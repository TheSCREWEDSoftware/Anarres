using Anarres.Core.Localization;
using Anarres.Core.Settings;
using Anarres.Core.Spells;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Anarres.App;

// Small builders for the controls every window repeats, so the layout code stays readable
public static class Ui
{
    public const double LABEL_WIDTH = 170;
    public const double FIELD_WIDTH = 160;
    public const double GAP = 8;

    public static TextBlock Label(string text, double width = LABEL_WIDTH)
    {
        return new TextBlock
        {
            Text = text,
            Width = width,
            Classes = { "label" },
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Left
        };
    }

    public static TextBlock Hint(string text)
    {
        return new TextBlock { Text = text, Classes = { "hint" } };
    }

    public static TextBlock Title(string text)
    {
        return new TextBlock { Text = text, Classes = { "groupTitle" } };
    }

    // A labelled row: the label on the left, then the controls
    public static StackPanel Row(string label, params Control[] controls)
    {
        StackPanel row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = GAP,
            Margin = new Thickness(0, 2)
        };
        row.Children.Add(Label(label));
        foreach (Control control in controls)
            row.Children.Add(control);
        return row;
    }

    // "Importing Spell.dbc (12 of 246, 5%)..."; tableBar and tableText follow each file on its own, for big ones
    public static Progress<(string File, double Done)> Steps(string verb, int total, TextBlock status, ProgressBar bar,
                                                             ProgressBar? tableBar = null, TextBlock? tableText = null)
    {
        int index = 0;
        string last = string.Empty;
        double start = 0;
        return new Progress<(string File, double Done)>(update =>
        {
            // A Progress made off the interface's thread reports on the thread pool: hand the update over
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => Show(update));
                return;
            }

            Show(update);
        });

        void Show((string File, double Done) update)
        {
            bar.Value = update.Done;
            if (update.File.Length == 0)
            {
                ShowTable(tableBar, tableText, false);
                return;
            }

            if (update.File != last)
            {
                last = update.File;
                start = update.Done;
                ++index;
            }

            System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
            string percent = (update.Done * 100).ToString("0", invariant);
            status.Text = Tr.T("UI.STEP", ("verb", verb), ("file", update.File),
                               ("index", Math.Min(index, Math.Max(total, 1))), ("total", total), ("percent", percent));
            if (tableBar == null)
                return;
            // Each file takes an equal share of the whole, so its own part is how far into that share it is
            double part = Math.Clamp((update.Done - start) * Math.Max(total, 1), 0, 1);
            ShowTable(tableBar, tableText, true);
            // Reading and merging the file comes before the first row is saved, with nothing to count
            tableBar.IsIndeterminate = part <= 0;
            tableBar.Value = part;
            if (tableText != null)
                tableText.Text = update.File + (part > 0 ? ": " + (part * 100).ToString("0", invariant) + "%"
                                                         : ": " + Tr.T("UI.READING"));
        }
    }

    private static void ShowTable(ProgressBar? tableBar, TextBlock? tableText, bool show)
    {
        if (tableBar != null)
        {
            tableBar.IsVisible = show;
            if (!show)
                tableBar.IsIndeterminate = false;
        }

        if (tableText != null)
            tableText.IsVisible = show;
    }

    // A small x inside a search box that empties it; shown only while there's text
    public static TextBox Clearable(TextBox box)
    {
        Button clear = new Button
        {
            Content = "x",
            Padding = new Thickness(6, 0),
            Margin = new Thickness(0, 0, 4, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = !string.IsNullOrEmpty(box.Text),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        ToolTip.SetTip(clear, Tr.T("UI.CLEAR"));
        clear.Click += (_, _) =>
        {
            box.Text = string.Empty;
            box.Focus();
        };
        box.TextChanged += (_, _) => clear.IsVisible = !string.IsNullOrEmpty(box.Text);
        box.InnerRightContent = clear;
        return box;
    }

    public const double BADGE_SIZE = 16;

    // A small round "!" that explains a field when hovered, like Keira3's column notes
    public static Control InfoBadge(string tip)
    {
        Border badge = new Border
        {
            Width = BADGE_SIZE,
            Height = BADGE_SIZE,
            CornerRadius = new CornerRadius(BADGE_SIZE / 2),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Help),
            Background = Brushes.Transparent,
            Classes = { "info" },
            Child = Themed(new InfoGlyph(), InfoGlyph.ForegroundProperty, ThemeColours.ACCENT)
        };
        Themed(badge, Border.BorderBrushProperty, ThemeColours.ACCENT);
        ToolTip.SetTip(badge, tip);
        ToolTip.SetShowDelay(badge, 150);
        return badge;
    }

    // Tooltip on the row, plus a badge after its label (or an equal gap, so fields stay lined up)
    public static Control Explained(Control row, string tip, bool described)
    {
        ToolTip.SetTip(row, tip);
        if (row is not StackPanel { Orientation: Orientation.Horizontal } panel || panel.Children.Count == 0 ||
            panel.Children[0] is not TextBlock label || double.IsNaN(label.Width))
            return row;
        label.Width = Math.Max(40, label.Width - BADGE_SIZE - panel.Spacing);
        Control badge = described ? InfoBadge(tip) : new Control { Width = BADGE_SIZE };
        // A label lifted to the top of a tall row takes its badge along, level with the text
        if (label.VerticalAlignment == VerticalAlignment.Top)
        {
            badge.VerticalAlignment = VerticalAlignment.Top;
            badge.Margin = new Thickness(0, label.Margin.Top + 2, 0, 0);
        }

        panel.Children.Insert(1, badge);
        return row;
    }

    // A row for a column, explained by what ColumnDocs knows about it
    public static Control Documented(Control row, string file, string column, string? table = null)
    {
        return Explained(row, ColumnDocs.Tooltip(file, column, table), ColumnDocs.Describe(file, column) != null);
    }

    public static StackPanel Horizontal(params Control[] controls)
    {
        StackPanel panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = GAP };
        foreach (Control control in controls)
            panel.Children.Add(control);
        return panel;
    }

    public static StackPanel Vertical(double spacing, params Control[] controls)
    {
        StackPanel panel = new StackPanel { Spacing = spacing };
        foreach (Control control in controls)
            panel.Children.Add(control);
        return panel;
    }

    // A titled box of fields inside an editor tab
    public static Border Group(string title, params Control[] content)
    {
        StackPanel panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(Title(title));
        foreach (Control control in content)
            panel.Children.Add(control);
        return new Border { Classes = { "group" }, Child = panel };
    }

    // Follows a theme colour, so the control changes with the theme instead of keeping the colour it was made with
    public static T Themed<T>(T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(ThemeBrushes.RESOURCE_PREFIX + key));
        return control;
    }

    public static Border Card(Control child)
    {
        return new Border { Classes = { "card" }, Child = child };
    }

    public static Button Button(string text, Action onClick, bool accent = false)
    {
        Button button = new Button { Content = text };
        if (accent)
            button.Classes.Add("accent");
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Button AsyncButton(string text, Func<Task> onClick, bool accent = false)
    {
        Button button = new Button { Content = text };
        if (accent)
            button.Classes.Add("accent");
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try
            {
                await onClick();
            }
            finally
            {
                button.IsEnabled = true;
            }
        };
        return button;
    }

    // A path box with a Browse button that picks a folder
    public static StackPanel FolderPicker(Window owner, TextBox box, string title)
    {
        box.Width = 420;
        Button browse = new Button { Content = Tr.T("COMMON.BROWSE") };
        browse.Click += async (_, _) =>
        {
            if (await PickFolderAsync(owner, title) is { } folder)
                box.Text = folder;
        };
        return Horizontal(box, browse);
    }

    public static async Task<string?> PickFolderAsync(Window owner, string title)
    {
        IReadOnlyList<IStorageFolder> folders = await owner.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public static async Task<List<string>> PickFilesAsync(Window owner, string title, string typeName,
                                                         string[] patterns, bool many)
    {
        IReadOnlyList<IStorageFile> files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = many,
            FileTypeFilter = new[] { new FilePickerFileType(typeName) { Patterns = patterns } }
        });
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
    }

    public static async Task<string?> SaveFileAsync(Window owner, string title, string suggested, string typeName,
                                                    string extension)
    {
        IStorageFile? file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggested,
            DefaultExtension = extension,
            FileTypeChoices = new[] { new FilePickerFileType(typeName) { Patterns = new[] { "*." + extension } } }
        });
        return file?.TryGetLocalPath();
    }
}
