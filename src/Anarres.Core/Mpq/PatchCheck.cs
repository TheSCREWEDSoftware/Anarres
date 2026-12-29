using Anarres.Core.Localization;

namespace Anarres.Core.Mpq;

// A later archive that also has some of the .dbc files a patch carries, so the client reads its copies instead
public sealed record LaterCopy(string Archive, List<string> Files);

// Whether the client will load a patch of a given name, and whether it will see the files in it
public static class PatchCheck
{
    private const string EXTENSION = ".mpq";
    private const string ATTRIBUTES_FILE = "(attributes)";
    private const string SIGNATURE_FILE = "(signature)";

    // Why the client never loads a patch named so, or null when it does
    public static string? NameProblem(string name, string locale, bool inLocaleFolder)
    {
        string trimmed = name.Trim();
        string prefix = inLocaleFolder ? "patch-" + locale + "-" : "patch-";
        string examples = Tr.T("PATCH_NAME.EXAMPLES", ("first", prefix + "2.MPQ"), ("second", prefix + "9.MPQ"),
                               ("third", prefix + "A.MPQ"), ("fourth", prefix + "Z.MPQ"));
        if (trimmed.Length == 0)
            return Tr.T("PATCH_NAME.EMPTY", ("examples", examples));
        if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || trimmed.Contains('/') ||
            trimmed.Contains('\\'))
            return Tr.T("PATCH_NAME.NOT_A_FILE_NAME", ("name", trimmed));
        if (!trimmed.EndsWith(EXTENSION, StringComparison.OrdinalIgnoreCase))
            return Tr.T("PATCH_NAME.NOT_MPQ", ("examples", examples));
        string stem = trimmed[..^EXTENSION.Length];
        string? archiveLocale = inLocaleFolder ? locale : null;
        int priority = ClientArchives.Priority(stem, archiveLocale);
        int firstPatch = ClientArchives.Priority(inLocaleFolder ? "patch-" + locale : "patch", archiveLocale);
        if (priority < 0)
            return inLocaleFolder
                       ? Tr.T("PATCH_NAME.NEVER_LOADED_LOCALE", ("name", trimmed), ("locale", locale),
                              ("examples", examples))
                       : Tr.T("PATCH_NAME.NEVER_LOADED", ("name", trimmed), ("examples", examples));
        if (priority < firstPatch)
            return Tr.T("PATCH_NAME.CLIENT_ARCHIVE", ("name", trimmed));
        return null;
    }

    // Archives the client reads after the patch that have some of these files, such as DBFilesClient\Spell.dbc
    public static List<LaterCopy> LaterCopies(string dataFolder, string locale, string patchPath,
                                              IEnumerable<string> dbcFiles)
    {
        List<LaterCopy> later = new List<LaterCopy>();
        if (!Directory.Exists(dataFolder))
            return later;
        string localeFolder = Path.GetFullPath(Path.Combine(dataFolder, locale));
        int ours = PriorityOf(patchPath, localeFolder, locale);
        if (ours < 0)
            return later;
        List<string> names = dbcFiles.Select(file => ClientArchives.DBC_FOLDER + "\\" + file).ToList();
        using ClientArchives archives = ClientArchives.Open(dataFolder, locale, skip: patchPath);
        foreach (MpqArchive archive in archives.Archives)
        {
            if (PriorityOf(archive.Path, localeFolder, locale) <= ours)
                continue;
            List<string> found = names.Where(archive.Contains).Select(FileName).ToList();
            if (found.Count > 0)
                later.Add(new LaterCopy(archive.Path, found));
        }

        return later;
    }

    // Files an existing patch at that path holds that writing these .dbc files over it would lose
    public static List<string> LostFiles(string patchPath, IEnumerable<string> dbcFiles)
    {
        if (!File.Exists(patchPath))
            return new List<string>();
        HashSet<string> kept = new HashSet<string>(dbcFiles.Select(file => ClientArchives.DBC_FOLDER + "\\" + file),
                                                   StringComparer.OrdinalIgnoreCase)
        {
            MpqArchive.LIST_FILE, ATTRIBUTES_FILE, SIGNATURE_FILE
        };
        try
        {
            using MpqArchive archive = MpqArchive.Open(patchPath);
            return archive.ListFiles().Where(name => !kept.Contains(name)).ToList();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or
                                              UnauthorizedAccessException)
        {
            return new List<string>();
        }
    }

    // The last-loading patch name that nothing hides and that holds nothing else yet, or null when none is free
    public static (string Name, bool InLocaleFolder)? SuggestName(string dataFolder, string locale,
                                                                  IReadOnlyCollection<string> dbcFiles)
    {
        if (!Directory.Exists(dataFolder))
            return null;
        // The folder the client reads last comes first (Data for English clients), latest letter first
        IEnumerable<(string Name, bool InLocale)> data =
            SuffixesLastFirst().Select(suffix => ("patch-" + suffix + ".MPQ", false));
        IEnumerable<(string Name, bool InLocale)> localeFolder =
            SuffixesLastFirst().Select(suffix => ("patch-" + locale + "-" + suffix + ".MPQ", true));
        IEnumerable<(string Name, bool InLocale)> candidates = ClientArchives.IsEnglish(locale)
                                                                   ? data.Concat(localeFolder)
                                                                   : localeFolder.Concat(data);
        foreach ((string name, bool inLocale) in candidates)
        {
            string path = Path.Combine(inLocale ? Path.Combine(dataFolder, locale) : dataFolder, name);
            if (LostFiles(path, dbcFiles).Count == 0 && LaterCopies(dataFolder, locale, path, dbcFiles).Count == 0)
                return (name, inLocale);
        }

        return null;
    }

    private static IEnumerable<string> SuffixesLastFirst()
    {
        for (char letter = 'Z'; letter >= 'A'; --letter)
            yield return letter.ToString();
        for (char digit = '9'; digit >= '4'; --digit)
            yield return digit.ToString();
    }

    private static int PriorityOf(string path, string localeFolder, string locale)
    {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
        bool inLocale = string.Equals(folder, localeFolder, StringComparison.OrdinalIgnoreCase);
        return ClientArchives.LoadOrder(Path.GetFileNameWithoutExtension(path), inLocale ? locale : null, locale);
    }

    // MPQ names use backslashes, which Path.GetFileName doesn't split on Linux or macOS
    private static string FileName(string path)
    {
        return path[(path.LastIndexOf('\\') + 1)..];
    }
}
