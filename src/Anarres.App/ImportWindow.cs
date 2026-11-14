using System.Globalization;
using Anarres.Core;
using Anarres.Core.Dbc;
using Anarres.Core.Export;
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
        Content = "A folder of .dbc files",
        GroupName = "from"
    };
    private readonly RadioButton _fromClient = new RadioButton { Content = "The client's MPQs (WoW folder)",
                                                                 GroupName = "from" };
    private readonly RadioButton _fromWorld = new RadioButton
    {
        // Underscores are doubled so they aren't read as access keys
        Content = "Changed rows from the world database (spell__dbc and the other __dbc tables)",
        GroupName = "from"
    };
    private readonly TextBox _folder = new TextBox();
    private readonly TextBox _worldDatabase = new TextBox();
    private readonly CheckBox _addNew = new CheckBox
    {
        Content = "Also add rows with IDs the project doesn't have, such as server-side spells"
    };
    private readonly TextBox _client = new TextBox();
    private readonly LocalePicker _locale;
    private readonly TextBox _filter = Ui.Clearable(new TextBox { Watermark = "Filter", Width = 220 });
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
        Content = "Skip tables already in the project (to carry on after an import that stopped)",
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
        Title = "Import";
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
            _status.Text = "Stopping; the table being imported is left as it was...";
            _running.Cancel();
        };
        _fromFolder.IsChecked = true;
        _fromWorld.IsCheckedChanged += async (_, _) => await ListAsync();
        _fromFolder.IsCheckedChanged += (_, _) => ShowSource();
        _fromClient.IsCheckedChanged += (_, _) => ShowSource();

        Button list = Ui.AsyncButton("List files", ListAsync);
        Button spellSet = Ui.Button("Spell editor set", () => Tick(name => SpellSet.Contains(name,
                                                                         StringComparer.OrdinalIgnoreCase)));
        Button all = Ui.Button("All", () => Tick(_ => true));
        Button none = Ui.Button("None", () => Tick(_ => false));
        ToolTip.SetTip(spellSet, "Spell.dbc and the tables its fields refer to: cast times, durations, ranges...");
        _filter.TextChanged += (_, _) =>
        {
            string text = _filter.Text ?? string.Empty;
            foreach (CheckBox box in _boxes)
                box.IsVisible = (box.Tag as string ?? string.Empty).Contains(text, StringComparison.OrdinalIgnoreCase);
        };

        _import = Ui.AsyncButton("Import", ImportAsync, accent: true);
        Button close = new Button { Content = "Close", IsCancel = true };
        close.Click += (_, _) => Close();

        _folderDetails.Children.Add(Ui.Row("Folder", Ui.FolderPicker(this, _folder, "Folder of .dbc files")));
        _folderDetails.Children.Add(Ui.Hint("A folder of .dbc files, or the worldserver's Data folder (its dbc " +
                                            "folder is used)."));
        _clientDetails.Children.Add(Ui.Row("WoW client folder", Ui.FolderPicker(this, _client, "WoW client folder")));
        _clientDetails.Children.Add(Ui.Row("Locale", _locale));
        _clientDetails.Children.Add(_locale.Note);
        _worldDetails.Children.Add(Ui.Row("World database", _worldDatabase));
        _worldDetails.Children.Add(Ui.Hint("Uses the world database connection from Settings. Each row replaces the " +
                                           "project's row with the same ID; nothing is removed, and the changes " +
                                           "count as edits."));
        _worldDetails.Children.Add(_addNew);
        _fileDetails.Children.Add(_language);
        _fileDetails.Children.Add(_skipImported);
        _fileDetails.Children.Add(Ui.Hint("Each table is saved as soon as it's imported, replacing the project's " +
                                          "copy. Files without a known layout get one guessed from their data; " +
                                          "rename its columns later in the DBC editor."));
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
            _status.Text = "The files couldn't be listed: " + exception.Message;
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
            _status.Text = names.Count == 0 ? "No .dbc files found there." : FoundText() + ".";
        if (names.Count > 0)
            await DetectLanguageAsync();
    }

    // "246 files found, 245 already in the project (99.6%)": how far along the project is
    private string FoundText()
    {
        int found = _boxes.Count;
        int imported = _boxes.Count(box => _inProject.Contains(box.Tag as string ?? string.Empty));
        string text = found.ToString("N0", CultureInfo.InvariantCulture) + (found == 1 ? " file" : " files") +
                      " found";
        if (imported == 0)
            return text + ", none in the project yet";
        double share = Math.Floor(imported * 1000.0 / found) / 10.0;
        return text + ", " + imported.ToString("N0", CultureInfo.InvariantCulture) +
               " already in the project (" + share.ToString("0.#", CultureInfo.InvariantCulture) + "%)";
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
                box.Content = name.Replace("_", "__") + "   (in the project)";
        }
    }

    // Which of the 16 text columns is filled tells the files' language
    private async Task DetectLanguageAsync()
    {
        _language.Text = "Finding the files' language...";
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
                             ? "The files' language couldn't be told (no ChrRaces, ChrClasses or Spell .dbc)."
                             : "Text in these files is " + found.Locale + " (" + found.Rows + " of " + found.Total +
                               " rows of " + found.File + " have it).";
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
            _status.Text = already > 0 ? "Every ticked table is already in the project; untick \"Skip tables " +
                                         "already in the project\" to import them again."
                                       : "Tick the files to import first.";
            return;
        }

        // AzerothCore's tables override the client's files row by row, so a whole file there overrides every row
        if (_session.Settings.Store == Anarres.Core.Settings.StoreKind.MySql &&
            _session.Settings.MySqlNaming == TableNaming.AzerothCore &&
            !await Dialogs.ConfirmAsync(this, "Import into AzerothCore's tables",
                                        "This replaces the rows of " + string.Join(", ", chosen.Take(5)) +
                                        (chosen.Count > 5 ? " and more" : string.Empty) + " in " +
                                        _session.Settings.MySqlDatabase + " with every row of the files. The " +
                                        "worldserver then loads all of them over its .dbc files, including " +
                                        "AzerothCore's own fixes in those tables. Usually only changed rows " +
                                        "belong there; use DBC names for a full working copy.", "Import anyway"))
            return;

        IDbcStore store = await _session.StoreAsync(createDatabase: true);
        Progress<(string File, double Done)> progress = Ui.Steps("Importing", chosen.Count, _status, _progress,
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
            _status.Text = "Imported " + results.Count + (results.Count == 1 ? " table" : " tables") + " (" +
                           results.Sum(result => result.Rows).ToString("N0") + " rows)" +
                           (guessed > 0 ? "; " + guessed + " with a guessed layout" : string.Empty) +
                           (unreadable.Count > 0
                                ? ". Skipped " + string.Join(", ", unreadable) + ": empty or unreadable, as a few " +
                                  "of the client's own files are."
                                : ".") +
                           (already > 0 ? " " + already + " already in the project were left as they were." : "");
            await MarkImportedAsync();
            _status.Text += " " + FoundText() + ".";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or
                                              InvalidOperationException or NotSupportedException or
                                              System.Data.Common.DbException)
        {
            Imported = true;
            _tableProgress.IsVisible = _tableStatus.IsVisible = false;
            _status.Text = "The import stopped: " + exception.Message + " The tables before it are saved; Import " +
                           "again carries on with the rest.";
            await MarkImportedAsync();
        }
        catch (OperationCanceledException)
        {
            Imported = true;
            _tableProgress.IsVisible = _tableStatus.IsVisible = false;
            _status.Text = "The import was stopped. The tables before it are saved; tick \"Skip tables already in " +
                           "the project\" and Import again to carry on.";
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
            _status.Text = "The project is kept in " + source.Database + "'s own tables, so its rows are already " +
                           "there.";
            return;
        }

        _status.Text = "Reading " + source.Database + "...";
        List<StoredTable> tables;
        try
        {
            using MySqlDbcStore world = await MySqlDbcStore.OpenAsync(source, TableNaming.AzerothCore);
            tables = await RowMerge.ListAsync(world);
        }
        catch (Exception exception) when (exception is InvalidOperationException or
                                              System.Data.Common.DbException)
        {
            _status.Text = source.Database + " couldn't be read: " + exception.Message + " Check the world database " +
                           "in Settings.";
            return;
        }

        await MarkImportedAsync();
        _boxes = tables.Select(table =>
        {
            bool inProject = _inProject.Contains(table.File);
            bool keyed = _session.Definitions.Find(table.File) is { HasKey: true };
            string note = !keyed ? "; no ID column, so its rows can't be matched"
                          : inProject ? string.Empty
                          : "; import the file first";
            string text = table.File + "   (" + table.TableName + ", " +
                          table.Rows.ToString("N0", CultureInfo.InvariantCulture) +
                          (table.Rows == 1 ? " row" : " rows") + note + ")";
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
                           ? "No _dbc table in " + source.Database + " has rows."
                           : tables.Count + (tables.Count == 1 ? " table" : " tables") + " in " + source.Database +
                             (tables.Count == 1 ? " has rows." : " have rows.");
    }

    private async Task MergeWorldAsync()
    {
        List<string> chosen = _boxes.Where(box => box.IsChecked == true && box.IsEnabled)
                                    .Select(box => box.Tag as string ?? string.Empty).ToList();
        if (chosen.Count == 0)
        {
            _status.Text = "Tick the tables to bring in first.";
            return;
        }

        MySqlSettings source = WorldSource();
        if (!await Dialogs.ConfirmAsync(this, "Bring in rows from " + source.Database,
                                        "The rows of " + string.Join(", ", chosen.Take(5)) +
                                        (chosen.Count > 5 ? " and more" : string.Empty) + " in " + source.Database +
                                        " replace the project's rows with the same IDs. The project's other rows " +
                                        "stay as they are.", "Bring them in"))
            return;

        IDbcStore store = await _session.StoreAsync(createDatabase: true);
        Progress<(string File, double Done)> progress = Ui.Steps("Bringing in", chosen.Count, _status, _progress,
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
            _status.Text = "Bringing in the rows stopped: " + exception.Message + " Tables before it are saved.";
        }
        catch (OperationCanceledException)
        {
            Imported = true;
            _tableProgress.IsVisible = _tableStatus.IsVisible = false;
            _status.Text = "Stopped. Tables before it are saved.";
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
            string line = result.File + ": " + Count(result.Changed, "changed");
            if (result.Added > 0)
                line += ", " + Count(result.Added, "added");
            if (result.LeftOut > 0)
                line += " (" + Count(result.LeftOut, "new IDs left out") + ")";
            lines.Add(line);
        }

        if (lines.Count == 0)
            lines.Add("Nothing differed from the project.");
        List<string> same = worked.Where(result => result.Changed == 0 && result.Added == 0)
                                  .Select(result => result.File).ToList();
        if (same.Count > 0)
            lines.Add("Nothing to change in " + string.Join(", ", same) + ".");
        int leftOut = worked.Where(result => result.Changed == 0 && result.Added == 0).Sum(result => result.LeftOut);
        if (leftOut > 0)
            lines.Add(Count(leftOut, "rows") + " in those have IDs the project doesn't have; tick \"Also add " +
                      "rows\" to bring them in.");
        foreach (MergeResult result in results.Where(result => result.Problem != null))
            lines.Add(result.File + " wasn't brought in: " + result.Problem + ".");
        return string.Join(Environment.NewLine, lines);
    }

    private static string Count(int value, string what)
    {
        return value.ToString("N0", CultureInfo.InvariantCulture) + " " + what;
    }
}
