using Anarres.Core.Localization;
using Anarres.Core.Mpq;
using Anarres.Core.Settings;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Anarres.App;

// The client's archives in load order, what .dbc files each has and which it wins, and whether ours is hidden
public sealed class PatchesWindow : Window
{
    private readonly ProjectSettings _settings;
    private readonly StackPanel _list = new StackPanel { Spacing = 6 };
    private readonly TextBlock _summary = new TextBlock { TextWrapping = TextWrapping.Wrap };

    public PatchesWindow(ProjectSettings settings)
    {
        _settings = settings;
        Title = Tr.T("PATCHES.CLIENT_PATCHES");
        Width = 900;
        Height = 660;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Button close = new Button { Content = Tr.T("COMMON.CLOSE"), IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();
        StackPanel buttons = Ui.Horizontal(close);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(20, 10);
        _summary.Margin = new Thickness(20, 16, 20, 8);
        DockPanel root = new DockPanel();
        DockPanel.SetDock(_summary, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(_summary);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = _list, Padding = new Thickness(20, 0) });
        Content = root;
        Opened += async (_, _) => await FillAsync();
    }

    private async Task FillAsync()
    {
        string data = _settings.ClientData();
        if (data.Length == 0 || !Directory.Exists(data))
        {
            _summary.Text = Tr.T("PATCHES.SET_WOW_CLIENT_FOLDER");
            return;
        }

        _summary.Text = Tr.T("PATCHES.READING_CLIENT_ARCHIVES");
        List<PatchArchive> archives;
        try
        {
            archives = await Task.Run(() => ClientPatches.List(data, _settings.Locale, _settings.PatchPath()));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            _summary.Text = Tr.T("PATCHES.CLIENT_ARCHIVES_COULDN_READ", ("reason", exception.Message));
            return;
        }

        List<string> hidden = ClientPatches.Hidden(archives);
        bool hasOurs = archives.Any(archive => archive.IsOurs);
        _summary.Text = Tr.T("PATCHES.ORDER") + "\n" +
                        (!hasOurs ? Tr.T("PATCHES.NOT_BUILT", ("patch", Path.GetFileName(_settings.PatchPath())))
                         : hidden.Count == 0 ? Tr.T("PATCHES.NOTHING_HIDES")
                         : Tr.Count("PATCHES.HIDDEN", hidden.Count, ("files", Words.List(hidden.Take(10)))));
        _list.Children.Clear();
        foreach (PatchArchive archive in archives)
        {
            string title = Path.GetRelativePath(data, archive.Path) +
                           (archive.IsOurs ? "   " + Tr.T("PATCHES.YOUR_PATCH") : string.Empty);
            string files = archive.DbcFiles.Count == 0
                               ? Tr.T("PATCHES.NO_DBC_FILES")
                               : Tr.Count("PATCHES.DBC_FILES", archive.DbcFiles.Count) + ", " +
                                 Tr.Count("PATCHES.USED_FROM_HERE", archive.Wins.Count) +
                                 (archive.Wins.Count > 0 ? ": " + string.Join(", ", archive.Wins.Take(12)) +
                                                           (archive.Wins.Count > 12 ? "..." : string.Empty)
                                                         : string.Empty);
            TextBlock heading = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold };
            if (archive.IsOurs)
                Ui.Themed(heading, TextBlock.ForegroundProperty, Anarres.Core.Settings.ThemeColours.ACCENT);
            _list.Children.Add(Ui.Vertical(2, heading,
                                           new TextBlock { Text = files, Classes = { "hint" },
                                                           TextWrapping = TextWrapping.Wrap }));
        }
    }
}
