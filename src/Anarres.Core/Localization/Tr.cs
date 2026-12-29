using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Anarres.Core.Localization;

// The texts of one language file, by key such as "MENU.FILE"; counted texts by "KEY.one", "KEY.other" and so on
public sealed class TextTable
{
    private readonly Dictionary<string, string> _texts;

    private TextTable(Dictionary<string, string> texts)
    {
        _texts = texts;
    }

    public static TextTable Empty { get; } = new TextTable(new Dictionary<string, string>());

    public IReadOnlyDictionary<string, string> Texts => _texts;

    public static TextTable Parse(string json)
    {
        Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.Ordinal);
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        Flatten(document.RootElement, string.Empty, texts);
        return new TextTable(texts);
    }

    public string? Get(string key)
    {
        return _texts.GetValueOrDefault(key);
    }

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string> texts)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                    Flatten(property.Value, prefix.Length == 0 ? property.Name : prefix + "." + property.Name, texts);
                break;
            case JsonValueKind.String:
                texts[prefix] = element.GetString() ?? string.Empty;
                break;
            default:
                throw new JsonException(prefix + " should be text or a group of texts.");
        }
    }
}

// The app's texts in the chosen language: Tr.T("MENU.FILE"), Tr.T("CLI.WROTE", ("path", file))
public static class Tr
{
    private static readonly Dictionary<string, TextTable> Loaded = new Dictionary<string, TextTable>();
    private static readonly object Lock = new object();
    private static TextTable _english = TextTable.Empty;
    private static TextTable _current = TextTable.Empty;

    static Tr()
    {
        Use(null);
    }

    public static Language Current { get; private set; } = Languages.English;

    // How the chosen language writes numbers, such as 1,5 in German
    public static CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;

    // A language by code, or the system's when code is empty or unknown
    public static void Use(string? code)
    {
        Language language = Languages.Find(code) ?? Languages.FromCulture(CultureInfo.CurrentUICulture);
        lock (Lock)
        {
            _english = Table(Languages.ENGLISH);
            _current = Table(language.Code);
            Current = language;
            Culture = CultureFor(language.Culture);
        }
    }

    // The text for key with each {{name}} filled in; English when this language lacks it, the key when both do
    public static string T(string key, params (string Name, object? Value)[] values)
    {
        string text = _current.Get(key) ?? _english.Get(key) ?? key;
        return Fill(text, values);
    }

    // A counted text in the form this language uses for count, with {{count}} filled in
    public static string Count(string key, long count, params (string Name, object? Value)[] values)
    {
        string form = Current.FormFor(count);
        string text = _current.Get(key + "." + form) ?? _current.Get(key + ".other") ??
                      _english.Get(key + "." + Languages.English.FormFor(count)) ?? key;
        // Counts are quantities, so they get the language's thousands separator: 49,839 or 49.839
        return Fill(text, values.Append(("count", count.ToString("N0", Culture))).ToArray());
    }

    // The texts of a language, from an i18n folder beside the program if there is one, else from inside it
    public static TextTable Table(string code)
    {
        lock (Lock)
        {
            if (Loaded.TryGetValue(code, out TextTable? table))
                return table;
            table = Read(code);
            Loaded[code] = table;
            return table;
        }
    }

    // The language files built into the program, by code
    public static IEnumerable<(string Code, string Json)> BuiltIn()
    {
        Assembly assembly = typeof(Tr).Assembly;
        foreach (Language language in Languages.All)
        {
            using Stream? stream = assembly.GetManifestResourceStream("Anarres.Core.i18n." + language.Code + ".json");
            if (stream == null)
                continue;
            using StreamReader reader = new StreamReader(stream, Encoding.UTF8);
            yield return (language.Code, reader.ReadToEnd());
        }
    }

    public static string Fill(string text, IReadOnlyCollection<(string Name, object? Value)> values)
    {
        if (values.Count == 0 || !text.Contains("{{", StringComparison.Ordinal))
            return text;
        StringBuilder result = new StringBuilder(text.Length + 16);
        int at = 0;
        while (at < text.Length)
        {
            int open = text.IndexOf("{{", at, StringComparison.Ordinal);
            int close = open < 0 ? -1 : text.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0)
            {
                result.Append(text, at, text.Length - at);
                break;
            }
            result.Append(text, at, open - at);
            string name = text[(open + 2)..close].Trim();
            (string Name, object? Value) value = values.FirstOrDefault(pair => pair.Name == name);
            result.Append(value.Name == null ? text[open..(close + 2)] : Format(value.Value));
            at = close + 2;
        }
        return result.ToString();
    }

    private static CultureInfo CultureFor(string name)
    {
        try
        {
            return CultureInfo.GetCultureInfo(name, predefinedOnly: true);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    private static string Format(object? value)
    {
        return value switch
        {
            null => string.Empty,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };
    }

    private static TextTable Read(string code)
    {
        try
        {
            string beside = Path.Combine(AppContext.BaseDirectory, "i18n", code + ".json");
            if (File.Exists(beside))
                return TextTable.Parse(File.ReadAllText(beside, Encoding.UTF8));
            foreach ((string builtCode, string json) in BuiltIn())
            {
                if (builtCode == code)
                    return TextTable.Parse(json);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // A broken file leaves the language to English, rather than stopping the program
        }
        return TextTable.Empty;
    }
}
