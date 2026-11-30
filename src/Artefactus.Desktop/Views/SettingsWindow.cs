using System.ComponentModel;
using System.Globalization;
using Artefactus.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Artefactus.Desktop;

/// <summary>The settings window: General, Network, Categories, Styles, Trash and About, as tabs on the left.</summary>
public sealed class SettingsWindow : Window
{
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas, monospace");

    readonly SettingsViewModel _model;
    readonly TabControl _tabs;
    readonly List<Action> _refreshers = [];
    bool _syncing;

    public SettingsWindow(SettingsViewModel model)
    {
        _model = model;
        Title = Strings.SettingsTitle;
        Name = "SettingsWindow";
        Width = 820;
        Height = 600;
        MinWidth = 640;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this.Res(BackgroundProperty, "WindowBg");
        try
        {
            Icon = IconAssets.CreateWindowIcon();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or FileNotFoundException)
        {
            AppLog.Warn("The settings icon could not be loaded: " + e.Message);
        }

        _tabs = new TabControl { Name = "SettingsTabs", TabStripPlacement = Dock.Left, Padding = new Thickness(0) };
        _tabs.Classes.Add("settings");
        _tabs.Items.Add(Tab(Strings.TabGeneral, "GeneralTab", BuildGeneral()));
        _tabs.Items.Add(Tab(Strings.TabNetwork, "NetworkTab", BuildNetwork()));
        _tabs.Items.Add(Tab(Strings.TabCategories, "CategoriesTab", BuildCategories()));
        _tabs.Items.Add(Tab(Strings.TabStyles, "StylesTab", BuildStyles()));
        _tabs.Items.Add(Tab(Strings.TabTrash, "TrashTab", BuildTrash()));
        _tabs.Items.Add(Tab(Strings.TabAbout, "AboutTab", BuildAbout()));
        Content = new Border { Padding = new Thickness(8, 12, 0, 0), Child = _tabs };

        _model.PropertyChanged += OnModelChanged;
        _model.Updates.PropertyChanged += OnModelChanged;
        _model.Categories.CollectionChanged += (_, _) => Refresh();
        _model.Trash.CollectionChanged += (_, _) => Refresh();
        TitleBar.Slate(this);
        Opened += (_, _) => _ = _model.LoadAsync();
        Closed += (_, _) =>
        {
            _model.PropertyChanged -= OnModelChanged;
            _model.Updates.PropertyChanged -= OnModelChanged;
            _model.Dispose();
        };
        Refresh();
    }

    public SettingsViewModel Model => _model;

    /// <summary>Opens a tab by its index (General = 0 ... About = 5).</summary>
    public void SelectTab(int index) => _tabs.SelectedIndex = index;

    void OnModelChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    void Refresh()
    {
        _syncing = true;
        try
        {
            foreach (var refresh in _refreshers) refresh();
        }
        finally
        {
            _syncing = false;
        }
    }

    static TabItem Tab(string header, string name, Control content) => new()
    {
        Header = header,
        Name = name,
        Content = new ScrollViewer
        {
            Content = new Border { Padding = new Thickness(24, 4, 28, 24), Child = content },
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        },
    };

    // General

    Control BuildGeneral()
    {
        var autostart = Check(Strings.StartWithWindows, "AutostartCheck", () => _model.Autostart, v => _model.Autostart = v);
        var notices = Check(Strings.ShowNotifications, "NotificationsCheck", () => _model.Notifications, v => _model.Notifications = v);
        var message = Message(() => _model.GeneralMessage);

        var numbers = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowSpacing = 8, ColumnSpacing = 16 };
        AddNumber(numbers, 0, Strings.ArchiveAfter, "ArchiveDays", () => _model.ArchiveAfterDays, v => _model.ArchiveAfterDays = v);
        AddNumber(numbers, 1, Strings.KeepVersions, "KeepVersions", () => _model.KeepVersions, v => _model.KeepVersions = v);
        AddNumber(numbers, 2, Strings.KeepVersionDays, "KeepVersionDays", () => _model.KeepVersionDays, v => _model.KeepVersionDays = v);
        AddNumber(numbers, 3, Strings.TrashDays, "TrashDays", () => _model.TrashDays, v => _model.TrashDays = v);

        var folder = new TextBox { Text = _model.DataFolder, IsReadOnly = true, FontFamily = Mono, FontSize = 12 };
        var open = Ui.TextButton(Strings.Open, _model.OpenDataFolder, name: "OpenDataFolderButton");
        var folderRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        folderRow.Children.Add(folder);
        Grid.SetColumn(open, 1);
        folderRow.Children.Add(open);

        return Ui.Column(14,
            Heading(Strings.TabGeneral),
            Ui.Column(6, autostart, notices, message),
            Section("Storage"),
            numbers,
            Section(Strings.DataFolder),
            folderRow);
    }

    void AddNumber(Grid grid, int row, string label, string name, Func<int> read, Action<int> write)
    {
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var text = Ui.Text(label, 13, "TextMain");
        Grid.SetRow(text, row);
        grid.Children.Add(text);
        var box = new NumericUpDown
        {
            Name = name,
            Minimum = 1,
            Maximum = 10000,
            Increment = 1,
            FormatString = "0",
            Width = 130,
            Value = read(),
        };
        box.ValueChanged += (_, e) =>
        {
            if (!_syncing && e.NewValue is { } value) write((int)value);
        };
        _refreshers.Add(() => box.Value = read());
        Grid.SetRow(box, row);
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
    }

    // Network

    Control BuildNetwork()
    {
        var lan = new ToggleSwitch { Name = "AllowLanSwitch", OnContent = "On", OffContent = "Off" };
        lan.IsCheckedChanged += (_, _) =>
        {
            if (!_syncing) _model.AllowLan = lan.IsChecked == true;
        };
        _refreshers.Add(() => lan.IsChecked = _model.AllowLan);
        var lanRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        lanRow.Children.Add(Ui.Wrap(Strings.AllowLan, 13, "TextMain"));
        Grid.SetColumn(lan, 1);
        lanRow.Children.Add(lan);

        var port = new TextBox { Name = "PortBox", Width = 100, FontFamily = Mono };
        port.TextChanged += (_, _) =>
        {
            if (!_syncing) _model.PortText = port.Text ?? "";
        };
        _refreshers.Add(() =>
        {
            if (port.Text != _model.PortText) port.Text = _model.PortText;
        });
        var apply = Ui.TextButton(Strings.Apply, () => _ = _model.ApplyPortAsync(), "accent", "ApplyPortButton");
        _refreshers.Add(() => apply.IsEnabled = _model.PortChanged);
        var portRow = Ui.Row(8, Ui.Text(Strings.McpPort, 13, "TextMain"), port, apply);

        var token = new TextBox { Name = "TokenBox", IsReadOnly = true, FontFamily = Mono, FontSize = 12 };
        _refreshers.Add(() => token.Text = _model.TokenText);
        var show = Ui.TextButton(Strings.Show, () => _model.TokenVisible = !_model.TokenVisible, name: "ShowTokenButton");
        _refreshers.Add(() => show.Content = _model.TokenVisible ? Strings.Hide : Strings.Show);
        var copy = Ui.TextButton(Strings.Copy, () => _ = _model.CopyTokenAsync(), name: "CopyTokenButton");
        var regenerate = Ui.TextButton(Strings.Regenerate, () => _ = _model.RegenerateTokenAsync(), name: "RegenerateTokenButton");
        var tokenRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 6 };
        tokenRow.Children.Add(token);
        Grid.SetColumn(show, 1);
        tokenRow.Children.Add(show);
        Grid.SetColumn(copy, 2);
        tokenRow.Children.Add(copy);
        Grid.SetColumn(regenerate, 3);
        tokenRow.Children.Add(regenerate);

        var patchbay = Code(() => _model.PatchbayUrl, "PatchbayLine");
        var copyPatchbay = Ui.TextButton(Strings.Copy, () => _ = _model.CopyPatchbayUrlAsync(), name: "CopyPatchbayButton");
        var network = Code(() => _model.NetworkAgentsText, "NetworkLines");
        var copyNetwork = Ui.TextButton("Copy MCP entry", () => _ = _model.CopyNetworkLinesAsync(), name: "CopyNetworkButton");
        _refreshers.Add(() => copyNetwork.IsEnabled = _model.LanUrls.Count > 0);

        var status = Ui.Wrap("", 12.5, "TextDim");
        status.Name = "ServerStatus";
        _refreshers.Add(() =>
        {
            status.Text = _model.ServerStatus;
            status.Res(TextBlock.ForegroundProperty, _model.ServerRunning ? "OkText" : "DangerText");
        });
        var test = Ui.TextButton(Strings.Test, () => _ = _model.TestAsync(), name: "TestButton");
        _refreshers.Add(() => test.IsEnabled = !_model.Testing);
        var testResult = Ui.Wrap("", 12.5, "TextDim");
        testResult.Name = "TestResult";
        _refreshers.Add(() =>
        {
            testResult.Text = _model.TestResult;
            testResult.IsVisible = !string.IsNullOrEmpty(_model.TestResult);
        });

        var firewall = Code(() => _model.FirewallCommand, "FirewallCommand");
        var copyFirewall = Ui.TextButton(Strings.Copy, () => _ = _model.CopyFirewallCommandAsync(), name: "CopyFirewallButton");

        return Ui.Column(12,
            Heading(Strings.TabNetwork),
            status,
            lanRow,
            portRow,
            Section(Strings.Token),
            tokenRow,
            Section(Strings.ForPatchbay),
            WithButton(patchbay, copyPatchbay),
            Section(Strings.ForNetworkAgents),
            WithButton(network, copyNetwork),
            Ui.Row(10, test, testResult),
            Section(Strings.FirewallTitle),
            WithButton(firewall, copyFirewall),
            Message(() => _model.NetworkMessage));
    }

    Control Code(Func<string> read, string name)
    {
        var text = new SelectableTextBlock { Name = name, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        text.Res(TextBlock.ForegroundProperty, "TextMain");
        _refreshers.Add(() => text.Text = read());
        return new Border
        {
            Padding = new Thickness(10, 7),
            CornerRadius = new CornerRadius(6),
            Child = text,
        }.Res(Border.BackgroundProperty, "ChipBg");
    }

    static Control WithButton(Control content, Button button)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        grid.Children.Add(content);
        button.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(button, 1);
        grid.Children.Add(button);
        return grid;
    }

    // Categories

    Control BuildCategories()
    {
        var list = new ListBox
        {
            Name = "CategoryList",
            MinHeight = 200,
            MaxHeight = 320,
            ItemTemplate = Ui.Template<CategoryInfo>(c => new TextBlock { Text = Strings.CategoryRow(c.Name, c.Count) }),
        };
        list.SelectionChanged += (_, _) =>
        {
            if (!_syncing) _model.SelectedCategory = list.SelectedItem as CategoryInfo;
        };
        _refreshers.Add(() =>
        {
            if (!ReferenceEquals(list.ItemsSource, _model.Categories)) list.ItemsSource = _model.Categories;
            list.SelectedItem = _model.SelectedCategory;
        });

        var name = new TextBox { Name = "NewCategoryBox", Watermark = Strings.NewCategory };
        name.TextChanged += (_, _) =>
        {
            if (!_syncing) _model.NewCategoryName = name.Text ?? "";
        };
        _refreshers.Add(() =>
        {
            if (name.Text != _model.NewCategoryName) name.Text = _model.NewCategoryName;
        });
        var add = Ui.TextButton(Strings.Add, () => _ = _model.AddCategoryAsync(), "accent", "AddCategoryButton");

        var rename = new TextBox { Name = "RenameCategoryBox" };
        rename.TextChanged += (_, _) =>
        {
            if (!_syncing) _model.RenameText = rename.Text ?? "";
        };
        _refreshers.Add(() =>
        {
            if (rename.Text != _model.RenameText) rename.Text = _model.RenameText;
            rename.IsEnabled = _model.SelectedCategory is not null;
        });
        var renameButton = Ui.TextButton(Strings.Rename, () => _ = _model.RenameCategoryAsync(), name: "RenameCategoryButton");
        var delete = Ui.TextButton(Strings.Delete, () => _ = _model.DeleteCategoryAsync(), name: "DeleteCategoryButton");
        _refreshers.Add(() =>
        {
            renameButton.IsEnabled = _model.SelectedCategory is not null;
            delete.IsEnabled = _model.SelectedCategory is not null;
        });

        var target = new ComboBox
        {
            Name = "MergeTargetBox",
            MinWidth = 180,
            PlaceholderText = Strings.MergeInto,
            ItemTemplate = Ui.Template<CategoryInfo>(c => new TextBlock { Text = c.Name }),
        };
        target.SelectionChanged += (_, _) =>
        {
            if (!_syncing) _model.MergeTarget = target.SelectedItem as CategoryInfo;
        };
        var merge = Ui.TextButton(Strings.Merge, () => _ = _model.MergeCategoryAsync(), name: "MergeCategoryButton");
        _refreshers.Add(() =>
        {
            target.ItemsSource = _model.MergeTargets;
            target.SelectedItem = _model.MergeTarget;
            target.IsEnabled = _model.SelectedCategory is not null;
            merge.IsEnabled = _model.SelectedCategory is not null && _model.MergeTarget is not null;
        });

        // Rename, merge and delete appear once a category is chosen.
        var selected = Ui.Column(10, Section("Selected category"), Row(rename, renameButton, delete),
            Ui.Row(8, Ui.Text(Strings.MergeInto, 13, "TextMain"), target, merge));
        selected.Name = "SelectedCategorySection";
        var hint = Ui.Wrap("Select a category to rename, merge or delete it.", 12, "TextFaint");
        _refreshers.Add(() =>
        {
            selected.IsVisible = _model.SelectedCategory is not null;
            hint.IsVisible = _model.SelectedCategory is null && _model.Categories.Count > 0;
        });

        return Ui.Column(12,
            Heading(Strings.TabCategories),
            Ui.Wrap("Agents may create categories by name; rename, merge or delete them here. Artefacts of a deleted category stay, without one.", 12.5, "TextDim"),
            Row(name, add),
            list,
            hint,
            selected,
            Message(() => _model.CategoriesMessage));
    }

    static Grid Row(Control stretch, params Control[] rest)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        grid.Children.Add(stretch);
        for (var i = 0; i < rest.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            Grid.SetColumn(rest[i], i + 1);
            grid.Children.Add(rest[i]);
        }

        return grid;
    }

    // Styles

    Control BuildStyles()
    {
        var packs = _model.StylePacks;
        var main = new ComboBox
        {
            Name = "MainStyleBox",
            MinWidth = 260,
            ItemsSource = packs,
            ItemTemplate = Ui.Template<StylePack>(p => new TextBlock { Text = p.Name }),
        };
        main.SelectionChanged += (_, _) =>
        {
            if (!_syncing && main.SelectedItem is StylePack pack) _model.MainStyleId = pack.Id;
        };
        _refreshers.Add(() => main.SelectedItem = packs.FirstOrDefault(p => p.Id == _model.MainStyleId));

        var list = new StackPanel { Spacing = 10 };
        foreach (var pack in packs)
        {
            var meta = new List<string>();
            if (!string.IsNullOrWhiteSpace(pack.License)) meta.Add(pack.License!);
            if (!string.IsNullOrWhiteSpace(pack.Source)) meta.Add(pack.Source!);
            meta.Add(Strings.Count(pack.Templates.Count, "template", "templates"));
            var card = new Border
            {
                Padding = new Thickness(12, 9),
                CornerRadius = new CornerRadius(8),
                Child = Ui.Column(3,
                    Ui.Text(pack.Name, 13.5, "TextMain", FontWeight.SemiBold),
                    Ui.Wrap(pack.Description, 12.5, "TextDim"),
                    Ui.Wrap(string.Join("  ·  ", meta), 11.5, "TextFaint")),
            }.Res(Border.BackgroundProperty, "SurfaceBg");
            list.Children.Add(card);
        }

        if (packs.Count == 0) list.Children.Add(Ui.Wrap(Strings.NoStyles, 12.5, "TextDim"));

        var browse = Ui.TextButton(Strings.BrowseStyles, () =>
        {
            _model.OpenGallery();
        }, "accent", "BrowseStylesButton");

        return Ui.Column(12,
            Heading(Strings.TabStyles),
            Ui.Wrap(Strings.MainStyleHint, 12.5, "TextDim"),
            Ui.Row(8, Ui.Text(Strings.MainStyle, 13, "TextMain"), main),
            browse,
            Section("Packs"),
            list);
    }

    // Trash

    Control BuildTrash()
    {
        var list = new ItemsControl
        {
            Name = "TrashList",
            ItemTemplate = Ui.Template<ArtifactSummary>(TrashRow),
        };
        _refreshers.Add(() =>
        {
            if (!ReferenceEquals(list.ItemsSource, _model.Trash)) list.ItemsSource = _model.Trash;
        });
        return Ui.Column(12,
            Heading(Strings.TabTrash),
            Ui.Wrap("Artefacts moved to the trash stay here until they are restored or the trash is emptied.", 12.5, "TextDim"),
            list,
            Message(() => _model.TrashMessage));
    }

    Control TrashRow(ArtifactSummary item)
    {
        var title = Ui.Text(string.IsNullOrWhiteSpace(item.Title) ? Strings.Untitled : item.Title, 13, "TextMain", FontWeight.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var when = item.DeletedAt is { } deleted ? "Deleted " + RelativeTime.Exact(deleted) : "";
        var meta = Ui.Text(string.Join(" · ", new[] { item.Author, item.Project, when }.Where(s => !string.IsNullOrWhiteSpace(s))), 11.5, "TextDim");
        var restore = Ui.TextButton(Strings.Restore, () => _ = _model.RestoreAsync(item), name: "RestoreButton");
        var purge = Ui.TextButton(Strings.DeleteForever, () => _ = _model.PurgeAsync(item), name: "PurgeButton");
        purge.Res(Button.ForegroundProperty, "DangerText");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
        grid.Children.Add(Ui.Column(2, title, meta));
        Grid.SetColumn(restore, 1);
        grid.Children.Add(restore);
        Grid.SetColumn(purge, 2);
        grid.Children.Add(purge);
        return new Border
        {
            Padding = new Thickness(12, 8),
            Margin = new Thickness(0, 0, 0, 6),
            CornerRadius = new CornerRadius(8),
            Child = grid,
        }.Res(Border.BackgroundProperty, "SurfaceBg");
    }

    // About

    Control BuildAbout()
    {
        var icon = new Image { Width = 56, Height = 56 };
        try
        {
            icon.Source = IconAssets.Load(128);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or FileNotFoundException)
        {
            icon.IsVisible = false;
        }

        var title = Ui.Column(2,
            Ui.Text(Strings.AppName, 20, "TextMain", FontWeight.SemiBold),
            Ui.Text(Strings.Version(SettingsViewModel.AppVersion), 12.5, "TextDim"));
        var licenses = new StackPanel { Spacing = 4 };
        foreach (var pack in _model.StylePacks)
        {
            var line = pack.Name + " — " + (pack.License ?? "own") + (string.IsNullOrWhiteSpace(pack.Source) ? "" : " · " + pack.Source);
            licenses.Children.Add(Ui.Wrap(line, 12, "TextDim"));
        }

        // The update: one line that says where it stands, a button to look and, once a newer version is found, one to
        // install it. Nothing is asked of the network before the first press.
        var updates = _model.Updates;
        var updateStatus = Ui.Wrap("", 12.5, "TextDim");
        updateStatus.Name = "UpdateStatus";
        var check = Ui.TextButton(Strings.CheckForUpdates, () => _ = updates.CheckAsync(), name: "CheckUpdatesButton");
        var install = Ui.TextButton(Strings.InstallUpdate, () => _ = updates.InstallAsync(), "accent", "InstallUpdateButton");
        _refreshers.Add(() =>
        {
            updateStatus.Text = updates.Status;
            check.IsEnabled = updates.CanCheck;
            install.IsVisible = updates.Available is not null;
            install.IsEnabled = updates.CanInstall;
        });

        return Ui.Column(14,
            Ui.Row(14, icon, title),
            Ui.Wrap(Strings.AboutText, 13, "TextMain"),
            Section(Strings.UpdatesSection),
            updateStatus,
            Ui.Row(8, check, install),
            Section(Strings.StylePackLicenses),
            licenses,
            Section(Strings.DataFolder),
            Ui.Wrap(_model.DataFolder, 12, "TextDim"));
    }

    // Helpers

    static TextBlock Heading(string text)
    {
        var block = Ui.Text(text, 20, "TextMain", FontWeight.SemiBold);
        block.Margin = new Thickness(0, 0, 0, 2);
        return block;
    }

    static TextBlock Section(string text)
    {
        var block = Ui.Text(text, 12, "TextDim", FontWeight.SemiBold);
        block.Margin = new Thickness(0, 6, 0, -4);
        return block;
    }

    CheckBox Check(string label, string name, Func<bool> read, Action<bool> write)
    {
        var box = new CheckBox { Content = label, Name = name };
        box.IsCheckedChanged += (_, _) =>
        {
            if (!_syncing) write(box.IsChecked == true);
        };
        _refreshers.Add(() => box.IsChecked = read());
        return box;
    }

    TextBlock Message(Func<string?> read)
    {
        var block = Ui.Wrap("", 12.5, "Accent");
        _refreshers.Add(() =>
        {
            block.Text = read();
            block.IsVisible = !string.IsNullOrEmpty(block.Text);
        });
        return block;
    }

    internal static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);
}
