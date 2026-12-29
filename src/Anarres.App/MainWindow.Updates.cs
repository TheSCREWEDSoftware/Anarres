using Anarres.Core.Localization;
using Anarres.Core.Settings;
using Avalonia.Controls;
using Avalonia.Media;

namespace Anarres.App;

// At each start Anarres asks GitHub for its releases: a required one has to be installed, a newer one is offered
public sealed partial class MainWindow
{
    // A moment after opening, so the check never slows the start
    private static readonly TimeSpan UPDATE_DELAY = TimeSpan.FromSeconds(5);
    private static readonly HttpClient UpdateHttp = new HttpClient();
    private readonly Button _updateButton = new Button { IsVisible = false, Classes = { "accent" } };
    private List<Release>? _releases;

    private void InitializeUpdates()
    {
        _updateButton.Click += async (_, _) => await ShowReleaseNotesAsync(false);
        Opened += async (_, _) =>
        {
            if (IsTest)
                return;
            await Task.Delay(UPDATE_DELAY);
            await CheckForUpdatesAsync(false);
        };
    }

    // asked: from the Help menu, so the releases always show; at start only a newer or required one does
    private async Task CheckForUpdatesAsync(bool asked)
    {
        List<Release>? releases = await UpdateCheck.ReleasesAsync(UpdateHttp, AppVersion);
        _options.LastUpdateCheck = DateTimeOffset.Now;
        SaveOptions();
        if (releases != null)
            _releases = releases;
        List<Release> newer = UpdateCheck.Newer(_releases ?? new List<Release>(), AppVersion);
        _updateButton.IsVisible = newer.Count > 0 && (asked || _options.CheckForUpdates);
        if (newer.Count > 0)
        {
            _updateButton.Content = Tr.T("UPDATES.OUT", ("app", UpdateCheck.APP), ("version", newer[0].Version));
            ToolTip.SetTip(_updateButton, Tr.T("UPDATES.SEE_WHATS_NEW"));
        }

        // A required version is asked for whatever the option, as this one shouldn't be used any more
        if (newer.Any(release => release.Mandatory))
        {
            await ShowReleaseNotesAsync(true);
            return;
        }

        if (asked)
        {
            await ShowReleaseNotesAsync(false, releases == null);
            return;
        }

        if (newer.Count > 0 && _options.CheckForUpdates && !_options.UpdateNoticeAsked)
            await AskAboutNoticesAsync(newer[0]);
    }

    // The first time a newer version is found: keep telling, or only when Help › Check for updates is used
    private async Task AskAboutNoticesAsync(Release newer)
    {
        Window dialog = Dialogs.CreateWindow(Tr.T("UPDATES.ASK_TITLE"));
        Button keep = new Button { Content = Tr.T("UPDATES.ASK_YES"), IsDefault = true, Classes = { "accent" } };
        Button only = new Button { Content = Tr.T("UPDATES.ASK_NO") };
        keep.Click += (_, _) => dialog.Close(true);
        only.Click += (_, _) => dialog.Close(false);
        TextBlock text = new TextBlock
        {
            Text = Tr.T("UPDATES.ASK_TEXT", ("app", UpdateCheck.APP), ("version", newer.Version)),
            TextWrapping = TextWrapping.Wrap
        };
        dialog.Content = Dialogs.Layout(text, null, keep, only);
        bool? choice = await dialog.ShowDialog<bool?>(this);
        if (choice == null)
            return;
        _options.UpdateNoticeAsked = true;
        _options.CheckForUpdates = choice.Value;
        SaveOptions();
        _updateButton.IsVisible = _options.CheckForUpdates;
    }

    // unreachable: GitHub didn't answer this time, so what was found before is shown with that said
    private async Task ShowReleaseNotesAsync(bool required, bool unreachable = false)
    {
        ReleaseNotesWindow window = new ReleaseNotesWindow(AppVersion, unreachable ? null : _releases,
                                                           _options.LastUpdateCheck, required, OpenPage);
        UpdateChoice choice = await window.ShowDialog<UpdateChoice>(this);
        if (!required)
            return;

        // Update now opens the download; either way this version closes, as it shouldn't be used any more
        if (choice == UpdateChoice.UpdateNow &&
            UpdateCheck.Newer(_releases ?? new List<Release>(), AppVersion).FirstOrDefault() is { } latest)
            OpenPage(latest.Url);
        _exiting = true;
        Close();
    }

    private void OpenPage(string url)
    {
        if (SystemShell.OpenUrl(url) is { } problem)
            SetStatus(problem);
    }

    private void SaveOptions()
    {
        if (!IsTest)
            _options.Save();
    }
}
