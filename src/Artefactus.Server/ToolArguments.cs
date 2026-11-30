using System.Text.Json;
using Artefactus.Core;

namespace Artefactus.Server;

/// <summary>Reads tool arguments strictly: an unknown field or a wrong type is a clear refusal, not a silent default.</summary>
internal static class ToolArguments
{
    public static void CheckKnown(JsonElement arguments, params string[] allowed)
    {
        if (arguments.ValueKind != JsonValueKind.Object) return;
        foreach (var property in arguments.EnumerateObject())
        {
            if (Array.IndexOf(allowed, property.Name) < 0)
                throw Invalid($"Unknown field '{property.Name}'.", "Allowed fields: " + string.Join(", ", allowed) + ".");
        }
    }

    public static string? OptionalString(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out var value) ||
            value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String) throw Invalid($"'{name}' must be a string.");
        return value.GetString();
    }

    public static string RequiredString(JsonElement arguments, string name, string? hint = null) =>
        OptionalString(arguments, name) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw Invalid($"'{name}' is required.", hint);

    public static bool? OptionalBool(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out var value) ||
            value.ValueKind == JsonValueKind.Null)
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Invalid($"'{name}' must be true or false."),
        };
    }

    public static int? OptionalInt(JsonElement arguments, string name, int min, int max)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out var value) ||
            value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
            throw Invalid($"'{name}' must be a whole number.");
        if (number < min || number > max) throw Invalid($"'{name}' must be between {min} and {max}.");
        return number;
    }

    public static IReadOnlyList<string>? OptionalStrings(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out var value) ||
            value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Array) throw Invalid($"'{name}' must be an array of strings.");
        var result = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) throw Invalid($"'{name}' must be an array of strings.");
            result.Add(item.GetString() ?? string.Empty);
        }

        return result;
    }

    /// <summary>
    /// The files of create/update plus the html shortcut: html becomes the start page (<paramref name="entry"/>), files are
    /// [{path, text}|{path, base64}]. Null when neither is given.
    /// </summary>
    public static List<ArtifactFile>? Files(JsonElement arguments, string entry)
    {
        var html = OptionalString(arguments, "html");
        List<ArtifactFile>? files = null;
        if (arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("files", out var value) &&
            value.ValueKind != JsonValueKind.Null)
        {
            if (value.ValueKind != JsonValueKind.Array) throw Invalid("'files' must be an array of {path, text} or {path, base64}.");
            files = [];
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) throw Invalid("Every entry of 'files' must be an object {path, text|base64}.");
                CheckKnown(item, "path", "text", "base64");
                var path = RequiredString(item, "path");
                var text = OptionalString(item, "text");
                var base64 = OptionalString(item, "base64");
                if ((text is null) == (base64 is null))
                    throw Invalid($"The file '{path}' needs exactly one of 'text' or 'base64'.",
                        "Use text for text files (HTML, CSS, JS, JSON, SVG) and base64 for binary files.");
                byte[]? bytes = null;
                if (base64 is not null)
                {
                    try
                    {
                        bytes = Convert.FromBase64String(base64);
                    }
                    catch (FormatException)
                    {
                        throw Invalid($"The base64 of '{path}' is not valid.", "Send standard base64 (A-Z a-z 0-9 + /, padded with =).");
                    }
                }

                files.Add(new ArtifactFile(path, text, bytes));
            }
        }

        if (html is null) return files;
        files ??= [];
        if (files.Any(f => string.Equals(f.Path.Replace('\\', '/'), entry, StringComparison.OrdinalIgnoreCase)))
            throw Invalid($"'html' and a file named '{entry}' were both sent.", "Send the start page once: either in html or in files.");
        files.Insert(0, new ArtifactFile(entry, html, null));
        return files;
    }

    public static ArtefactusException Invalid(string message, string? hint = null) =>
        new(ArtefactusException.InvalidArgument, message, hint);
}
