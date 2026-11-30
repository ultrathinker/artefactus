using System.Globalization;
using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;

namespace Artefactus.Desktop.Tests;

/// <summary>Artifacts for tests and snapshots; times are relative to the fake clock.</summary>
public static class SampleData
{
    /// <summary>A valid upper-case ULID-shaped id: 22 letters and four digits.</summary>
    public static string Id(int n) => "01JDAAAAAAAAAAAAAAAAAA" + n.ToString("D4", CultureInfo.InvariantCulture);

    public static ArtifactSummary Summary(string id, string title, IClock clock, double minutesAgo = 10, string? project = null,
        string? author = "Codex", int version = 1, bool seen = true, ArtifactState state = ArtifactState.Published,
        IReadOnlyList<string>? tags = null, string? categoryId = null, string? categoryName = null, bool hot = true,
        ArtifactSource source = ArtifactSource.Mcp, string? description = null, string? headline = null)
    {
        var at = clock.UtcNow.AddMinutes(-minutesAgo);
        return new ArtifactSummary(id, title, description, project, categoryId, categoryName, tags ?? [], author, source, state,
            "index.html", state == ArtifactState.Draft ? 0 : version, at.AddHours(-1), at,
            state == ArtifactState.Draft ? null : at, seen ? at : null, seen, hot, 12345, null, headline);
    }

    /// <summary>A store with <paramref name="count"/> published artifacts, one minute apart, newest first by number.</summary>
    public static FakeArtifactStore Store(int count, FakeClock? clock = null)
    {
        clock ??= new FakeClock();
        var store = new FakeArtifactStore(clock);
        for (var i = 0; i < count; i++)
            store.Add(Summary(Id(i), "Artifact " + i.ToString(CultureInfo.InvariantCulture), clock, minutesAgo: i + 1,
                project: i % 3 == 0 ? "artefactus" : i % 3 == 1 ? "notes" : null, tags: i % 2 == 0 ? ["report"] : ["chart", "draft"]));
        return store;
    }

    /// <summary>A store that looks like a real feed, for snapshots.</summary>
    public static FakeArtifactStore Showcase(FakeClock clock)
    {
        var store = new FakeArtifactStore(clock);
        var research = store.AddCategory("Research");
        var reports = store.AddCategory("Reports");
        store.Add(Summary(Id(1), "Release 2.12 readiness: test matrix and open risks", clock, 3, "notes", "Claude Code", 3, seen: false,
            tags: ["release", "qa"], categoryId: reports.Id, categoryName: reports.Name));
        store.Add(Summary(Id(2), "Comparison of local TTS engines on a laptop", clock, 42, "voice-lab", "Codex", 1, seen: false,
            tags: ["benchmark"], categoryId: research.Id, categoryName: research.Name));
        store.Add(Summary(Id(3), "Patchbay gateway: latency per jack over the last week", clock, 130, "patchbay", "DeepSeek", 2,
            tags: ["dashboard"]));
        store.Add(Summary(Id(4), "Draft: onboarding flow for the tray app", clock, 200, "artefactus", "Qwen", state: ArtifactState.Draft));
        store.Add(Summary(Id(5), "Weekly digest of agent activity", clock, 60 * 26, null, "GLM", 5, hot: false, tags: ["digest"]));
        store.Add(Summary(Id(6), "Chess opening explorer from scoresheet photos", clock, 60 * 72, "chess", "Gemini", 1));
        return store;
    }

    public static ArtefactusSettings Settings(int contentPort = 39301) => new() { ContentPort = contentPort };
}
