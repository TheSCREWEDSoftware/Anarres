using System.Globalization;
using Anarres.Core;
using Anarres.Core.Dbc;
using Anarres.Core.Export;
using Anarres.Core.Localization;
using Anarres.Core.Mpq;
using Anarres.Core.Settings;
using Anarres.Core.Spells;
using Anarres.Core.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Anarres.App;

// Brings .dbc files into the project from a folder, the client's MPQs, or rows of the world database's _dbc tables
public sealed class ImportWindow : Window
{
    private const double WINDOW_WIDTH = 760;
    private const double WINDOW_HEIGHT = 720;
    // The status can list many tables; past this it scrolls
    private const double STATUS_MAX_HEIGHT = 150;

    // Spell.dbc and the tables the spell editor shows names and values from
    private static readonly string[] SpellSet =
    {
        "Spell.dbc", "SpellCastTimes.dbc", "SpellDuration.dbc", "SpellRange.dbc", "SpellRadius.dbc", "SpellIcon.dbc",
        "SpellCategory.dbc", "SpellVisual.dbc", "SpellRuneCost.dbc", "SpellDifficulty.dbc",
        "SpellDescriptionVariables.dbc"
    };

    private readonly Session _session;
    private readonly RadioButton _fromFolder = new RadioButton
    {
        Content = Tr.T("IMPORT.FOLDER_DBC_FILES"),
        GroupName = "from"
    };
    private readonly RadioButton _fromClient = new RadioButton { Content = Tr.T("IMPORT.CLIENT_MPQS_WOW_FOLDER"),
                                                                 GroupName = "from" };
    private readonly RadioButton _fromWorld = new RadioButton
    {
        // Underscores are doubled so they aren't read as access keys
        Content = Tr.T("IMPORT.CHANGED_ROWS_WORLD_DATABASE"),
        GroupName = "from"
    };
    private readonly TextBox _folder = new TextBox();
    private readonly TextBox _worldDatabase = new TextBox();
    private readonly CheckBox _addNew = new CheckBox
    {
        Content = Tr.T("IMPORT.ALSO_ADD_ROWS_IDS")
    };
    private readonly TextBox _client = new TextBox();
    private readonly LocalePicker _locale;
    private readonly TextBox _filter = Ui.Clearable(new TextBox { Watermark = Tr.T("IMPORT.FILTER"), Width = 220 });
    private readonly StackPanel _files = new StackPanel { Spacing = 0 };
    private readonly ProgressBar _progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6 };
    private readonly TextBlock _status = new TextBlock { Classes = { "hint" }, TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _tableProgress = new ProgressBar
    {
        Minimum = 0, Maximum = 1, Height = 4, IsVisible = false
    };
    private readonly TextBlock _tableStatus = new TextBlock { Classes = { "hint" }, IsVisible = false };
    private readonly Button _import;
    // Set while an import runs; closing then stops it after the current table instead of leaving it behind
    private CancellationTokenSource? _running;
    private bool _closeWhenStopped;
    private List<CheckBox> _boxes = new List<CheckBox>();
    private readonly CheckBox _skipImported = new CheckBox
    {
        Content = Tr.T("IMPORT.SKIP_TABLES_ALREADY_PROJECT"),
        IsChecked = true
    };
    private readonly TextBlock _language = new TextBlock { Classes = { "hint" } };
    private HashSet<string> _inProject = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    // Only the chosen source's settings show, so the list of tables keeps its room
    private readonly StackPanel _folderDetails = new StackPanel { Spacing = 4 };
    private readonly StackPanel _clientDetails = new StackPanel { Spacing = 4 };
    private readonly StackPanel _worldDetails = new StackPanel { Spacing = 4 };
    private readonly StackPanel _fileDetails = new StackPanel { Spacing = 4 };
    private readonly Button _spellSet;

    public ImportWindow(Session session)
    {
        _session = session;
        Title = Tr.T("IMPORT.IMPORT");
        Width = WINDOW_WIDTH;
        Height = WINDOW_HEIGHT;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _folder.Text = session.Settings.SourceDbcFolder;
        _client.Text = session.Settings.ClientDataFolder;
        _worldDatabase.Text = session.Settings.WorldDatabase;
        _locale = new LocalePicker(session.Settings.Locale, session.Settings.AllLocales);
        _locale.Detect(session.Settings.ClientDataFolder);
        _client.TextChanged += (_, _) => _locale.Detect(_client.Text ?? string.Empty);
        Closing += (_, args) =>
        {
            if (_running == null)
                return;
            args.Cancel = true;
            _closeWhenStopped = true;
            _status.Text = Tr.T("IMPORT.STOPPING_TABLE_BEING_IMPORTED");
            _running.Cancel();
        };
        _fromFolder.IsChecked = true;
        _fromWorld.IsCheckedChanged += async (_, _) => await ListAsync();
        _fromFolder.IsCheckedChanged += (_, _) => ShowSource();
        _fromClient.IsCheckedChanged += (_, _) => ShowSource();

        Button list = Ui.AsyncButton(Tr.T("IMPORT.LIST_FILES"), ListAsync);
        Button spellSet = Ui.Button(Tr.T("IMPORT.SPELL_EDITOR_SET"), () => Tick(name => SpellSet.Contains(name,
                                                                         StringComparer.OrdinalIgnoreCase)));
        Button all = Ui.Button(Tr.T("IMPORT.ALL"), () => Tick(_ => true));
        Button none = Ui.Button(Tr.T("COMMON.NONE"), () => Tick(_ => false));
        ToolTip.SetTip(spellSet, Tr.T("IMPORT.SPELL_DBC_TABLES_FIELDS"));
        _filter.TextChanged += (_, _) =>
        {
            string text = _filter.Text ?? string.Empty;
            foreach (CheckBox box in _boxes)
                box.IsVisible = (box.Tag as string ?? string.Empty).Contains(text, StringComparison.OrdinalIgnoreCase);
        };

        _import = Ui.AsyncButton(Tr.T("IMPORT.IMPORT"), ImportAsync, accent: true);
        Button close = new Button { Content = Tr.T("COMMON.CLOSE"), IsCancel = true };
        close.Click += (_, _) => Close();

        _folderDetails.Children.Add(Ui.Row(Tr.T("IMPORT.FOLDER"),
                                           Ui.FolderPicker(this, _folder, Tr.T("IMPORT.FOLDER_OF_DBC_FILES"))));
        _folderDetails.Children.Add(Ui.Hint(Tr.T("IMPORT.FOLDER_DBC_FILES_WORLDSERVER")));
        _clientDetails.Children.Add(Ui.Row(Tr.T("IMPORT.WOW_CLIENT_FOLDER"),
                                           Ui.FolderPicker(this, _client, Tr.T("IMPORT.WOW_CLIENT_FOLDER"))));
        _clientDetails.Children.Add(Ui.Row(Tr.T("IMPORT.LOCALE"), _locale));
        _clientDetails.Children.Add(_locale.Note);
        _worldDetails.Children.Add(Ui.Row(Tr.T("IMPORT.WORLD_DATABASE"), _worldDatabase));
        _worldDetails.Children.Add(Ui.Hint(Tr.T("IMPORT.USES_WORLD_DATABASE_CONNECTION")));
        _worldDetails.Children.Add(_addNew);
        _fileDetails.Children.Add(_language);
        _fileDetails.Children.Add(_skipImported);
        _fileDetails.Children.Add(Ui.Hint(Tr.T("IMPORT.EACH_TABLE_SAVED_SOON")));
        _spellSet = spellSet;

        StackPanel top = new StackPanel { Margin = new Thickness(20, 16, 20, 0), Spacing = 4 };
        top.Children.Add(_fromFolder);
        top.Children.Add(_folderDetails);
        top.Children.Add(_fromClient);
        top.Children.Add(_clientDetails);
        top.Children.Add(_fromWorld);
        top.Children.Add(_worldDetails);
        top.Children.Add(_fileDetails);
        top.Children.Add(Ui.Horizontal(list, spellSet, all, none, _filter));
        ShowSource();

        StackPanel bottom = new StackPanel { Margin = new Thickness(20, 8, 20, 16), Spacing = 8 };
        bottom.Children.Add(_progress);
        bottom.Children.Add(new ScrollViewer { Content = _status, MaxHeight = STATUS_MAX_HEIGHT });
        bottom.Children.Add(_tableProgress);
        bottom.Children.Add(_tableStatus);
        StackPanel buttons = Ui.Horizontal(_import, close);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        bottom.Children.Add(buttons);

        DockPanel root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(new Border
        {
            Classes = { "group" },
            Margin = new Thickness(20, 8, 20, 0),
            Child = new ScrollViewer { Content = _files }
        });
        Content = root;
        Opened += async (_, _) => await ListAsync();
    }

    private void ShowSource()
    {
        bool world = _fromWorld.IsChecked == true;
        _folderDetails.IsVisible = _fromFolder.IsChecked == true;
        _clientDetails.IsVisible = _fromClient.IsChecked == true;
        _worldDetails.IsVisible = world;
        _fileDetails.IsVisible = !world;
        _spellSet.IsVisible = !world;
    }

    // True once anything was imported, so the window behind reloads
    public bool Imported { get; private set; }

    private void Tick(Func<string, bool> choose)
    {
        foreach (CheckBox box in _boxes.Where(box => box.IsVisible))
            box.IsChecked = choose(box.Tag as string ?? string.Empty);
    }

    private async Task ListAsync()
    {
        ShowSource();
        if (_fromWorld.IsChecked == true)
        {
            await ListWorldAsync();
            return;
        }

        List<string> names = new List<string>();
        try
        {
            if (_fromFolder.IsChecked == true)
            {
                string folder = ProjectSettings.ResolveServerDbc((_folder.Text ?? string.Empty).Trim());
                if (Directory.Exists(folder))
                    names = Directory.EnumerateFiles(folder, "*.dbc", Files.AnyCase).Select(Path.GetFileName)
                                     .OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList();
            }
            else
            {
                string data = ProjectSettings.ResolveClientData(_client.Text ?? string.Empty);
                string locale = _locale.Locale;
                if (Directory.Exists(data))
                    names = await Task.Run(() =>
                    {
                        using ClientArchives archives = ClientArchives.Open(data, locale);
                        return archives.ListDbcFiles().Select(Path.GetFileName).OfType<string>().ToList();
                    });
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or
                                              UnauthorizedAccessException)
        {
            _status.Text = Tr.T("IMPORT.FILES_COULDN_LISTED", ("exception", exception.Message));
        }

        // In AzerothCore's tables, only files AzerothCore has a table for can go in
        bool acTables = _session.Settings.Store == Anarres.Core.Settings.StoreKind.MySql &&
                        _session.Settings.MySqlNaming == TableNaming.AzerothCore;
        // Underscores are doubled so Achievement_Category isn't read as an access key
        _boxes = names.Select(name => new CheckBox
        {
            Content = name.Replace("_", "__"),
            Tag = name,
            IsChecked = SpellSet.Contains(name, StringComparer.OrdinalIgnoreCase),
            IsEnabled = !acTables || _session.Definitions.Find(name) is { Table.Length: > 0 }
        }).ToList();
        _files.Children.Clear();
        foreach (CheckBox box in _boxes)
            _files.Children.Add(box);
        await MarkImportedAsync();
        if (_status.Text is null or "" || names.Count > 0)
            _status.Text = names.Count == 0 ? Tr.T("IMPORT.NO_DBC_FILES_FOUND") : FoundText() + ".";
        if (names.Count > 0)
            await DetectLanguageAsync();
    }

    // "246 files found, 245 already in the project (99.6%)": how far along the project is
    private string FoundText()
    {
        int found = _boxes.Count;
        int imported = _boxes.Count(box => _inProject.Contains(box.Tag as string ?? string.Empty));
        if (imported == 0)
            return Tr.Count("IMPORT.FOUND_NONE_IN_PROJECT", found);
        double share = Math.Floor(imported * 1000.0 / found) / 10.0;
        return Tr.Count("IMPORT.FOUND_SOME_IN_PROJECT", found,
                        ("imported", imported.ToString("N0", CultureInfo.InvariantCulture)),
                        ("share", share.ToString("0.#", CultureInfo.InvariantCulture)));
    }

    // Files already in the project are marked, so a stopped import can carry on with the rest
    private async Task MarkImportedAsync()
    {
        try
        {
            IDbcStore store = await _session.StoreAsync(createDatabase: true);
            _inProject = new HashSet<string>((await store.ListTablesAsync()).Select(table => table.File),
                                             StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or
                                              System.Data.Common.DbException)
        {
            _inProject.Clear();
        }

        foreach (CheckBox box in _boxes)
        {
            string name = box.Tag as string ?? string.Empty;
            if (_inProject.Contains(name))
                box.Content = Tr.T("IMPORT.PROJECT", ("name", name.Replace("_", "__")));
        }
    }

    // Which of the 16 text columns is filled tells the files' language
    private async Task DetectLanguageAsync()
    {
        _language.Text = Tr.T("IMPORT.FINDING_FILES_LANGUAGE");
        bool fromFolder = _fromFolder.IsChecked == true;
        string folder = (_folder.Text ?? string.Empty).Trim();
        string data = ProjectSettings.ResolveClientData(_client.Text ?? string.Empty);
        string locale = _locale.Locale;
        string patch = _session.Settings.PatchPath();
        DbcDefinitions definitions = _session.Definitions;
        DetectedLocale? found = null;
        try
        {
            found = await Task.Run(() => fromFolder ? LocaleDetector.DetectFolder(folder, definitions)
                                                    : LocaleDetector.DetectClient(data, locale, patch, definitions));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or
                                              UnauthorizedAccessException)
        {
            _language.Text = string.Empty;
            return;
        }

        _language.Text = found == null
                             ? Tr.T("IMPORT.LANGUAGE_UNKNOWN")
                             : Tr.T("IMPORT.LANGUAGE_FOUND", ("locale", found.Locale), ("rows", found.Rows),
                                    ("total", found.Total), ("file", found.File));
    }

    private async Task ImportAsync()
    {
        if (_fromWorld.IsChecked == true)
        {
            await MergeWorldAsync();
            return;
        }

        List<string> chosen = _boxes.Where(box => box.IsChecked == true && box.IsEnabled)
                                    .Select(box => box.Tag as string ?? string.Empty).ToList();
        int already = 0;
        if (_skipImported.IsChecked == true)
        {
            already = chosen.Count(name => _inProject.Contains(name));
            chosen = chosen.Where(name => !_inProject.Contains(name)).ToList();
        }

        if (chosen.Count == 0)
        {
            _status.Text = already > 0 ? Tr.T("IMPORT.EVERY_TICKED_TABLE_ALREADY")
                                       : Tr.T("IMPORT.TICK_FILES_IMPORT_FIRST");
            return;
        }

        // AzerothCore's tables override the client's files row by row, so a whole file there overrides every row
        if (_session.Settings.Store == Anarres.Core.Settings.StoreKind.MySql &&
            _session.Settings.MySqlNaming == TableNaming.AzerothCore &&
            !await Dialogs.ConfirmAsync(this, Tr.T("IMPORT.INTO_AZEROTHCORE_TITLE"),
                                        Tr.T("IMPORT.INTO_AZEROTHCORE", ("tables", Listed(chosen)),
                                             ("database", _session.Settings.MySqlDatabase)),
                                        Tr.T("IMPORT.IMPORT_ANYWAY")))
            return;

        IDbcStore store = await _session.StoreAsync(createDatabase: true);
        Progress<(string File, double Done)> progress = Ui.Steps(Tr.T("IMPORT.IMPORTING"), chosen.Count, _status,
                                                                 _progress,
                                                                        _tableProgress, _tableStatus);

        using CancellationTokenSource stop = new CancellationTokenSource();
        _running = stop;
        try
        {
            List<ImportResult> results;
            if (_fromFolder.IsChecked == true)
            {
                string folder = ProjectSettings.ResolveServerDbc((_folder.Text ?? string.Empty).Trim());
                _session.Settings.SourceDbcFolder = folder;
                results = await Task.Run(() => Deployment.ImportFolderAsync(store, folder, _session.Definitions,
                                                                             chosen, progress, stop.Token));
            }
            else
            {
                string data = ProjectSettings.ResolveClientData(_client.Text ?? string.Empty);
                string locale = _locale.Locale;
                List<string> others = _locale.OtherLocales;
                _session.Settings.ClientDataFolder = (_client.Text ?? string.Empty).Trim();
                _session.Settings.Locale = locale;
                _session.Settings.AllLocales = _locale.All;
                results = await Task.Run(() => Deployment.ImportClientAsync(store, data, locale, _session.Definitions,
                                                                             chosen, progress, stop.Token,
                                                                             others));
            }

            Imported = true;
            List<string> unreadable = results.Where(result => result.Problem != null)
                                             .Select(result => result.File).ToList();
            results = results.Where(result => !result.Skipped).ToList();
            int guessed = results.Count(result => result.Inferred);
            _progress.Value = 1;
            _tableProgress.IsVisible = _tableStatus.IsVisible = false;
            _status.Text = Tr.Count("IMPORT.IMPORTED_TABLES", results.Count,
                                    ("rows", results.Sum(result => result.Rows).ToString("N0"))) +
                           (guessed > 0 ? "; " + Tr.Count("IMPORT.GUESSED_LAYOUT", guessed) : string.Empty) +
                           (unreadable.Count > 0
                                ? ". " + Tr.T("IMPORT.SKIPPED_UNREADABLE", ("files", string.Join(", ", unreadable)))
                                : ".") +
                           (already > 0 ? " " + Tr.Count("IMPORT.ALREADY_LEFT", already) : "");
            await MarkImportedAsync();
            _status.Text += " " + FoundText() + ".";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or
                                              InvalidOperationException or NotSupportedException or
                                              System.Data.Common.DbException)
        {
            Imported = true;
            _tableProgress.IsVisible = _tableStatus.IsVisible = false;
            _status.Text = Tr.T("IMPORT.IMPORT_STOPPED_TABLES_BEFORE", ("exception", exception.Message));
            await MarkImportedAsync();
        }
        catch (OperationCanceledException)
        {
            Imported = true;
            _tableProgress.IsVisible = _tableStatus.IsVisible = false;
            _status.Text = Tr.T("IMPORT.IMPORT_WAS_STOPPED_TABLES");
        }
        finally
        {
            _running = null;
        }

        if (_closeWhenStopped)
            Close();
    }

    private MySqlSettings WorldSource()
    {
        string database = (_worldDatabase.Text ?? string.Empty).Trim();
        return _session.Settings.World() with
        {
            Database = database.Length > 0 ? database : _session.Settings.WorldDatabase
        };
    }

    // A project kept in AzerothCore's own tables of that same database already is those rows
    private bool IsProjectItself(MySqlSettings source)
    {
        ProjectSettings settings = _session.Settings;
        return settings.Store == Anarres.Core.Settings.StoreKind.MySql &&
               settings.MySqlNaming == TableNaming.AzerothCore &&
               string.Equals(settings.MySqlHost, source.Host, StringComparison.OrdinalIgnoreCase) &&
               settings.MySqlPort == source.Port &&
               string.Equals(settings.MySqlDatabase, source.Database, StringComparison.OrdinalIgnoreCase);
    }

    // The world database's _dbc tables that hold rows; only files in the project can take them
    private async Task ListWorldAsync()
    {
        _language.Text = string.Empty;
        _files.Children.Clear();
        _boxes = new List<CheckBox>();
        MySqlSettings source = WorldSource();
        if (IsProjectItself(source))
        {
            _status.Text = Tr.T("IMPORT.PROJECT_KEPT_OWN_TABLES", ("source", source.Database));
            return;
        }

        _status.Text = Tr.T("IMPORT.READING", ("source", source.Database));
        List<StoredTable> tables;
        try
        {
            using MySqlDbcStore world = await MySqlDbcStore.OpenAsync(source, TableNaming.AzerothCore);
            tables = await RowMerge.ListAsync(world);
        }
        catch (Exception exception) when (exception is InvalidOperationException or
                                              System.Data.Common.DbException)
        {
            _status.Text = Tr.T("IMPORT.COULDN_READ_CHECK_WORLD", ("source", source.Database),
                                ("exception", exception.Message));
            return;
        }

        await MarkImportedAsync();
        _boxes = tables.Select(table =>
        {
            bool inProject = _inProject.Contains(table.File);
            bool keyed = _session.Definitions.Find(table.File) is { HasKey: true };
            string note = !keyed ? "; " + Tr.T("IMPORT.NO_ID_COLUMN")
                          : inProject ? string.Empty
                          : "; " + Tr.T("IMPORT.IMPORT_FILE_FIRST");
            string text = table.File + "   (" + table.TableName + ", " + Tr.Count("IMPORT.ROWS", table.Rows) +
                          note + ")";
            // Underscores are doubled so they aren't read as access keys
            return new CheckBox
            {
                Content = text.Replace("_", "__"),
                Tag = table.File,
                IsChecked = inProject && keyed,
                IsEnabled = inProject && keyed
            };
        }).ToList();
        foreach (CheckBox box in _boxes)
            _files.Children.Add(box);
        _status.Text = tables.Count == 0
                           ? Tr.T("IMPORT.NO_TABLE_HAS_ROWS", ("database", source.Database))
                           : Tr.Count("IMPORT.TABLES_HAVE_ROWS", tables.Count, ("database", source.Database));
    }

    private async Task MergeWorldAsync()
    {
        List<string> chosen = _boxes.Where(box => box.IsChecked == true && box.IsEnabled)
                                    .Select(box => box.Tag as string ?? string.Empty).ToList();
        if (chosen.Count == 0)
        {
            _status.Text = Tr.T("IMPORT.TICK_TABLES_BRING_FIRST");
            return;
        }

        MySqlSettings source = WorldSource();
        if (!await Dialogs.ConfirmAsync(this, Tr.T("IMPORT.BRING_IN_TITLE", ("database", source.Database)),
                                        Tr.T("IMPORT.BRING_IN", ("tables", Listed(chosen)),
                                             ("database", source.Database)),
                                        Tr.T("IMPORT.BRING_THEM")))
            return;

        IDbcStore store = await _session.StoreAsync(createDatabase: true);
        Progress<(string File, double Done)> progress = Ui.Steps(Tr.T("IMPORT.BRINGING"), chosen.Count, _status,
                                                                 _progress,
                                                                        _tableProgress, _tableStatus);
        bool addNew = _addNew.IsChecked == true;
        DbcDefinitions definitions = _session.Definitions;
        using CancellationTokenSource stop = new CancellationTokenSource();
        _running = stop;
        try
        {
            List<MergeResult> results = await Task.Run(async () =>
            {
                using MySqlDbcStore world = await MySqlDbcStore.OpenAsync(source, TableNaming.AzerothCore,
                                                                          cancellation: stop.Token);
                return await RowMerge.MergeAsync(store, world, definitions, chosen, addNew, progress, stop.Token);
            });
            Imported = true;
            _session.Settings.WorldDatabase = source.Database;
            _progress.Value = 1;
            _tableProgress.IsVisible = _tableStatus.IsVisible = false;
            _status.Text = MergeSummary(results);
        }
        catch (Exception exception) when (exception is InvalidOperationException or
                                              System.Data.Common.DbException)
        {
            Imported = true;
            _tableProgress.IsVisible = _tableStatus.IsVisible = false;
            _status.Text = Tr.T("IMPORT.BRINGING_ROWS_STOPPED_TABLES", ("exception", exception.Message));
        }
        catch (OperationCanceledException)
        {
            Imported = true;
            _tableProgress.IsVisible = _tableStatus.IsVisible = false;
            _status.Text = Tr.T("IMPORT.STOPPED_TABLES_BEFORE_SAVED");
        }
        finally
        {
            _running = null;
        }

        if (_closeWhenStopped)
            Close();
    }

    // A line per table that changed, one for those already matching, then what went wrong
    private static string MergeSummary(List<MergeResult> results)
    {
        List<MergeResult> worked = results.Where(result => result.Problem == null).ToList();
        List<string> lines = new List<string>();
        foreach (MergeResult result in worked.Where(result => result.Changed > 0 || result.Added > 0))
        {
            string line = result.File + ": " + Tr.Count("IMPORT.CHANGED", result.Changed);
            if (result.Added > 0)
                line += ", " + Tr.Count("IMPORT.ADDED", result.Added);
            if (result.LeftOut > 0)
                line += " (" + Tr.Count("IMPORT.LEFT_OUT", result.LeftOut) + ")";
            lines.Add(line);
        }

        if (lines.Count == 0)
            lines.Add(Tr.T("IMPORT.NOTHING_DIFFERED_PROJECT"));
        List<string> same = worked.Where(result => result.Changed == 0 && result.Added == 0)
                                  .Select(result => result.File).ToList();
        if (same.Count > 0)
            lines.Add(Tr.T("IMPORT.NOTHING_CHANGE", ("same", string.Join(", ", same))));
        int leftOut = worked.Where(result => result.Changed == 0 && result.Added == 0).Sum(result => result.LeftOut);
        if (leftOut > 0)
            lines.Add(Tr.Count("IMPORT.ROWS_WITH_NEW_IDS", leftOut));
        foreach (MergeResult result in results.Where(result => result.Problem != null))
            lines.Add(Tr.T("IMPORT.WASN_BROUGHT", ("file", result.File), ("problem", result.Problem)));
        return string.Join(Environment.NewLine, lines);
    }

    // The first few tables, and "and more" for the rest
    private static string Listed(List<string> chosen)
    {
        return string.Join(", ", chosen.Take(5)) + (chosen.Count > 5 ? " " + Tr.T("IMPORT.AND_MORE") : string.Empty);
    }
}
