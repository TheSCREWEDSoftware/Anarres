using System.Text.RegularExpressions;

namespace Anarres.Core.Settings;

public enum ReleaseLineKind
{
    Text,
    Heading,
    New,
    Added,
    Improved,
    Fixed,
    Changed,
    Removed
}

// One line of a release's notes: a heading, or a change with what kind of change it is
public sealed record ReleaseLine(ReleaseLineKind Kind, string Text);

// A piece of a line: plain text, or a link such as #123 to the issue or pull request
public sealed record ReleasePiece(string Text, string? Link);

// Reads a GitHub release's text: "Added: …" lines, commit titles such as "feat(UI): …" and GitHub's own notes
public static partial class ReleaseNotes
{
    [GeneratedRegex(@"^\s*Mandatory:\s*yes\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex MandatoryLine();

    [GeneratedRegex(@"^(?<kind>Added|New|Improved|Fixed|Changed|Removed)\s*:\s*(?<text>.+)$",
                    RegexOptions.IgnoreCase)]
    private static partial Regex KindLine();

    [GeneratedRegex(@"^(?<type>feat|fix|perf|refactor|docs|chore|test|style|build|ci)(\([^)]*\))?!?:\s*(?<text>.+)$",
                    RegexOptions.IgnoreCase)]
    private static partial Regex CommitTitle();

    [GeneratedRegex(@"https://github\.com/[^/\s]+/[^/\s]+/(?:pull|issues)/(?<number>\d+)")]
    private static partial Regex IssueAddress();

    [GeneratedRegex(@"(?<link>https?://\S+)|(?<issue>#\d+)|(?<user>@[A-Za-z0-9-]+)")]
    private static partial Regex Linkable();

    public static bool IsMandatory(string body)
    {
        return MandatoryLine().IsMatch(body);
    }

    // The lines worth showing, the Mandatory line left out as it shows as a badge instead
    public static List<ReleaseLine> Parse(string body)
    {
        List<ReleaseLine> lines = new List<ReleaseLine>();
        foreach (string raw in body.Replace("\r", string.Empty).Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || MandatoryLine().IsMatch(line) || line.StartsWith("<!--", StringComparison.Ordinal))
                continue;
            if (line.StartsWith('#'))
            {
                lines.Add(new ReleaseLine(ReleaseLineKind.Heading, line.TrimStart('#').Trim()));
                continue;
            }

            if (line.StartsWith("* ", StringComparison.Ordinal) || line.StartsWith("- ", StringComparison.Ordinal))
                line = line[2..].Trim();
            line = IssueAddress().Replace(line, match => "#" + match.Groups["number"].Value)
                                 .Replace("**", string.Empty);
            lines.Add(Classify(line));
        }

        return lines;
    }

    // A line cut into text and links, for showing with the links clickable
    public static List<ReleasePiece> Pieces(string text, string repository)
    {
        List<ReleasePiece> pieces = new List<ReleasePiece>();
        int at = 0;
        foreach (Match match in Linkable().Matches(text))
        {
            if (match.Index > at)
                pieces.Add(new ReleasePiece(text[at..match.Index], null));
            string link = match.Groups["link"].Success ? match.Value
                : match.Groups["issue"].Success ? repository + "/issues/" + match.Value[1..]
                : "https://github.com/" + match.Value[1..];
            pieces.Add(new ReleasePiece(match.Value, link));
            at = match.Index + match.Length;
        }

        if (at < text.Length)
            pieces.Add(new ReleasePiece(text[at..], null));
        return pieces;
    }

    private static ReleaseLine Classify(string line)
    {
        Match kind = KindLine().Match(line);
        if (kind.Success && Enum.TryParse(kind.Groups["kind"].Value, true, out ReleaseLineKind named))
            return new ReleaseLine(named, kind.Groups["text"].Value.Trim());

        Match commit = CommitTitle().Match(line);
        if (!commit.Success)
            return new ReleaseLine(ReleaseLineKind.Text, line);
        ReleaseLineKind type = commit.Groups["type"].Value.ToLowerInvariant() switch
        {
            "feat" => ReleaseLineKind.New,
            "fix" => ReleaseLineKind.Fixed,
            "perf" or "refactor" => ReleaseLineKind.Improved,
            _ => ReleaseLineKind.Changed
        };
        return new ReleaseLine(type, commit.Groups["text"].Value.Trim());
    }
}
