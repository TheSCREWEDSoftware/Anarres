using Anarres.Core.Dbc;
using Anarres.Core.Export;
using Anarres.Core.Storage;

namespace Anarres.Core.Tests;

public static class MergeTests
{
    private static DbcDefinitions Definitions()
    {
        DbcDefinitions definitions = new DbcDefinitions();
        definitions.Add(DbcTests.SampleDefinition());
        return definitions;
    }

    // Rows as a server's spell_dbc would hold them: one changed, one as it was, one the project doesn't have
    private static DbcTable ServerRows(DbcDefinition definition)
    {
        DbcTable rows = new DbcTable(definition);
        int changed = rows.AddRow(10);
        rows.SetInt(changed, 1, 42);
        rows.SetFloat(changed, 2, 1.5f);
        rows.SetString(changed, 3, "Pyroblast");
        rows.SetUInt(changed, 4, 255);
        rows.SetInt(changed, 7, -1);
        int same = rows.AddRow(11);
        rows.SetString(same, 3, "Fireball");
        int added = rows.AddRow(500);
        rows.SetString(added, 3, "Server-side");
        rows.AddRow(501);
        return rows;
    }

    public static void PutsRowsOverTheProjectsRows()
    {
        DbcTable project = DbcTests.SampleTable();
        project.AcceptChanges();
        MergeResult result = RowMerge.Merge(project, ServerRows(DbcTests.SampleDefinition()), addNew: false);

        Assert.Equal(null, result.Problem, "no problem");
        Assert.Equal(1, result.Changed, "one row differs");
        Assert.Equal(1, result.Same, "one row is the same");
        Assert.Equal(2, result.LeftOut, "new IDs left out");
        Assert.Equal(0, result.Added, "nothing added");
        Assert.Equal(42, project.GetInt(project.FindRow(10), 1), "number copied");
        Assert.Equal("Pyroblast", project.GetString(project.FindRow(10), 3), "text copied from the other pool");
        Assert.Equal("Frost Nova", project.GetString(project.FindRow(12), 3), "rows not in the server are kept");
        Assert.Equal(-1, project.FindRow(500), "new ID not added");
        Assert.True(project.ChangedKeys.SetEquals(new uint[] { 10 }), "only the changed row needs saving");
    }

    public static void AddsNewRowsWhenAsked()
    {
        DbcTable project = DbcTests.SampleTable();
        project.AcceptChanges();
        MergeResult result = RowMerge.Merge(project, ServerRows(DbcTests.SampleDefinition()), addNew: true);

        Assert.Equal(2, result.Added, "both new IDs added");
        Assert.Equal(0, result.LeftOut, "none left out");
        Assert.Equal("Server-side", project.GetString(project.FindRow(500), 3), "new row filled in");
        Assert.Equal(5, project.Rows.Count, "three rows and two new ones");
    }

    // A layout with other column names but the same columns still lines up, by position
    public static void MatchesLayoutsByPosition()
    {
        DbcDefinition renamed = DbcTests.SampleDefinition();
        renamed.Columns = renamed.Columns.Select((column, index) => new DbcColumn("field_" + index, column.Type))
                                 .ToList();
        DbcTable project = DbcTests.SampleTable();
        MergeResult result = RowMerge.Merge(project, ServerRows(renamed), addNew: false);

        Assert.Equal(1, result.Changed, "matched by position");
        Assert.Equal("Pyroblast", project.GetString(project.FindRow(10), 3), "text column found");
    }

    public static void MatchesShorterLayoutsByName()
    {
        DbcDefinition shorter = DbcTests.SampleDefinition();
        shorter.Columns = shorter.Columns.Where(column => column.Name is "ID" or "Name").ToList();
        DbcTable rows = new DbcTable(shorter);
        rows.SetString(rows.AddRow(12), 1, "Ice Lance");
        DbcTable project = DbcTests.SampleTable();
        MergeResult result = RowMerge.Merge(project, rows, addNew: false);

        Assert.Equal(1, result.Changed, "matched by name");
        Assert.Equal("Ice Lance", project.GetString(project.FindRow(12), 3), "named column copied");
        Assert.Equal(0, project.GetInt(project.FindRow(12), 1), "columns it lacks are left alone");
    }

    public static async Task SavesMergedRowsInTheProject()
    {
        using TempFolder temp = new TempFolder();
        using SqliteDbcStore project = await SqliteDbcStore.OpenAsync(temp.File("project.anarres"));
        using SqliteDbcStore server = await SqliteDbcStore.OpenAsync(temp.File("server.anarres"));
        await project.ImportAsync(DbcTests.SampleTable());
        await server.ImportAsync(ServerRows(DbcTests.SampleDefinition()));

        List<MergeResult> results = await RowMerge.MergeAsync(project, server, Definitions(),
                                                              new[] { "Sample.dbc", "Missing.dbc" }, addNew: false);

        Assert.Equal(1, results[0].Changed, "Sample.dbc merged");
        Assert.True(results[1].Problem != null, "a file not in the project is reported");
        DbcTable saved = await project.LoadAsync("Sample.dbc", Definitions());
        Assert.Equal("Pyroblast", saved.GetString(saved.FindRow(10), 3), "saved in the project");
        Assert.Equal(3, saved.Rows.Count, "no rows added or removed");
        List<EditedTable> edited = await project.EditedTablesAsync();
        Assert.True(edited.Any(table => table.File == "Sample.dbc"), "the table counts as edited");
    }

    // Runs against a real server when ANARRES_TEST_MYSQL is host:port/database (user and password acore)
    public static async Task ReadsAzerothCoreTables()
    {
        string? target = Environment.GetEnvironmentVariable("ANARRES_TEST_MYSQL");
        if (string.IsNullOrEmpty(target))
            return;
        string[] parts = target.Split('/', 2);
        string[] host = parts[0].Split(':');
        MySqlSettings world = new MySqlSettings(host[0], host.Length > 1 ? int.Parse(host[1]) : 3306, "acore",
                                                "acore", parts[1] + "_merge");
        DbcDefinition definition = DbcTests.SampleDefinition();
        definition.Table = "sample_dbc";
        DbcDefinitions definitions = new DbcDefinitions();
        definitions.Add(definition);
        using (MySqlDbcStore setup = await MySqlDbcStore.OpenAsync(world, TableNaming.AzerothCore,
                                                                   createDatabase: true))
            await setup.ImportAsync(ServerRows(definition));

        using TempFolder temp = new TempFolder();
        using SqliteDbcStore project = await SqliteDbcStore.OpenAsync(temp.File("project.anarres"));
        await project.ImportAsync(DbcTests.SampleTable());
        using MySqlDbcStore server = await MySqlDbcStore.OpenAsync(world, TableNaming.AzerothCore);
        List<MergeResult> results = await RowMerge.MergeAsync(project, server, definitions, new[] { "Sample.dbc" },
                                                              addNew: true);

        Assert.Equal(null, results[0].Problem, "no problem");
        Assert.Equal(1, results[0].Changed, "changed row");
        Assert.Equal(2, results[0].Added, "new rows");
        DbcTable saved = await project.LoadAsync("Sample.dbc", Definitions());
        Assert.Equal(1.5f, saved.GetFloat(saved.FindRow(10), 2), "floats come back whole");
        Assert.Equal("Pyroblast", saved.GetString(saved.FindRow(10), 3), "from sample_dbc");
    }
}
