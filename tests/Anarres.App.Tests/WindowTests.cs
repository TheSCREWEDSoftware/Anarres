using Anarres.Core.Dbc;
using Anarres.Core.Settings;
using Anarres.Core.Spells;
using Anarres.Core.Storage;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace Anarres.App.Tests;

public static class WindowTests
{
    public static async Task MainWindowLoadsSpells()
    {
        using TestProject project = await TestProject.CreateAsync();
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        Assert.Equal(3, window.SpellEditor.Spells!.Rows.Count, "spells");
        window.Session.Close();
        window.Close();
    }

    public static async Task SpellEditsUndoAndSave()
    {
        using TestProject project = await TestProject.CreateAsync();
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        DbcTable spells = window.SpellEditor.Spells!;
        int name = spells.Definition.IndexOf("Name_Lang_enUS");
        int row = spells.FindRow(133);
        spells.SetString(row, name, "Pyroblast");
        window.SpellEditor.Undo(redo: false);
        Assert.Equal("Fireball", spells.GetString(row, name), "undone");
        window.SpellEditor.Undo(redo: true);
        await window.SpellEditor.SaveAsync();
        Assert.True(!spells.IsModified, "saved");

        window.Session.Forget(SpellRecord.FILE);
        DbcTable reloaded = await window.Session.LoadAsync(SpellRecord.FILE);
        Assert.Equal("Pyroblast", reloaded.GetString(reloaded.FindRow(133), name), "saved name");
        window.Session.Close();
        window.Close();
    }

    // Revert and imports load the spells again; the rebuilt tabs reuse the previews without an error
    public static async Task SpellEditorReloads()
    {
        using TestProject project = await TestProject.CreateAsync();
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        for (int reload = 0; reload < 2; ++reload)
        {
            window.Session.Forget(SpellRecord.FILE);
            await window.SpellEditor.LoadAsync();
            Assert.True(window.SpellEditor.ShowsTabs, "the editor came back after reload " + (reload + 1));
        }

        window.Session.Close();
        window.Close();
    }

    // Moving quickly through spells with the 3D tab open loads its list once, without errors
    public static async Task ModelTabFollowsQuickChanges()
    {
        using TestProject project = await TestProject.CreateAsync();
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        TabControl tabs = window.GetLogicalDescendants().OfType<TabControl>().First(tab => tab.ItemCount > 5);
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().First(tab => tab.Header as string == "3D");
        List<Exception> errors = new List<Exception>();
        Avalonia.Threading.DispatcherUnhandledExceptionEventHandler catcher = (_, e) =>
        {
            errors.Add(e.Exception);
            e.Handled = true;
        };
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += catcher;
        DbcTable spells = window.SpellEditor.Spells!;
        for (int i = 0; i < Math.Min(20, spells.Rows.Count); ++i)
            window.SpellEditor.Select(spells.Key(i));
        await Task.Delay(300);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException -= catcher;
        Assert.Equal(string.Empty, string.Join(" | ", errors.Select(error => error.Message)), "no errors");
        window.Session.Close();
        window.Close();
    }

    // Fields carry a "?" badge explaining the column, as Keira3 does
    public static async Task FieldsExplainColumns()
    {
        using TestProject project = await TestProject.CreateAsync();
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        List<string> tips = window.SpellEditor.GetLogicalDescendants().OfType<Border>()
                                  .Where(border => border.Classes.Contains("info"))
                                  .Select(border => ToolTip.GetTip(border) as string ?? string.Empty).ToList();
        Assert.True(tips.Count > 50, "badges on the fields (" + tips.Count + ")");
        Assert.True(tips.Any(tip => tip.Contains("global cooldown") && tip.Contains("StartRecoveryCategory")),
                    "the global cooldown field is explained");
        window.Session.Close();
        window.Close();
    }

    // Ctrl+F finds fields and flag bits by label, column, notes or AzerothCore name; toggles change the bits
    public static async Task FindsFieldsAndTogglesFlags()
    {
        using TestProject project = await TestProject.CreateAsync();
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        FieldFinder finder = window.SpellEditor.Finder;
        List<FoundField> gcd = finder.Find("global cooldown");
        Assert.True(gcd.Any(field => field.Words.Contains("StartRecoveryCategory")),
                    "a field by its label: " + string.Join(" | ", gcd.Take(5).Select(field => field.Label)));
        Assert.True(finder.Find("school").Count > 0, "school");
        Assert.True(finder.Find("range").Count > 0, "range");
        FoundField passive = finder.Find("SPELL_ATTR0_PASSIVE").First();
        Assert.Equal("Passive spell", passive.Label, "a flag by its AzerothCore name");
        Assert.True(passive.Where.StartsWith("Attributes"), "found on the Attributes tab: " + passive.Where);

        DbcTable spells = window.SpellEditor.Spells!;
        int column = spells.Definition.IndexOf("Attributes");
        int row = spells.FindRow(window.SpellEditor.CurrentSpellId!.Value);
        uint before = spells.GetRaw(row, column);
        ToggleSwitch toggle = passive.Target.GetLogicalDescendants().OfType<ToggleSwitch>().First();
        toggle.IsChecked = toggle.IsChecked != true;
        Assert.Equal(before ^ 0x40u, spells.GetRaw(row, column), "bit 6 flipped");
        window.Session.Close();
        window.Close();
    }

    public static async Task GridSortsAndHides()
    {
        using TestProject project = await TestProject.CreateAsync();
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await window.ShowTablesForTestAsync();
        await window.TableEditor.OpenForTestAsync(SpellRecord.FILE);
        DbcGrid grid = window.TableEditor.Grid;
        Assert.Equal(3, grid.ShownRows.Count, "rows shown");

        grid.SortBy(0, descending: false);
        DbcTable table = grid.Table!;
        Assert.Equal("10,116,133", string.Join(",", grid.ShownRows.Select(row => table.Key(row))), "sorted by ID");
        grid.SortBy(0, descending: true);
        Assert.Equal("133,116,10", string.Join(",", grid.ShownRows.Select(row => table.Key(row))), "descending");

        grid.HideEmptyColumns();
        Assert.True(grid.ShownColumns.Count < table.ColumnCount, "empty columns hidden");
        grid.ShowAllColumns();
        Assert.Equal(table.ColumnCount, grid.ShownColumns.Count, "all columns back");
        window.Session.Close();
        window.Close();
    }

    // Every dialog builds and opens without an error
    public static async Task DialogsOpen()
    {
        using TestProject project = await TestProject.CreateAsync();
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        DbcDefinition spell = DbcDefinitions.Default.Find(SpellRecord.FILE)!;
        DbcTable spells = window.SpellEditor.Spells!;
        int row = Math.Max(0, spells.FindRow(133));
        List<Window> dialogs = new List<Window>
        {
            new SettingsWindow(project.Settings),
            new ImportWindow(window.Session),
            new ExportWindow(window.Session),
            new ColumnsWindow(spell, project.Settings.DefinitionsFolder),
            new WorldDatabaseWindow(project.Settings, "Spell 133 (Fireball)"),
            new SetupWindow(project.Settings, showAgain: true),
            new FlagsDialog("Attributes", SpellEnums.Get("Attributes"), 0x10000),
            new OptionsWindow(new AppOptions(), OptionsWindow.GENERAL),
            new ThemeEditorWindow(Theme.BuiltIn(ThemeBase.Light), new ThemeStore(project.Folder)),
            new CompareWindow(spells, spells, row, window.Session.Loaded),
            new TemplateWindow(),
            new FindReplaceWindow(spells, "school:fire"),
            new UsedByWindow(133, "Fireball", SpellReferences.Find(spells, row)),
            new DiffWindow("old.dbc", spells, "new.dbc", spells),
            new PatchesWindow(project.Settings),
            new ModelWindow(window.Session),
            new TableLinksWindow(window, window.Session.Definitions)
        };
        foreach (Window dialog in dialogs)
        {
            dialog.Show(window);
            await Task.Delay(50);
            dialog.Close();
        }

        window.Session.Close();
        window.Close();
    }

    public static async Task OptionsApply()
    {
        using TestProject project = await TestProject.CreateAsync();
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        AppOptions options = new AppOptions
        {
            Look = ThemeLook.Light,
            Colours = ThemePresets.PARCHMENT,
            GridFontSize = 16,
            FlagsInHex = false
        };
        App.UseOptions(options);
        window.SpellEditor.UseOptions(options);
        window.TableEditor.UseOptions(options);
        Assert.Equal(ThemePresets.PARCHMENT, ThemeBrushes.Current.Name, "theme in use");
        Assert.Equal(16.0, window.TableEditor.Grid.CellFontSize, "grid text size");
        App.UseOptions(new AppOptions());
        window.Session.Close();
        window.Close();
    }

    // Runs against a real server when ANARRES_TEST_MYSQL is host:port/database (user and password acore)
    public static async Task ImportListsWorldRows()
    {
        string? target = Environment.GetEnvironmentVariable("ANARRES_TEST_MYSQL");
        if (string.IsNullOrEmpty(target))
            return;
        string[] parts = target.Split('/', 2);
        string[] host = parts[0].Split(':');
        using TestProject project = await TestProject.CreateAsync();
        project.Settings.WorldHost = host[0];
        project.Settings.WorldPort = host.Length > 1 ? int.Parse(host[1]) : MySqlSettings.DEFAULT_PORT;
        project.Settings.WorldUser = "acore";
        project.Settings.WorldPassword = "acore";
        project.Settings.WorldDatabase = parts[1] + "_world";
        DbcTable rows = new DbcTable(DbcDefinitions.Default.Find(SpellRecord.FILE)!);
        rows.AddRow(133);
        using (MySqlDbcStore world = await MySqlDbcStore.OpenAsync(project.Settings.World(), TableNaming.AzerothCore,
                                                                   createDatabase: true))
            await world.ImportAsync(rows);

        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        ImportWindow import = new ImportWindow(window.Session);
        import.Show(window);
        RadioButton fromWorld = import.GetLogicalDescendants().OfType<RadioButton>()
                                      .First(radio => (radio.Content as string ?? string.Empty).StartsWith("Changed"));
        fromWorld.IsChecked = true;
        await Pump.WaitForAsync(() => import.GetLogicalDescendants().OfType<CheckBox>()
                                            .Any(box => box.Tag as string == SpellRecord.FILE && box.IsEnabled &&
                                                        box.IsChecked == true),
                                "spell_dbc to be listed and ticked");
        import.Close();
        window.Session.Close();
        window.Close();
    }

    public static async Task ExportWarnsAboutThePatch()
    {
        using TestProject project = await TestProject.CreateAsync();
        string data = Path.Combine(project.Folder, "Data");
        Directory.CreateDirectory(Path.Combine(data, "enUS"));
        Anarres.Core.Mpq.MpqWriter.Write(Path.Combine(data, "patch-Z.MPQ"), new List<(string, byte[])>
        {
            ("DBFilesClient\\Spell.dbc", new byte[] { 1 })
        });
        project.Settings.ClientDataFolder = data;
        project.Settings.Locale = "enUS";
        project.Settings.PatchName = "patch-A.MPQ";
        project.Settings.ExportEditedOnly = false;
        project.Settings.ExportTables = new List<string> { SpellRecord.FILE };
        MainWindow window = new MainWindow(project.Settings) { IsTest = true };
        window.Show();
        await Pump.WaitForAsync(() => window.SpellEditor.Spells != null, "the spells to load");
        ExportWindow export = new ExportWindow(window.Session);
        export.Show(window);
        TextBox name = export.GetLogicalDescendants().OfType<TextBox>().First(box => box.Text == "patch-A.MPQ");
        TextBlock? note = null;
        await Pump.WaitForAsync(() =>
        {
            note = export.GetLogicalDescendants().OfType<TextBlock>()
                         .FirstOrDefault(block => block.IsVisible &&
                                                  (block.Text ?? string.Empty).Contains("Hidden: patch-Z.MPQ " +
                                                                                        "loads after it"));
            return note != null;
        }, "the warning that patch-Z hides Spell.dbc");
        name.Text = "patch-custom.MPQ";
        await Pump.WaitForAsync(() => (note!.Text ?? string.Empty).Contains("never loads"),
                                "the warning about the name");
        Button use = export.GetLogicalDescendants().OfType<Button>()
                           .First(button => (button.Content as string ?? string.Empty).StartsWith("Use "));
        await Pump.WaitForAsync(() => use.IsVisible &&
                                      (string)use.Content! == "Use patch-enUS-Z.MPQ in the enUS folder",
                                "the suggested name");
        use.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Pump.WaitForAsync(() => !note!.IsVisible, "no warning once the suggestion is taken");
        Assert.Equal("patch-enUS-Z.MPQ", name.Text, "the suggested name is used");
        export.Close();
        window.Session.Close();
        window.Close();
    }
}
