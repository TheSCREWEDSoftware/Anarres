using System.Text;
using Anarres.Core.Dbc;
using Anarres.Core.Mpq;
using Anarres.Core.Settings;
using Anarres.Core.Spells;
using Anarres.Core.Storage;

namespace Anarres.Core.Export;

// Skipped: not imported, because the world database has no table for it or the file couldn't be read (Problem)
public sealed record ImportResult(string File, int Rows, bool Inferred, bool Skipped = false, string? Problem = null);

// BackedUp counts the server files copied aside before they were first replaced
public sealed record ExportResult(List<string> DbcFiles, string? ServerFolder, string? PatchPath, int BackedUp = 0);

// What Apply did, one line a step, and what it couldn't do
public sealed record ApplyResult(List<string> Done, List<string> Problems);

// Where tables go in a database (naming, rows, emptied first); SqlFile also, SqlOnly only, saves them as SQL
public sealed record DatabaseExport(MySqlSettings Target, TableNaming Naming, bool ChangedOnly, bool EmptyFirst,
                                    string Prefix = "", string? SqlFile = null, bool SqlOnly = false);

// Moves data between .dbc files, MPQs and the store: the import, export and deploy steps of the workflow
public static class Deployment
{
    // Every .dbc in a folder, or the ones named
    public static async Task<List<ImportResult>> ImportFolderAsync(IDbcStore store, string folder,
                                                                   DbcDefinitions definitions,
                                                                   IReadOnlyCollection<string>? only = null,
                                                                   IProgress<(string File, double Done)>? progress =
                                                                       null,
                                                                   CancellationToken cancellation = default)
    {
        List<string> files = Directory.EnumerateFiles(folder, "*.dbc", Files.AnyCase)
                                      .Where(path => only == null ||
                                                     only.Contains(Path.GetFileName(path),
                                                                   StringComparer.OrdinalIgnoreCase))
                                      .Order(StringComparer.OrdinalIgnoreCase).ToList();
        List<ImportResult> results = new List<ImportResult>();
        for (int i = 0; i < files.Count; ++i)
        {
            string file = Path.GetFileName(files[i]);
            string path = files[i];
            results.Add(await ImportTableAsync(store, () => DbcFile.Read(path, definitions), file, i, files.Count,
                                               progress, cancellation));
        }

        return results;
    }

    // The client's newest DBFilesClient files; otherLocales fill the other language columns from their own folders
    public static async Task<List<ImportResult>> ImportClientAsync(IDbcStore store, string dataFolder, string locale,
                                                                   DbcDefinitions definitions,
                                                                   IReadOnlyCollection<string>? only = null,
                                                                   IProgress<(string File, double Done)>? progress =
                                                                       null,
                                                                   CancellationToken cancellation = default,
                                                                   IReadOnlyList<string>? otherLocales = null)
    {
        using ClientArchives archives = ClientArchives.Open(dataFolder, locale);
        // Each other locale's archives are opened once, then read for every table with text
        List<(string Locale, ClientArchives Archives)> others = (otherLocales ?? Array.Empty<string>())
                                                                 .Where(other => other != locale)
                                                                 .Select(other => (other,
                                                                                   ClientArchives.Open(dataFolder,
                                                                                                       other)))
                                                                 .ToList();
        try
        {
            return await ImportClientTablesAsync(store, archives, others, definitions, only, progress, cancellation);
        }
        finally
        {
            foreach ((string _, ClientArchives open) in others)
                open.Dispose();
        }
    }

    private static async Task<List<ImportResult>> ImportClientTablesAsync(
        IDbcStore store, ClientArchives archives, List<(string Locale, ClientArchives Archives)> others,
        DbcDefinitions definitions, IReadOnlyCollection<string>? only,
        IProgress<(string File, double Done)>? progress, CancellationToken cancellation)
    {
        List<string> names = archives.ListDbcFiles()
                                     .Where(name => only == null ||
                                                    only.Contains(Path.GetFileName(name),
                                                                  StringComparer.OrdinalIgnoreCase)).ToList();
        List<ImportResult> results = new List<ImportResult>();
        for (int i = 0; i < names.Count; ++i)
        {
            byte[]? data = archives.TryRead(names[i]);
            if (data == null)
                continue;
            // MPQ names use backslashes, which Path splits only on Windows
            string file = names[i][(names[i].LastIndexOf('\\') + 1)..];
            results.Add(await ImportTableAsync(store, () =>
            {
                DbcTable table = DbcFile.Read(data, file, definitions);
                if (others.Count > 0 && LocaleMerge.HasText(table.Definition))
                {
                    foreach ((string other, ClientArchives otherArchives) in others)
                    {
                        if (LocaleMerge.Read(otherArchives, other, file, definitions) is { } copy)
                            LocaleMerge.Apply(table, copy, onlyEmpty: true);
                    }
                }

                table.ClearUndo();
                return table;
            }, file, i, names.Count, progress, cancellation));
        }

        return results;
    }

    // Writes the tables to the export folder, then to the server's dbc folder and a client patch when set
    public static async Task<ExportResult> ExportAsync(IDbcStore store, ProjectSettings settings,
                                                       IReadOnlyCollection<string> files, DbcDefinitions definitions,
                                                       bool copyToServer, bool buildPatch,
                                                       IProgress<(string File, double Done)>? progress = null,
                                                       CancellationToken cancellation = default)
    {
        string dbcFolder = Path.Combine(settings.ExportFolder, ClientArchives.DBC_FOLDER);
        Directory.CreateDirectory(dbcFolder);
        List<string> written = new List<string>();
        List<(string Name, byte[] Data)> patch = new List<(string, byte[])>();
        int index = 0;
        foreach (string file in files)
        {
            progress?.Report((file, (double)index++ / files.Count));
            DbcTable table = await store.LoadAsync(file, definitions, null, cancellation);
            // AzerothCore's world tables hold only the rows that differ, so they're laid over the clean file
            if (store.Naming == TableNaming.AzerothCore)
                table = DbcMerge.Overlay(LoadSourceOrFail(settings, file, definitions), table);
            if (settings.ExportAllLanguages)
                FillLanguages(table, settings, definitions);
            byte[] data = DbcFile.Write(table);
            string path = Path.Combine(dbcFolder, table.Definition.File);
            await WriteSafelyAsync(path, data, cancellation);
            written.Add(path);
            patch.Add((ClientArchives.DBC_FOLDER + "\\" + table.Definition.File, data));
        }

        string? server = null;
        int backedUp = 0;
        string serverDbc = settings.ServerDbc();
        if (copyToServer && serverDbc.Length > 0)
        {
            Directory.CreateDirectory(serverDbc);
            // Export and Apply alike keep the server's own files before replacing them the first time
            if (settings.ApplyBackupServer)
                backedUp = BackUpServerFiles(settings, written.Select(Path.GetFileName).OfType<string>(), serverDbc);
            foreach (string path in written)
                ReplaceSafely(path, Path.Combine(serverDbc, Path.GetFileName(path)));
            server = serverDbc;
        }

        string? patchPath = null;
        if (buildPatch && settings.ClientData().Length > 0)
        {
            patchPath = settings.PatchPath();
            MpqWriter.Write(patchPath, patch);
        }

        progress?.Report((string.Empty, 1));
        return new ExportResult(written, server, patchPath, backedUp);
    }

    // Written beside the target and then swapped in, so a crash or a full disk never leaves half a file
    private static async Task WriteSafelyAsync(string path, byte[] data, CancellationToken cancellation)
    {
        string temporary = path + TEMPORARY_EXTENSION;
        await File.WriteAllBytesAsync(temporary, data, cancellation);
        File.Move(temporary, path, overwrite: true);
    }

    private static void ReplaceSafely(string source, string target)
    {
        string temporary = target + TEMPORARY_EXTENSION;
        File.Copy(source, temporary, overwrite: true);
        File.Move(temporary, target, overwrite: true);
    }


    // Empty language columns filled from each locale folder the client has, so one file carries every language
    public static int FillLanguages(DbcTable table, ProjectSettings settings, DbcDefinitions definitions)
    {
        string data = settings.ClientData();
        if (data.Length == 0 || !table.Definition.Columns.Any(column => column.Name.EndsWith(
                "_Lang_" + Spells.SpellRecord.ENGLISH, StringComparison.OrdinalIgnoreCase)))
            return 0;
        int filled = 0;
        foreach (string locale in Spells.LocaleMerge.Order(ClientArchives.FindLocales(data)))
        {
            if (Spells.LocaleMerge.Read(data, locale, table.Definition.File, settings.PatchPath(), definitions) is
                { } source)
                filled += Spells.LocaleMerge.Apply(table, source, onlyEmpty: true);
        }

        return filled;
    }

    // Tables edited since import plus unsaved ones; untracked older imports are compared with clean files once
    public static async Task<List<string>> EditedFilesAsync(IDbcStore store, ProjectSettings settings,
                                                            DbcDefinitions definitions,
                                                            IEnumerable<string>? unsaved = null,
                                                            IProgress<(string File, double Done)>? progress = null,
                                                            CancellationToken cancellation = default)
    {
        List<EditedTable> edited = await store.EditedTablesAsync(cancellation);
        List<string> unknown = edited.Where(table => !table.Known).Select(table => table.File).ToList();
        List<string> files = edited.Where(table => table.Known).Select(table => table.File).ToList();
        if (unknown.Count > 0)
            files.AddRange(await CheckEditedAsync(store, settings, unknown, definitions, progress, cancellation));
        files.AddRange(unsaved ?? Enumerable.Empty<string>());
        return files.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Compares tables with their clean files and records which differ; returns those that do
    public static async Task<List<string>> CheckEditedAsync(IDbcStore store, ProjectSettings settings,
                                                            IReadOnlyCollection<string> files,
                                                            DbcDefinitions definitions,
                                                            IProgress<(string File, double Done)>? progress = null,
                                                            CancellationToken cancellation = default)
    {
        List<string> edited = new List<string>();
        int index = 0;
        foreach (string file in files)
        {
            progress?.Report((file, (double)index++ / files.Count));
            DbcTable table = await store.LoadAsync(file, definitions, null, cancellation);
            DbcTable? clean = DbcMerge.LoadSource(settings, file, definitions);
            bool differs = clean == null || !DbcMerge.Same(clean, table);
            await store.MarkEditedAsync(file, differs, cancellation);
            if (differs)
                edited.Add(file);
        }

        progress?.Report((string.Empty, 1));
        return edited;
    }

    private static DbcTable LoadSourceOrFail(ProjectSettings settings, string file, DbcDefinitions definitions)
    {
        string table = definitions.Find(file)?.Table ?? file;
        return DbcMerge.LoadSource(settings, file, definitions) ??
               throw new InvalidOperationException(
                   "AzerothCore's " + table + " table holds only the rows that differ from the client's file, so " +
                   "exporting needs the clean file to lay them over. Set the Clean DBC folder or the WoW Data " +
                   "folder in Project settings.");
    }

    public const string BACKUP_FOLDER = "server-backup";
    // Files are written under this name beside their target, then swapped in
    private const string TEMPORARY_EXTENSION = ".anarres-new";

    // The one-click deploy: tables written, server copies backed up and replaced, patch built, and the chosen extras
    public static async Task<ApplyResult> ApplyAsync(IDbcStore store, ProjectSettings settings,
                                                     IReadOnlyCollection<string> files, DbcDefinitions definitions,
                                                     IProgress<(string File, double Done)>? progress = null,
                                                     CancellationToken cancellation = default)
    {
        List<string> done = new List<string>();
        List<string> problems = new List<string>();
        string serverDbc = settings.ServerDbc();
        bool toServer = settings.ApplyToServer && serverDbc.Length > 0;
        bool patch = settings.ApplyPatch && settings.ClientData().Length > 0;
        if (settings.ApplyToServer && serverDbc.Length == 0)
            problems.Add("No server data folder is set, so the server's files weren't replaced.");
        if (settings.ApplyPatch && settings.ClientData().Length == 0)
            problems.Add("No client folder is set, so no patch was built.");

        ExportResult result = await ExportAsync(store, settings, files, definitions, toServer, patch, progress,
                                                cancellation);
        if (result.BackedUp > 0)
            done.Add("Kept the server's own copy of " + result.BackedUp + (result.BackedUp == 1 ? " file" : " files") +
                     " in " + Path.Combine(settings.ExportFolder, BACKUP_FOLDER) + ".");
        done.Add("Wrote " + result.DbcFiles.Count + " .dbc " + (result.DbcFiles.Count == 1 ? "file" : "files") +
                 " to " + Path.Combine(settings.ExportFolder, ClientArchives.DBC_FOLDER) + ".");
        if (result.ServerFolder != null)
            done.Add("Copied them to the server's " + result.ServerFolder + ". Restart the worldserver.");
        if (result.PatchPath != null)
            done.Add("Built " + result.PatchPath + ". Restart the client.");

        if (settings.ApplyWorldDatabase)
            await ApplyWorldAsync(store, settings, files, definitions, done, problems, cancellation);

        if (settings.ApplyClearClientCache)
        {
            string cache = settings.ClientCache();
            if (cache.Length > 0 && Directory.Exists(cache))
            {
                try
                {
                    Directory.Delete(cache, recursive: true);
                    done.Add("Emptied the client's cache (" + cache + ").");
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    problems.Add("The client's cache couldn't be emptied; is WoW still open? " + exception.Message);
                }
            }
        }

        return new ApplyResult(done, problems);
    }

    // Copies the server's file aside the first time it would be replaced; later runs keep that first copy
    private static int BackUpServerFiles(ProjectSettings settings, IEnumerable<string> files, string serverDbc)
    {
        string backup = Path.Combine(settings.ExportFolder, BACKUP_FOLDER);
        int kept = 0;
        foreach (string file in files)
        {
            string name = file.EndsWith(".dbc", StringComparison.OrdinalIgnoreCase) ? file : file + ".dbc";
            string source = Path.Combine(serverDbc, name);
            string target = Path.Combine(backup, name);
            if (!File.Exists(source) || File.Exists(target))
                continue;
            Directory.CreateDirectory(backup);
            File.Copy(source, target);
            ++kept;
        }

        return kept;
    }

    // Rows that differ from the clean files go into acore_world's matching _dbc tables
    private static async Task ApplyWorldAsync(IDbcStore store, ProjectSettings settings, IEnumerable<string> files,
                                              DbcDefinitions definitions, List<string> done, List<string> problems,
                                              CancellationToken cancellation)
    {
        DatabaseExport world = new DatabaseExport(settings.World(), TableNaming.AzerothCore, ChangedOnly: true,
                                                  EmptyFirst: false);
        ApplyResult result = await ExportToDatabaseAsync(store, settings, files, definitions, world, null,
                                                         cancellation);
        done.AddRange(result.Done);
        problems.AddRange(result.Problems);
    }

    // The ticked tables written into a database of the user's choosing, such as acore_world's spell_dbc
    public static async Task<ApplyResult> ExportToDatabaseAsync(IDbcStore store, ProjectSettings settings,
                                                                IEnumerable<string> files, DbcDefinitions definitions,
                                                                DatabaseExport target,
                                                                IProgress<(string File, double Done)>? progress = null,
                                                                CancellationToken cancellation = default)
    {
        List<string> done = new List<string>();
        List<string> problems = new List<string>();
        List<string> list = files.ToList();
        StringBuilder? sql = target.SqlFile == null ? null : SqlHeader(target);
        try
        {
            using MySqlDbcStore? database = target.SqlOnly && sql != null ? null
                                                                          : await OpenTargetAsync(target, cancellation);
            // AzerothCore's own table names stay as they are; tables named after files take the prefix
            if (database != null && target.Naming == TableNaming.DbcName)
                database.TablePrefix = target.Prefix;
            for (int index = 0; index < list.Count; index++)
            {
                progress?.Report((list[index], (double)index / list.Count));
                // One table that fails is reported and the rest still go in
                try
                {
                    await ExportTableAsync(store, settings, list[index], definitions, target, database, sql, done,
                                           problems, cancellation);
                }
                catch (Exception exception) when (exception is System.Data.Common.DbException or
                                                      InvalidOperationException or InvalidDataException)
                {
                    problems.Add(list[index] + " wasn't put in " + target.Target.Database + ": " + exception.Message);
                }
            }
        }
        catch (Exception exception) when (exception is System.Data.Common.DbException or InvalidOperationException)
        {
            problems.Add(target.Target.Database + " couldn't be updated: " + exception.Message);
        }

        List<string> summary = Summarised(done, target.SqlOnly ? "the .sql file" : target.Target.Database);
        if (sql != null && target.SqlFile != null)
        {
            string? folder = Path.GetDirectoryName(target.SqlFile);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(target.SqlFile, sql.ToString(), cancellation);
            summary.Add("Saved the DELETEs and INSERTs as " + target.SqlFile + ".");
        }

        progress?.Report((string.Empty, 1));
        return new ApplyResult(summary, problems);
    }

    // A few tables are named one by one; many are counted, so the window isn't filled with them
    private const int TABLES_NAMED = 5;

    private static List<string> Summarised(List<string> done, string database)
    {
        if (done.Count <= TABLES_NAMED)
            return done;
        return new List<string> { "Put rows of " + done.Count + " tables in " + database + "." };
    }

    // The database is made when missing, if the account may; an account that may not still writes to one that exists
    private static async Task<MySqlDbcStore> OpenTargetAsync(DatabaseExport target, CancellationToken cancellation)
    {
        try
        {
            return await MySqlDbcStore.OpenAsync(target.Target, target.Naming, createDatabase: true, cancellation);
        }
        catch (Exception exception) when (MySqlDbcStore.IsCreateRefused(exception))
        {
            return await MySqlDbcStore.OpenAsync(target.Target, target.Naming, cancellation: cancellation);
        }
    }

    // The top of the .sql file: which database it's for, and the session setting the text escapes need
    private static StringBuilder SqlHeader(DatabaseExport target)
    {
        StringBuilder sql = new StringBuilder();
        sql.Append("-- Written by Anarres for ").Append(target.Target.Database).Append('\n');
        sql.Append("USE `").Append(target.Target.Database.Replace("`", "``")).Append("`;\n\n");
        return sql;
    }

    private static string TableNameFor(DatabaseExport target, DbcDefinition definition)
    {
        return target.Naming == TableNaming.AzerothCore ? definition.Table : target.Prefix + definition.Name;
    }

    private static async Task ExportTableAsync(IDbcStore store, ProjectSettings settings, string file,
                                               DbcDefinitions definitions, DatabaseExport target,
                                               MySqlDbcStore? database, StringBuilder? sql, List<string> done,
                                               List<string> problems, CancellationToken cancellation)
    {
        DbcTable table = await store.LoadAsync(file, definitions, null, cancellation);
        if (target.Naming == TableNaming.AzerothCore && table.Definition.Table.Length == 0)
            return;
        string name = database?.TableName(table.Definition) ?? TableNameFor(target, table.Definition);
        string where = target.Target.Database + "." + name;

        List<int> rows = Enumerable.Range(0, table.Rows.Count).ToList();
        if (target.ChangedOnly)
        {
            DbcTable? clean = DbcMerge.LoadSource(settings, file, definitions);
            if (clean == null)
            {
                problems.Add("There's no clean " + table.Definition.File + " to compare with, so its rows " +
                             "weren't put in " + where + ".");
                return;
            }

            rows = DbcMerge.Changed(clean, table);
        }

        if (sql != null)
            AppendSql(sql, settings, file, definitions, target, table, rows, name);
        if (database == null)
        {
            if (rows.Count > 0)
                done.Add("Wrote " + rows.Count + (rows.Count == 1 ? " row" : " rows") + " for " + name + ".");
            return;
        }

        if (target.EmptyFirst)
            await database.ClearAsync(table.Definition, cancellation);
        if (rows.Count == 0)
        {
            if (target.EmptyFirst)
                done.Add("Emptied " + where + "; nothing in it differs from the clean file.");
            return;
        }

        // Every row of a table named after its file makes a full copy that Anarres can open as a project
        if (!target.ChangedOnly && target.Naming == TableNaming.DbcName)
            await database.ImportAsync(table, null, cancellation);
        else
            await database.UpsertRowsAsync(table, rows, cancellation);
        string kind = target.ChangedOnly ? " changed" : string.Empty;
        done.Add("Put " + rows.Count + kind + (rows.Count == 1 ? " row" : " rows") + " in " + where + ".");
    }

    // The same rows as DELETEs and INSERTs: the table made first for a full copy, emptied first when asked
    private static void AppendSql(StringBuilder sql, ProjectSettings settings, string file, DbcDefinitions definitions,
                                  DatabaseExport target, DbcTable table, List<int> rows, string name)
    {
        if (rows.Count == 0 && !target.EmptyFirst)
            return;
        if (target.Naming == TableNaming.DbcName)
            sql.Append(SqlExport.CreateTable(table.Definition, name));
        if (target.EmptyFirst)
            sql.Append("DELETE FROM `").Append(name.Replace("`", "``")).Append("`;\n");
        SqlNulls? nulls = target.Naming == TableNaming.AzerothCore ? SqlExport.NullsFor(settings, file, definitions)
                                                                    : null;
        sql.Append(SqlExport.Build(table, rows, name, nulls)).Append('\n');
    }

    // A patch MPQ from .dbc files already on disk, such as the export folder's
    public static void BuildPatch(string patchPath, IEnumerable<string> dbcFiles)
    {
        List<(string Name, byte[] Data)> files = dbcFiles
            .Select(path => (ClientArchives.DBC_FOLDER + "\\" + Path.GetFileName(path), File.ReadAllBytes(path)))
            .ToList();
        MpqWriter.Write(patchPath, files);
    }

    // A file that can't be read, such as the empty ones the client ships, is skipped and the import goes on
    private static async Task<ImportResult> ImportTableAsync(IDbcStore store, Func<DbcTable> read, string file,
                                                             int index, int count,
                                                             IProgress<(string File, double Done)>? progress,
                                                             CancellationToken cancellation)
    {
        progress?.Report((file, (double)index / count));
        DbcTable table;
        try
        {
            table = read();
        }
        catch (InvalidDataException exception)
        {
            return new ImportResult(file, 0, Inferred: false, Skipped: true, Problem: exception.Message);
        }

        if (store.Naming == TableNaming.AzerothCore && table.Definition.Table.Length == 0)
            return new ImportResult(file, 0, table.Definition.IsInferred, Skipped: true);
        IProgress<double> part = new Relay(done => progress?.Report((file, (index + done) / count)));
        await store.ImportAsync(table, part, cancellation);
        return new ImportResult(file, table.Rows.Count, table.Definition.IsInferred);
    }
}

// Passes progress on straight away on the same thread; the caller's own Progress moves it to the interface
internal sealed class Relay : IProgress<double>
{
    private readonly Action<double> _report;

    public Relay(Action<double> report)
    {
        _report = report;
    }

    public void Report(double value)
    {
        _report(value);
    }
}
