using Anarres.Core.Dbc;
using Anarres.Core.Localization;
using Anarres.Core.Settings;
using Anarres.Core.Spells;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Anarres.App;

// The log book: spells opened lately and pinned ones, with back and forward (Alt+arrows or the mouse's side buttons)
public sealed partial class SpellEditorView
{
    private const double ICON_SIZE = 20;
    private readonly Button _backButton = NavigationButton(back: true);
    private readonly Button _forwardButton = NavigationButton(back: false);
    private readonly Button _logButton = new Button { Content = Tr.T("SPELL_EDITOR.LOG_BOOK") };
    private SpellLogBook _logBook = new SpellLogBook();
    private bool _logBookLoaded;
    // Set while going back or forward, so the step isn't recorded as a new visit
    private bool _navigating;

    private Control BuildNavigation()
    {
        ToolTip.SetTip(_backButton, Tr.T("SPELL_EDITOR.BACK"));
        ToolTip.SetTip(_forwardButton, Tr.T("SPELL_EDITOR.FORWARD"));
        ToolTip.SetTip(_logButton, Tr.T("SPELL_EDITOR.LOG_BOOK_TIP"));
        _backButton.Click += (_, _) => Go(back: true);
        _forwardButton.Click += (_, _) => Go(back: false);
        // Built afresh each time, as pins and the recent list change between openings
        _logButton.Click += (_, _) =>
        {
            MenuFlyout book = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
            FillLogBook(book);
            book.ShowAt(_logButton);
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Left or Key.Right))
                return;
            e.Handled = true;
            Go(back: e.Key == Key.Left);
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            PointerPointProperties pressed = e.GetCurrentPoint(this).Properties;
            if (!pressed.IsXButton1Pressed && !pressed.IsXButton2Pressed)
                return;
            e.Handled = true;
            Go(back: pressed.IsXButton1Pressed);
        }, RoutingStrategies.Tunnel);
        UpdateNavigation();
        StackPanel buttons = Ui.Horizontal(_backButton, _forwardButton);
        buttons.Spacing = 2;
        buttons.VerticalAlignment = VerticalAlignment.Center;
        buttons.Margin = new Thickness(0, 0, 10, 0);
        return buttons;
    }

    // Saved in options.json, so pins and the recent list are there next time
    public void RememberLogBook(AppOptions options)
    {
        options.RecentSpells = _logBook.Recent.ToList();
        options.PinnedSpells = _logBook.Pinned.ToList();
    }

    private void LoadLogBook(AppOptions options)
    {
        if (_logBookLoaded)
            return;
        _logBookLoaded = true;
        _logBook = new SpellLogBook(options.RecentSpells, options.PinnedSpells);
    }

    // Called once a spell is shown: one picked in the list or from a link is a visit
    private void LogVisit(uint id)
    {
        if (!_navigating)
            _logBook.Visit(id);
        UpdateNavigation();
    }

    private void Go(bool back)
    {
        if (_spells == null)
            return;
        DbcTable spells = _spells;
        uint? id = back ? _logBook.Back(spell => Find(spells, spell) >= 0)
                        : _logBook.Forward(spell => Find(spells, spell) >= 0);
        if (id is { } step)
        {
            _navigating = true;
            try
            {
                Select(step);
            }
            finally
            {
                _navigating = false;
            }
        }

        UpdateNavigation();
    }

    private void UpdateNavigation()
    {
        _backButton.IsEnabled = _logBook.CanGoBack;
        _forwardButton.IsEnabled = _logBook.CanGoForward;
    }

    // Pin or unpin the shown spell, the pinned ones, then the ones opened lately
    private void FillLogBook(MenuFlyout menu)
    {
        menu.Items.Clear();
        if (CurrentSpellId is { } current)
        {
            string key = _logBook.IsPinned(current) ? "SPELL_EDITOR.UNPIN" : "SPELL_EDITOR.PIN";
            menu.Items.Add(Item(Tr.T(key, ("name", ChipLook(current).Name)), () =>
            {
                _logBook.TogglePin(current);
                return Task.CompletedTask;
            }));
        }

        AddSpells(menu, Tr.T("SPELL_EDITOR.PINNED"), _logBook.Pinned);
        List<uint> recent = _logBook.Recent.Where(id => !_logBook.IsPinned(id)).ToList();
        AddSpells(menu, Tr.T("SPELL_EDITOR.RECENT"), recent);
        if (recent.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Tr.T("SPELL_EDITOR.CLEAR_RECENT"), () =>
            {
                _logBook.ClearRecent();
                return Task.CompletedTask;
            }));
        }

        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = Tr.T("SPELL_EDITOR.LOG_BOOK_EMPTY"), IsEnabled = false });
    }

    private void AddSpells(MenuFlyout menu, string title, IReadOnlyList<uint> spells)
    {
        if (spells.Count == 0)
            return;
        if (menu.Items.Count > 0)
            menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = title, IsEnabled = false });
        foreach (uint id in spells)
        {
            SpellLook look = ChipLook(id);
            MenuItem item = Item(look.Name + "  ·  " + id, () =>
            {
                Select(id);
                return Task.CompletedTask;
            });
            if (look.Icon != null)
                item.Icon = new Image { Source = look.Icon, Width = ICON_SIZE, Height = ICON_SIZE };
            menu.Items.Add(item);
        }
    }

    // A thick arrow, drawn so it looks the same with every font
    private static Button NavigationButton(bool back)
    {
        Avalonia.Controls.Shapes.Path arrow = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(back ? "M 8,2 L 2,8 L 8,14 M 2,8 L 15,8" : "M 9,2 L 15,8 L 9,14 M 15,8 L 2,8"),
            StrokeThickness = 2.4,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = 17,
            Height = 16,
            Stretch = Stretch.None
        };
        Ui.Themed(arrow, Avalonia.Controls.Shapes.Shape.StrokeProperty, ThemeColours.TEXT);
        return new Button { Content = arrow, Padding = new Thickness(7, 5) };
    }
}
