using System.Globalization;

namespace Anarres.Core.Localization;

// How a language picks the form of a word for a count, from CLDR's rules for whole numbers
public enum PluralRule
{
    // 1 spell, 2 spells: English, German and Spanish
    OneOther,
    // 0 and 1 take the singular: French
    ZeroOneOther,
    // One form for every count: Korean and Chinese
    Other,
    // 1 and 21, 2-4 and 22-24, the rest: Russian
    Slavic
}

// A language Anarres speaks: its WoW locale, its own name, its English name and the culture for numbers
public sealed record Language(string Code, string NativeName, string EnglishName, string Culture, PluralRule Plural)
{
    // "Deutsch (German)"
    public string Label => NativeName == EnglishName ? NativeName : NativeName + " (" + EnglishName + ")";

    // The forms a language file has to give for a counted text
    public IReadOnlyList<string> Forms => Plural switch
    {
        PluralRule.Other => new[] { "other" },
        PluralRule.Slavic => new[] { "one", "few", "many", "other" },
        _ => new[] { "one", "other" }
    };

    // The form a count takes in this language
    public string FormFor(long count)
    {
        long n = Math.Abs(count);
        long ten = n % 10;
        long hundred = n % 100;
        return Plural switch
        {
            PluralRule.Other => "other",
            PluralRule.ZeroOneOther => n <= 1 ? "one" : "other",
            PluralRule.Slavic => ten == 1 && hundred != 11 ? "one"
                                 : ten is >= 2 and <= 4 && hundred is < 12 or > 14 ? "few" : "many",
            _ => n == 1 ? "one" : "other"
        };
    }
}

// The locales the WoW 3.3.5a client has text for; enGB, enCN and enTW read as English
public static class Languages
{
    public const string ENGLISH = "enUS";

    public static readonly IReadOnlyList<Language> All = new List<Language>
    {
        new Language(ENGLISH, "English", "English", "en-US", PluralRule.OneOther),
        new Language("koKR", "한국어", "Korean", "ko-KR", PluralRule.Other),
        new Language("frFR", "Français", "French", "fr-FR", PluralRule.ZeroOneOther),
        new Language("deDE", "Deutsch", "German", "de-DE", PluralRule.OneOther),
        new Language("zhCN", "简体中文", "Chinese Simplified", "zh-CN", PluralRule.Other),
        new Language("zhTW", "繁體中文", "Chinese Traditional", "zh-TW", PluralRule.Other),
        new Language("esES", "Español (España)", "Spanish (Spain)", "es-ES", PluralRule.OneOther),
        new Language("esMX", "Español (México)", "Spanish (Mexico)", "es-MX", PluralRule.OneOther),
        new Language("ruRU", "Русский", "Russian", "ru-RU", PluralRule.Slavic)
    };

    private static readonly string[] EnglishLocales = { "enGB", "enCN", "enTW" };

    public static Language English => All[0];

    // A language by its WoW locale; the English locales the client also has give English
    public static Language? Find(string? code)
    {
        if (EnglishLocales.Contains(code, StringComparer.OrdinalIgnoreCase))
            return English;
        return All.FirstOrDefault(language => language.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    // The language of the system, such as es-AR as Mexican Spanish; English when it isn't one of these
    public static Language FromCulture(CultureInfo culture)
    {
        for (CultureInfo current = culture; current.Name.Length > 0; current = current.Parent)
        {
            string name = current.Name;
            if (All.FirstOrDefault(language => language.Culture.Equals(name, StringComparison.OrdinalIgnoreCase))
                is { } exact)
                return exact;
            if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                return Find(name.Contains("Hant") || name is "zh-HK" or "zh-MO" ? "zhTW" : "zhCN")!;
            // Spain's Spanish for Spain and plain es; the Americas' for every other country
            if (name.StartsWith("es", StringComparison.OrdinalIgnoreCase))
                return Find(name is "es" or "es-ES" ? "esES" : "esMX")!;
            Language? same = All.FirstOrDefault(language => language.Culture.StartsWith(
                name + "-", StringComparison.OrdinalIgnoreCase));
            if (same != null)
                return same;
        }
        return English;
    }
}
