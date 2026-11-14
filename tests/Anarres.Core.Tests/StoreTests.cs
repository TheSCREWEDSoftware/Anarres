using Anarres.Core.Dbc;
using Anarres.Core.Export;
using Anarres.Core.Settings;
using Anarres.Core.Storage;

namespace Anarres.Core.Tests;

public static class StoreTests
{
    private static DbcDefinitions Definitions()
    {
        DbcDefinitions definitions = new DbcDefinitions();
        definitions.Add(DbcTests.SampleDefinition());
        return definitions;
    }

    public static async Task ImportsLoadsAndSaves()
    {
        using TempFolder temp = new TempFolder();
        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("project.anarres"));
        await store.ImportAsync(DbcTests.SampleTable());

        List<StoredTable> tables = await store.ListTablesAsync();
        Assert.Equal(1, tables.Count, "one table");
        Assert.Equal(3L, tables[0].Rows, "rows");

        DbcTable table = await store.LoadAsync("Sample.dbc", Definitions());
        Assert.Equal(-5, table.GetInt(0, 1), "negative int");
        Assert.Equal(1.5f, table.GetFloat(0, 2), "float");
        Assert.Equal("Fireball", table.GetString(1, 3), "string");
        Assert.Equal(-1, table.GetInt(0, 7), "signed byte");

        table.SetString(2, 3, "Ice Lance");
        table.RemoveRow(0);
        table.CopyRow(0, 99);
        await store.SaveChangesAsync(table);
        Assert.True(!table.IsModified, "saved");

        DbcTable again = await store.LoadAsync("Sample", Definitions());
        Assert.Equal(3, again.Rows.Count, "one removed, one added");
        Assert.Equal(-1, again.FindRow(10), "removed row is gone");
        Assert.Equal("Ice Lance", again.GetString(again.FindRow(12), 3), "changed string");
        Assert.Equal("Fireball", again.GetString(again.FindRow(99), 3), "copied row");
    }

    public static async Task KeepsInferredDefinitions()
    {
        using TempFolder temp = new TempFolder();
        DbcDefinition definition = DbcTests.SampleDefinition();
        definition.File = "Custom.dbc";
        definition.IsInferred = true;
        DbcTable table = new DbcTable(definition);
        table.AddRow(1);
        using (SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres")))
            await store.ImportAsync(table);

        using SqliteDbcStore reopened = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        DbcTable loaded = await reopened.LoadAsync("Custom.dbc", new DbcDefinitions());
        Assert.True(loaded.Definition.IsInferred, "the layout comes back from the project file");
        Assert.Equal(8, loaded.Definition.Columns.Count, "columns");
    }

    public static async Task HandlesRepeatedKeys()
    {
        using TempFolder temp = new TempFolder();
        // Rows with the same ID come only from files; editing can't make them
        DbcTable table = new DbcTable(DbcTests.SampleDefinition());
        table.Load(new uint[8] { 5, 0, 0, 0, 0, 0, 0, 0 });
        table.Load(new uint[8] { 5, 0, 0, table.Intern("second"), 0, 0, 0, 0 });
        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(table);
        DbcTable loaded = await store.LoadAsync("Sample.dbc", Definitions());
        Assert.Equal(2, loaded.Rows.Count, "both rows kept");
        Assert.Equal("second", loaded.GetString(1, 3), "order kept");
    }

    public static async Task ImportsRowNumberTablesWithAnIdColumn()
    {
        using TempFolder temp = new TempFolder();
        // Like Cfg_Configs.dbc: the row number is the key and the layout also has a column called ID
        DbcDefinition definition = DbcTests.SampleDefinition();
        definition.IndexIsRowNumber = true;
        DbcTable table = new DbcTable(definition);
        table.Load(new uint[8] { 7, 1, 0, 0, 0, 0, 0, 0 });
        table.Load(new uint[8] { 3, 2, 0, 0, 0, 0, 0, 0 });
        DbcDefinitions definitions = new DbcDefinitions();
        definitions.Add(definition);
        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(table);
        DbcTable loaded = await store.LoadAsync("Sample.dbc", definitions);
        Assert.Equal(2, loaded.Rows.Count, "both rows kept");
        Assert.Equal(3, loaded.GetInt(1, 0), "the layout's own ID column");
        Assert.Equal(2, loaded.GetInt(1, 1), "values");
    }

    public static async Task PrefixesTableNames()
    {
        using TempFolder temp = new TempFolder();
        DbcTable table = DbcTests.SampleTable();
        DbcDefinitions definitions = new DbcDefinitions();
        definitions.Add(table.Definition);
        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        store.TablePrefix = "dbc_extracted_anarres_";
        await store.ImportAsync(table);
        List<StoredTable> tables = await store.ListTablesAsync();
        Assert.Equal("dbc_extracted_anarres_Sample", tables.Single().TableName, "the prefixed table");
        Assert.Equal(table.Rows.Count, (await store.LoadAsync("Sample.dbc", definitions)).Rows.Count, "rows back");
    }

    // Only the .sql file: no database is reached, and the file makes, clears and fills the prefixed table
    public static async Task ExportsTablesAsSql()
    {
        using TempFolder temp = new TempFolder();
        DbcTable table = DbcTests.SampleTable();
        DbcDefinitions definitions = new DbcDefinitions();
        definitions.Add(table.Definition);
        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(table);
        string path = temp.File("acore_world.sql");
        DatabaseExport target = new DatabaseExport(new MySqlSettings("localhost", 3306, "acore", "", "acore_world"),
                                                   TableNaming.DbcName, ChangedOnly: false, EmptyFirst: true,
                                                   "dbc_extracted_anarres_", path, SqlOnly: true);
        ApplyResult result = await Deployment.ExportToDatabaseAsync(store, new ProjectSettings(),
                                                                    new[] { "Sample.dbc" }, definitions, target);
        string sql = await File.ReadAllTextAsync(path);
        Assert.Equal(0, result.Problems.Count, "no problems: " + string.Join(" ", result.Problems));
        Assert.True(sql.Contains("USE `acore_world`;"), "for the chosen database");
        Assert.True(sql.Contains("CREATE TABLE IF NOT EXISTS `dbc_extracted_anarres_Sample`"), "made when missing");
        Assert.True(sql.Contains("DELETE FROM `dbc_extracted_anarres_Sample`;"), "emptied first");
        Assert.True(sql.Contains("INSERT INTO `dbc_extracted_anarres_Sample`"), "rows put in");
    }

    public static async Task ExportsAndBuildsPatch()
    {
        using TempFolder temp = new TempFolder();
        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(DbcTests.SampleTable());
        ProjectSettings settings = new ProjectSettings
        {
            ExportFolder = temp.File("Export"),
            ServerDbcFolder = temp.File("server-dbc"),
            ClientDataFolder = temp.File("Data"),
            PatchName = "patch-A.MPQ"
        };

        ExportResult result = await Deployment.ExportAsync(store, settings, new[] { "Sample.dbc" }, Definitions(),
                                                           copyToServer: true, buildPatch: true);
        Assert.True(File.Exists(Path.Combine(settings.ServerDbcFolder, "Sample.dbc")), "copied to the server");
        Assert.True(result.PatchPath != null && File.Exists(result.PatchPath), "patch written");
        using Anarres.Core.Mpq.MpqArchive patch = Anarres.Core.Mpq.MpqArchive.Open(result.PatchPath!);
        DbcTable fromPatch = DbcFile.Read(patch.Read("DBFilesClient\\Sample.dbc"), "Sample.dbc", Definitions());
        Assert.Equal("Frost Nova", fromPatch.GetString(2, 3), "the patch has the data");
    }

    public static async Task ExportsToANewFolderEachTime()
    {
        using TempFolder temp = new TempFolder();
        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(DbcTests.SampleTable());
        ProjectSettings settings = new ProjectSettings { ExportFolder = temp.File("Export") };

        ExportResult same = await Deployment.ExportAsync(store, settings, new[] { "Sample.dbc" }, Definitions(),
                                                         copyToServer: false, buildPatch: false);
        Assert.Equal(Path.Combine(settings.ExportFolder, "DBFilesClient"), same.DbcFolder, "the usual folder");

        settings.ExportNewFolder = true;
        ExportResult first = await Deployment.ExportAsync(store, settings, new[] { "Sample.dbc" }, Definitions(),
                                                          copyToServer: false, buildPatch: false);
        ExportResult second = await Deployment.ExportAsync(store, settings, new[] { "Sample.dbc" }, Definitions(),
                                                           copyToServer: false, buildPatch: false);
        Assert.True(first.DbcFolder != second.DbcFolder, "each export gets its own folder");
        Assert.True(File.Exists(Path.Combine(first.DbcFolder, "Sample.dbc")) &&
                    File.Exists(Path.Combine(second.DbcFolder, "Sample.dbc")), "both kept");
        Assert.Equal("DBFilesClient", Path.GetFileName(first.DbcFolder), "files still under DBFilesClient");
        Assert.Equal(settings.ExportFolder, Path.GetDirectoryName(Path.GetDirectoryName(first.DbcFolder)),
                     "inside the export folder");
    }

    public static void WritesSqlForAzerothCore()
    {
        DbcTable table = DbcTests.SampleTable();
        table.SetString(0, 3, "It's \\ new");
        string sql = SqlExport.Build(table, new[] { 0 }, "sample_dbc");
        Assert.True(sql.Contains("DELETE FROM `sample_dbc` WHERE `ID` IN (10);"), "delete first");
        Assert.True(sql.Contains("(10, -5, 1.5, 'It\\'s \\\\ new', 255, 0, 0, -1);"), "row values: " + sql);
    }

    public static void WritesEmptyNumbersAsNull()
    {
        DbcTable table = DbcTests.SampleTable();
        string plain = SqlExport.Build(table, new[] { 0 }, "spell_dbc");
        Assert.True(plain.Contains("(10, -5, 1.5, 'Fireball', 255, 0, 0, -1);"), "off by default: " + plain);

        string nulls = SqlExport.Build(table, new[] { 0 }, "spell_dbc", new SqlNulls(null));
        Assert.True(nulls.Contains("(10, -5, 1.5, 'Fireball', 255, NULL, NULL, -1);"), "empty numbers: " + nulls);
        Assert.True(nulls.Contains("WHERE `ID` IN (10);"), "the key keeps its value");

        DbcTable clean = DbcTests.SampleTable();
        clean.SetRaw(0, 5, 7);
        string cleared = SqlExport.Build(table, new[] { 0 }, "spell_dbc", new SqlNulls(clean));
        Assert.True(cleared.Contains("(10, -5, 1.5, 'Fireball', 255, 0, NULL, -1);"), "a 0 set on purpose: " + cleared);

        string other = SqlExport.Build(table, new[] { 0 }, "sample_dbc", new SqlNulls(null));
        Assert.True(!other.Contains("NULL"), "tables that refuse NULL get their values");
    }

    public static async Task KeepsFileOrder()
    {
        using TempFolder temp = new TempFolder();
        DbcTable table = new DbcTable(DbcTests.SampleDefinition());
        foreach (uint id in new uint[] { 30, 10, 20 })
            table.AddRow(id);
        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(table);
        DbcTable loaded = await store.LoadAsync("Sample.dbc", Definitions());
        Assert.Equal("30,10,20", string.Join(",", loaded.Rows.Select(row => row[0])), "rows in the file's order");
        Assert.True(DbcFile.Write(table).AsSpan().SequenceEqual(DbcFile.Write(loaded)), "same bytes");

        loaded.SetString(1, 3, "changed");
        await store.SaveChangesAsync(loaded);
        DbcTable again = await store.LoadAsync("Sample.dbc", Definitions());
        Assert.Equal("changed", again.GetString(1, 3), "saved in an unsorted table");
    }

    public static async Task ImportReplacesWholeTable()
    {
        using TempFolder temp = new TempFolder();
        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(DbcTests.SampleTable());
        DbcTable smaller = new DbcTable(DbcTests.SampleDefinition());
        smaller.AddRow(1);
        await store.ImportAsync(smaller);
        Assert.Equal(1, (await store.LoadAsync("Sample.dbc", Definitions())).Rows.Count, "old rows gone");
        Assert.Equal(1, (await store.ListTablesAsync()).Count, "no staging table left behind");
    }

    public static void OverlaysAndFindsChanges()
    {
        DbcTable clean = DbcTests.SampleTable();
        DbcTable overrides = new DbcTable(DbcTests.SampleDefinition());
        int changed = overrides.AddRow(11);
        overrides.SetString(changed, 3, "Override");
        overrides.AddRow(5);

        DbcTable merged = DbcMerge.Overlay(clean, overrides);
        Assert.Equal(4, merged.Rows.Count, "three clean rows and one new");
        Assert.Equal("Override", merged.GetString(merged.FindRow(11), 3), "override wins");
        Assert.Equal("Frost Nova", merged.GetString(merged.FindRow(12), 3), "clean row kept");

        List<int> rows = DbcMerge.Changed(clean, merged);
        Assert.Equal("11,5", string.Join(",", rows.Select(row => merged.Key(row))), "changed and new rows");
    }

    public static void FindsServerAndClientFolders()
    {
        using TempFolder temp = new TempFolder();
        string data = Directory.CreateDirectory(temp.File("server-data")).FullName;
        Directory.CreateDirectory(Path.Combine(data, "dbc"));
        Directory.CreateDirectory(Path.Combine(data, "maps"));
        Assert.Equal(Path.Combine(data, "dbc"), ProjectSettings.ResolveServerDbc(data), "DataDir to its dbc folder");
        Assert.Equal(Path.Combine(data, "dbc"), ProjectSettings.ResolveServerDbc(Path.Combine(data, "dbc")),
                     "the dbc folder itself");

        string wow = Directory.CreateDirectory(temp.File("WoW")).FullName;
        Directory.CreateDirectory(Path.Combine(wow, "Data"));
        File.WriteAllBytes(Path.Combine(wow, "Data", "common.MPQ"), Array.Empty<byte>());
        Assert.Equal(Path.Combine(wow, "Data"), ProjectSettings.ResolveClientData(wow), "WoW folder to Data");
        Assert.Equal(Path.Combine(wow, "Data"), ProjectSettings.ResolveClientData(Path.Combine(wow, "Data")),
                     "Data itself");
        ProjectSettings settings = new ProjectSettings { ClientDataFolder = wow };
        Assert.Equal(Path.Combine(wow, "Cache"), settings.ClientCache(), "Cache beside Data");
        Assert.Equal(string.Empty, ProjectSettings.ResolveServerDbc(" "), "unset");
    }

    public static async Task AppliesToServerAndClient()
    {
        using TempFolder temp = new TempFolder();
        string wow = Directory.CreateDirectory(temp.File("WoW")).FullName;
        Directory.CreateDirectory(Path.Combine(wow, "Data"));
        Directory.CreateDirectory(Path.Combine(wow, "Cache", "WDB"));
        string dbc = Directory.CreateDirectory(Path.Combine(temp.File("server"), "dbc")).FullName;
        File.WriteAllText(Path.Combine(dbc, "Sample.dbc"), "the server's own file");

        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(DbcTests.SampleTable());
        ProjectSettings settings = new ProjectSettings
        {
            ExportFolder = temp.File("Export"),
            ServerDbcFolder = temp.File("server"),
            ClientDataFolder = wow,
            ApplyClearClientCache = true,
            // No world database in this test; the MySQL path is covered by CacheTests when a server is there
            ApplyWorldDatabase = false
        };

        ApplyResult result = await Deployment.ApplyAsync(store, settings, new[] { "Sample.dbc" }, Definitions());
        Assert.Equal(0, result.Problems.Count, "no problems: " + string.Join(" ", result.Problems));
        Assert.Equal("the server's own file",
                     File.ReadAllText(Path.Combine(settings.ExportFolder, Deployment.BACKUP_FOLDER, "Sample.dbc")),
                     "the server's copy kept");
        Assert.Equal(3, DbcFile.Read(Path.Combine(dbc, "Sample.dbc"), Definitions()).Rows.Count, "server replaced");
        Assert.True(File.Exists(Path.Combine(wow, "Data", "patch-A.MPQ")), "patch in the client's Data");
        Assert.True(!Directory.Exists(Path.Combine(wow, "Cache")), "cache emptied");

        await Deployment.ApplyAsync(store, settings, new[] { "Sample.dbc" }, Definitions());
        Assert.Equal("the server's own file",
                     File.ReadAllText(Path.Combine(settings.ExportFolder, Deployment.BACKUP_FOLDER, "Sample.dbc")),
                     "the first copy stays the backup");
    }

    // Export copies to the server too, so it keeps the server's own file first, and leaves no half-written files
    public static async Task ExportKeepsTheServersFilesFirst()
    {
        using TempFolder temp = new TempFolder();
        string dbc = Directory.CreateDirectory(Path.Combine(temp.File("server"), "dbc")).FullName;
        File.WriteAllText(Path.Combine(dbc, "Sample.dbc"), "the server's own file");

        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(DbcTests.SampleTable());
        ProjectSettings settings = new ProjectSettings
        {
            ExportFolder = temp.File("Export"),
            ServerDbcFolder = temp.File("server")
        };

        ExportResult result = await Deployment.ExportAsync(store, settings, new[] { "Sample.dbc" }, Definitions(),
                                                           copyToServer: true, buildPatch: false);
        Assert.Equal(1, result.BackedUp, "one file kept");
        Assert.Equal("the server's own file",
                     File.ReadAllText(Path.Combine(settings.ExportFolder, Deployment.BACKUP_FOLDER, "Sample.dbc")),
                     "the server's copy kept");
        Assert.Equal(3, DbcFile.Read(Path.Combine(dbc, "Sample.dbc"), Definitions()).Rows.Count, "server replaced");
        Assert.Equal(0, Directory.GetFiles(temp.Path, "*.anarres-new", SearchOption.AllDirectories).Length,
                     "no temporary files left");
    }

    // Without a Clean DBC folder the server's files are clean, even after Apply; Anarres's own patch never is
    public static async Task FindsCleanFilesWithoutACleanFolder()
    {
        using TempFolder temp = new TempFolder();
        string wow = Directory.CreateDirectory(temp.File("WoW")).FullName;
        Directory.CreateDirectory(Path.Combine(wow, "Data"));
        string dbc = Directory.CreateDirectory(Path.Combine(temp.File("server"), "dbc")).FullName;
        DbcFile.Write(DbcTests.SampleTable(), Path.Combine(dbc, "Sample.dbc"));

        using SqliteDbcStore store = await SqliteDbcStore.OpenAsync(temp.File("p.anarres"));
        await store.ImportAsync(DbcTests.SampleTable());
        ProjectSettings settings = new ProjectSettings
        {
            ExportFolder = temp.File("Export"),
            ServerDbcFolder = temp.File("server"),
            ClientDataFolder = wow,
            ApplyWorldDatabase = false
        };
        Assert.Equal("Fireball", DbcMerge.LoadSource(settings, "Sample", Definitions())!.GetString(1, 3),
                     "the server's file");

        DbcTable edited = await store.LoadAsync("Sample.dbc", Definitions());
        edited.SetString(1, 3, "Edited Fireball");
        await store.SaveChangesAsync(edited);
        await Deployment.ApplyAsync(store, settings, new[] { "Sample.dbc" }, Definitions());
        Assert.Equal("Edited Fireball", DbcFile.Read(Path.Combine(dbc, "Sample.dbc"), Definitions()).GetString(1, 3),
                     "the server has the edit");
        Assert.Equal("Fireball", DbcMerge.LoadSource(settings, "Sample", Definitions())!.GetString(1, 3),
                     "the copy kept before Apply replaced it");

        ProjectSettings clientOnly = new ProjectSettings { ClientDataFolder = wow };
        Assert.True(File.Exists(clientOnly.PatchPath()), "the patch was built");
        Assert.True(DbcMerge.LoadSource(clientOnly, "Sample", Definitions()) == null, "the patch isn't clean");

        Directory.CreateDirectory(Path.Combine(wow, "Data", "enGB"));
        File.WriteAllBytes(Path.Combine(wow, "Data", "enGB", "locale-enGB.MPQ"), new byte[] { 0 });
        Directory.CreateDirectory(Path.Combine(wow, "Data", "Interface"));
        Assert.Equal("enGB", string.Join(",", Anarres.Core.Mpq.ClientArchives.FindLocales(Path.Combine(wow, "Data"))),
                     "locale folders found");
        Assert.Equal(dbc, ProjectSettings.ResolveServerDbc(temp.File("server")), "a Data folder gives its dbc");
    }
}
