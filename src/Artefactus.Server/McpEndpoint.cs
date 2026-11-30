using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;

namespace Artefactus.Server;

/// <summary>
/// The MCP endpoint: one JSON-RPC message per POST, no server-side session. Notifications and responses are answered
/// with 202; protocol mistakes with 400 and an error without an id; batches are refused.
/// </summary>
internal sealed class McpEndpoint
{
    public const string LatestVersion = "2025-11-25";

    public static readonly string[] SupportedVersions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    static readonly string ServerVersion =
        typeof(McpEndpoint).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    readonly McpTools _tools;

    public McpEndpoint(McpTools tools) => _tools = tools;

    public async Task HandleAsync(HttpContext context, CallContext caller, CancellationToken shutdown)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, shutdown);
        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(context.Request.Body, default, linked.Token).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, null, -32700, "The MCP request was not valid JSON.");
            return;
        }
        catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            await WriteErrorAsync(context, StatusCodes.Status413PayloadTooLarge, null, -32600,
                "The MCP request is larger than 80 MB. Send fewer or smaller files per call.");
            return;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using (document)
        {
            await HandleMessageAsync(context, document.RootElement, caller, linked.Token).ConfigureAwait(false);
        }
    }

    async Task HandleMessageAsync(HttpContext context, JsonElement root, CallContext caller, CancellationToken ct)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, null, -32600,
                "Batch messages are not supported; send one JSON-RPC message per request.");
            return;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, null, -32600, "The MCP request must be a JSON object.");
            return;
        }

        var hasMethod = root.TryGetProperty("method", out var methodElement) && methodElement.ValueKind == JsonValueKind.String;
        var method = hasMethod ? methodElement.GetString() : null;
        var hasId = root.TryGetProperty("id", out var idElement);

        var version = context.Request.Headers["MCP-Protocol-Version"].ToString();
        if (method != "initialize" && !string.IsNullOrEmpty(version) && Array.IndexOf(SupportedVersions, version) < 0)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, null, -32600,
                $"Unsupported MCP protocol version '{version}'. Supported versions: {string.Join(", ", SupportedVersions)}.");
            return;
        }

        if (!hasMethod)
        {
            if (root.TryGetProperty("result", out _) || root.TryGetProperty("error", out _))
            {
                context.Response.StatusCode = StatusCodes.Status202Accepted;
                return;
            }

            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, null, -32600, "The MCP request needs a method.");
            return;
        }

        if (method!.StartsWith("notifications/", StringComparison.Ordinal) || !hasId)
        {
            context.Response.StatusCode = StatusCodes.Status202Accepted;
            return;
        }

        var id = IdNode(idElement);
        try
        {
            var result = method switch
            {
                "initialize" => Initialize(root),
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject { ["tools"] = McpToolCatalog.Tools() },
                "tools/call" => await CallToolAsync(root, caller, ct).ConfigureAwait(false),
                _ => throw new McpRpcException(-32601, $"The MCP method '{method}' is not supported."),
            };
            await HttpJson.WriteAsync(context, StatusCodes.Status200OK, HttpJson.RpcResult(id, result));
        }
        catch (McpRpcException error)
        {
            await WriteErrorAsync(context, StatusCodes.Status200OK, id, error.Code, error.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The caller went away or the server is stopping; there is nobody left to answer.
        }
        catch (Exception error)
        {
            Core.Log.Error("The MCP request failed: " + error.Message, error);
            await WriteErrorAsync(context, StatusCodes.Status200OK, id, -32603, "The server could not complete the request. Try again.");
        }
    }

    static JsonObject Initialize(JsonElement root)
    {
        string? requested = null;
        if (root.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Object &&
            parameters.TryGetProperty("protocolVersion", out var versionElement) && versionElement.ValueKind == JsonValueKind.String)
            requested = versionElement.GetString();

        var selected = requested is not null && Array.IndexOf(SupportedVersions, requested) >= 0 ? requested : LatestVersion;
        return new JsonObject
        {
            ["protocolVersion"] = selected,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject { ["listChanged"] = false },
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = McpText.ServerName,
                ["title"] = "Artefactus",
                ["version"] = ServerVersion,
            },
            ["instructions"] = McpText.Instructions,
        };
    }

    async Task<JsonObject> CallToolAsync(JsonElement root, CallContext caller, CancellationToken ct)
    {
        if (!root.TryGetProperty("params", out var parameters) || parameters.ValueKind != JsonValueKind.Object)
            throw new McpRpcException(-32602, "tools/call needs params with a tool name and its arguments.");

        if (!parameters.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(nameElement.GetString()))
            throw new McpRpcException(-32602, "tools/call needs the name of a tool.");

        var arguments = parameters.TryGetProperty("arguments", out var argumentsElement) ? argumentsElement : default;
        if (arguments.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null))
            throw new McpRpcException(-32602, "tools/call arguments must be a JSON object.");

        var outcome = await _tools.InvokeAsync(nameElement.GetString()!, arguments, caller, ct).ConfigureAwait(false);
        var result = new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject
            {
                ["type"] = "text",
                ["text"] = outcome.Text,
            }),
            ["isError"] = outcome.IsError,
        };
        if (outcome.Structured is not null) result["structuredContent"] = outcome.Structured;
        return result;
    }

    static JsonNode? IdNode(JsonElement id) => id.ValueKind switch
    {
        JsonValueKind.String => JsonValue.Create(id.GetString()),
        JsonValueKind.Null => null,
        _ => JsonNode.Parse(id.GetRawText()),
    };

    static Task WriteErrorAsync(HttpContext context, int status, JsonNode? id, int code, string message) =>
        HttpJson.WriteAsync(context, status, HttpJson.RpcError(id, code, message));
}
