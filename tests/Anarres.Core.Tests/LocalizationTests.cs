using System.Globalization;
using System.Text.RegularExpressions;
using Anarres.Core.Localization;

namespace Anarres.Core.Tests;

// The language files, the plural rules and the keys the code asks for
public static partial class LocalizationTests
{
    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
    private static partial Regex PlaceholderPattern();

    // Keys written out whole in the code, such as "MENU.FILE"
    [GeneratedRegex(@"""([A-Z][A-Z0-9_]+(?:\.[A-Z][A-Za-z0-9_]*)+)""")]
    private static partial Regex KeyPattern();

    private static readonly string[] PluralForms = { "one", "few", "many", "other" };

    public static void PicksTheFormForACount()
    {
        Language russian = Languages.Find("ruRU")!;
        Assert.Equal("one many few many one few many", string.Join(" ", new long[] { 1, 11, 2, 5, 21, 22, 112 }
                         .Select(russian.FormFor)), "Russian");
        Assert.Equal("one", Languages.Find("frFR")!.FormFor(0), "French: 0 is singular");
        Assert.Equal("other", Languages.English.FormFor(0), "English: 0 is plural");
        Assert.Equal("other", Languages.Find("koKR")!.FormFor(1), "Korean has one form");
    }

    public static void FindsTheSystemsLanguage()
    {
        Assert.Equal("zhTW", Languages.FromCulture(CultureInfo.GetCultureInfo("zh-HK")).Code, "Hong Kong");
        Assert.Equal("zhCN", Languages.FromCulture(CultureInfo.GetCultureInfo("zh-SG")).Code, "Singapore");
        Assert.Equal("esES", Languages.FromCulture(CultureInfo.GetCultureInfo("es-ES")).Code, "Spain");
        Assert.Equal("esMX", Languages.FromCulture(CultureInfo.GetCultureInfo("es-AR")).Code, "Argentina");
        Assert.Equal("deDE", Languages.FromCulture(CultureInfo.GetCultureInfo("de-AT")).Code, "Austria");
        Assert.Equal("enUS", Languages.FromCulture(CultureInfo.GetCultureInfo("nl-NL")).Code, "one WoW lacks");
        Assert.Equal("enUS", Languages.Find("enGB")!.Code, "British English is English");
    }

    public static void FillsInPlaceholders()
    {
        Assert.Equal("a 2 {{b}}", Tr.Fill("{{ name }} {{count}} {{b}}", new[] { ("name", (object?)"a"),
                                                                               ("count", 2) }),
                     "known names filled, unknown kept");
        Assert.Equal("3 rows", Tr.Count("CLI.ROWS", 3), "a counted text");
        Assert.Equal("NO.SUCH_KEY", Tr.T("NO.SUCH_KEY"), "a missing key shows itself");
    }

    // Every language has English's texts, the forms its counts need, and the same {{names}}
    public static void LanguageFilesMatchEnglish()
    {
        Dictionary<string, TextTable> tables = Tr.BuiltIn().ToDictionary(file => file.Code,
                                                                          file => TextTable.Parse(file.Json));
        Assert.Equal(Languages.All.Count, tables.Count, "a file for every language");
        TextTable english = tables[Languages.ENGLISH];
        Dictionary<string, string> englishTexts = Texts(english);
        List<string> problems = new List<string>();
        foreach ((string code, TextTable table) in tables.Where(pair => pair.Key != Languages.ENGLISH))
        {
            Language language = Languages.Find(code)!;
            Dictionary<string, string> texts = Texts(table);
            foreach (string key in englishTexts.Keys.Except(texts.Keys))
                problems.Add(code + " lacks " + key);
            foreach (string key in texts.Keys.Except(englishTexts.Keys))
                problems.Add(code + " has " + key + ", which English doesn't");
            foreach (string counted in CountedKeys(english))
            {
                foreach (string form in language.Forms.Where(form => table.Get(counted + "." + form) == null))
                    problems.Add(code + " lacks the " + form + " form of " + counted);
            }

            foreach ((string key, string text) in table.Texts)
                problems.AddRange(Compare(code, key, text, english));
        }

        Assert.True(problems.Count == 0, string.Join("; ", problems.Take(20)));
    }

    // A key the code asks for that English doesn't have would show up as the key itself
    public static void CodeAsksOnlyForKnownKeys()
    {
        if (FindRoot() is not { } root)
            return;
        TextTable english = TextTable.Parse(Tr.BuiltIn().First(file => file.Code == Languages.ENGLISH).Json);
        HashSet<string> counted = CountedKeys(english).ToHashSet();
        List<string> missing = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                                         .Where(path => !path.Contains("obj") && !path.Contains("bin")))
        {
            foreach (Match match in KeyPattern().Matches(File.ReadAllText(file)))
            {
                string key = match.Groups[1].Value;
                if (english.Get(key) == null && !counted.Contains(key))
                    missing.Add(Path.GetFileName(file) + ": " + key);
            }
        }

        Assert.True(missing.Count == 0, "not in enUS.json: " + string.Join(", ", missing.Distinct().Take(20)));
    }

    // The same {{names}}, a menu's access key, and "__" (a plain _ on screen) kept as English has them
    private static IEnumerable<string> Compare(string code, string key, string text, TextTable english)
    {
        // A form English has too is compared with it; few and many with English's other
        string? original = english.Get(key) ?? (IsForm(key) ? english.Get(CountedKey(key) + ".other") : null);
        if (original == null)
            yield break;
        HashSet<string> wanted = Names(original);
        wanted.Remove("count");
        if (!wanted.SetEquals(Names(text).Where(name => name != "count")))
            yield return code + " " + key + " has other {{names}} than English";
        if (key.StartsWith("MENU.", StringComparison.Ordinal) && !HasAccessKey(text))
            yield return code + " " + key + " needs an access key: _ before a letter, as English has";
        if (Regex.Matches(original, "__").Count != Regex.Matches(text, "__").Count)
            yield return code + " " + key + " needs __ where English has it";
    }

    // Plain texts by key; counted texts count as one key each
    private static Dictionary<string, string> Texts(TextTable table)
    {
        Dictionary<string, string> texts = new Dictionary<string, string>();
        foreach ((string key, string text) in table.Texts)
            texts[IsForm(key) ? CountedKey(key) : key] = text;
        return texts;
    }

    private static IEnumerable<string> CountedKeys(TextTable table)
    {
        return table.Texts.Keys.Where(IsForm).Select(CountedKey).Distinct();
    }

    private static bool IsForm(string key)
    {
        return PluralForms.Contains(key[(key.LastIndexOf('.') + 1)..]);
    }

    private static string CountedKey(string key)
    {
        return key[..key.LastIndexOf('.')];
    }

    private static HashSet<string> Names(string text)
    {
        return PlaceholderPattern().Matches(text).Select(match => match.Groups[1].Value).ToHashSet();
    }

    private static bool HasAccessKey(string text)
    {
        for (int i = text.IndexOf('_'); i >= 0 && i < text.Length - 1; i = text.IndexOf('_', i + 1))
        {
            if (char.IsLetterOrDigit(text[i + 1]))
                return true;
        }

        return false;
    }

    private static string? FindRoot()
    {
        DirectoryInfo? folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Anarres.sln")))
            folder = folder.Parent;
        return folder?.FullName;
    }
}
