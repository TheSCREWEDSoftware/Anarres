using Anarres.Core.Export;
using Anarres.Core.Localization;
using Anarres.Core.Mpq;
using Anarres.Core.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Anarres.App;

// Writes tables out of the project as .dbc files, copies them to the server and packs the client patch MPQ
public sealed class ExportWindow : Window
{
    private const double WINDOW_WIDTH = 720;
    private const double WINDOW_HEIGHT = 640;

    private readonly Session _session;
    private readonly StackPanel _tables = new StackPanel();
    private readonly CheckBox _server = new CheckBox();
    private readonly CheckBox _patch = new CheckBox();
    private readonly TextBox _patchName = new TextBox { Width = 200 };
    private readonly CheckBox _patchInLocale = new CheckBox();
    // Takes the suggested name when the chosen one is hidden or taken
    private readonly Button _useSuggested = new Button { IsVisible = false };
    private (string Name, bool InLocaleFolder)? _suggested;
    // Why the client wouldn't load the patch, or wouldn't see some of its files
    private readonly TextBlock _patchNote = new TextBlock
    {
        Classes = { "hint" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsVisible = false
    };
    private CancellationTokenSource? _patchCheck;
    // A pause after typing before the client's archives are opened to check the name
    private const int PATCH_CHECK_DELAY_MS = 400;
    // Files named in a warning before the rest are counted
    private const int MAX_LISTED = 4;
    // The folder the last export in this window went to, opened by "Open export folder"
    private string? _lastFolder;
    private readonly CheckBox _editedOnly = new CheckBox
    {
        Content = Tr.T("EXPORT.ONLY_TABLES_EDITED_SINCE")
    };
    // Straight into a database too, such as acore_world's spell_dbc
    private readonly CheckBox _toDatabase = new CheckBox { Content = Tr.T("EXPORT.ALSO_WRITE_TICKED_TABLES") };
    private readonly TextBox _database = new TextBox { Width = 200 };
    private readonly ComboBox _naming = new ComboBox
    {
        ItemsSource = new[] { Tr.T("EXPORT.AZEROTHCORE_SPELL_DBC"), Tr.T("EXPORT.NAMED_AFTER_FILES_SPELL") }
    };
    private readonly ComboBox _rows = new ComboBox
    {
        ItemsSource = new[] { Tr.T("EXPORT.ONLY_ROWS_CHANGED_CLEAN"), Tr.T("EXPORT.EVERY_ROW") }
    };
    private readonly TextBox _prefix = new TextBox { Width = 240 };
    private readonly CheckBox _emptyFirst = new CheckBox
    {
        Content = Tr.T("EXPORT.EMPTY_THOSE_TABLES_FIRST")
    };
    private readonly CheckBox _sqlFile = new CheckBox
    {
        Content = Tr.T("EXPORT.SAVE_DELETES_INSERTS_SQL")
    };
    private readonly CheckBox _sqlOnly = new CheckBox
    {
        Content = Tr.T("EXPORT.ONLY_SQL_FILE_LEAVE")
    };
    private readonly ProgressBar _progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6 };
    private readonly TextBlock _status = new TextBlock { Classes = { "hint" } };
    private List<CheckBox> _boxes = new List<CheckBox>();
    private HashSet<string> _edited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public ExportWindow(Session session)
    {
        _session = session;
        Title = Tr.T("EXPORT.EXPORT_DEPLOY");
        Width = WINDOW_WIDTH;
        Height = WINDOW_HEIGHT;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        string serverFolder = session.Settings.ServerDbc();
        string dataFolder = session.Settings.ClientData();
        _server.Content = serverFolder.Length > 0 ? Tr.T("EXPORT.COPY_SERVER", ("serverFolder", serverFolder))
                                                  : Tr.T("EXPORT.COPY_SERVER_SET_DBC");
        _server.IsEnabled = serverFolder.Length > 0;
        _server.IsChecked = serverFolder.Length > 0;
        _patch.Content = Tr.T("EXPORT.BUILD_CLIENT_PATCH_SET");
        _patchName.Text = session.Settings.PatchName;
        _patchName.IsEnabled = dataFolder.Length > 0;
        _patchInLocale.Content = Tr.T("EXPORT.FOLDER", ("locale", session.Settings.Locale));
        _patchInLocale.IsChecked = session.Settings.PatchInLocaleFolder;
        _patchInLocale.IsEnabled = dataFolder.Length > 0;
        _patchInLocale.IsCheckedChanged += (_, _) =>
        {
            ShowPatchFolder();
            CheckPatchSoon();
        };
        _useSuggested.Click += (_, _) =>
        {
            if (_suggested is not { } suggested)
                return;
            _patchInLocale.IsChecked = suggested.InLocaleFolder;
            _patchName.Text = suggested.Name;
        };
        ShowPatchFolder();
        _patchName.TextChanged += (_, _) => CheckPatchSoon();
        _patch.IsCheckedChanged += (_, _) => CheckPatchSoon();
        _patch.IsEnabled = dataFolder.Length > 0;
        _patch.IsChecked = dataFolder.Length > 0;

        Button all = Ui.Button(Tr.T("EXPORT.ALL"), () => _boxes.ForEach(box => box.IsChecked = true));
        Button none = Ui.Button(Tr.T("COMMON.NONE"), () => _boxes.ForEach(box => box.IsChecked = false));
        Button check = Ui.AsyncButton(Tr.T("EXPORT.CHECK_AGAINST_CLEAN_FILES"), CheckAsync);
        ToolTip.SetTip(check, Tr.T("EXPORT.COMPARE_EVERY_TABLE_CLEAN"));
        _editedOnly.IsChecked = session.Settings.ExportEditedOnly;
        _editedOnly.IsCheckedChanged += (_, _) => ShowEdited();
        Button export = Ui.AsyncButton(Tr.T("EXPORT.EXPORT"), ExportAsync, accent: true);
        Button open = Ui.Button(Tr.T("EXPORT.OPEN_EXPORT_FOLDER"), () => SystemShell.Open(OpenFolder()));
        Button close = new Button { Content = Tr.T("COMMON.CLOSE"), IsCancel = true };
        close.Click += (_, _) => Close();

        StackPanel top = new StackPanel { Margin = new Thickness(20, 16, 20, 0), Spacing = 6 };
        string target = session.Settings.ExportNewFolder
                            ? Tr.T("EXPORT.NEW_FOLDER_IN", ("folder", session.Settings.ExportFolder))
                            : Path.Combine(session.Settings.ExportFolder, ClientArchives.DBC_FOLDER);
        top.Children.Add(Ui.Hint(Tr.T("EXPORT.TICKED_TABLES_WRITTEN", ("target", target))));
        if (session.Settings.Store == Anarres.Core.Settings.StoreKind.MySql &&
            session.Settings.MySqlNaming == TableNaming.AzerothCore)
            top.Children.Add(Ui.Hint(Tr.T("EXPORT.AZEROTHCORE_TABLES_HOLD_ONLY")));
        top.Children.Add(_server);
        top.Children.Add(_patch);
        top.Children.Add(Ui.Row(Tr.T("EXPORT.PATCH_NAME"), _patchName, _patchInLocale));
        top.Children.Add(_patchNote);
        top.Children.Add(_useSuggested);
        top.Children.Add(_editedOnly);
        top.Children.Add(DatabaseOptions(session.Settings));
        top.Children.Add(Ui.Horizontal(all, none, check));

        StackPanel bottom = new StackPanel { Margin = new Thickness(20, 8, 20, 16), Spacing = 8 };
        bottom.Children.Add(_progress);
        bottom.Children.Add(_status);
        StackPanel buttons = Ui.Horizontal(open, export, close);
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
            Child = new ScrollViewer { Content = _tables }
        });
        Content = root;
        Opened += async (_, _) => await ListAsync();
    }

    private Control DatabaseOptions(Anarres.Core.Settings.ProjectSettings settings)
    {
        _toDatabase.IsChecked = settings.ExportToDatabase;
        _database.Text = settings.ExportDatabase;
        _naming.SelectedIndex = settings.ExportDatabaseNaming == TableNaming.AzerothCore ? 0 : 1;
        _rows.SelectedIndex = settings.ExportDatabaseChangedOnly ? 0 : 1;
        _emptyFirst.IsChecked = settings.ExportDatabaseEmptyFirst;
        _prefix.Text = settings.ExportDatabasePrefix;
        _sqlFile.IsChecked = settings.ExportDatabaseSqlFile;
        _sqlOnly.IsChecked = settings.ExportDatabaseSqlOnly;
        TextBlock sqlPath = Ui.Hint(string.Empty);
        void ShowSqlPath()
        {
            string database = (_database.Text ?? string.Empty).Trim();
            sqlPath.Text = Tr.T("EXPORT.SQL_SAVED_AS", ("path", Path.Combine(settings.ExportFolder, database + ".sql")),
                                ("database", database));
            sqlPath.IsVisible = _sqlFile.IsChecked == true;
            _sqlOnly.IsVisible = _sqlFile.IsChecked == true;
        }

        _database.TextChanged += (_, _) => ShowSqlPath();
        _sqlFile.IsCheckedChanged += (_, _) => ShowSqlPath();
        ShowSqlPath();
        ToolTip.SetTip(_prefix, Tr.T("EXPORT.PUT_BEFORE_EACH_TABLE"));

        StackPanel details = new StackPanel { Spacing = 6, Margin = new Thickness(28, 0, 0, 0) };
        details.Children.Add(Ui.Row(Tr.T("EXPORT.DATABASE"), _database));
        details.Children.Add(Ui.Row(Tr.T("EXPORT.TABLES"), _naming));
        Control prefixRow = Ui.Row(Tr.T("EXPORT.TABLE_PREFIX"), _prefix);
        prefixRow.IsVisible = _naming.SelectedIndex == 1;
        _naming.SelectionChanged += (_, _) => prefixRow.IsVisible = _naming.SelectedIndex == 1;
        details.Children.Add(prefixRow);
        details.Children.Add(Ui.Row(Tr.T("EXPORT.ROWS"), _rows));
        details.Children.Add(_emptyFirst);
        details.Children.Add(_sqlFile);
        _sqlOnly.Margin = new Thickness(28, 0, 0, 0);
        sqlPath.Margin = new Thickness(28, 0, 0, 0);
        details.Children.Add(_sqlOnly);
        details.Children.Add(sqlPath);
        details.Children.Add(Ui.Hint(Tr.T("EXPORT.WORLD_DATABASE_SERVER_PROJECT", ("settings", settings.WorldUser))));
        details.IsVisible = _toDatabase.IsChecked == true;
        _toDatabase.IsCheckedChanged += (_, _) => details.IsVisible = _toDatabase.IsChecked == true;

        StackPanel panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(_toDatabase);
        panel.Children.Add(details);
        return panel;
    }

    private void SaveDatabaseOptions(Anarres.Core.Settings.ProjectSettings settings)
    {
        settings.ExportToDatabase = _toDatabase.IsChecked == true;
        string name = (_database.Text ?? string.Empty).Trim();
        settings.ExportDatabase = name.Length > 0 ? name : Anarres.Core.Settings.ProjectSettings.DEFAULT_WORLD_DATABASE;
        settings.ExportDatabaseNaming = _naming.SelectedIndex == 1 ? TableNaming.DbcName : TableNaming.AzerothCore;
        settings.ExportDatabaseChangedOnly = _rows.SelectedIndex != 1;
        settings.ExportDatabaseEmptyFirst = _emptyFirst.IsChecked == true;
        settings.ExportDatabaseSqlFile = _sqlFile.IsChecked == true;
        settings.ExportDatabaseSqlOnly = settings.ExportDatabaseSqlFile && _sqlOnly.IsChecked == true;
        settings.ExportDatabasePrefix = (_prefix.Text ?? string.Empty).Trim();
    }

    private async Task ListAsync()
    {
        IDbcStore store = await _session.StoreAsync();
        List<StoredTable> tables = await store.ListTablesAsync();
        HashSet<string> previous = new HashSet<string>(_session.Settings.ExportTables,
                                                       StringComparer.OrdinalIgnoreCase);
        _boxes = tables.Select(table => new CheckBox
        {
            Content = table.File.Replace("_", "__"),
            Tag = table.File,
            IsChecked = previous.Contains(table.File)
        }).ToList();
        foreach (CheckBox box in _boxes)
            box.IsCheckedChanged += (_, _) => CheckPatchSoon();
        _tables.Children.Clear();
        foreach (CheckBox box in _boxes)
            _tables.Children.Add(box);
        _status.Text = tables.Count == 0 ? Tr.T("EXPORT.PROJECT_HAS_NO_TABLES")
                                         : Tr.Count("EXPORT.TABLES_IN_PROJECT", tables.Count);
        if (tables.Count > 0)
            await FindEditedAsync(check: false);
    }

    // Marks the edited tables; older projects have their tables compared with the clean files once
    private async Task FindEditedAsync(bool check)
    {
        IDbcStore store = await _session.StoreAsync();
        Progress<(string File, double Done)> progress = Progress(Tr.T("EXPORT.COMPARING"), _boxes.Count);
        try
        {
            List<string> unsaved = _session.ModifiedTables.Select(table => table.Definition.File).ToList();
            List<string> edited = check
                                      ? await Task.Run(() => Deployment.CheckEditedAsync(
                                                           store, _session.Settings,
                                                           _boxes.Select(box => box.Tag as string ?? string.Empty)
                                                                 .ToList(), _session.Definitions, progress))
                                      : await Task.Run(() => Deployment.EditedFilesAsync(
                                                           store, _session.Settings, _session.Definitions, unsaved,
                                                           progress));
            _edited = new HashSet<string>(edited.Concat(unsaved), StringComparer.OrdinalIgnoreCase);
            _status.Text = Tr.Count("EXPORT.TABLES_EDITED", _edited.Count);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or
                                              InvalidOperationException or System.Data.Common.DbException)
        {
            _status.Text = Tr.T("EXPORT.COULDN_TELL_WHICH_TABLES", ("exception", exception.Message));
        }

        _progress.Value = 0;
        ShowEdited();
    }

    private Task CheckAsync()
    {
        return FindEditedAsync(check: true);
    }

    private void ShowEdited()
    {
        bool editedOnly = _editedOnly.IsChecked == true;
        foreach (CheckBox box in _boxes)
        {
            string file = box.Tag as string ?? string.Empty;
            bool edited = _edited.Contains(file);
            box.Content = file.Replace("_", "__") + (edited ? "   (" + Tr.T("EXPORT.EDITED") + ")" : string.Empty);
            box.IsEnabled = !editedOnly;
            if (editedOnly)
                box.IsChecked = edited;
        }
    }

    private Progress<(string File, double Done)> Progress(string verb, int total)
    {
        return Ui.Steps(verb, total, _status, _progress);
    }

    private async Task ExportAsync()
    {
        List<string> files = _boxes.Where(box => box.IsChecked == true)
                                   .Select(box => box.Tag as string ?? string.Empty).ToList();
        if (files.Count == 0)
        {
            _status.Text = _editedOnly.IsChecked == true ? Tr.T("EXPORT.NO_TABLE_HAS_BEEN")
                                                         : Tr.T("EXPORT.TICK_TABLES_EXPORT_FIRST");
            return;
        }

        bool buildPatch = _patch.IsChecked == true;
        if (buildPatch && !await ConfirmPatchAsync(files))
            return;

        _session.Settings.ExportEditedOnly = _editedOnly.IsChecked == true;
        SaveDatabaseOptions(_session.Settings);
        if (!_session.Settings.ExportEditedOnly)
            _session.Settings.ExportTables = files;
        IDbcStore store = await _session.StoreAsync();
        Progress<(string File, double Done)> progress = Progress(Tr.T("EXPORT.WRITING"), files.Count);
        bool server = _server.IsChecked == true;
        bool patch = buildPatch;
        try
        {
            ExportResult result = await Task.Run(() => Deployment.ExportAsync(store, _session.Settings, files,
                                                                               _session.Definitions, server, patch,
                                                                               progress));
            List<string> done = new List<string>
            {
                Tr.Count("EXPORT.WROTE_DBC_FILES", result.DbcFiles.Count, ("folder", result.DbcFolder))
            };
            _lastFolder = result.DbcFolder;
            if (result.BackedUp > 0)
                done.Add(Tr.Count("EXPORT.KEPT_SERVER_COPY", result.BackedUp, ("folder", Deployment.BACKUP_FOLDER)));
            if (result.ServerFolder != null)
                done.Add(Tr.T("EXPORT.COPIED_THEM_SERVER_RESTART"));
            if (result.PatchPath != null)
                done.Add(Tr.T("EXPORT.BUILT_RESTART_CLIENT", ("result", Path.GetFileName(result.PatchPath))));
            if (_session.Settings.ExportToDatabase)
            {
                Anarres.Core.Settings.ProjectSettings settings = _session.Settings;
                DatabaseExport target = new DatabaseExport(settings.ExportTarget(), settings.ExportDatabaseNaming,
                                                           settings.ExportDatabaseChangedOnly,
                                                           settings.ExportDatabaseEmptyFirst,
                                                           settings.ExportDatabasePrefix,
                                                           settings.ExportDatabaseSqlFile ? settings.ExportSqlPath()
                                                                                          : null,
                                                           settings.ExportDatabaseSqlOnly);
                // acore can't make a new database on its own; an admin account can, and give it to acore
                if (!target.SqlOnly &&
                    !await DatabaseRights.EnsureAsync(this, target.Target, target.Naming, text => _status.Text = text))
                {
                    done.Add(Tr.T("EXPORT.WASN_WRITTEN_MAY_NOT", ("database", target.Target.Database),
                                  ("user", settings.WorldUser)));
                    _status.Text = string.Join(" ", done);
                    return;
                }

                // Made here, on the interface's thread, so its updates come back to it
                string writingTo = Tr.T("EXPORT.WRITING_TO", ("target", target.Target.Database));
                Progress<(string File, double Done)> writing = Progress(writingTo, files.Count);
                ApplyResult written = await Task.Run(() => Deployment.ExportToDatabaseAsync(
                                                         store, settings, files, _session.Definitions, target,
                                                         writing));
                done.AddRange(written.Done);
                done.AddRange(written.Problems);
                if (written.Done.Count == 0 && written.Problems.Count == 0)
                    done.Add(Tr.T("EXPORT.NOTHING_TICKED_TABLES_DIFFERS", ("target", target.Target.Database)));
            }

            _status.Text = string.Join(" ", done);
            _progress.Value = 1;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              InvalidOperationException or System.Data.Common.DbException)
        {
            _status.Text = Tr.T("EXPORT.EXPORT_STOPPED", ("exception", exception.Message));
        }
    }

    // The last export's folder, or the plain one; with a new folder each time, the folder holding them all
    private string OpenFolder()
    {
        Anarres.Core.Settings.ProjectSettings settings = _session.Settings;
        if (_lastFolder != null)
            return _lastFolder;
        return settings.ExportNewFolder ? settings.ExportFolder
                                        : Path.Combine(settings.ExportFolder, ClientArchives.DBC_FOLDER);
    }

    private string PatchFolder()
    {
        Anarres.Core.Settings.ProjectSettings settings = _session.Settings;
        return _patchInLocale.IsChecked == true ? Path.Combine(settings.ClientData(), settings.Locale)
                                                : settings.ClientData();
    }

    private void ShowPatchFolder()
    {
        if (_session.Settings.ClientData().Length > 0)
            _patch.Content = Tr.T("EXPORT.BUILD_CLIENT_PATCH", ("patchFolder", PatchFolder()));
    }

    private string PatchName()
    {
        return (_patchName.Text ?? string.Empty).Trim();
    }

    private List<string> TickedFiles()
    {
        return _boxes.Where(box => box.IsChecked == true).Select(box => box.Tag as string ?? string.Empty).ToList();
    }

    // Checks the name and the client's later patches shortly after the last change, not on every key
    private async void CheckPatchSoon()
    {
        _patchCheck?.Cancel();
        CancellationTokenSource check = new CancellationTokenSource();
        _patchCheck = check;
        try
        {
            await Task.Delay(PATCH_CHECK_DELAY_MS, check.Token);
            (List<string> notes, (string Name, bool InLocaleFolder)? suggested) = await PatchNotesAsync(TickedFiles());
            if (check.IsCancellationRequested)
                return;
            _patchNote.Text = string.Join(Environment.NewLine, notes);
            _patchNote.IsVisible = notes.Count > 0;
            _patchNote.Foreground = notes.Count > 0 ? ThemeBrushes.Warning : null;
            _suggested = suggested;
            _useSuggested.IsVisible = suggested != null;
            if (suggested is { } use)
                _useSuggested.Content = use.InLocaleFolder
                                            ? Tr.T("EXPORT.USE_IN_LOCALE", ("name", use.Name),
                                                   ("locale", _session.Settings.Locale))
                                            : Tr.T("EXPORT.USE", ("name", use.Name));
        }
        catch (OperationCanceledException)
        {
            // A newer change started its own check
        }
    }

    // A short line per problem, and a name that has none when the chosen one is hidden or taken
    private async Task<(List<string> Notes, (string Name, bool InLocaleFolder)? Suggested)> PatchNotesAsync(
        List<string> files)
    {
        List<string> notes = new List<string>();
        Anarres.Core.Settings.ProjectSettings settings = _session.Settings;
        if (_patch.IsChecked != true || settings.ClientData().Length == 0)
            return (notes, null);
        string name = PatchName();
        bool inLocale = _patchInLocale.IsChecked == true;
        string data = settings.ClientData();
        string locale = settings.Locale;
        string? problem = PatchCheck.NameProblem(name, locale, inLocale);
        string path = Path.Combine(PatchFolder(), name);
        try
        {
            return await Task.Run(() =>
            {
                if (problem != null)
                    notes.Add(problem);
                else
                {
                    List<LaterCopy> later = PatchCheck.LaterCopies(data, locale, path, files);
                    if (later.Count > 0)
                    {
                        List<string> hidden = later.SelectMany(copy => copy.Files)
                                                   .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        string patches = Listed(later.Select(copy => Path.GetFileName(copy.Archive)).ToList());
                        notes.Add(Tr.Count("EXPORT.HIDDEN_BY_LATER", later.Count, ("patches", patches),
                                           ("files", Listed(hidden))));
                    }

                    List<string> lost = PatchCheck.LostFiles(path, files);
                    if (lost.Count > 0)
                        notes.Add(Tr.Count("EXPORT.NAME_TAKEN", lost.Count, ("name", name)));
                }

                (string, bool)? suggested = notes.Count > 0 ? PatchCheck.SuggestName(data, locale, files) : null;
                return (notes, suggested);
            });
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or
                                              UnauthorizedAccessException)
        {
            notes.Add(Tr.T("EXPORT.CLIENT_PATCHES_COULDN_READ", ("exception", exception.Message)));
            return (notes, null);
        }
    }

    private static string Listed(List<string> names)
    {
        return string.Join(", ", names.Take(MAX_LISTED)) +
               (names.Count > MAX_LISTED ? " " + Tr.Count("EXPORT.AND_MORE", names.Count - MAX_LISTED) : string.Empty);
    }

    // A bad name stops the export; hidden or lost files ask first. The chosen name is kept for next time.
    private async Task<bool> ConfirmPatchAsync(List<string> files)
    {
        Anarres.Core.Settings.ProjectSettings settings = _session.Settings;
        string name = PatchName();
        bool inLocale = _patchInLocale.IsChecked == true;
        string? problem = PatchCheck.NameProblem(name, settings.Locale, inLocale);
        if (problem != null)
        {
            _status.Text = problem;
            return false;
        }

        (List<string> notes, _) = await PatchNotesAsync(files);
        if (notes.Count > 0 &&
            !await Dialogs.ConfirmAsync(this, Tr.T("EXPORT.CLIENT_PATCH"),
                                        Tr.T("EXPORT.BUILD_ANYWAY", ("notes", string.Join("\n\n", notes))),
                                        Tr.T("EXPORT.BUILD_ANYWAY_BUTTON")))
            return false;
        settings.PatchName = name;
        settings.PatchInLocaleFolder = inLocale;
        return true;
    }
}
