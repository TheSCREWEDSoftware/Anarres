using System.Text;
using Anarres.Core.Localization;

namespace Anarres.Cli;

// The help in the chosen language, each description wrapped beside its command
internal static class Help
{
    private const int INDENT = 31;
    private const int WIDEST = 120;
    private const int NARROWEST = 60;

    private static readonly (string Syntax, string Key)[] Commands =
    {
        ("list", "LIST"), ("import <folder>", "IMPORT"), ("import-client <Data folder>", "IMPORT_CLIENT"),
        ("edited", "EDITED"), ("diff [old.dbc new.dbc]", "DIFF"), ("export", "EXPORT"), ("apply", "APPLY"),
        ("patch <out.MPQ> <files...>", "PATCH"), ("sql <file> --ids 1,2,...", "SQL_IDS"),
        ("sql <file> --changed", "SQL_CHANGED"), ("todb <database>", "TODB"), ("fromdb <database>", "FROMDB")
    };

    private static readonly (string Syntax, string? Key)[] StoreOptions =
    {
        ("--settings <settings.json>", null), ("--sqlite <project.anarres>", null),
        ("--mysql <host[:port]/database> --user <name> --password <password> [--naming dbc|ac]", null),
        ("--no-cache", "NO_CACHE")
    };

    public static string Text()
    {
        int width = Width();
        StringBuilder help = new StringBuilder();
        help.AppendLine(Tr.T("CLI.HELP.USAGE")).AppendLine();
        help.AppendLine(Tr.T("CLI.HELP.COMMANDS"));
        foreach ((string syntax, string key) in Commands)
            Entry(help, syntax, Tr.T("CLI.HELP." + key), width);
        help.AppendLine();
        foreach (string line in Wrap(Tr.T("CLI.HELP.PATHS"), width))
            help.AppendLine(line);
        help.AppendLine().AppendLine(Tr.T("CLI.HELP.STORE_OPTIONS"));
        foreach ((string syntax, string? key) in StoreOptions)
            Entry(help, syntax, key == null ? string.Empty : Tr.T("CLI.HELP." + key), width);
        return help.ToString();
    }

    // A long syntax gets its own line, with the description under it
    private static void Entry(StringBuilder help, string syntax, string text, int width)
    {
        string start = "  " + syntax;
        List<string> lines = Wrap(text, width - INDENT);
        if (start.Length + 2 > INDENT)
        {
            help.AppendLine(start);
            start = string.Empty;
        }

        if (lines.Count == 0 && start.Length > 0)
            help.AppendLine(start);
        for (int i = 0; i < lines.Count; ++i)
            help.Append((i == 0 ? start : string.Empty).PadRight(INDENT)).AppendLine(lines[i]);
    }

    private static int Width()
    {
        try
        {
            return Console.IsOutputRedirected ? WIDEST : Math.Clamp(Console.WindowWidth - 1, NARROWEST, WIDEST);
        }
        catch (IOException)
        {
            return WIDEST;
        }
    }

    // Words into lines of at most width columns; languages without spaces break anywhere
    private static List<string> Wrap(string text, int width)
    {
        List<string> lines = new List<string>();
        StringBuilder line = new StringBuilder();
        int used = 0;
        void Flush()
        {
            lines.Add(line.ToString());
            line.Clear();
            used = 0;
        }

        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            // A word with Chinese, Japanese or Korean letters goes on and breaks where the line ends
            bool breaksAnywhere = word.Any(letter => Columns(letter) > 1);
            if (used > 0 && !breaksAnywhere && used + 1 + Math.Min(Columns(word), width) > width)
                Flush();
            if (used > 0 && used + 1 < width)
            {
                line.Append(' ');
                ++used;
            }
            else if (used > 0)
                Flush();

            foreach (char letter in word)
            {
                if (used + Columns(letter) > width)
                    Flush();
                line.Append(letter);
                used += Columns(letter);
            }
        }

        if (line.Length > 0)
            lines.Add(line.ToString());
        return lines;
    }

    // Chinese, Japanese and Korean letters take two columns of a terminal
    private static int Columns(string text)
    {
        return text.Sum(Columns);
    }

    private static int Columns(char letter)
    {
        bool wide = letter is >= '\u1100' and <= '\u115F' or >= '\u2E80' and <= '\uA4CF' or >= '\uAC00' and <= '\uD7A3'
                    or >= '\uF900' and <= '\uFAFF' or >= '\uFE30' and <= '\uFE4F' or >= '\uFF00' and <= '\uFF60'
                    or >= '\uFFE0' and <= '\uFFE6';
        return wide ? 2 : 1;
    }
}
