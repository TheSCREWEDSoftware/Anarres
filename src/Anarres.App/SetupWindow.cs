using System.Globalization;
using Anarres.Core.Localization;
using Anarres.Core.Settings;
using Anarres.Core.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Anarres.App;

// First-start questions like Stoneharry's editor asks; shown once, then from Tools > Setup or Options
public sealed class SetupWindow : Window
{
    private const double WINDOW_WIDTH = 720;
    private const double LOGO_SIZE = 96;

    private readonly ProjectSettings _settings;
    private readonly RadioButton _sqlite = new RadioButton
    {
        Content = Tr.T("SETUP.SQLITE_PROJECT_FILE_ONE"),
        GroupName = "setup-store"
    };
    private readonly RadioButton _mysql = new RadioButton
    {
        Content = Tr.T("SETUP.MYSQL_MARIADB_QUERY_BULK"),
        GroupName = "setup-store"
    };
    private readonly TextBox _sqlitePath = new TextBox { Width = 420 };
    private readonly TextBox _host = new TextBox { Width = 200 };
    private readonly TextBox _port = new TextBox { Width = 80 };
    private readonly TextBox _user = new TextBox { Width = 200 };
    private readonly TextBox _password = new TextBox { Width = 200, PasswordChar = '*' };
    private readonly TextBox _database = new TextBox { Width = 200 };
    private readonly TextBox _source = new TextBox();
    private readonly TextBox _client = new TextBox();
    private readonly TextBox _server = new TextBox();
    private readonly CheckBox _world = new CheckBox
    {
        Content = Tr.T("SETUP.APPLY_ALSO_UPDATES_SPELL")
    };
    private readonly TextBox _worldHost = new TextBox { Width = 200 };
    private readonly TextBox _worldPort = new TextBox { Width = 80 };
    private readonly TextBox _worldUser = new TextBox { Width = 200 };
    private readonly TextBox _worldPassword = new TextBox { Width = 200, PasswordChar = '*' };
    private readonly TextBox _worldDatabase = new TextBox { Width = 200 };
    private readonly CheckBox _import = new CheckBox { Content = Tr.T("SETUP.IMPORT_CLEAN_FILES_WHEN") };
    private readonly CheckBox _dontShow = new CheckBox
    {
        Content = Tr.T("SETUP.DON_SHOW_START_AGAIN")
    };
    private readonly StackPanel _mysqlPanel;
    private readonly StackPanel _worldPanel;

    public SetupWindow(ProjectSettings settings, bool showAgain)
    {
        _settings = settings.Clone();
        Title = Tr.T("SETUP.SET_UP_ANARRES");
        Width = WINDOW_WIDTH;
        Height = 760;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _sqlite.IsChecked = settings.Store == StoreKind.Sqlite;
        _mysql.IsChecked = settings.Store == StoreKind.MySql;
        _sqlitePath.Text = settings.SqlitePath;
        _host.Text = settings.MySqlHost;
        _port.Text = settings.MySqlPort.ToString(CultureInfo.InvariantCulture);
        _user.Text = settings.MySqlUser;
        _password.Text = settings.MySqlPassword;
        _database.Text = settings.MySqlDatabase;
        _source.Text = settings.SourceDbcFolder;
        _client.Text = settings.ClientDataFolder;
        _server.Text = settings.ServerDbcFolder;
        _world.IsChecked = settings.ApplyWorldDatabase;
        _worldHost.Text = settings.WorldHost;
        _worldPort.Text = settings.WorldPort.ToString(CultureInfo.InvariantCulture);
        _worldUser.Text = settings.WorldUser;
        _worldPassword.Text = settings.WorldPassword;
        _worldDatabase.Text = settings.WorldDatabase;
        _import.IsChecked = true;
        // Ticked from the start: the questions are for the first run, not every run
        _dontShow.IsChecked = true;

        Image logo = new Image
        {
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://Anarres/Assets/anarres.png"))),
            Width = LOGO_SIZE,
            Height = LOGO_SIZE,
            Margin = new Thickness(0, 0, 16, 0)
        };
        TextBlock welcome = new TextBlock
        {
            Text = Tr.T("SETUP.WELCOME_ANARRES"),
            FontSize = 22,
            FontWeight = Avalonia.Media.FontWeight.SemiBold
        };
        StackPanel heading = Ui.Horizontal(logo, Ui.Vertical(4, welcome, Ui.Hint(
            Tr.T("SETUP.FEW_QUESTIONS_START_EVERYTHING"))));

        _mysqlPanel = Ui.Vertical(2,
            Ui.Row(Tr.T("SETUP.HOST_PORT"), _host, _port),
            Ui.Row(Tr.T("SETUP.USER"), _user),
            Ui.Row(Tr.T("SETUP.PASSWORD"), _password),
            Ui.Row(Tr.T("SETUP.DATABASE"), _database),
            Ui.Hint(Tr.T("SETUP.CREATED_FIRST_USE_AZEROTHCORE")));
        _worldPanel = Ui.Vertical(2,
            Ui.Row(Tr.T("SETUP.HOST_PORT"), _worldHost, _worldPort),
            Ui.Row(Tr.T("SETUP.USER"), _worldUser),
            Ui.Row(Tr.T("SETUP.PASSWORD"), _worldPassword),
            Ui.Row(Tr.T("SETUP.WORLD_DATABASE"), _worldDatabase));
        _sqlite.IsCheckedChanged += (_, _) => UpdateEnabled();
        _world.IsCheckedChanged += (_, _) => UpdateEnabled();
        UpdateEnabled();

        Button browse = new Button { Content = Tr.T("COMMON.BROWSE") };
        browse.Click += async (_, _) =>
        {
            string? path = await Ui.SaveFileAsync(this, Tr.T("SETUP.PROJECT_FILE"),
                                                  Path.GetFileName(_sqlitePath.Text ?? ""),
                                                  Tr.T("SETUP.ANARRES_PROJECT"),
                                                  SqliteDbcStore.EXTENSION.TrimStart('.'));
            if (path != null)
                _sqlitePath.Text = path;
        };

        StackPanel body = new StackPanel { Margin = new Thickness(20), Spacing = 4 };
        body.Children.Add(heading);
        body.Children.Add(Ui.Group(Tr.T("SETUP.STEP_EDITS"),
                                   _sqlite, Ui.Row(Tr.T("SETUP.PROJECT_FILE"), _sqlitePath, browse), _mysql,
                                   _mysqlPanel));
        body.Children.Add(Ui.Group(Tr.T("SETUP.STEP_CLEAN_FILES"),
                                   Ui.Row(Tr.T("SETUP.CLEAN_DBC_FOLDER"),
                                          Ui.FolderPicker(this, _source, Tr.T("SETUP.CLEAN_DBC_FOLDER"))),
                                   Ui.Hint(SettingsWindow.CleanFolderHint),
                                   Ui.Row(Tr.T("SETUP.WOW_CLIENT_FOLDER"),
                                          Ui.FolderPicker(this, _client, Tr.T("SETUP.WOW_CLIENT_FOLDER"))),
                                   Ui.Hint(Tr.T("SETUP.FOLDER_WOW_EXE_DATA"))));
        body.Children.Add(Ui.Group(Tr.T("SETUP.STEP_SERVER"),
                                   Ui.Row(Tr.T("SETUP.SERVER_DATA_FOLDER"),
                                          Ui.FolderPicker(this, _server, Tr.T("SETUP.SERVER_DATA_FOLDER"))),
                                   Ui.Hint(Tr.T("SETUP.WORLDSERVER_DATADIR_DBC_MAPS")),
                                   _world, _worldPanel,
                                   Ui.Hint(Tr.T("SETUP.SPELL_DBC_HOLDS_SERVER"))));
        body.Children.Add(Ui.Group(Tr.T("SETUP.STEP_FINISH"), _import, _dontShow));

        Button start = new Button { Content = Tr.T("SETUP.START"), IsDefault = true, Classes = { "accent" } };
        Button skip = new Button { Content = Tr.T("SETUP.SKIP"), IsCancel = true };
        start.Click += (_, _) => Close(Build());
        skip.Click += (_, _) => Close(null);
        StackPanel buttons = Ui.Horizontal(start, skip);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(20, 10);

        DockPanel root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = body });
        Content = root;
    }

    // Read after the window closes, whether it was started or skipped
    public bool DontShowAgain => _dontShow.IsChecked == true;

    public bool ImportNow => _import.IsChecked == true;

    private void UpdateEnabled()
    {
        _sqlitePath.IsEnabled = _sqlite.IsChecked == true;
        _mysqlPanel.IsEnabled = _sqlite.IsChecked != true;
        _worldPanel.IsEnabled = _world.IsChecked == true;
    }

    private ProjectSettings Build()
    {
        ProjectSettings settings = _settings;
        settings.Store = _sqlite.IsChecked == true ? StoreKind.Sqlite : StoreKind.MySql;
        settings.SqlitePath = (_sqlitePath.Text ?? string.Empty).Trim();
        settings.MySqlHost = (_host.Text ?? string.Empty).Trim();
        settings.MySqlPort = Port(_port, settings.MySqlPort);
        settings.MySqlUser = (_user.Text ?? string.Empty).Trim();
        settings.MySqlPassword = _password.Text ?? string.Empty;
        settings.MySqlDatabase = (_database.Text ?? string.Empty).Trim();
        settings.SourceDbcFolder = (_source.Text ?? string.Empty).Trim();
        settings.ClientDataFolder = (_client.Text ?? string.Empty).Trim();
        settings.ServerDbcFolder = (_server.Text ?? string.Empty).Trim();
        settings.ApplyWorldDatabase = _world.IsChecked == true;
        settings.WorldHost = (_worldHost.Text ?? string.Empty).Trim();
        settings.WorldPort = Port(_worldPort, settings.WorldPort);
        settings.WorldUser = (_worldUser.Text ?? string.Empty).Trim();
        settings.WorldPassword = _worldPassword.Text ?? string.Empty;
        settings.WorldDatabase = (_worldDatabase.Text ?? ProjectSettings.DEFAULT_WORLD_DATABASE).Trim();
        return settings;
    }

    private static int Port(TextBox box, int fallback)
    {
        return int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)
                   ? port
                   : fallback;
    }
}
