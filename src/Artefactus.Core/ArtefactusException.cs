namespace Artefactus.Core;

/// <summary>
/// A refusal of the store that the caller can fix: a missing artifact, a bad argument, a limit. <see cref="Code"/> is a
/// stable word for programs; <see cref="Message"/> says what is wrong and <see cref="Hint"/> what to do about it.
/// </summary>
public sealed class ArtefactusException : Exception
{
    public const string NotFound = "not_found";
    public const string InvalidArgument = "invalid_argument";
    public const string TooLarge = "too_large";
    public const string Conflict = "conflict";
    public const string InTrash = "in_trash";
    public const string FilesInUse = "files_in_use";

    public ArtefactusException(string code, string message, string? hint = null) : base(message)
    {
        Code = code;
        Hint = hint;
    }

    public string Code { get; }

    public string? Hint { get; }

    internal static ArtefactusException Invalid(string message, string? hint = null) => new(InvalidArgument, message, hint);

    internal static ArtefactusException Missing(string id) =>
        new(NotFound, $"There is no artifact '{id}'.", "Check the id; list_artifacts shows the existing ones.");
}

/// <summary>The limits of one artifact and of its metadata. The MCP schemas repeat them.</summary>
public static class StoreLimits
{
    public const long MaxArtifactBytes = 50L * 1024 * 1024;
    public const int MaxFiles = 2000;
    public const int MaxTitle = 200;
    public const int MaxDescription = 2000;
    public const int MaxNote = 500;
    public const int MaxProject = 100;
    public const int MaxCategory = 60;
    public const int MaxAuthor = 100;
    public const int MaxTags = 20;
    public const int MaxTagLength = 40;

    /// <summary>A published artifact above this size gets a warning.</summary>
    public const long LargeArtifactBytes = 20L * 1024 * 1024;

    /// <summary>A file path inside a working folder, as a full path, may not be longer than this (MAX_PATH without long path support).</summary>
    public const int MaxFullPath = 240;
}
