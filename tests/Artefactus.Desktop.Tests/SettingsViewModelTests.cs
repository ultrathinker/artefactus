using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;

namespace Artefactus.Desktop.Tests;

public sealed class SettingsViewModelTests
{
    sealed class Rig : IDisposable
    {
        public Rig(FakeArtifactStore? store = null)
        {
            Store = store ?? SampleData.Showcase(Clock);
            Model = new SettingsViewModel(Settings, Store, Styles, Token, Server, Autostart, Clipboard, Shell, Confirmer,
                new ImmediateDispatcher(), @"X:\data\Artefactus", () => GalleryOpened++);
        }

        public FakeClock Clock { get; } = new();
        public FakeArtifactStore Store { get; }
        public FakeSettingsStore Settings { get; } = new();
        public FakeStyleRegistry Styles { get; } = new();
        public FakeTokenStore Token { get; } = new();
        public FakeServerControl Server { get; } = new();
        public FakeAutostart Autostart { get; } = new();
        public FakeClipboard Clipboard { get; } = new();
        public FakeShell Shell { get; } = new();
        public FakeConfirmer Confirmer { get; } = new();
        public int GalleryOpened { get; private set; }
        public SettingsViewModel Model { get; }

        public void Dispose() => Model.Dispose();
    }

    [Fact]
    public void General_values_are_saved_the_moment_they_change()
    {
        using var rig = new Rig();
        var model = rig.Model;

        model.Notifications = false;
        model.ArchiveAfterDays = 30;
        model.KeepVersions = 0;
        model.KeepVersionDays = 90;
        model.TrashDays = 7;
        model.Autostart = false;

        var saved = rig.Settings.Current;
        Assert.False(saved.Notifications);
        Assert.Equal(30, saved.ArchiveAfterDays);
        Assert.Equal(1, saved.KeepVersions);
        Assert.Equal(90, saved.KeepVersionDays);
        Assert.Equal(7, saved.TrashDays);
        Assert.False(saved.Autostart);
        Assert.Equal(30, model.ArchiveAfterDays);

        rig.Autostart.IsEnabled = false;
        model.Autostart = true;
        Assert.True(rig.Settings.Current.Autostart);
        Assert.Equal([true], rig.Autostart.Calls);

        model.OpenDataFolder();
        Assert.Equal([@"X:\data\Artefactus"], rig.Shell.Folders);
    }

    [Fact]
    public void An_uninstalled_copy_keeps_the_autostart_choice_without_touching_the_registry()
    {
        using var rig = new Rig();
        rig.Settings.Update(s => s with { Autostart = false });
        rig.Autostart.CanRegister = false;

        rig.Model.Autostart = true;

        Assert.True(rig.Settings.Current.Autostart);
        Assert.Empty(rig.Autostart.Calls);
        Assert.NotNull(rig.Model.GeneralMessage);
    }

    [Fact]
    public async Task The_network_tab_switches_lan_applies_the_port_and_restarts_the_server()
    {
        using var rig = new Rig();
        var model = rig.Model;

        model.AllowLan = false;
        await Task.Yield();
        Assert.False(rig.Settings.Current.AllowLan);
        Assert.Equal(1, rig.Server.Restarts);
        Assert.Equal("Network access is off.", model.NetworkAgentsText);

        model.PortText = "80";
        await model.ApplyPortAsync();
        Assert.Equal(39300, rig.Settings.Current.McpPort);
        Assert.NotNull(model.NetworkMessage);

        model.PortText = "39301";
        await model.ApplyPortAsync();
        Assert.Equal(39300, rig.Settings.Current.McpPort);

        model.PortText = "39500";
        Assert.True(model.PortChanged);
        await model.ApplyPortAsync();
        Assert.Equal(39500, rig.Settings.Current.McpPort);
        Assert.Equal(2, rig.Server.Restarts);
        Assert.False(model.PortChanged);
        Assert.Contains("localport=39500", model.FirewallCommand, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_token_is_hidden_until_shown_and_copies_and_regenerates()
    {
        using var rig = new Rig();
        var model = rig.Model;

        Assert.DoesNotContain("tok-", model.TokenText, StringComparison.Ordinal);
        Assert.Contains("Bearer <token>", model.NetworkAgentsText, StringComparison.Ordinal);
        Assert.Contains("http://192.168.1.20:39300/mcp", model.NetworkAgentsText, StringComparison.Ordinal);

        model.TokenVisible = true;
        Assert.Equal(rig.Token.Token, model.TokenText);
        Assert.Contains("Bearer " + rig.Token.Token, model.NetworkAgentsText, StringComparison.Ordinal);

        await model.CopyTokenAsync();
        Assert.Equal(rig.Token.Token, rig.Clipboard.Text);

        rig.Confirmer.Answer = false;
        await model.RegenerateTokenAsync();
        Assert.StartsWith("tok-0-", model.TokenText, StringComparison.Ordinal);
        rig.Confirmer.Answer = true;
        await model.RegenerateTokenAsync();
        Assert.StartsWith("tok-1-", model.TokenText, StringComparison.Ordinal);

        await model.CopyNetworkLinesAsync();
        Assert.Contains("\"url\":\"http://192.168.1.20:39300/mcp\"", rig.Clipboard.Text, StringComparison.Ordinal);
        Assert.Contains(rig.Token.Token, rig.Clipboard.Text, StringComparison.Ordinal);

        Assert.Equal("http://127.0.0.1:39300/mcp", model.PatchbayUrl);
    }

    [Fact]
    public async Task The_test_button_asks_the_server_to_call_its_lan_addresses()
    {
        using var rig = new Rig();
        await rig.Model.TestAsync();
        Assert.Equal(1, rig.Server.LanTests);
        Assert.StartsWith("OK: http://192.168.1.20:39300/mcp", rig.Model.TestResult, StringComparison.Ordinal);
        Assert.False(rig.Model.Testing);

        rig.Server.LanResults = [new("http://10.0.0.5:39300/mcp", false, "No answer: refused.")];
        await rig.Model.TestAsync();
        Assert.Equal("Failed: http://10.0.0.5:39300/mcp — No answer: refused.", rig.Model.TestResult);
    }

    [Fact]
    public void The_server_status_shows_the_last_error()
    {
        using var rig = new Rig();
        Assert.Equal(Strings.ServerRunning, rig.Model.ServerStatus);
        rig.Server.IsRunning = false;
        rig.Server.LastError = "Port 39300 is busy.";
        Assert.Equal("Port 39300 is busy.", rig.Model.ServerStatus);
    }

    [Fact]
    public async Task Categories_can_be_added_renamed_merged_and_deleted()
    {
        using var rig = new Rig();
        var model = rig.Model;
        await model.LoadCategoriesAsync();
        Assert.Equal(["Research", "Reports"], model.Categories.Select(c => c.Name));

        model.NewCategoryName = "research";
        await model.AddCategoryAsync();
        Assert.Equal(2, model.Categories.Count);
        Assert.NotNull(model.CategoriesMessage);

        model.NewCategoryName = "Ideas";
        await model.AddCategoryAsync();
        Assert.Equal(["Research", "Reports", "Ideas"], model.Categories.Select(c => c.Name));
        Assert.Equal("", model.NewCategoryName);

        model.SelectedCategory = model.Categories.Single(c => c.Name == "Ideas");
        model.RenameText = "Notes";
        await model.RenameCategoryAsync();
        Assert.Contains(model.Categories, c => c.Name == "Notes");

        model.SelectedCategory = model.Categories.Single(c => c.Name == "Research");
        Assert.DoesNotContain(model.MergeTargets, c => c.Name == "Research");
        model.MergeTarget = model.MergeTargets.Single(c => c.Name == "Reports");
        await model.MergeCategoryAsync();
        Assert.Equal(["Reports", "Notes"], model.Categories.Select(c => c.Name));
        Assert.Equal(2, model.Categories.Single(c => c.Name == "Reports").Count);

        model.SelectedCategory = model.Categories.Single(c => c.Name == "Reports");
        rig.Confirmer.Answer = false;
        await model.DeleteCategoryAsync();
        Assert.Equal(2, model.Categories.Count);
        rig.Confirmer.Answer = true;
        await model.DeleteCategoryAsync();
        Assert.Equal(["Notes"], model.Categories.Select(c => c.Name));
        Assert.Contains("stay, without a category", rig.Confirmer.Questions[^1], StringComparison.Ordinal);
        Assert.All(rig.Store.Items, i => Assert.NotEqual("Reports", i.CategoryName));
    }

    [Fact]
    public async Task The_trash_lists_deleted_artifacts_and_restores_or_purges_them()
    {
        using var rig = new Rig();
        await rig.Store.SoftDeleteAsync(SampleData.Id(2));
        await rig.Store.SoftDeleteAsync(SampleData.Id(3));
        var model = rig.Model;
        await model.LoadTrashAsync();
        Assert.Equal(2, model.Trash.Count);

        await model.RestoreAsync(model.Trash.Single(i => i.Id == SampleData.Id(2)));
        Assert.Equal([SampleData.Id(2)], rig.Store.Restored);
        Assert.Single(model.Trash);

        rig.Confirmer.Answer = false;
        await model.PurgeAsync(model.Trash[0]);
        Assert.Empty(rig.Store.Purged);
        rig.Confirmer.Answer = true;
        await model.PurgeAsync(model.Trash[0]);
        Assert.Equal([SampleData.Id(3)], rig.Store.Purged);
        Assert.Empty(model.Trash);
        Assert.Equal(Strings.TrashEmpty, model.TrashMessage);
    }

    [Fact]
    public void The_styles_tab_sets_the_main_style_and_opens_the_gallery()
    {
        using var rig = new Rig();
        Assert.Equal("artefactus", rig.Model.MainStyleId);
        rig.Model.MainStyleId = "anthropic-html";
        Assert.Equal(["anthropic-html"], rig.Styles.MainStyleChanges);
        Assert.Equal("anthropic-html", rig.Model.MainStyleId);
        rig.Model.OpenGallery();
        Assert.Equal(1, rig.GalleryOpened);
        Assert.Equal(2, rig.Model.StylePacks.Count);
    }
}
