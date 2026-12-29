using Anarres.Core.Dbc;
using Anarres.Core.Export;
using Anarres.Core.Localization;
using Anarres.Core.Settings;
using Anarres.Core.Spells;
using Anarres.Core.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Shape = Avalonia.Controls.Shapes.Path;

namespace Anarres.App;

// The window: a title bar with the menu and the two editors, the editor itself, and a status line
public sealed partial class MainWindow : Window
{
    private const double TITLE_BAR_HEIGHT = 40;
    // The maximise button's square, and two overlapping squares once maximised
    private const string MAXIMISE_GLYPH = "M0.5,0.5 H9.5 V9.5 H0.5 Z";
    private const string RESTORE_GLYPH = "M2.5,0.5 H9.5 V7.5 M0.5,2.5 H7.5 V9.5 H0.5 Z";
    private const double ICON_SIZE = 20;

    private readonly Session _session;
    private readonly SpellEditorView _spells;
    private readonly DbcEditorView _tables;
    private readonly ContentControl _content = new ContentControl { Margin = new Thickness(10, 0, 10, 0) };
    private readonly TextBlock _status = new TextBlock
    {
        Classes = { "hint" },
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _store = new TextBlock
    {
        Classes = { "hint" },
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _windowTitle = new TextBlock { Text = "Anarres", Classes = { "windowTitle" },
                                                              VerticalAlignment = VerticalAlignment.Center };
    // The editor switch: a label each side of a light switch whose knob sits on the open editor's side
    private readonly Button _spellTab = new Button { Content = Tr.T("MAIN.SPELL_EDITOR"), Classes = { "subtle" } };
    private readonly Button _tableTab = new Button { Content = Tr.T("MAIN.DBC_EDITOR"), Classes = { "subtle" } };
    private readonly Border _switchKnob = new Border
    {
        Width = SWITCH_KNOB,
        Height = SWITCH_KNOB,
        CornerRadius = new CornerRadius(SWITCH_KNOB / 2),
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(SWITCH_GAP, 0)
    };
    private const double SWITCH_KNOB = 14;
    private const double SWITCH_GAP = 3;
    private const double SWITCH_WIDTH = 40;
    private const double SWITCH_HEIGHT = 20;
    private readonly Grid _root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
    private const int STATUS_SECONDS = 12;

    private readonly Avalonia.Threading.DispatcherTimer _statusTimer = new Avalonia.Threading.DispatcherTimer
    {
        Interval = TimeSpan.FromSeconds(STATUS_SECONDS)
    };
    private bool _closingConfirmed;
    // Set while closing to start again in a new language; a cancelled close clears it
    private bool _restarting;
    private bool _restartHooked;
    private AppOptions _options;

    public MainWindow(ProjectSettings settings, AppOptions? options = null)
    {
        _options = options ?? new AppOptions();
        Title = "Anarres";
        Width = 1400;
        Height = 880;
        MinWidth = 1000;
        MinHeight = 620;
        _session = new Session(settings);
        _spells = new SpellEditorView(this, _session);
        _tables = new DbcEditorView(this, _session);
        _session.Changed += UpdateStatus;

        Control titleBar = BuildTitleBar();
        Grid.SetRow(_content, 1);
        Control statusBar = BuildStatusBar();
        Grid.SetRow(statusBar, 2);
        _root.Children.Add(titleBar);
        _root.Children.Add(_content);
        _root.Children.Add(statusBar);
        Content = _root;

        if (OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            // Windows' own buttons turn white on hover in dark themes, so Anarres draws themed ones instead
            ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome;
            ExtendClientAreaTitleBarHeightHint = TITLE_BAR_HEIGHT;
            // Maximised, Windows puts the window's edges off-screen; the content moves in to stay visible
            PropertyChanged += (_, change) =>
            {
                if (change.Property == OffScreenMarginProperty || change.Property == WindowStateProperty)
                    _root.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
            };
        }

        _spellTab.Click += async (_, _) => await ShowSpellsAsync();
        _tableTab.Click += async (_, _) => await ShowTablesAsync();
        KeyDown += async (_, e) =>
        {
            bool control = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
            if (e.Key == Key.S && control)
            {
                e.Handled = true;
                await SaveCurrentAsync();
            }
            else if (e.Key == Key.F && control)
            {
                e.Handled = true;
                if (_content.Content == _spells)
                    _spells.FocusFind();
                else
                    _tables.FocusFilter();
            }
            // A text box handles its own undo first; this one undoes table edits
            else if ((e.Key == Key.Z || e.Key == Key.Y) && control)
            {
                e.Handled = true;
                await UndoAsync(redo: e.Key == Key.Y || (e.KeyModifiers & KeyModifiers.Shift) != 0);
            }
        };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            _status.Text = string.Empty;
        };
        RestoreWindow();
        UseOptions(_options);
        Opened += async (_, _) =>
        {
            if (_options.ShowSetup && !IsTest)
                await RunSetupAsync(reload: false);
            StartEditor start = _options.StartIn == StartEditor.Last ? _options.LastEditor : _options.StartIn;
            if (start == StartEditor.Tables)
                await ShowTablesAsync();
            else
                await ShowSpellsAsync();
        };
        Closing += OnClosing;
        InitializeUpdates();
        UpdateStatus();
    }

    public Session Session => _session;

    // The version from Directory.Build.props, without the commit .NET adds after a +
    public static string AppVersion =>
        (System.Reflection.Assembly.GetExecutingAssembly()
               .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
               .FirstOrDefault() as System.Reflection.AssemblyInformationalVersionAttribute)?.InformationalVersion
        .Split('+')[0] ?? "?";

    internal SpellEditorView SpellEditor => _spells;

    // Tests don't write options.json in the user's folder
    internal bool IsTest { get; set; }

    internal DbcEditorView TableEditor => _tables;

    internal Task ShowTablesForTestAsync()
    {
        return ShowTablesAsync();
    }

    // Messages fade from the status line after a while, so an old one isn't read as news
    public void SetStatus(string text)
    {
        _status.Text = text;
        _statusTimer.Stop();
        if (text.Length > 0)
            _statusTimer.Start();
    }

    public void ShowError(Exception exception, string? log)
    {
        SetStatus(log != null ? Tr.T("MAIN.WENT_WRONG_DETAILS", ("reason", exception.Message), ("log", log))
                              : Tr.T("MAIN.WENT_WRONG", ("reason", exception.Message)));
    }

    // Opens the store, asking for the MySQL password when it isn't remembered; false when it can't be opened
    public async Task<bool> EnsureStoreAsync()
    {
        if (_session.IsOpen)
            return true;
        ProjectSettings settings = _session.Settings;
        if (settings.Store == StoreKind.MySql && !settings.RememberMySqlPassword && _session.MySqlPassword == null)
        {
            string? password = await Dialogs.PromptAsync(this, Tr.T("MAIN.MYSQL_PASSWORD"),
                                                         Tr.T("MAIN.PASSWORD", ("user", settings.MySqlUser),
                                                              ("host", settings.MySqlHost)), password: true);
            if (password == null)
                return false;
            _session.MySqlPassword = password;
        }

        try
        {
            try
            {
                await _session.StoreAsync(createDatabase: true);
            }
            catch (Exception refused) when (settings.Store == StoreKind.MySql &&
                                            MySqlDbcStore.IsCreateRefused(refused))
            {
                if (!await CreateDatabaseForUserAsync())
                    throw;
                await _session.StoreAsync(createDatabase: true);
            }

            UpdateStatus();
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or
                                              UnauthorizedAccessException or System.Data.Common.DbException)
        {
            _session.MySqlPassword = null;
            SetStatus(Tr.T("MAIN.PROJECT_COULDN_OPENED", ("exception", exception.Message)));
            await Dialogs.MessageAsync(this, Tr.T("MAIN.PROJECT_NOT_OPENED"),
                                       Tr.T("MAIN.PROJECT_COULDN_OPENED_CHECK", ("exception", exception.Message)));
            return false;
        }
    }

    // acore may not create databases; an admin makes it and grants acore every right, as create_mysql.sql does
    private async Task<bool> CreateDatabaseForUserAsync()
    {
        ProjectSettings settings = _session.Settings;
        string? made = await DatabaseRights.CreateForUserAsync(this, settings.MySqlHost, settings.MySqlPort,
                                                               settings.MySqlUser, settings.MySqlDatabase);
        if (made != null)
            SetStatus(made);
        return made != null;
    }

    // Like Keira's: the system and what's open, then frame times every 2 seconds, in perf.log beside the settings
    private void TogglePerfLog(MenuItem item)
    {
        if (PerfLog.IsOn)
        {
            PerfLog.Stop();
            item.IsChecked = false;
            SetStatus(Tr.T("MAIN.STOPPED_PERFORMANCE_LOG", ("defaultPath", PerfLog.DefaultPath)));
            return;
        }

        try
        {
            PerfLog.Start(PerfLog.DefaultPath, AppVersion, new[]
            {
                ("Project", _session.Settings.Store + " " + (_session.Settings.Store == StoreKind.MySql
                                                                 ? _session.Settings.MySqlHost + "/" +
                                                                   _session.Settings.MySqlDatabase
                                                                 : _session.Settings.SqlitePath)),
                ("Client", _session.Settings.ClientData()),
                ("Screen scale", RenderScaling.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
            });
            item.IsChecked = true;
            SetStatus(Tr.T("MAIN.WRITING_PERFORMANCE_LOG_OPEN", ("defaultPath", PerfLog.DefaultPath)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            item.IsChecked = false;
            SetStatus(Tr.T("MAIN.PERFORMANCE_LOG_COULDN_STARTED", ("exception", exception.Message)));
        }
    }

    // Minimise, maximise and close, themed; the maximise glyph follows the window's state
    private Control CaptionButtons()
    {
        Shape maximiseGlyph = new Shape { Data = Geometry.Parse(MAXIMISE_GLYPH) };
        Button minimise = CaptionButton(new Shape { Data = Geometry.Parse("M0,5.5 H10") }, Tr.T("MAIN.MINIMISE"),
                                        () => WindowState = WindowState.Minimized);
        Button maximise = CaptionButton(maximiseGlyph, Tr.T("MAIN.MAXIMISE"), ToggleMaximised);
        Button close = CaptionButton(new Shape { Data = Geometry.Parse("M0,0 L10,10 M10,0 L0,10") },
                                     Tr.T("COMMON.CLOSE"), Close);
        close.Classes.Add("close");
        PropertyChanged += (_, change) =>
        {
            if (change.Property != WindowStateProperty)
                return;
            bool maximised = WindowState == WindowState.Maximized;
            maximiseGlyph.Data = Geometry.Parse(maximised ? RESTORE_GLYPH : MAXIMISE_GLYPH);
            ToolTip.SetTip(maximise, maximised ? Tr.T("MAIN.RESTORE") : Tr.T("MAIN.MAXIMISE"));
        };
        StackPanel buttons = Ui.Horizontal(minimise, maximise, close);
        buttons.Spacing = 0;
        buttons.Margin = new Thickness(8, 0, 0, 0);
        return buttons;
    }

    private static Button CaptionButton(Shape glyph, string tip, Action onClick)
    {
        Button button = new Button { Content = glyph, Classes = { "caption" } };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => onClick();
        return button;
    }

    private void ToggleMaximised()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    // The empty parts of the title bar drag the window; a double-click maximises or restores it
    private void DragsWindow(Grid bar)
    {
        bar.PointerPressed += (_, e) =>
        {
            if (e.Source != bar || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            if (e.ClickCount == 2)
                ToggleMaximised();
            else
                BeginMoveDrag(e);
            e.Handled = true;
        };
    }

    private Control BuildTitleBar()
    {
        Image icon = new Image
        {
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://Anarres/Assets/anarres.png"))),
            Width = ICON_SIZE,
            Height = ICON_SIZE,
            Margin = new Thickness(12, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        Menu menu = new Menu { VerticalAlignment = VerticalAlignment.Center };
        MenuItem file = new MenuItem { Header = Tr.T("MENU.FILE") };
        file.Items.Add(Item(Tr.T("MENU.PROJECT_SETTINGS"), OpenSettingsAsync));
        file.Items.Add(Item(Tr.T("MENU.IMPORT"), OpenImportAsync));
        file.Items.Add(Item(Tr.T("MENU.EXPORT_DEPLOY"), OpenExportAsync));
        file.Items.Add(Item(Tr.T("MENU.APPLY"), ApplyAsync, "F6"));
        file.Items.Add(new Separator());
        file.Items.Add(Item(Tr.T("MENU.SAVE"), SaveCurrentAsync, "Ctrl+S"));
        file.Items.Add(Item(Tr.T("MENU.SAVE_ALL"), SaveAllAsync));
        file.Items.Add(new Separator());
        file.Items.Add(Item(Tr.T("MENU.EXIT"), () =>
        {
            _exiting = true;
            Close();
            return Task.CompletedTask;
        }));
        MenuItem edit = new MenuItem { Header = Tr.T("MENU.EDIT") };
        edit.Items.Add(Item(Tr.T("MENU.UNDO"), () => UndoAsync(redo: false), "Ctrl+Z"));
        edit.Items.Add(Item(Tr.T("MENU.REDO"), () => UndoAsync(redo: true), "Ctrl+Y"));
        MenuItem tools = new MenuItem { Header = Tr.T("MENU.TOOLS") };
        tools.Items.Add(Item(Tr.T("MENU.SETUP"), () => RunSetupAsync(reload: true)));
        tools.Items.Add(new Separator());
        tools.Items.Add(Item(Tr.T("MENU.OPEN_IN_SQL_TOOL"), OpenInSqlToolAsync));
        tools.Items.Add(Item(Tr.T("MENU.BUILD_PATCH"), BuildPatchFromFilesAsync));
        tools.Items.Add(Item(Tr.T("MENU.MODEL_VIEWER"), () => new ModelWindow(_session).ShowDialog(this)));
        tools.Items.Add(Item(Tr.T("MENU.TABLE_LINKS"),
                             () => new TableLinksWindow(this, _session.Definitions, _options).ShowDialog(this)));
        tools.Items.Add(Item(Tr.T("MENU.COMPARE_FILES"), CompareFilesAsync));
        tools.Items.Add(Item(Tr.T("MENU.CHANGES_REPORT"), ChangesReportAsync));
        tools.Items.Add(Item(Tr.T("MENU.CLIENT_PATCHES"), ShowPatchesAsync));
        tools.Items.Add(Item(Tr.T("MENU.OPEN_EXPORT_FOLDER"), () =>
        {
            SystemShell.Open(_session.Settings.ExportFolder);
            return Task.CompletedTask;
        }));
        MenuItem view = new MenuItem { Header = Tr.T("MENU.VIEW") };
        view.Items.Add(Item(Tr.T("MENU.OPTIONS"), () => OpenOptionsAsync(OptionsWindow.Appearance), "Ctrl+OemComma"));
        view.Items.Add(new Separator());
        view.Items.Add(Item(Tr.T("MENU.DARK"), () => SetLookAsync(ThemeLook.Dark)));
        view.Items.Add(Item(Tr.T("MENU.LIGHT"), () => SetLookAsync(ThemeLook.Light)));
        view.Items.Add(Item(Tr.T("MENU.SYSTEM"), () => SetLookAsync(ThemeLook.System)));
        view.Items.Add(new Separator());
        MenuItem perf = new MenuItem { Header = Tr.T("MENU.PERFORMANCE_LOG"),
                                      ToggleType = MenuItemToggleType.CheckBox };
        perf.Click += (_, _) => TogglePerfLog(perf);
        view.Items.Add(perf);
        MenuItem help = new MenuItem { Header = Tr.T("MENU.HELP") };
        help.Items.Add(Item(Tr.T("MENU.GITHUB"), () =>
        {
            SystemShell.OpenUrl(AboutWindow.REPOSITORY);
            return Task.CompletedTask;
        }));
        help.Items.Add(Item(Tr.T("UPDATES.CHECK"), () => CheckForUpdatesAsync(true)));
        help.Items.Add(Item(Tr.T("MENU.ABOUT"), () => new AboutWindow().ShowDialog(this)));
        menu.Items.Add(file);
        menu.Items.Add(edit);
        menu.Items.Add(view);
        menu.Items.Add(tools);
        menu.Items.Add(help);

        Button import = Ui.AsyncButton(Tr.T("MAIN.IMPORT"), OpenImportAsync);
        Button export = Ui.AsyncButton(Tr.T("MAIN.EXPORT"), OpenExportAsync);
        Button apply = Ui.AsyncButton(Tr.T("COMMON.APPLY"), ApplyAsync, accent: true);
        ToolTip.SetTip(apply, Tr.T("MAIN.SAVE_PUT_CHANGES_PLACE"));
        ToolTip.SetTip(import, Tr.T("MAIN.BRING_DBC_FILES_PROJECT"));
        ToolTip.SetTip(export, Tr.T("MAIN.WRITE_DBC_FILES_COPY"));
        // Spell Editor ( o  ) DBC Editor: click either name, or the switch to flip it
        Ui.Themed(_switchKnob, Border.BackgroundProperty, ThemeColours.ACCENT_TEXT);
        Border track = Ui.Themed(new Border
        {
            Width = SWITCH_WIDTH,
            Height = SWITCH_HEIGHT,
            CornerRadius = new CornerRadius(SWITCH_HEIGHT / 2),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Child = _switchKnob
        }, Border.BackgroundProperty, ThemeColours.ACCENT);
        ToolTip.SetTip(track, Tr.T("MAIN.SWITCH_BETWEEN_SPELL_EDITOR"));
        track.PointerPressed += async (_, _) =>
        {
            if (_content.Content == _spells)
                await ShowTablesAsync();
            else
                await ShowSpellsAsync();
        };
        StackPanel switcher = Ui.Horizontal(_spellTab, track, _tableTab);
        switcher.Spacing = 2;
        Border tabs = new Border { VerticalAlignment = VerticalAlignment.Center, Child = switcher };
        StackPanel actions = Ui.Horizontal(_updateButton, import, export, apply);
        actions.VerticalAlignment = VerticalAlignment.Center;

        Grid bar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto"),
            Height = TITLE_BAR_HEIGHT,
            Background = Brushes.Transparent,
            Margin = OperatingSystem.IsWindows() ? default : new Thickness(0, 4, 8, 4)
        };
        bar.Children.Add(icon);
        Grid.SetColumn(menu, 1);
        bar.Children.Add(menu);
        tabs.Margin = new Thickness(16, 0, 0, 0);
        tabs.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(tabs, 2);
        bar.Children.Add(tabs);
        Grid.SetColumn(_windowTitle, 3);
        _windowTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _windowTitle.IsHitTestVisible = false;
        bar.Children.Add(_windowTitle);
        Grid.SetColumn(actions, 4);
        bar.Children.Add(actions);
        if (OperatingSystem.IsWindows())
        {
            Control captions = CaptionButtons();
            Grid.SetColumn(captions, 5);
            bar.Children.Add(captions);
            DragsWindow(bar);
        }
        return new Border { Margin = new Thickness(0, 0, 0, 8), Child = bar };
    }

    private Control BuildStatusBar()
    {
        Grid bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(14, 6) };
        bar.Children.Add(_status);
        Grid.SetColumn(_store, 1);
        bar.Children.Add(_store);
        return bar;
    }

    private MenuItem Item(string header, Func<Task> action, string? gesture = null)
    {
        MenuItem item = new MenuItem { Header = header };
        if (gesture != null)
            item.InputGesture = KeyGesture.Parse(gesture);
        item.Click += async (_, _) => await action();
        return item;
    }

    private void UpdateStatus()
    {
        List<string> modified = _session.ModifiedTables.Select(table => table.Definition.File).ToList();
        _store.Text = _session.Description + (modified.Count > 0 ? Tr.T("MAIN.UNSAVED",
                                                                        ("modified", string.Join(", ", modified)))
                                                                 : string.Empty);
        Ui.Themed(_store, TextBlock.ForegroundProperty,
                  modified.Count > 0 ? ThemeColours.WARNING : ThemeColours.MUTED_TEXT);
        string title = modified.Count > 0 ? "Anarres *" : "Anarres";
        Title = title;
        _windowTitle.Text = title;
    }

    // The knob on the open editor's side, its name in full text and the other dimmed
    private void ShowSwitch(bool spells)
    {
        _switchKnob.HorizontalAlignment = spells ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _spellTab.FontWeight = spells ? FontWeight.SemiBold : FontWeight.Normal;
        _tableTab.FontWeight = spells ? FontWeight.Normal : FontWeight.SemiBold;
        Ui.Themed(_spellTab, Button.ForegroundProperty, spells ? ThemeColours.TEXT : ThemeColours.MUTED_TEXT);
        Ui.Themed(_tableTab, Button.ForegroundProperty, spells ? ThemeColours.MUTED_TEXT : ThemeColours.TEXT);
    }

    private async Task ShowSpellsAsync()
    {
        ShowSwitch(spells: true);
        _content.Content = _spells;
        if (_spells.Spells == null)
            await _spells.LoadAsync();
    }

    // From Table links: the table in the DBC editor
    internal async Task OpenTableAsync(string file)
    {
        await ShowTablesAsync();
        await _tables.OpenTableAsync(file);
    }

    // From the DBC editor's Spell.dbc: the same spell in the spell editor's friendlier tabs
    internal async Task OpenInSpellEditorAsync(uint id)
    {
        await ShowSpellsAsync();
        _spells.Select(id);
    }

    private async Task ShowTablesAsync()
    {
        ShowSwitch(spells: false);
        _content.Content = _tables;
        await _tables.RefreshListAsync();
    }

    // A number typed in a box is written when the box loses focus; Ctrl+S and the menus don't move focus
    private void CommitEdits()
    {
        FocusManager?.ClearFocus();
    }

    private async Task SaveCurrentAsync()
    {
        CommitEdits();
        if (_content.Content == _spells)
            await _spells.SaveAsync();
        else
            await _tables.SaveAsync();
    }

    private Task UndoAsync(bool redo)
    {
        CommitEdits();
        if (_content.Content == _spells)
            _spells.Undo(redo);
        else
            _tables.Undo(redo);
        return Task.CompletedTask;
    }

    private async Task SaveAllAsync()
    {
        CommitEdits();
        try
        {
            await _session.SaveAllAsync();
            SetStatus(Tr.T("MAIN.SAVED_EVERY_CHANGED_TABLE"));
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or
                                              System.Data.Common.DbException)
        {
            await Dialogs.MessageAsync(this, Tr.T("MAIN.NOT_SAVED"),
                                       Tr.T("MAIN.SAVING_FAILED", ("exception", exception.Message)));
        }
    }

    // Unsaved tables are offered for saving before anything replaces them
    private async Task<bool> ResolveUnsavedAsync()
    {
        CommitEdits();
        List<string> modified = _session.ModifiedTables.Select(table => table.Definition.File).ToList();
        if (_tables.UnsavedFile is { } file)
            modified.Add(file);
        if (modified.Count == 0)
            return true;
        switch (await Dialogs.UnsavedAsync(this, modified))
        {
            case Dialogs.UnsavedChoice.Save:
            {
                await SaveAllAsync();
                await _tables.SaveFileAsync();
                return !_session.ModifiedTables.Any() && _tables.UnsavedFile == null;
            }
            case Dialogs.UnsavedChoice.Discard:
                return true;
            default:
                return false;
        }
    }

    private async Task OpenSettingsAsync()
    {
        if (!await ResolveUnsavedAsync())
            return;
        SettingsWindow dialog = new SettingsWindow(_session.Settings);
        ProjectSettings? settings = await dialog.ShowDialog<ProjectSettings?>(this);
        if (settings == null)
            return;
        settings.Save();
        _session.Use(settings);
        _tables.ForgetStoredTable();
        _session.MySqlPassword = dialog.TypedPassword;
        await ReloadAsync();
    }

    private async Task OpenImportAsync()
    {
        if (!await EnsureStoreAsync() || !await ResolveUnsavedAsync())
            return;
        ImportWindow dialog = new ImportWindow(_session);
        await dialog.ShowDialog(this);
        if (!dialog.Imported)
            return;
        _session.Settings.Save();
        _session.ForgetAll();
        _tables.ForgetStoredTable();
        await ReloadAsync();
    }

    private async Task OpenExportAsync()
    {
        if (!await EnsureStoreAsync() || !await ResolveUnsavedAsync())
            return;
        ExportWindow dialog = new ExportWindow(_session);
        await dialog.ShowDialog(this);
        _session.Settings.Save();
    }

    // The one-click deploy: save, then write the files where the server and client read them
    private async Task ApplyAsync()
    {
        CommitEdits();
        if (!await EnsureStoreAsync())
            return;
        ProjectSettings settings = _session.Settings;
        List<string> plan = new List<string>();
        if (settings.ApplyToServer && settings.ServerDbc().Length > 0)
            plan.Add(settings.ApplyBackupServer ? Tr.T("MAIN.PLAN_COPY_KEEPING", ("folder", settings.ServerDbc()))
                                                : Tr.T("MAIN.PLAN_COPY", ("folder", settings.ServerDbc())));
        if (settings.ApplyPatch && settings.ClientData().Length > 0)
            plan.Add(Tr.T("MAIN.PLAN_BUILD", ("patch", settings.PatchPath())));
        if (settings.ApplyClearClientCache && settings.ClientData().Length > 0)
            plan.Add(Tr.T("MAIN.PLAN_EMPTY", ("cache", settings.ClientCache())));
        if (settings.ApplyWorldDatabase)
            plan.Add(Tr.T("MAIN.PLAN_WORLD", ("database", settings.WorldDatabase), ("host", settings.WorldHost)));
        if (plan.Count == 0)
        {
            await Dialogs.MessageAsync(this, Tr.T("COMMON.APPLY"), Tr.T("MAIN.APPLY_HAS_NOTHING_DO"));
            return;
        }

        List<string> unsaved = _session.ModifiedTables.Select(table => table.Definition.File).ToList();
        List<string> files;
        if (settings.ExportEditedOnly)
        {
            SetStatus(Tr.T("MAIN.FINDING_EDITED_TABLES"));
            IDbcStore edited = await _session.StoreAsync();
            files = await Task.Run(() => Deployment.EditedFilesAsync(edited, settings, _session.Definitions,
                                                                     unsaved));
            SetStatus(string.Empty);
            if (files.Count == 0)
            {
                await Dialogs.MessageAsync(this, Tr.T("COMMON.APPLY"), Tr.T("MAIN.NO_TABLE_HAS_BEEN"));
                return;
            }
        }
        else
            files = settings.ExportTables.Count > 0 ? settings.ExportTables : new List<string> { SpellRecord.FILE };
        string message = unsaved.Count > 0
                             ? Tr.T("MAIN.PLAN_SAVE_THEN", ("unsaved", string.Join(", ", unsaved)),
                                    ("files", string.Join(", ", files)), ("plan", string.Join("; ", plan)))
                             : Tr.T("MAIN.PLAN_WRITE", ("files", string.Join(", ", files)),
                                    ("plan", string.Join("; ", plan)));
        // Edited spells that point at things that don't exist are worth a look first, so Apply asks then too
        List<SpellProblem> problems = new List<SpellProblem>();
        if (files.Contains(SpellRecord.FILE, StringComparer.OrdinalIgnoreCase) && _spells.Spells != null)
        {
            SetStatus(Tr.T("MAIN.CHECKING_EDITED_SPELLS"));
            problems = await _spells.CheckEditedAsync(quiet: true) ?? problems;
            SetStatus(string.Empty);
        }

        if (problems.Count > 0)
            message += Tr.T("MAIN.APPLY_ANYWAY", ("problems", SpellEditorView.Describe(problems, 12)));
        if ((_options.ConfirmApply || problems.Count > 0) &&
            !await Dialogs.ConfirmAsync(this, Tr.T("COMMON.APPLY"), message,
                                        problems.Count > 0 ? Tr.T("MAIN.APPLY_ANYWAY_BUTTON") : Tr.T("COMMON.APPLY")))
            return;

        await SaveAllAsync();
        if (_session.ModifiedTables.Any())
            return;
        try
        {
            IDbcStore store = await _session.StoreAsync();
            Progress<(string File, double Done)> progress = new Progress<(string File, double Done)>(update =>
            {
                if (update.File.Length > 0)
                    SetStatus(Tr.T("MAIN.APPLYING", ("update", update.File)));
            });
            ApplyResult result = await Task.Run(() => Deployment.ApplyAsync(store, settings, files,
                                                                             _session.Definitions, progress));
            List<string> lines = new List<string>(result.Done);
            lines.AddRange(result.Problems);
            if (System.Diagnostics.Process.GetProcessesByName("worldserver").Length > 0)
                lines.Add(Tr.T("MAIN.WORLDSERVER_RUNNING_RESTART_LOAD"));
            if (System.Diagnostics.Process.GetProcessesByName("Wow").Length > 0)
                lines.Add(Tr.T("MAIN.WOW_OPEN_PATCH_LOADS"));
            SetStatus(result.Problems.Count == 0 ? Tr.T("MAIN.APPLIED_STATUS") : Tr.T("MAIN.APPLIED_PROBLEMS"));
            await Dialogs.MessageAsync(this, result.Problems.Count == 0 ? Tr.T("MAIN.APPLIED")
                                                                        : Tr.T("MAIN.APPLIED_PROBLEMS_TITLE"),
                                       string.Join("\n", lines.Select(line => "- " + line)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              InvalidOperationException or System.Data.Common.DbException)
        {
            await Dialogs.MessageAsync(this, Tr.T("MAIN.NOT_APPLIED"),
                                       Tr.T("MAIN.APPLY_STOPPED", ("reason", exception.Message)) +
                                       (exception is IOException ? " " + Tr.T("MAIN.FILE_IN_USE") : string.Empty));
        }
    }

    private async Task CompareFilesAsync()
    {
        List<string> before = await Ui.PickFilesAsync(this, Tr.T("MAIN.OLDER_DBC_FILE"), Tr.T("MAIN.DBC_FILES"),
                                                      new[] { "*.dbc" },
                                                      many: false);
        if (before.Count == 0)
            return;
        List<string> after = await Ui.PickFilesAsync(this, Tr.T("MAIN.NEWER_DBC_FILE"), Tr.T("MAIN.DBC_FILES"),
                                                     new[] { "*.dbc" },
                                                     many: false);
        if (after.Count == 0)
            return;
        try
        {
            DbcTable old = await Task.Run(() => DbcFile.Read(before[0], _session.Definitions));
            DbcTable current = await Task.Run(() => DbcFile.Read(after[0], _session.Definitions));
            if (old.Definition.Columns.Count != current.Definition.Columns.Count)
            {
                await Dialogs.MessageAsync(this, Tr.T("MAIN.COMPARE"),
                                           Tr.T("MAIN.TWO_FILES_HAVE_DIFFERENT", ("old", old.Definition.Columns.Count),
                                                ("current", current.Definition.Columns.Count)));
                return;
            }

            await new DiffWindow(before[0], old, after[0], current).ShowDialog(this);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            await Dialogs.MessageAsync(this, Tr.T("MAIN.COMPARE"),
                                       Tr.T("MAIN.FILES_COULDN_READ", ("exception", exception.Message)));
        }
    }

    // Every table edited since import, against its clean file, written as Markdown
    private async Task ChangesReportAsync()
    {
        if (!await EnsureStoreAsync())
            return;
        string? path = await Ui.SaveFileAsync(this, Tr.T("MAIN.SAVE_CHANGES_REPORT"), "changes.md",
                                              Tr.T("MAIN.MARKDOWN"), "md");
        if (path == null)
            return;
        IDbcStore store = await _session.StoreAsync();
        ProjectSettings settings = _session.Settings;
        DbcDefinitions definitions = _session.Definitions;
        SetStatus(Tr.T("MAIN.COMPARING_EDITED_TABLES_CLEAN"));
        string report = await Task.Run(async () =>
        {
            List<string> files = await Deployment.EditedFilesAsync(store, settings, definitions);
            return await ChangeReport.BuildAsync(store, settings, definitions, files);
        });
        await File.WriteAllTextAsync(path, report);
        SetStatus(Tr.T("MAIN.WROTE_CHANGES_REPORT", ("path", path)));
        string? problem = ExternalTools.OpenInEditor(_options.TextEditor, path);
        if (problem != null)
            SetStatus(problem);
    }

    private async Task ShowPatchesAsync()
    {
        await new PatchesWindow(_session.Settings).ShowDialog(this);
    }

    private async Task BuildPatchFromFilesAsync()
    {
        List<string> files = await Ui.PickFilesAsync(this, Tr.T("MAIN.PICK_DBC_FILES_PATCH"), Tr.T("MAIN.DBC_FILES"),
                                                     new[] { "*.dbc" }, many: true);
        if (files.Count == 0)
            return;
        string? path = await Ui.SaveFileAsync(this, Tr.T("MAIN.SAVE_PATCH_MPQ"), _session.Settings.PatchName,
                                              Tr.T("MAIN.MPQ_ARCHIVE"),
                                              "MPQ");
        if (path == null)
            return;
        await Task.Run(() => Anarres.Core.Export.Deployment.BuildPatch(path, files));
        SetStatus(Tr.Count("MAIN.BUILT_PATCH", files.Count, ("path", path)));
    }

    // The first-start questions; Start saves them as the project settings and can go straight to importing
    internal async Task RunSetupAsync(bool reload)
    {
        if (reload && !await ResolveUnsavedAsync())
            return;
        SetupWindow dialog = new SetupWindow(_session.Settings, _options.ShowSetup);
        ProjectSettings? settings = await dialog.ShowDialog<ProjectSettings?>(this);
        if (_options.ShowSetup == dialog.DontShowAgain)
        {
            _options.ShowSetup = !dialog.DontShowAgain;
            if (!IsTest)
                _options.Save();
        }

        if (settings == null)
            return;
        if (!IsTest)
            settings.Save();
        _session.Use(settings);
        _session.ForgetAll();
        _tables.ForgetStoredTable();
        if (settings.MySqlPassword.Length > 0)
            _session.MySqlPassword = settings.MySqlPassword;
        if (dialog.ImportNow && await EnsureStoreAsync())
        {
            ImportWindow import = new ImportWindow(_session);
            await import.ShowDialog(this);
            if (import.Imported && !IsTest)
                _session.Settings.Save();
            _session.ForgetAll();
        }

        if (reload)
            await ReloadAsync();
    }

    private async Task OpenInSqlToolAsync()
    {
        string password = _session.MySqlPassword ?? _session.Settings.MySqlPassword;
        string? problem = ExternalTools.OpenProject(_options.SqlTool, _session.Settings, password);
        if (problem != null)
            await Dialogs.MessageAsync(this, Tr.T("MAIN.SQL_TOOL"), problem);
    }

    // A file Anarres just wrote, opened in the text editor when Options says so
    public void OpenWritten(string path)
    {
        if (!_options.OpenSqlAfterSaving || IsTest)
            return;
        string? problem = ExternalTools.OpenInEditor(_options.TextEditor, path);
        if (problem != null)
            SetStatus(problem);
    }

    private async Task OpenOptionsAsync(string section)
    {
        AppOptions? options = await new OptionsWindow(_options, section).ShowDialog<AppOptions?>(this);
        if (options == null)
            return;
        string language = _options.Language;
        UseOptions(options);
        options.Save();
        SetStatus(Tr.T("MAIN.OPTIONS_SAVED"));
        if (options.Language != language)
            await OfferRestartAsync(options.Language);
    }

    // Windows are built in one language, so a new one shows after a restart; closing still asks about unsaved work
    private async Task OfferRestartAsync(string code)
    {
        Tr.Use(code);
        string title = Tr.T("MAIN.LANGUAGE_TITLE");
        // Run through dotnet while developing, there's no program of its own to start again
        if (IsTest || Environment.ProcessPath is not { } program ||
            !Path.GetFileNameWithoutExtension(program).Equals("Anarres", StringComparison.OrdinalIgnoreCase))
        {
            await Dialogs.MessageAsync(this, title, Tr.T("MAIN.LANGUAGE_LATER"));
            return;
        }

        if (!await Dialogs.ConfirmAsync(this, title, Tr.T("MAIN.LANGUAGE_RESTART"), Tr.T("MAIN.RESTART_NOW")))
            return;
        if (!_restartHooked)
            Closed += (_, _) =>
            {
                if (_restarting)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program))?.Dispose();
            };
        _restartHooked = true;
        _restarting = true;
        _exiting = true;
        Close();
    }

    // The look alone, from the View menu; the colours go back to the built-in ones of that look
    private Task SetLookAsync(ThemeLook look)
    {
        AppOptions options = _options.Copy();
        options.Look = look;
        options.Colours = AppOptions.BUILT_IN_COLOURS;
        UseOptions(options);
        options.Save();
        return Task.CompletedTask;
    }

    private void UseOptions(AppOptions options)
    {
        _options = options;
        _session.Cache = options.KeepTableCache ? new DbcCache(DbcCache.DefaultFolder) : null;
        App.UseOptions(options);
        _spells.UseOptions(options);
        _tables.UseOptions(options);
        // Code-drawn parts pick the new colours up when they're drawn again
        InvalidateVisual();
    }

    private void RestoreWindow()
    {
        const double MIN_VISIBLE = 100;
        if (!_options.RememberWindow || _options.WindowWidth < MinWidth || _options.WindowHeight < MinHeight)
            return;
        Width = _options.WindowWidth;
        Height = _options.WindowHeight;
        if (_options.WindowX is { } x && _options.WindowY is { } y && x > -_options.WindowWidth + MIN_VISIBLE &&
            y >= 0)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint((int)x, (int)y);
        }

        if (_options.WindowMaximized)
            WindowState = WindowState.Maximized;
    }

    // Where the window was, which editor and which spell, for next time
    private void RememberState()
    {
        _options.LastEditor = _content.Content == _tables ? StartEditor.Tables : StartEditor.Spells;
        if (_spells.CurrentSpellId is { } spell)
            _options.LastSpellId = spell;
        _spells.RememberLogBook(_options);
        if (_options.RememberWindow)
        {
            _options.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                _options.WindowX = Position.X;
                _options.WindowY = Position.Y;
                _options.WindowWidth = Width;
                _options.WindowHeight = Height;
            }
        }

        _options.Save();
    }

    private async Task ReloadAsync()
    {
        UpdateStatus();
        if (_content.Content == _tables)
            await _tables.RefreshListAsync();
        else
            await _spells.LoadAsync();
    }

    private TrayIcon? _tray;
    private bool _exiting;

    private void HideToTray()
    {
        if (_tray == null)
        {
            NativeMenu menu = new NativeMenu();
            NativeMenuItem show = new NativeMenuItem(Tr.T("MAIN.SHOW_ANARRES"));
            show.Click += (_, _) => ShowFromTray();
            NativeMenuItem exit = new NativeMenuItem(Tr.T("MAIN.EXIT"));
            exit.Click += (_, _) =>
            {
                ShowFromTray();
                _exiting = true;
                Close();
            };
            menu.Items.Add(show);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(exit);
            _tray = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Anarres/Assets/anarres.png"))),
                ToolTipText = "Anarres",
                Menu = menu
            };
            _tray.Clicked += (_, _) => ShowFromTray();
            if (Application.Current != null)
                TrayIcon.SetIcons(Application.Current, new TrayIcons { _tray });
        }

        _tray.IsVisible = true;
        Hide();
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        if (_tray != null)
            _tray.IsVisible = false;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        CommitEdits();
        // The close button hides Anarres in the tray; Exit from the tray menu closes it for real
        if (!_exiting && !_closingConfirmed && !IsTest && _options.OnClose == CloseAction.Tray &&
            e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        bool unsaved = _session.ModifiedTables.Any() || _tables.UnsavedFile != null;
        if (!_closingConfirmed && !unsaved && !_restarting && _options.ConfirmExit && !IsTest &&
            e.CloseReason != WindowCloseReason.OSShutdown)
        {
            e.Cancel = true;
            if (!await Dialogs.ConfirmAsync(this, Tr.T("MAIN.EXIT_ANARRES"), Tr.T("MAIN.EXIT_ANARRES_QUESTION"),
                                            Tr.T("MAIN.EXIT")))
            {
                _exiting = false;
                return;
            }

            _closingConfirmed = true;
            Close();
            return;
        }

        if (_closingConfirmed || !unsaved)
        {
            _tray?.Dispose();
            if (!IsTest)
                RememberState();
            _session.Dispose();
            return;
        }

        e.Cancel = true;
        if (await ResolveUnsavedAsync())
        {
            _closingConfirmed = true;
            Close();
        }
        else
        {
            _exiting = false;
            _restarting = false;
        }
    }
}
