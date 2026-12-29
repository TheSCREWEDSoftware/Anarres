using Anarres.Core.Settings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Anarres.App.Tests;

public static class UpdateWindowTests
{
    // The release notes show each change with its badge; a required release offers Update now and Later
    public static async Task ReleaseNotesAskForARequiredUpdate()
    {
        List<Release> releases = UpdateCheck.Read("[" +
            "{\"tag_name\": \"v9.1.0\", \"html_url\": \"https://x/v9.1.0\"," +
            " \"published_at\": \"2026-12-20T10:00:00Z\"," +
            " \"body\": \"Mandatory: yes\\nFixed: A crash (#9)\"}," +
            "{\"tag_name\": \"v0.1.0\", \"html_url\": \"https://x/v0.1.0\", \"body\": \"Added: Tabs\"}]");
        Window owner = new Window();
        owner.Show();
        ReleaseNotesWindow window = new ReleaseNotesWindow("0.1.0", releases, null, true, _ => { });
        Task<UpdateChoice> shown = window.ShowDialog<UpdateChoice>(owner);
        List<string> texts = window.GetLogicalDescendants().OfType<TextBlock>()
                                   .Select(block => block.Text ?? string.Empty).ToList();
        Assert.True(texts.Contains("Anarres 9.1.0 is required"), "the required release is named");
        Assert.True(texts.Contains("Fixed") && texts.Contains("#9"), "a change shows its badge and link");
        Button later = window.GetLogicalDescendants().OfType<Button>()
                             .First(button => (string?)button.Content == "Later");
        later.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(UpdateChoice.Later, await shown, "Later is what closed it");
        owner.Close();
    }
}
