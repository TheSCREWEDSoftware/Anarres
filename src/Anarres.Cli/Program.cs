using System.Globalization;
using Anarres.Cli;
using Anarres.Core.Dbc;
using Anarres.Core.Export;
using Anarres.Core.Localization;
using Anarres.Core.Mpq;
using Anarres.Core.Settings;
using Anarres.Core.Storage;

// Anarres without a window, for scripts and build servers: import, export, patch and SQL from the command line

// ANARRES_LANGUAGE wins, then the window's choice, then the system's
Tr.Use(Environment.GetEnvironmentVariable("ANARRES_LANGUAGE") is { Length: > 0 } language
           ? language
           : AppOptions.Load(AppOptions.DefaultPath).Language);
Console.OutputEncoding = System.Text.Encoding.UTF8;

Dictionary<string, string> options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
List<string> positional = new List<string>();
HashSet<string> switches = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "--server", "--patch", "--changed", "--edited", "--check", "--no-cache", "--null-empty", "--all-rows",
    "--dbc-names", "--empty", "--sql-only", "--add-new", "--new-folder"
};
for (int i = 0; i < args.Length; ++i)
{
    if (args[i].StartsWith("--", StringComparison.Ordinal))
    {
        if (switches.Contains(args[i]) || i + 1 >= args.Length)
            options[args[i]] = "true";
        else
            options[args[i]] = args[++i];
    }
    else
        positional.Add(args[i]);
}

if (positional.Count == 0 || positional[0] is "help" or "-h")
{
    Console.Write(Help.Text());
    return positional.Count == 0 ? 2 : 0;
}

ProjectSettings settings = ProjectSettings.Load(options.GetValueOrDefault("--settings"));
ApplyStoreOptions(settings, options);
DbcDefinitions definitions = DbcDefinitions.Default.WithFolder(settings.DefinitionsFolder);
List<string>? only = options.TryGetValue("--only", out string? list)
                         ? list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                               .Select(name => name.EndsWith(".dbc", StringComparison.OrdinalIgnoreCase)
                                                   ? name
                                                   : name + ".dbc").ToList()
                         : null;
ConsoleProgress progress = new ConsoleProgress();

try
{
    switch (positional[0])
    {
        case "patch":
        {
            if (positional.Count < 3)
                return Fail(Tr.T("CLI.GIVE_MPQ"));
            Deployment.BuildPatch(positional[1], positional.Skip(2));
            Console.WriteLine(Tr.T("CLI.WROTE", ("path", positional[1])));
            return 0;
        }
        case "list":
        {
            using IDbcStore store = await OpenAsync();
            Console.WriteLine(store.Description);
            foreach (StoredTable table in await store.ListTablesAsync())
                Console.WriteLine("  " + table.File.PadRight(40) + Tr.Count("CLI.ROWS", table.Rows));
            return 0;
        }
        case "import":
        case "import-client":
        {
            if (positional.Count < 2)
                return Fail(Tr.T("CLI.GIVE_FOLDER"));
            using IDbcStore store = await OpenAsync(createDatabase: true);
            List<ImportResult> results = positional[0] == "import"
                                             ? await Deployment.ImportFolderAsync(store,
                                                                                  ProjectSettings.ResolveServerDbc(
                                                                                      positional[1]), definitions,
                                                                                  only, progress)
                                             : await Deployment.ImportClientAsync(store, positional[1],
                                                                                  options.GetValueOrDefault("--locale",
                                                                                      settings.Locale),
                                                                                  definitions, only, progress);
            Console.WriteLine();
            foreach (ImportResult result in results)
            {
                string rows = result.Skipped ? "  " + Tr.T("CLI.SKIPPED") : Tr.Count("CLI.ROWS", result.Rows);
                string guessed = result.Inferred && !result.Skipped ? "  " + Tr.T("CLI.LAYOUT_GUESSED") : string.Empty;
                Console.WriteLine("  " + result.File.PadRight(40) + rows + guessed);
            }

            Console.WriteLine(Tr.Count("CLI.IMPORTED", results.Count(result => !result.Skipped),
                                       ("store", store.Description)));
            return 0;
        }
        case "diff":
        {
            string report;
            if (positional.Count >= 3)
            {
                DbcTable old = DbcFile.Read(positional[1], definitions);
                DbcTable current = DbcFile.Read(positional[2], definitions);
                report = ChangeReport.Tables(Path.GetFileName(positional[1]) + " → " + Path.GetFileName(positional[2]),
                                             old, current);
            }
            else
            {
                using IDbcStore store = await OpenAsync();
                List<string> files = await Deployment.EditedFilesAsync(store, settings, definitions);
                report = await ChangeReport.BuildAsync(store, settings, definitions, files);
            }

            if (options.TryGetValue("--out", out string? reportPath))
            {
                File.WriteAllText(reportPath, report);
                Console.WriteLine(Tr.T("CLI.WROTE", ("path", reportPath)));
            }
            else
                Console.Write(report);
            return 0;
        }
        case "edited":
        {
            using IDbcStore store = await OpenAsync();
            List<string> files = options.ContainsKey("--check")
                                     ? await Deployment.CheckEditedAsync(store, settings,
                                                                         (await store.ListTablesAsync())
                                                                         .Select(table => table.File).ToList(),
                                                                         definitions, progress)
                                     : await Deployment.EditedFilesAsync(store, settings, definitions, null, progress);
            Console.WriteLine();
            foreach (string file in files)
                Console.WriteLine("  " + file);
            Console.WriteLine(Tr.Count("CLI.EDITED", files.Count));
            return 0;
        }
        case "export":
        {
            using IDbcStore store = await OpenAsync();
            List<string> files = only ?? (options.ContainsKey("--edited")
                                              ? await Deployment.EditedFilesAsync(store, settings, definitions)
                                              : (await store.ListTablesAsync()).Select(table => table.File).ToList());
            ExportResult result = await Deployment.ExportAsync(store, settings, files, definitions,
                                                               options.ContainsKey("--server"),
                                                               options.ContainsKey("--patch"), progress);
            Console.WriteLine();
            Console.WriteLine(Tr.Count("EXPORT.WROTE_DBC_FILES", result.DbcFiles.Count, ("folder", result.DbcFolder)));
            if (result.BackedUp > 0)
                Console.WriteLine(Tr.Count("EXPORT.KEPT_SERVER_COPY", result.BackedUp,
                                           ("folder", Path.Combine(settings.ExportFolder, Deployment.BACKUP_FOLDER))));
            if (result.ServerFolder != null)
                Console.WriteLine(Tr.T("DEPLOY.COPIED_TO_SERVER", ("folder", result.ServerFolder)));
            if (result.PatchPath != null)
                Console.WriteLine(Tr.T("CLI.BUILT", ("path", result.PatchPath)));
            return 0;
        }
        case "todb":
        {
            if (positional.Count < 2)
            {
                Console.Error.WriteLine(Tr.T("CLI.NAME_DATABASE"));
                return 1;
            }

            using IDbcStore store = await OpenAsync();
            List<string> files = only ?? (options.ContainsKey("--edited")
                                              ? await Deployment.EditedFilesAsync(store, settings, definitions)
                                              : (await store.ListTablesAsync()).Select(table => table.File).ToList());
            settings.ExportDatabase = positional[1];
            DatabaseExport target = new DatabaseExport(settings.ExportTarget(),
                                                       options.ContainsKey("--dbc-names") ? TableNaming.DbcName
                                                                                          : TableNaming.AzerothCore,
                                                       !options.ContainsKey("--all-rows"),
                                                       options.ContainsKey("--empty"),
                                                       options.GetValueOrDefault("--prefix",
                                                                                 settings.ExportDatabasePrefix),
                                                       options.GetValueOrDefault("--sql"),
                                                       options.ContainsKey("--sql") &&
                                                       options.ContainsKey("--sql-only"));
            ApplyResult result = await Deployment.ExportToDatabaseAsync(store, settings, files, definitions, target,
                                                                        progress);
            Console.WriteLine();
            foreach (string line in result.Done)
                Console.WriteLine(line);
            foreach (string line in result.Problems)
                Console.Error.WriteLine(line);
            if (result.Done.Count == 0 && result.Problems.Count == 0)
                Console.WriteLine(Tr.T("EXPORT.NOTHING_TICKED_TABLES_DIFFERS", ("target", positional[1])));
            return result.Problems.Count == 0 ? 0 : 1;
        }
        case "fromdb":
        {
            if (positional.Count < 2)
                return Fail(Tr.T("CLI.NAME_WORLD_DATABASE"));
            using IDbcStore store = await OpenAsync();
            MySqlSettings source = settings.World() with { Database = positional[1] };
            using MySqlDbcStore world = await MySqlDbcStore.OpenAsync(source, TableNaming.AzerothCore);
            List<string> files = only ?? (await RowMerge.ListAsync(world)).Select(table => table.File).ToList();
            List<MergeResult> results = await RowMerge.MergeAsync(store, world, definitions, files,
                                                                  options.ContainsKey("--add-new"), progress);
            Console.WriteLine();
            foreach (MergeResult result in results)
            {
                if (result.Problem != null)
                    Console.Error.WriteLine("  " + result.File.PadRight(40) +
                                            Tr.T("CLI.NOT_BROUGHT_IN", ("reason", result.Problem)));
                else
                    Console.WriteLine("  " + result.File.PadRight(40) +
                                      Tr.T("CLI.MERGED", ("changed", result.Changed), ("added", result.Added)) +
                                      (result.LeftOut > 0 ? "  " + Tr.Count("CLI.LEFT_OUT", result.LeftOut)
                                                          : string.Empty));
            }

            if (files.Count == 0)
                Console.WriteLine(Tr.T("CLI.NO_DBC_ROWS", ("database", positional[1])));
            return results.Any(result => result.Problem != null) ? 1 : 0;
        }
        case "apply":
        {
            using IDbcStore store = await OpenAsync();
            List<string> files = only ?? (settings.ExportEditedOnly || options.ContainsKey("--edited")
                                              ? await Deployment.EditedFilesAsync(store, settings, definitions)
                                              : settings.ExportTables.Count > 0
                                                  ? settings.ExportTables
                                                  : (await store.ListTablesAsync()).Select(table => table.File)
                                                                                    .ToList());
            if (files.Count == 0)
            {
                Console.WriteLine(Tr.T("CLI.NOTHING_TO_APPLY"));
                return 0;
            }

            ApplyResult result = await Deployment.ApplyAsync(store, settings, files, definitions, progress);
            Console.WriteLine();
            foreach (string line in result.Done)
                Console.WriteLine(line);
            foreach (string line in result.Problems)
                Console.Error.WriteLine(line);
            return result.Problems.Count == 0 ? 0 : 1;
        }
        case "sql":
        {
            bool changed = options.ContainsKey("--changed");
            if (positional.Count < 2 || (!options.TryGetValue("--ids", out string? ids) && !changed))
                return Fail(Tr.T("CLI.GIVE_TABLE"));
            using IDbcStore store = await OpenAsync();
            DbcTable table = await store.LoadAsync(positional[1], definitions);
            List<int> rows = new List<int>();
            if (changed)
            {
                DbcTable? clean = DbcMerge.LoadSource(settings, table.Definition.File, definitions);
                if (clean == null)
                    return Fail(Tr.T("CLI.NO_CLEAN", ("file", table.Definition.File)));
                rows = DbcMerge.Changed(clean, table);
            }

            StringSplitOptions split = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;
            foreach (string id in (ids ?? string.Empty).Split(',', split))
            {
                int row = uint.TryParse(id, CultureInfo.InvariantCulture, out uint key) ? table.FindRow(key) : -1;
                if (row < 0)
                    return Fail(Tr.T("CLI.NO_ROW", ("file", table.Definition.File), ("id", id)));
                rows.Add(row);
            }

            if (options.ContainsKey("--null-empty"))
                settings.SqlEmptyAsNull = true;
            string sql = SqlExport.Build(table, rows, options.GetValueOrDefault("--table"),
                                         SqlExport.NullsFor(settings, table.Definition.File, definitions));
            if (options.TryGetValue("--out", out string? output))
            {
                File.WriteAllText(output, sql);
                Console.WriteLine(Tr.T("CLI.WROTE", ("path", output)));
            }
            else
                Console.Write(sql);
            return 0;
        }
        default:
            return Fail(Tr.T("CLI.UNKNOWN_COMMAND", ("command", positional[0])));
    }
}
catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or
                                      NotSupportedException or System.Data.Common.DbException or
                                      UnauthorizedAccessException)
{
    Console.WriteLine();
    return Fail(exception.Message);
}

// The store, keeping big tables on this PC as the app does unless --no-cache says otherwise
async Task<IDbcStore> OpenAsync(bool createDatabase = false)
{
    IDbcStore store = await settings.OpenStoreAsync(createDatabase: createDatabase);
    if (!options.ContainsKey("--no-cache") && AppOptions.Load(AppOptions.DefaultPath).KeepTableCache)
        store.Cache = new DbcCache(DbcCache.DefaultFolder);
    return store;
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}

static void ApplyStoreOptions(ProjectSettings settings, Dictionary<string, string> options)
{
    if (options.TryGetValue("--sqlite", out string? sqlite))
    {
        settings.Store = StoreKind.Sqlite;
        settings.SqlitePath = sqlite;
    }

    if (options.TryGetValue("--mysql", out string? mysql))
    {
        settings.Store = StoreKind.MySql;
        string[] parts = mysql.Split('/', 2);
        string[] host = parts[0].Split(':', 2);
        settings.MySqlHost = host[0];
        if (host.Length > 1 && int.TryParse(host[1], CultureInfo.InvariantCulture, out int port))
            settings.MySqlPort = port;
        if (parts.Length > 1)
            settings.MySqlDatabase = parts[1];
    }

    if (options.TryGetValue("--user", out string? user))
        settings.MySqlUser = user;
    if (options.TryGetValue("--password", out string? password))
        settings.MySqlPassword = password;
    if (options.TryGetValue("--naming", out string? naming))
        settings.MySqlNaming = naming.Equals("ac", StringComparison.OrdinalIgnoreCase) ? TableNaming.AzerothCore
                                                                                       : TableNaming.DbcName;
    if (options.ContainsKey("--new-folder"))
        settings.ExportNewFolder = true;
    foreach ((string key, string value) in options)
    {
        switch (key.ToLowerInvariant())
        {
            case "--export":
                settings.ExportFolder = value;
                break;
            case "--server-dbc":
                settings.ServerDbcFolder = value;
                break;
            case "--client-data":
                settings.ClientDataFolder = value;
                break;
            case "--patch-name":
                settings.PatchName = value;
                break;
            case "--source":
                settings.SourceDbcFolder = value;
                break;
            default:
                break;
        }
    }
}

// Reports on the calling thread, so the last line is written before the summary
internal sealed class ConsoleProgress : IProgress<(string File, double Done)>
{
    private string _last = string.Empty;

    public void Report((string File, double Done) update)
    {
        if (update.File.Length == 0)
            return;
        string line = (update.Done * 100).ToString("0", CultureInfo.InvariantCulture).PadLeft(3) + "%  " +
                      update.File.PadRight(40);
        if (line == _last)
            return;
        _last = line;
        Console.Write("\r" + line);
    }
}
