using System.Globalization;
using Anarres.Core.Localization;
using Anarres.Core.Mpq;
using Anarres.Core.Settings;
using Anarres.Core.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Anarres.App;

// Project settings: where the data lives (SQLite file or MySQL) and the folders for import, export and deploy
public sealed class SettingsWindow : Window
{
    // What the Clean DBC folder is for, here and in the setup window
    public static readonly string CleanFolderHint =
        Tr.T("PROJECT_SETTINGS.OPTIONAL_UNMODIFIED_DBC_FILES");

    private const double WINDOW_WIDTH = 760;
    private const double WINDOW_HEIGHT = 720;

    private readonly ProjectSettings _original;
    private readonly RadioButton _sqlite = new RadioButton
    {
        Content = Tr.T("PROJECT_SETTINGS.SQLITE_PROJECT_FILE_LOCAL"),
        GroupName = "store"
    };
    private readonly RadioButton _mysql = new RadioButton
    {
        Content = Tr.T("PROJECT_SETTINGS.MYSQL_MARIADB_DATABASE"),
        GroupName = "store"
    };
    private readonly TextBox _sqlitePath = new TextBox();
    private readonly TextBox _host = new TextBox { Width = 200 };
    private readonly TextBox _port = new TextBox { Width = 80 };
    private readonly TextBox _user = new TextBox { Width = 200 };
    private readonly TextBox _password = new TextBox { Width = 200, PasswordChar = '*' };
    private readonly CheckBox _remember = new CheckBox
    {
        Content = Tr.T("PROJECT_SETTINGS.REMEMBER_PASSWORD_SAVED_SETTINGS")
    };
    private readonly TextBox _database = new TextBox { Width = 200 };
    private readonly ComboBox _naming = new ComboBox
    {
        Width = 420,
        ItemsSource = new[]
        {
            Tr.T("PROJECT_SETTINGS.DBC_NAMES_SPELL_SPELLICON"),
            Tr.T("PROJECT_SETTINGS.AZEROTHCORE_NAMES_SPELL_DBC")
        }
    };
    private readonly TextBlock _test = new TextBlock
    {
        Classes = { "hint" },
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBox _source = new TextBox();
    private readonly TextBox _client = new TextBox();
    private readonly LocalePicker _locale;
    private readonly TextBox _export = new TextBox();
    private readonly TextBox _server = new TextBox();
    private readonly TextBox _patch = new TextBox { Width = 200 };
    private readonly CheckBox _patchInLocale = new CheckBox
    {
        Content = Tr.T("PROJECT_SETTINGS.PUT_PATCH_DATA_LOCALE")
    };
    private readonly TextBox _definitions = new TextBox();
    private readonly TextBlock _serverResolved = new TextBlock { Classes = { "hint" } };
    private readonly TextBlock _clientResolved = new TextBlock { Classes = { "hint" } };
    private readonly CheckBox _applyServer = new CheckBox { Content = Tr.T("PROJECT_SETTINGS.COPY_DBC_FILES_SERVER") };
    private readonly CheckBox _applyBackup = new CheckBox
    {
        Content = Tr.T("PROJECT_SETTINGS.KEEP_SERVER_OWN_COPY")
    };
    private readonly CheckBox _applyPatch = new CheckBox { Content = Tr.T("PROJECT_SETTINGS.BUILD_CLIENT_PATCH_MPQ") };
    private readonly CheckBox _newFolder = new CheckBox
    {
        Content = Tr.T("PROJECT_SETTINGS.WRITE_EACH_EXPORT_NEW")
    };
    private readonly CheckBox _allLanguages = new CheckBox
    {
        Content = Tr.T("PROJECT_SETTINGS.EXPORT_EVERY_LANGUAGE_CLIENT")
    };
    private readonly CheckBox _sqlNulls = new CheckBox
    {
        Content = Tr.T("PROJECT_SETTINGS.WRITE_EMPTY_NUMBER_COLUMNS")
    };
    private readonly CheckBox _applyEdited = new CheckBox
    {
        Content = Tr.T("PROJECT_SETTINGS.WRITE_ONLY_TABLES_EDITED")
    };
    private readonly CheckBox _applyWorld = new CheckBox
    {
        Content = Tr.T("PROJECT_SETTINGS.PUT_ROWS_CHANGED_CLEAN")
    };
    private readonly CheckBox _applyCache = new CheckBox
    {
        Content = Tr.T("PROJECT_SETTINGS.EMPTY_CLIENT_CACHE_FOLDER")
    };
    private readonly TextBox _worldHost = new TextBox { Width = 200 };
    private readonly TextBox _worldPort = new TextBox { Width = 80 };
    private readonly TextBox _worldUser = new TextBox { Width = 200 };
    private readonly TextBox _worldPassword = new TextBox { Width = 200, PasswordChar = '*' };
    private readonly TextBox _worldDatabase = new TextBox { Width = 200 };
    private readonly StackPanel _mysqlPanel;

    public SettingsWindow(ProjectSettings settings)
    {
        _original = settings;
        Title = Tr.T("PROJECT_SETTINGS.PROJECT_SETTINGS");
        Width = WINDOW_WIDTH;
        Height = WINDOW_HEIGHT;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _sqlitePath.Text = settings.SqlitePath;
        _host.Text = settings.MySqlHost;
        _port.Text = settings.MySqlPort.ToString(CultureInfo.InvariantCulture);
        _user.Text = settings.MySqlUser;
        _password.Text = settings.MySqlPassword;
        _remember.IsChecked = settings.RememberMySqlPassword;
        _database.Text = settings.MySqlDatabase;
        _naming.SelectedIndex = settings.MySqlNaming == TableNaming.AzerothCore ? 1 : 0;
        _source.Text = settings.SourceDbcFolder;
        _client.Text = settings.ClientDataFolder;
        _locale = new LocalePicker(settings.Locale, settings.AllLocales);
        _locale.Detect(settings.ClientDataFolder);
        _export.Text = settings.ExportFolder;
        _newFolder.IsChecked = settings.ExportNewFolder;
        _server.Text = settings.ServerDbcFolder;
        _patch.Text = settings.PatchName;
        _patchInLocale.IsChecked = settings.PatchInLocaleFolder;
        _definitions.Text = settings.DefinitionsFolder;
        _applyEdited.IsChecked = settings.ExportEditedOnly;
        _allLanguages.IsChecked = settings.ExportAllLanguages;
        _sqlNulls.IsChecked = settings.SqlEmptyAsNull;
        _applyServer.IsChecked = settings.ApplyToServer;
        _applyBackup.IsChecked = settings.ApplyBackupServer;
        _applyPatch.IsChecked = settings.ApplyPatch;
        _applyWorld.IsChecked = settings.ApplyWorldDatabase;
        _applyCache.IsChecked = settings.ApplyClearClientCache;
        _worldHost.Text = settings.WorldHost;
        _worldPort.Text = settings.WorldPort.ToString(CultureInfo.InvariantCulture);
        _worldUser.Text = settings.WorldUser;
        _worldPassword.Text = settings.WorldPassword;
        _worldDatabase.Text = settings.WorldDatabase;
        _server.TextChanged += (_, _) => ShowResolved();
        _client.TextChanged += (_, _) => ShowResolved();
        _locale.Changed += (_, _) => ShowResolved();
        _client.TextChanged += (_, _) => _locale.Detect(_client.Text ?? string.Empty);
        _patch.TextChanged += (_, _) => ShowResolved();
        _patchInLocale.IsCheckedChanged += (_, _) => ShowResolved();
        _sqlite.IsChecked = settings.Store == StoreKind.Sqlite;
        _mysql.IsChecked = settings.Store == StoreKind.MySql;

        Button browseSqlite = new Button { Content = Tr.T("COMMON.BROWSE") };
        browseSqlite.Click += async (_, _) =>
        {
            string? path = await Ui.SaveFileAsync(this, Tr.T("PROJECT_SETTINGS.PROJECT_FILE"),
                                                  Path.GetFileName(_sqlitePath.Text ?? ""),
                                                  Tr.T("PROJECT_SETTINGS.ANARRES_PROJECT"),
                                                  SqliteDbcStore.EXTENSION.TrimStart('.'));
            if (path != null)
                _sqlitePath.Text = path;
        };
        _sqlitePath.Width = 420;
        Button test = Ui.AsyncButton(Tr.T("PROJECT_SETTINGS.TEST_CONNECTION"), TestAsync);
        _mysqlPanel = Ui.Vertical(2,
            Ui.Row(Tr.T("PROJECT_SETTINGS.HOST_PORT"), _host, _port),
            Ui.Row(Tr.T("PROJECT_SETTINGS.USER"), _user),
            Ui.Row(Tr.T("PROJECT_SETTINGS.PASSWORD"), _password),
            Ui.Row(string.Empty, _remember),
            Ui.Row(Tr.T("PROJECT_SETTINGS.DATABASE"), _database),
            Ui.Row(Tr.T("PROJECT_SETTINGS.TABLE_NAMES"), _naming),
            Ui.Hint(Tr.T("PROJECT_SETTINGS.SEPARATE_DATABASE_ACORE_DBC")),
            Ui.Row(string.Empty, test, _test));
        _sqlite.IsCheckedChanged += (_, _) => UpdateEnabled();
        UpdateEnabled();

        StackPanel body = new StackPanel { Margin = new Thickness(20), Spacing = 4 };
        body.Children.Add(Ui.Group(Tr.T("PROJECT_SETTINGS.WHERE_DATA_KEPT"),
                                   _sqlite, Ui.Row(Tr.T("PROJECT_SETTINGS.PROJECT_FILE"), _sqlitePath, browseSqlite),
                                   _mysql, _mysqlPanel));
        body.Children.Add(Ui.Group(Tr.T("PROJECT_SETTINGS.IMPORT"),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.CLEAN_DBC_FOLDER"),
                                          Ui.FolderPicker(this, _source, Tr.T("PROJECT_SETTINGS.CLEAN_DBC_FOLDER"))),
                                   Ui.Hint(CleanFolderHint),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.LOCALE"), _locale), _locale.Note));
        body.Children.Add(Ui.Group(Tr.T("PROJECT_SETTINGS.SERVER_CLIENT"),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.SERVER_DATA_FOLDER"),
                                          Ui.FolderPicker(this, _server, Tr.T("PROJECT_SETTINGS.SERVER_DATA_FOLDER"))),
                                   Ui.Row(string.Empty, _serverResolved),
                                   Ui.Hint(Tr.T("PROJECT_SETTINGS.WORLDSERVER_DATADIR_FOLDER_DBC")),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.WOW_CLIENT_FOLDER"),
                                          Ui.FolderPicker(this, _client, Tr.T("PROJECT_SETTINGS.WOW_CLIENT_FOLDER"))),
                                   Ui.Row(string.Empty, _clientResolved),
                                   Ui.Hint(Tr.T("PROJECT_SETTINGS.FOLDER_WOW_EXE_DATA")),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.PATCH_NAME"), _patch),
                                   Ui.Row(string.Empty, _patchInLocale),
                                   Ui.Hint(Tr.T("PROJECT_SETTINGS.LATER_LETTERS_WIN_PATCH")),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.EXPORT_FOLDER"),
                                          Ui.FolderPicker(this, _export, Tr.T("PROJECT_SETTINGS.EXPORT_FOLDER"))),
                                   Ui.Row(string.Empty, _newFolder)));
        body.Children.Add(Ui.Group(Tr.T("PROJECT_SETTINGS.APPLY_ONE_CLICK_SAVE"),
                                   _applyEdited, _allLanguages, _applyServer, _applyBackup, _applyPatch, _applyCache,
                                   _applyWorld,
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.WORLD_DATABASE"), _worldHost, _worldPort),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.USER"), _worldUser),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.PASSWORD"), _worldPassword),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.DATABASE"), _worldDatabase),
                                   Ui.Hint(Tr.T("PROJECT_SETTINGS.CLIENT_ALWAYS_NEEDS_WHOLE"))));
        body.Children.Add(Ui.Group(Tr.T("PROJECT_SETTINGS.SQL_FILES"), _sqlNulls,
                                   Ui.Hint(Tr.T("PROJECT_SETTINGS.NULL_TELLS_WORLDSERVER_KEEP"))));
        ShowResolved();
        body.Children.Add(Ui.Group(Tr.T("PROJECT_SETTINGS.OTHER"),
                                   Ui.Row(Tr.T("PROJECT_SETTINGS.EXTRA_DEFINITIONS"),
                                          Ui.FolderPicker(this, _definitions,
                                                          Tr.T("PROJECT_SETTINGS.DEFINITIONS_FOLDER"))),
                                   Ui.Hint(Tr.T("PROJECT_SETTINGS.LAYOUTS_SAVED_DBC_EDITOR")),
                                   Ui.Hint(Tr.T("PROJECT_SETTINGS.THEME_TEXT_SIZE_HOW"))));

        Button save = new Button { Content = Tr.T("COMMON.SAVE"), IsDefault = true, Classes = { "accent" } };
        Button cancel = new Button { Content = Tr.T("COMMON.CANCEL"), IsCancel = true };
        save.Click += (_, _) => Close(Build());
        cancel.Click += (_, _) => Close(null);
        StackPanel buttons = Ui.Horizontal(save, cancel);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(20, 10);

        DockPanel root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = body });
        Content = root;
    }

    // The password typed this time, for this run even when it isn't remembered
    public string? TypedPassword => string.IsNullOrEmpty(_password.Text) ? null : _password.Text;

    private void UpdateEnabled()
    {
        bool sqlite = _sqlite.IsChecked == true;
        _sqlitePath.IsEnabled = sqlite;
        _mysqlPanel.IsEnabled = !sqlite;
    }

    private ProjectSettings Build()
    {
        ProjectSettings settings = new ProjectSettings
        {
            Store = _sqlite.IsChecked == true ? StoreKind.Sqlite : StoreKind.MySql,
            SqlitePath = (_sqlitePath.Text ?? string.Empty).Trim(),
            MySqlHost = (_host.Text ?? string.Empty).Trim(),
            MySqlPort = int.TryParse(_port.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)
                            ? port
                            : MySqlSettings.DEFAULT_PORT,
            MySqlUser = (_user.Text ?? string.Empty).Trim(),
            MySqlPassword = _password.Text ?? string.Empty,
            RememberMySqlPassword = _remember.IsChecked == true,
            MySqlDatabase = (_database.Text ?? string.Empty).Trim(),
            MySqlNaming = _naming.SelectedIndex == 1 ? TableNaming.AzerothCore : TableNaming.DbcName,
            SourceDbcFolder = (_source.Text ?? string.Empty).Trim(),
            ClientDataFolder = (_client.Text ?? string.Empty).Trim(),
            Locale = _locale.Locale,
            AllLocales = _locale.All,
            ExportFolder = (_export.Text ?? string.Empty).Trim(),
            ExportNewFolder = _newFolder.IsChecked == true,
            ServerDbcFolder = (_server.Text ?? string.Empty).Trim(),
            PatchName = string.IsNullOrWhiteSpace(_patch.Text) ? ProjectSettings.DEFAULT_PATCH_NAME
                                                               : _patch.Text.Trim(),
            PatchInLocaleFolder = _patchInLocale.IsChecked == true,
            DefinitionsFolder = (_definitions.Text ?? string.Empty).Trim(),
            ExportTables = _original.ExportTables,
            ExportEditedOnly = _applyEdited.IsChecked == true,
            ExportAllLanguages = _allLanguages.IsChecked == true,
            SqlEmptyAsNull = _sqlNulls.IsChecked == true,
            ApplyToServer = _applyServer.IsChecked == true,
            ApplyBackupServer = _applyBackup.IsChecked == true,
            ApplyPatch = _applyPatch.IsChecked == true,
            ApplyWorldDatabase = _applyWorld.IsChecked == true,
            ApplyClearClientCache = _applyCache.IsChecked == true,
            WorldHost = (_worldHost.Text ?? string.Empty).Trim(),
            WorldPort = int.TryParse(_worldPort.Text, NumberStyles.Integer, CultureInfo.InvariantCulture,
                                     out int worldPort) ? worldPort : MySqlSettings.DEFAULT_PORT,
            WorldUser = (_worldUser.Text ?? string.Empty).Trim(),
            WorldPassword = _worldPassword.Text ?? string.Empty,
            WorldDatabase = (_worldDatabase.Text ?? ProjectSettings.DEFAULT_WORLD_DATABASE).Trim()
        };
        return settings;
    }

    // Where files will actually go, so a DataDir or WoW folder can be checked before saving
    private void ShowResolved()
    {
        string server = ProjectSettings.ResolveServerDbc(_server.Text ?? string.Empty);
        _serverResolved.Text = server.Length == 0 ? Tr.T("PROJECT_SETTINGS.NOT_SET") : Tr.T("PROJECT_SETTINGS.FILES_GO",
                                                                                            ("server", server));
        ProjectSettings probe = new ProjectSettings
        {
            ClientDataFolder = _client.Text ?? string.Empty,
            Locale = _locale.Locale,
            PatchName = string.IsNullOrWhiteSpace(_patch.Text) ? ProjectSettings.DEFAULT_PATCH_NAME
                                                               : _patch.Text.Trim(),
            PatchInLocaleFolder = _patchInLocale.IsChecked == true
        };
        string? problem = PatchCheck.NameProblem(probe.PatchName, probe.Locale, probe.PatchInLocaleFolder);
        _clientResolved.Text = probe.ClientData().Length == 0 ? Tr.T("PROJECT_SETTINGS.NOT_SET")
                               : problem ?? Tr.T("PROJECT_SETTINGS.PATCH_GOES", ("probe", probe.PatchPath()));
        _clientResolved.Foreground = problem != null && probe.ClientData().Length > 0 ? ThemeBrushes.Warning : null;
    }

    private async Task TestAsync()
    {
        _test.Text = Tr.T("PROJECT_SETTINGS.CONNECTING");
        ProjectSettings settings = Build();
        try
        {
            using MySqlDbcStore store = await MySqlDbcStore.OpenAsync(settings.MySql(), settings.MySqlNaming);
            List<StoredTable> tables = await store.ListTablesAsync();
            _test.Text = Tr.Count("PROJECT_SETTINGS.CONNECTED_TABLES", tables.Count);
        }
        catch (MySqlConnector.MySqlException exception) when (exception.ErrorCode ==
                                                              MySqlConnector.MySqlErrorCode.UnknownDatabase)
        {
            _test.Text = Tr.T("PROJECT_SETTINGS.CONNECTED_DATABASE_DOESN_EXIST", ("database", settings.MySqlDatabase));
        }
        catch (Exception exception) when (exception is System.Data.Common.DbException or InvalidOperationException)
        {
            _test.Text = Tr.T("PROJECT_SETTINGS.COULDN_CONNECT", ("exception", exception.Message));
        }
    }
}
