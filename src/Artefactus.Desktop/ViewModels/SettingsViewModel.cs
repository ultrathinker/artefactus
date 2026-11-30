using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>
/// The settings window as a model. Simple values are saved the moment they change; the network values that need a restart
/// of the server apply with the Apply button (the LAN switch applies at once). Categories and the trash act on the store.
/// </summary>
public sealed class SettingsViewModel : ObservableObject, IDisposable
{
    readonly ISettingsStore _settings;
    readonly IArtifactStore _store;
    readonly IStyleRegistry _styles;
    readonly ILanTokenStore _token;
    readonly IServerControl _server;
    readonly IAutostart _autostart;
    readonly IClipboardService _clipboard;
    readonly IShellService _shell;
    readonly IConfirmer _confirmer;
    readonly IUiDispatcher _ui;
    readonly Action _openGallery;
    string _portText;
    bool _tokenVisible;
    string? _tokenCache;
    string? _networkMessage;
    string? _testResult;
    bool _testing;
    string _newCategory = "";
    CategoryInfo? _selectedCategory;
    string _renameText = "";
    CategoryInfo? _mergeTarget;
    string? _categoriesMessage;
    string? _trashMessage;
    string? _generalMessage;
    bool _disposed;

    public SettingsViewModel(ISettingsStore settings, IArtifactStore store, IStyleRegistry styles, ILanTokenStore token,
        IServerControl server, IAutostart autostart, IClipboardService clipboard, IShellService shell, IConfirmer confirmer,
        IUiDispatcher ui, string dataFolder, Action openGallery, UpdateFlow? updates = null)
    {
        Updates = updates ?? new UpdateFlow(new NoUpdater(), ui, () => [], () => { });
        _settings = settings;
        _store = store;
        _styles = styles;
        _token = token;
        _server = server;
        _autostart = autostart;
        _clipboard = clipboard;
        _shell = shell;
        _confirmer = confirmer;
        _ui = ui;
        _openGallery = openGallery;
        DataFolder = dataFolder;
        _portText = settings.Current.McpPort.ToString(CultureInfo.InvariantCulture);
        _settings.Changed += OnSettingsChanged;
        _server.StatusChanged += OnServerChanged;
        _store.Changed += OnStoreChanged;
    }

    // General

    public bool Autostart
    {
        get => _settings.Current.Autostart;
        set
        {
            if (value == _settings.Current.Autostart) return;
            _settings.Update(s => s with { Autostart = value });
            WindowsAutostart.Align(value, _autostart);
            GeneralMessage = value && !_autostart.CanRegister ? "Only an installed copy starts with Windows; the choice is kept." : null;
            Raise();
        }
    }

    public bool Notifications
    {
        get => _settings.Current.Notifications;
        set
        {
            if (value == _settings.Current.Notifications) return;
            _settings.Update(s => s with { Notifications = value });
            Raise();
        }
    }

    public int ArchiveAfterDays
    {
        get => _settings.Current.ArchiveAfterDays;
        set => SaveNumber(value, 1, 3650, v => s => s with { ArchiveAfterDays = v });
    }

    public int KeepVersions
    {
        get => _settings.Current.KeepVersions;
        set => SaveNumber(value, 1, 10000, v => s => s with { KeepVersions = v });
    }

    public int KeepVersionDays
    {
        get => _settings.Current.KeepVersionDays;
        set => SaveNumber(value, 1, 3650, v => s => s with { KeepVersionDays = v });
    }

    public int TrashDays
    {
        get => _settings.Current.TrashDays;
        set => SaveNumber(value, 1, 3650, v => s => s with { TrashDays = v });
    }

    public string DataFolder { get; }

    public string? GeneralMessage
    {
        get => _generalMessage;
        private set => Set(ref _generalMessage, value);
    }

    public void OpenDataFolder() => _shell.OpenFolder(DataFolder);

    // Network

    public bool AllowLan
    {
        get => _settings.Current.AllowLan;
        set
        {
            if (value == _settings.Current.AllowLan) return;
            _settings.Update(s => s with { AllowLan = value });
            Raise();
            _ = RestartServerAsync();
        }
    }

    public string PortText
    {
        get => _portText;
        set
        {
            if (Set(ref _portText, value)) Raise(nameof(PortChanged));
        }
    }

    public bool PortChanged => _portText.Trim() != _settings.Current.McpPort.ToString(CultureInfo.InvariantCulture);

    public async Task ApplyPortAsync()
    {
        if (!int.TryParse(_portText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1024 or > 65535)
        {
            NetworkMessage = "The port must be a number from 1024 to 65535.";
            return;
        }

        if (port == _settings.Current.ContentPort)
        {
            NetworkMessage = "The content server already uses port " + port.ToString(CultureInfo.InvariantCulture) + ".";
            return;
        }

        _settings.Update(s => s with { McpPort = port });
        Raise(nameof(PortChanged));
        await RestartServerAsync();
    }

    public bool TokenVisible
    {
        get => _tokenVisible;
        set
        {
            if (!Set(ref _tokenVisible, value)) return;
            Raise(nameof(TokenText));
            Raise(nameof(NetworkAgentsText));
        }
    }

    /// <summary>The token, or dots while it is hidden.</summary>
    public string TokenText => _tokenVisible ? Token() : new string('•', 24);

    public async Task CopyTokenAsync()
    {
        await _clipboard.SetTextAsync(Token());
        NetworkMessage = "The token is on the clipboard.";
    }

    public async Task RegenerateTokenAsync()
    {
        if (!await _confirmer.ConfirmAsync(Strings.Regenerate, Strings.RegenerateQuestion, Strings.Regenerate)) return;
        try
        {
            _tokenCache = _token.Regenerate();
            NetworkMessage = "A new token is in use; give it to the agents on other machines.";
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            NetworkMessage = Strings.ActionFailed(e.Message);
        }

        Raise(nameof(TokenText));
        Raise(nameof(NetworkAgentsText));
    }

    /// <summary>The address Patchbay (or any agent on this machine) uses; no token is needed on loopback.</summary>
    public string PatchbayUrl => SafeServer(() => _server.McpLocalUrl,
        "http://127.0.0.1:" + _settings.Current.McpPort.ToString(CultureInfo.InvariantCulture) + "/mcp");

    public IReadOnlyList<string> LanUrls => _settings.Current.AllowLan ? SafeServer(() => _server.McpLanUrls, []) : [];

    /// <summary>Ready-to-copy lines for agents on other machines: the address and the header with the token.</summary>
    public string NetworkAgentsText
    {
        get
        {
            if (!_settings.Current.AllowLan) return "Network access is off.";
            var urls = LanUrls;
            if (urls.Count == 0) return "No network address was found on this machine.";
            var token = _tokenVisible ? Token() : "<token>";
            var lines = urls.Select(u => "URL:    " + u).ToList();
            lines.Add("Header: Authorization: Bearer " + token);
            return string.Join(Environment.NewLine, lines);
        }
    }

    public async Task CopyNetworkLinesAsync()
    {
        var urls = LanUrls;
        if (urls.Count == 0) return;
        var config = "{\"type\":\"http\",\"url\":\"" + urls[0] + "\",\"headers\":{\"Authorization\":\"Bearer " + Token() + "\"}}";
        await _clipboard.SetTextAsync(config);
        NetworkMessage = "An MCP client entry with the token is on the clipboard.";
    }

    public async Task CopyPatchbayUrlAsync()
    {
        await _clipboard.SetTextAsync(PatchbayUrl);
        NetworkMessage = "The address is on the clipboard.";
    }

    public string FirewallCommand => Artefactus.Server.ArtefactusServer.FirewallCommand(_settings.Current.McpPort);

    public async Task CopyFirewallCommandAsync()
    {
        await _clipboard.SetTextAsync(FirewallCommand);
        NetworkMessage = "The command is on the clipboard. Run it once in a terminal opened as administrator.";
    }

    public bool ServerRunning => SafeServer(() => _server.IsRunning, false);

    public string ServerStatus
    {
        get
        {
            var error = SafeServer(() => _server.LastError, null);
            if (error is not null) return error;
            return ServerRunning ? Strings.ServerRunning : Strings.ServerStopped;
        }
    }

    public string? NetworkMessage
    {
        get => _networkMessage;
        private set => Set(ref _networkMessage, value);
    }

    public string? TestResult
    {
        get => _testResult;
        private set => Set(ref _testResult, value);
    }

    public bool Testing
    {
        get => _testing;
        private set => Set(ref _testing, value);
    }

    /// <summary>Calls the server through each LAN address with the token, the way an agent on another machine would.</summary>
    public async Task TestAsync()
    {
        Testing = true;
        TestResult = "Testing…";
        try
        {
            var results = await _server.TestLanAsync();
            TestResult = results.Count == 0
                ? "Nothing to test."
                : string.Join(Environment.NewLine, results.Select(r => (r.Ok ? "OK: " : "Failed: ") + r.Url + " — " + r.Message));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            TestResult = Strings.ActionFailed(e.Message);
        }
        finally
        {
            Testing = false;
        }
    }

    async Task RestartServerAsync()
    {
        try
        {
            await _server.RestartAsync();
            NetworkMessage = null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            NetworkMessage = Strings.ActionFailed(e.Message);
            AppLog.Error("The server could not restart.", e);
        }

        RaiseNetwork();
    }

    string Token()
    {
        try
        {
            return _tokenCache ??= _token.GetOrCreate();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The LAN token could not be read.", e);
            return "";
        }
    }

    static T SafeServer<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return fallback;
        }
    }

    void RaiseNetwork()
    {
        Raise(nameof(AllowLan));
        Raise(nameof(PatchbayUrl));
        Raise(nameof(LanUrls));
        Raise(nameof(NetworkAgentsText));
        Raise(nameof(ServerRunning));
        Raise(nameof(ServerStatus));
        Raise(nameof(FirewallCommand));
    }

    // Categories

    public ObservableCollection<CategoryInfo> Categories { get; } = [];

    public string NewCategoryName
    {
        get => _newCategory;
        set => Set(ref _newCategory, value);
    }

    public CategoryInfo? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (!Set(ref _selectedCategory, value)) return;
            RenameText = value?.Name ?? "";
            if (_mergeTarget?.Id == value?.Id) MergeTarget = null;
            Raise(nameof(MergeTargets));
        }
    }

    public string RenameText
    {
        get => _renameText;
        set => Set(ref _renameText, value);
    }

    /// <summary>Every category except the selected one.</summary>
    public IReadOnlyList<CategoryInfo> MergeTargets => Categories.Where(c => c.Id != _selectedCategory?.Id).ToList();

    public CategoryInfo? MergeTarget
    {
        get => _mergeTarget;
        set => Set(ref _mergeTarget, value);
    }

    public string? CategoriesMessage
    {
        get => _categoriesMessage;
        private set => Set(ref _categoriesMessage, value);
    }

    public async Task LoadCategoriesAsync()
    {
        try
        {
            var list = await _store.GetCategoriesAsync();
            var keep = _selectedCategory?.Id;
            Categories.Clear();
            foreach (var category in list.OrderBy(c => c.Sort).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)) Categories.Add(category);
            _selectedCategory = Categories.FirstOrDefault(c => c.Id == keep);
            Raise(nameof(SelectedCategory));
            Raise(nameof(MergeTargets));
            if (_mergeTarget is not null) _mergeTarget = Categories.FirstOrDefault(c => c.Id == _mergeTarget.Id);
            Raise(nameof(MergeTarget));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            CategoriesMessage = Strings.ActionFailed(e.Message);
        }
    }

    public Task AddCategoryAsync()
    {
        var name = _newCategory.Trim();
        if (name.Length == 0) return Task.CompletedTask;
        if (Categories.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            CategoriesMessage = "That category exists already.";
            return Task.CompletedTask;
        }

        return RunCategoryActionAsync(async () =>
        {
            await _store.CreateCategoryAsync(name);
            NewCategoryName = "";
        });
    }

    public Task RenameCategoryAsync()
    {
        var name = _renameText.Trim();
        if (_selectedCategory is not { } category || name.Length == 0 || name == category.Name) return Task.CompletedTask;
        return RunCategoryActionAsync(() => _store.RenameCategoryAsync(category.Id, name));
    }

    public async Task DeleteCategoryAsync()
    {
        if (_selectedCategory is not { } category) return;
        if (!await _confirmer.ConfirmAsync(Strings.DeleteCategoryTitle, Strings.DeleteCategoryQuestion(category.Name, category.Count), Strings.Delete))
            return;
        await RunCategoryActionAsync(() => _store.DeleteCategoryAsync(category.Id));
    }

    public Task MergeCategoryAsync()
    {
        if (_selectedCategory is not { } from || _mergeTarget is not { } into || from.Id == into.Id) return Task.CompletedTask;
        return RunCategoryActionAsync(() => _store.MergeCategoriesAsync(from.Id, into.Id));
    }

    async Task RunCategoryActionAsync(Func<Task> action)
    {
        try
        {
            await action();
            CategoriesMessage = null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            CategoriesMessage = Strings.ActionFailed(e.Message);
        }

        await LoadCategoriesAsync();
    }

    // Styles

    public IReadOnlyList<StylePack> StylePacks
    {
        get
        {
            try
            {
                return _styles.Packs;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return [];
            }
        }
    }

    public string MainStyleId
    {
        get
        {
            try
            {
                return _styles.MainStyleId;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return _settings.Current.MainStyle;
            }
        }
        set
        {
            if (string.IsNullOrEmpty(value) || value == MainStyleId) return;
            try
            {
                _styles.SetMainStyle(value);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                AppLog.Error("The main style could not be changed.", e);
            }

            Raise();
        }
    }

    public void OpenGallery() => _openGallery();

    // Trash

    public ObservableCollection<ArtifactSummary> Trash { get; } = [];

    public string? TrashMessage
    {
        get => _trashMessage;
        private set => Set(ref _trashMessage, value);
    }

    public async Task LoadTrashAsync()
    {
        try
        {
            var page = await _store.ListAsync(new ArtifactQuery(Deleted: true, Limit: 200));
            Trash.Clear();
            foreach (var item in page.Items) Trash.Add(item);
            TrashMessage = Trash.Count == 0 ? Strings.TrashEmpty : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            TrashMessage = Strings.ActionFailed(e.Message);
        }
    }

    public async Task RestoreAsync(ArtifactSummary item)
    {
        try
        {
            await _store.RestoreAsync(item.Id);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            TrashMessage = Strings.ActionFailed(e.Message);
            return;
        }

        await LoadTrashAsync();
    }

    public async Task PurgeAsync(ArtifactSummary item)
    {
        if (!await _confirmer.ConfirmAsync(Strings.DeleteForeverTitle, Strings.DeleteForeverQuestion(item.Title), Strings.DeleteForever)) return;
        try
        {
            await _store.PurgeAsync(item.Id);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            TrashMessage = Strings.ActionFailed(e.Message);
            return;
        }

        await LoadTrashAsync();
    }

    // About

    /// <summary>The update of the program; it looks for a new version only when the owner presses the button.</summary>
    public UpdateFlow Updates { get; }

    public static string AppVersion =>
        typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public Task LoadAsync() => Task.WhenAll(LoadCategoriesAsync(), LoadTrashAsync());

    void SaveNumber(int value, int min, int max, Func<int, Func<ArtefactusSettings, ArtefactusSettings>> change,
        [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        var clamped = Math.Clamp(value, min, max);
        _settings.Update(change(clamped));
        Raise(property);
    }

    void OnSettingsChanged(object? sender, ArtefactusSettings settings) => _ui.Post(() =>
    {
        if (_disposed) return;
        Raise(nameof(Autostart));
        Raise(nameof(Notifications));
        Raise(nameof(ArchiveAfterDays));
        Raise(nameof(KeepVersions));
        Raise(nameof(KeepVersionDays));
        Raise(nameof(TrashDays));
        Raise(nameof(PortChanged));
        Raise(nameof(MainStyleId));
        RaiseNetwork();
    });

    void OnServerChanged(object? sender, EventArgs e) => _ui.Post(() =>
    {
        if (!_disposed) RaiseNetwork();
    });

    void OnStoreChanged(object? sender, ArtifactChange change)
    {
        if (_disposed) return;
        switch (change.Kind)
        {
            case ArtifactChangeKind.CategoriesChanged:
            case ArtifactChangeKind.MetadataChanged:
                _ui.Post(() => _ = LoadCategoriesAsync());
                break;
            case ArtifactChangeKind.Deleted:
            case ArtifactChangeKind.Restored:
            case ArtifactChangeKind.Purged:
                _ui.Post(() => _ = LoadTrashAsync());
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _settings.Changed -= OnSettingsChanged;
        _server.StatusChanged -= OnServerChanged;
        _store.Changed -= OnStoreChanged;
    }
}
