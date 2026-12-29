using Anarres.Core.Localization;
using Anarres.Core.Settings;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Anarres.App;

// What closing the release notes chose; only a required update offers Update now and Later
public enum UpdateChoice
{
    Closed,
    UpdateNow,
    Later
}

// The releases and what each changed, newest first, with what this version is and whether a newer one waits
public sealed class ReleaseNotesWindow : Window
{
    private const double WINDOW_WIDTH = 760;
    private const double WINDOW_HEIGHT = 640;
    private const double MARGIN = 16;
    private const double BADGE_WIDTH = 76;
    private const byte FAINT_ALPHA = 0x26;

    private readonly Action<string> _open;

    // releases is null when GitHub couldn't be reached; required asks to update before going on
    public ReleaseNotesWindow(string current, IReadOnlyList<Release>? releases, DateTimeOffset? lastChecked,
                              bool required, Action<string> open)
    {
        _open = open;
        string app = UpdateCheck.APP;
        List<Release> newer = releases == null ? new List<Release>() : UpdateCheck.Newer(releases, current);
        Version? installed = UpdateCheck.Parse(current);
        Title = Tr.T("UPDATES.RELEASE_NOTES", ("app", app));
        Width = WINDOW_WIDTH;
        Height = WINDOW_HEIGHT;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ThemeBrushes.Get(ThemeColours.SURFACE);
        ShowInTaskbar = false;

        string status = releases == null ? Tr.T("UPDATES.UNREACHABLE")
            : required ? Tr.T("UPDATES.REQUIRED_TEXT", ("app", app), ("version", newer[0].Version))
            : newer.Count > 0 ? Tr.T("UPDATES.NEWER_OUT", ("app", app), ("version", newer[0].Version),
                                     ("yours", installed?.ToString() ?? current))
            : Tr.T("UPDATES.LATEST", ("yours", installed?.ToString() ?? current));
        StackPanel top = new StackPanel { Margin = new Thickness(MARGIN, MARGIN, MARGIN, 8), Spacing = 2 };
        top.Children.Add(new TextBlock
        {
            Text = required ? Tr.T("UPDATES.REQUIRED_TITLE", ("app", app), ("version", newer[0].Version)) : status,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        if (required)
            top.Children.Add(new TextBlock { Text = status, TextWrapping = TextWrapping.Wrap });
        top.Children.Add(Muted(lastChecked is { } when
                                   ? Tr.T("UPDATES.LAST_CHECKED",
                                        ("when", when.ToLocalTime().ToString("g", Tr.Culture)))
                                   : Tr.T("UPDATES.NEVER_CHECKED")));

        StackPanel list = new StackPanel { Spacing = 12, Margin = new Thickness(MARGIN, 4, MARGIN, MARGIN) };
        foreach (Release release in releases ?? new List<Release>())
            list.Children.Add(ReleaseCard(release, newer.Contains(release), release.Version == installed));

        DockPanel root = new DockPanel();
        Border footer = Footer(required, newer.FirstOrDefault());
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(footer);
        root.Children.Add(top);
        root.Children.Add(new ScrollViewer { Content = list });
        Content = root;
    }

    private Border Footer(bool required, Release? latest)
    {
        StackPanel buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        if (required)
        {
            buttons.Children.Add(Action(Tr.T("UPDATES.UPDATE_NOW"), true, () => Close(UpdateChoice.UpdateNow)));
            buttons.Children.Add(Action(Tr.T("UPDATES.LATER"), false, () => Close(UpdateChoice.Later)));
        }
        else
        {
            if (latest != null)
                buttons.Children.Add(Action(Tr.T("UPDATES.DOWNLOAD", ("version", latest.Version)), true,
                                            () => _open(latest.Url)));
            Button close = Action(Tr.T("COMMON.CLOSE"), latest == null, () => Close(UpdateChoice.Closed));
            close.IsCancel = true;
            buttons.Children.Add(close);
        }

        return new Border
        {
            Background = ThemeBrushes.Get(ThemeColours.BACKGROUND),
            BorderBrush = ThemeBrushes.Get(ThemeColours.BORDER),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(MARGIN, 10),
            Child = buttons
        };
    }

    private static Button Action(string text, bool main, Action click)
    {
        Button button = new Button { Content = text };
        if (main)
            button.Classes.Add("accent");
        button.Click += (_, _) => click();
        return button;
    }

    // A release: its name, badges and date, then its notes
    private Control ReleaseCard(Release release, bool newer, bool installed)
    {
        DockPanel header = new DockPanel();
        if (release.Published is { } published)
        {
            TextBlock date = Muted(published.ToLocalTime().ToString("d MMMM yyyy", Tr.Culture));
            date.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(date, Dock.Right);
            header.Children.Add(date);
        }

        StackPanel title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        title.Children.Add(new TextBlock { Text = release.Name, FontSize = 15, FontWeight = FontWeight.SemiBold });
        if (release.Mandatory)
            title.Children.Add(Badge(Tr.T("UPDATES.BADGE_REQUIRED"), ThemeColours.ERROR));
        if (newer)
            title.Children.Add(Badge(Tr.T("UPDATES.BADGE_NEW"), ThemeColours.ACCENT));
        if (installed)
            title.Children.Add(Badge(Tr.T("UPDATES.BADGE_INSTALLED"), ThemeColours.ADDED));
        header.Children.Add(title);

        StackPanel body = new StackPanel { Spacing = 4 };
        body.Children.Add(header);
        foreach (ReleaseLine line in release.Notes)
            body.Children.Add(Line(line));
        return new Border
        {
            Background = ThemeBrushes.Get(ThemeColours.RAISED),
            BorderBrush = ThemeBrushes.Get(newer ? ThemeColours.ACCENT : ThemeColours.BORDER),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10),
            Child = body
        };
    }

    // A heading, or a change with its kind as a badge and #123 as links
    private Control Line(ReleaseLine line)
    {
        WrapPanel text = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (ReleasePiece piece in ReleaseNotes.Pieces(line.Text, UpdateCheck.REPOSITORY))
            AddPiece(text, piece, line.Kind == ReleaseLineKind.Heading);
        if (line.Kind is ReleaseLineKind.Text or ReleaseLineKind.Heading)
        {
            text.Margin = new Thickness(0, line.Kind == ReleaseLineKind.Heading ? 6 : 0, 0, 0);
            return text;
        }

        (string key, string colour) = line.Kind switch
        {
            ReleaseLineKind.New => ("UPDATES.KIND_NEW", ThemeColours.ACCENT),
            ReleaseLineKind.Added => ("UPDATES.KIND_ADDED", ThemeColours.ADDED),
            ReleaseLineKind.Improved => ("UPDATES.KIND_IMPROVED", ThemeColours.ATTENTION),
            ReleaseLineKind.Fixed => ("UPDATES.KIND_FIXED", ThemeColours.CHANGED),
            ReleaseLineKind.Removed => ("UPDATES.KIND_REMOVED", ThemeColours.ERROR),
            _ => ("UPDATES.KIND_CHANGED", ThemeColours.MUTED_TEXT)
        };
        Border badge = Badge(Tr.T(key), colour);
        badge.MinWidth = BADGE_WIDTH;
        badge.VerticalAlignment = VerticalAlignment.Top;
        badge.Margin = new Thickness(0, 1, 8, 0);
        DockPanel row = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);
        row.Children.Add(text);
        return row;
    }

    // Words one by one so a long line wraps; links open in the browser
    private void AddPiece(WrapPanel panel, ReleasePiece piece, bool heading)
    {
        if (piece.Link is { } link)
        {
            TextBlock linked = new TextBlock
            {
                Text = piece.Text,
                Foreground = ThemeBrushes.Get(ThemeColours.ACCENT),
                TextDecorations = TextDecorations.Underline,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            ToolTip.SetTip(linked, link);
            linked.PointerPressed += (_, _) => _open(link);
            panel.Children.Add(linked);
            return;
        }

        string[] words = piece.Text.Split(' ');
        for (int i = 0; i < words.Length; ++i)
        {
            string word = words[i] + (i < words.Length - 1 ? " " : string.Empty);
            if (word.Length == 0)
                continue;
            panel.Children.Add(new TextBlock
            {
                Text = word,
                FontWeight = heading ? FontWeight.SemiBold : FontWeight.Normal
            });
        }
    }

    private static Border Badge(string text, string colour)
    {
        return new Border
        {
            Background = Faint(colour),
            BorderBrush = ThemeBrushes.Get(colour),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 0),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = ThemeBrushes.Get(colour),
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
    }

    // The colour at low opacity, behind a badge's text
    private static IBrush Faint(string colour)
    {
        Color full = ThemeBrushes.ColourOf(colour);
        return new SolidColorBrush(Color.FromArgb(FAINT_ALPHA, full.R, full.G, full.B));
    }

    private static TextBlock Muted(string text)
    {
        return new TextBlock { Text = text, Foreground = ThemeBrushes.MutedText, FontSize = 12 };
    }
}
