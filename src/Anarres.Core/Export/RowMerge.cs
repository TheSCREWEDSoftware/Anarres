using Anarres.Core.Dbc;
using Anarres.Core.Storage;

namespace Anarres.Core.Export;

// What merging one table's rows did: rows changed, added, already the same, and new IDs left out
public sealed record MergeResult(string File, int Changed, int Added, int Same, int LeftOut, string? Problem = null)
{
    public int Rows => Changed + Added + Same + LeftOut;
}

// Rows from another store, such as acore_world's spell_dbc, put over the project's copies of the same files
public static class RowMerge
{
    // AzerothCore's _dbc tables in a world database that hold rows, by file
    public static async Task<List<StoredTable>> ListAsync(IDbcStore source, CancellationToken cancellation = default)
    {
        return (await source.ListTablesAsync(cancellation)).Where(table => table.Rows > 0).ToList();
    }

    // Each file's rows replace the project's rows with the same ID; addNew also brings in IDs the project lacks
    public static async Task<List<MergeResult>> MergeAsync(IDbcStore project, IDbcStore source,
                                                           DbcDefinitions definitions, IReadOnlyList<string> files,
                                                           bool addNew,
                                                           IProgress<(string File, double Done)>? progress = null,
                                                           CancellationToken cancellation = default)
    {
        List<MergeResult> results = new List<MergeResult>();
        for (int index = 0; index < files.Count; ++index)
        {
            cancellation.ThrowIfCancellationRequested();
            string file = files[index];
            progress?.Report((file, (double)index / files.Count));
            results.Add(await MergeFileAsync(project, source, definitions, file, addNew, cancellation));
        }

        progress?.Report((string.Empty, 1));
        return results;
    }

    private static async Task<MergeResult> MergeFileAsync(IDbcStore project, IDbcStore source,
                                                          DbcDefinitions definitions, string file, bool addNew,
                                                          CancellationToken cancellation)
    {
        if (!await project.ContainsAsync(file, cancellation))
            return new MergeResult(file, 0, 0, 0, 0, "it isn't in the project yet; import " + file + " first");
        try
        {
            DbcTable rows = await source.LoadAsync(file, definitions, cancellation: cancellation);
            DbcTable target = await project.LoadAsync(file, definitions, cancellation: cancellation);
            MergeResult result = Merge(target, rows, addNew);
            if (result.Problem == null && (result.Changed > 0 || result.Added > 0))
            {
                await project.SaveChangesAsync(target, cancellation);
                await project.MarkEditedAsync(file, true, cancellation);
            }

            return result;
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or
                                              System.Data.Common.DbException)
        {
            return new MergeResult(file, 0, 0, 0, 0, exception.Message);
        }
    }

    // Puts each row of rows over the row of target with its ID, cell by cell, so only real differences count
    public static MergeResult Merge(DbcTable target, DbcTable rows, bool addNew)
    {
        string file = target.Definition.File;
        if (!target.Definition.HasKey || !rows.Definition.HasKey)
            return new MergeResult(file, 0, 0, 0, 0, "it has no ID column to match rows by");
        int[]? map = ColumnMap(target.Definition, rows.Definition);
        if (map == null)
            return new MergeResult(file, 0, 0, 0, 0, "its columns don't match the project's layout");

        int changed = 0;
        int added = 0;
        int same = 0;
        int leftOut = 0;
        List<int> newRows = new List<int>();
        for (int source = 0; source < rows.Rows.Count; ++source)
        {
            int row = target.FindRow(rows.Key(source));
            if (row < 0)
            {
                if (addNew)
                    newRows.Add(source);
                else
                    ++leftOut;
                continue;
            }

            if (Copy(target, row, rows, source, map))
                ++changed;
            else
                ++same;
        }

        foreach (int source in newRows)
        {
            Copy(target, target.AddRow(rows.Key(source)), rows, source, map);
            ++added;
        }

        target.BreakUndoStep();
        return new MergeResult(file, changed, added, same, leftOut);
    }

    // Each target column's match in rows (-1 for none): by position for layouts as wide, as both are that file
    private static int[]? ColumnMap(DbcDefinition target, DbcDefinition rows)
    {
        int count = target.Columns.Count;
        int[] map = new int[count];
        if (rows.Columns.Count == count)
        {
            for (int column = 0; column < count; ++column)
                map[column] = IsText(target.Columns[column]) == IsText(rows.Columns[column]) ? column : -1;
            return map;
        }

        Dictionary<string, int> byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int column = 0; column < rows.Columns.Count; ++column)
            byName.TryAdd(rows.Columns[column].Name, column);
        for (int column = 0; column < count; ++column)
            map[column] = byName.TryGetValue(target.Columns[column].Name, out int found) &&
                          IsText(target.Columns[column]) == IsText(rows.Columns[found])
                              ? found
                              : -1;
        // The ID has to match, or no row could be found
        return map[0] == 0 ? map : null;
    }

    // Text cells point into each table's own string pool, so they're copied as text, never as raw values
    private static bool IsText(DbcColumn column)
    {
        return column.Type == DbcColumnType.String;
    }

    // Copies the mapped cells of one row; true when any of them was different
    private static bool Copy(DbcTable target, int row, DbcTable rows, int source, int[] map)
    {
        bool changed = false;
        for (int column = 1; column < map.Length; ++column)
        {
            int from = map[column];
            if (from < 0)
                continue;
            uint value = target.Definition.Columns[column].Type == DbcColumnType.String
                             ? target.Intern(rows.GetString(source, from))
                             : rows.Rows[source][from];
            if (target.Rows[row][column] == value)
                continue;
            target.SetRaw(row, column, value);
            changed = true;
        }

        return changed;
    }
}
