using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;

namespace Artefactus.Desktop.Tests;

public sealed class ImportAndStartupTests
{
    [Fact]
    public async Task A_drop_imports_html_files_and_folders_as_drops_and_skips_the_rest()
    {
        using var folder = new TempFolder();
        var page = folder.File("weekly report.html", "<html><head><title> Weekly &amp; report </title></head><body>x</body></html>");
        var site = Path.Combine(folder.Path, "my_site");
        folder.File(Path.Combine("my_site", "index.html"), "<html><body>no title</body></html>");
        var pdf = folder.File("paper.pdf", "%PDF");
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(2, clock), clock: clock);
        await harness.Model.InitializeAsync();

        var imported = await harness.Model.ImportAsync([page, site, pdf, Path.Combine(folder.Path, "missing.html")]);

        Assert.Equal(2, imported.Count);
        Assert.Equal([(page, "Weekly & report"), (site, "My site")], harness.Store.Imports.Select(i => (i.Path, i.Metadata.Title)));
        Assert.All(harness.Store.Imports, i => Assert.Equal(ArtifactSource.Drop, i.Metadata.Source));
        Assert.Contains("Imported 2 artefacts.", harness.Model.Notice, StringComparison.Ordinal);
        Assert.Contains("paper.pdf", harness.Model.Notice, StringComparison.Ordinal);
        Assert.Equal(imported[^1], harness.Feed.Selected?.Id);
        Assert.Equal(imported[^1], harness.Feed.Cards[0].Id);
    }

    [Fact]
    public async Task A_failed_import_is_reported()
    {
        using var folder = new TempFolder();
        var page = folder.File("a.html", "<title>A</title>");
        using var harness = new Harness();
        harness.Store.ImportFailure = new InvalidOperationException("The artifact is larger than 50 MB.");

        var imported = await harness.Model.ImportAsync([page]);

        Assert.Empty(imported);
        Assert.Contains("larger than 50 MB", harness.Model.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_command_line_import_uses_the_given_metadata_or_the_page_title()
    {
        using var folder = new TempFolder();
        var page = folder.File("x.html", "<title>From the page</title>");
        var store = new FakeArtifactStore();

        var first = await CommandLineImport.RunAsync(store, new ImportCommand(page, null, " notes ", "Reports", ["a", "b"]));
        var second = await CommandLineImport.RunAsync(store, new ImportCommand(page, "Given title", null, null, []));
        var missing = await CommandLineImport.RunAsync(store, new ImportCommand(Path.Combine(folder.Path, "nope.html"), null, null, null, []));

        Assert.True(first.Ok);
        Assert.NotNull(first.Id);
        Assert.Equal(("From the page", "notes", "Reports", ArtifactSource.Import), (store.Imports[0].Metadata.Title, store.Imports[0].Metadata.Project,
            store.Imports[0].Metadata.Category, store.Imports[0].Metadata.Source));
        Assert.Equal(["a", "b"], store.Imports[0].Metadata.Tags);
        Assert.Equal("Given title", store.Imports[1].Metadata.Title);
        Assert.Null(store.Imports[1].Metadata.Tags);
        Assert.True(second.Ok);
        Assert.False(missing.Ok);
        Assert.Equal(2, store.Imports.Count);
    }

    [Fact]
    public void The_command_line_parses_import_with_metadata()
    {
        Assert.True(StartupOptions.TryParse(["--import", @"C:\reports\a.html", "--title", "Q3 report", "--project", "notes", "--category",
            "Reports", "--tags", "q3, finance ,,", "--data", @"D:\alt"], out var options, out var error), error);
        var import = options.Import!;
        Assert.Equal(@"C:\reports\a.html", import.Path);
        Assert.Equal("Q3 report", import.Title);
        Assert.Equal("notes", import.Project);
        Assert.Equal("Reports", import.Category);
        Assert.Equal(["q3", "finance"], import.Tags);
        Assert.Equal(@"D:\alt", options.DataRoot);
        Assert.False(options.Background);
    }

    [Theory]
    [InlineData(new string[0], false, false)]
    [InlineData(new[] { "--background" }, true, false)]
    [InlineData(new[] { "--version" }, false, true)]
    [InlineData(new[] { "--veloapp-firstrun" }, false, false)]
    public void Plain_starts_parse(string[] args, bool background, bool version)
    {
        Assert.True(StartupOptions.TryParse(args, out var options, out _));
        Assert.Equal(background, options.Background);
        Assert.Equal(version, options.ShowVersion);
        Assert.Null(options.Import);
    }

    [Theory]
    [InlineData(new[] { "--import" }, "--import needs")]
    [InlineData(new[] { "--import", "--title", "x" }, "--import needs")]
    [InlineData(new[] { "--title", "x" }, "only goes with --import")]
    [InlineData(new[] { "--import", "a.html", "--background" }, "do not go together")]
    [InlineData(new[] { "--data" }, "--data needs")]
    [InlineData(new[] { "--whatever" }, "Unknown argument")]
    public void Bad_command_lines_say_what_is_wrong(string[] args, string expected)
    {
        Assert.False(StartupOptions.TryParse(args, out _, out var error));
        Assert.Contains(expected, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_start_reaches_the_running_copy_through_the_pipe()
    {
        var name = "Artefactus-test-" + Guid.NewGuid().ToString("N")[..10];
        var received = new List<InstanceRequest>();
        await using (var server = new InstanceChannelServer(name, request =>
                     {
                         lock (received) received.Add(request);
                         return Task.FromResult(request.Command == InstanceRequest.Show
                             ? new InstanceResponse(true)
                             : new InstanceResponse(true, "Imported X v1", "X", 1));
                     }))
        {
            server.Start();
            var show = await InstanceChannelClient.SendAsync(name, new InstanceRequest(InstanceRequest.Show), TimeSpan.FromSeconds(10));
            var import = await InstanceChannelClient.SendAsync(name,
                InstanceRequest.ForImport(new ImportCommand("rel\\page.html", "T", "P", null, ["t"])), TimeSpan.FromSeconds(10));

            Assert.True(show!.Ok);
            Assert.Equal(("X", 1, "Imported X v1"), (import!.Id, import.Version, import.Message));
            Assert.Equal(2, received.Count);
            Assert.True(Path.IsPathFullyQualified(received[1].Path!));
            Assert.Equal(("T", "P"), (received[1].Title, received[1].Project));
            Assert.Equal(["t"], received[1].Tags!);
        }

        Assert.Null(await InstanceChannelClient.SendAsync(name, new InstanceRequest(InstanceRequest.Show), TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void Two_data_folders_get_two_pipes_and_two_mutexes()
    {
        Assert.Equal(InstanceChannelServer.PipeNameFor(@"C:\Data\A"), InstanceChannelServer.PipeNameFor(@"c:\data\a\"));
        Assert.NotEqual(InstanceChannelServer.PipeNameFor(@"C:\Data\A"), InstanceChannelServer.PipeNameFor(@"C:\Data\B"));
        Assert.StartsWith("Local\\Artefactus-", SingleInstanceGuard.MutexName(@"C:\Data\A"), StringComparison.Ordinal);
    }

    [Fact]
    public void Autostart_writes_only_its_own_value_and_only_for_an_installed_copy()
    {
        var key = new FakeRunKey();
        key.Values["SomethingElse"] = "\"other.exe\"";
        var installed = true;
        var autostart = new WindowsAutostart(key, () => installed, () => @"C:\Apps\ArtefactusApp\current\Artefactus.exe");

        autostart.Set(true);
        Assert.Equal("\"C:\\Apps\\ArtefactusApp\\current\\Artefactus.exe\" --background", key.Values[WindowsAutostart.RunName]);
        Assert.True(autostart.IsEnabled);
        autostart.Set(false);
        Assert.False(autostart.IsEnabled);
        Assert.Equal("\"other.exe\"", key.Values["SomethingElse"]);

        installed = false;
        Assert.Throws<InvalidOperationException>(() => autostart.Set(true));
        WindowsAutostart.Align(true, autostart);
        Assert.False(autostart.IsEnabled);
        Assert.Single(key.Values);
    }

    [Fact]
    public void Only_the_current_folder_of_an_install_counts_as_installed()
    {
        using var folder = new TempFolder();
        var current = Path.Combine(folder.Path, "ArtefactusApp", "current");
        Directory.CreateDirectory(current);
        Assert.False(WindowsAutostart.IsInstalledCopy(current));
        Directory.CreateDirectory(Path.Combine(folder.Path, "ArtefactusApp", "packages"));
        Assert.True(WindowsAutostart.IsInstalledCopy(current));
        Assert.False(WindowsAutostart.IsInstalledCopy(Path.Combine(folder.Path, "ArtefactusApp")));
    }

    [Fact]
    public async Task Housekeeping_runs_at_start_and_then_on_its_interval()
    {
        var maintenance = new CountingMaintenance();
        await using (var scheduler = new MaintenanceScheduler(maintenance, TimeSpan.FromMilliseconds(40), TimeSpan.Zero))
        {
            scheduler.Start();
            var until = DateTime.UtcNow.AddSeconds(5);
            while (maintenance.Runs < 3 && DateTime.UtcNow < until) await Task.Delay(10);
        }

        Assert.True(maintenance.Runs >= 3);
        var after = maintenance.Runs;
        await Task.Delay(120);
        Assert.Equal(after, maintenance.Runs);
    }

    sealed class CountingMaintenance : IStoreMaintenance
    {
        int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public Task RunOnceAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref _runs);
            if (_runs == 2) throw new IOException("a locked file");
            return Task.CompletedTask;
        }
    }
}
