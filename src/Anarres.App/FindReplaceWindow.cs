using Anarres.Core.Dbc;
using Anarres.Core.Localization;
using Anarres.Core.Spells;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Anarres.App;

// Changes one field on many spells at once, previewed first and applied as one undo step
public sealed class FindReplaceWindow : Window
{
    private const int PREVIEW_ROWS = 200;

    private static readonly (string Label, BulkOperation Operation)[] Operations =
    {
        (Tr.T("FIND_REPLACE.SET_TO"), BulkOperation.Set), (Tr.T("COMMON.ADD"), BulkOperation.Add),
        (Tr.T("FIND_REPLACE.MULTIPLY"), BulkOperation.Multiply),
        (Tr.T("FIND_REPLACE.TURN_BITS"), BulkOperation.TurnBitsOn),
        (Tr.T("FIND_REPLACE.TURN_BITS_OFF"), BulkOperation.TurnBitsOff),
        (Tr.T("FIND_REPLACE.REPLACE_TEXT"), BulkOperation.ReplaceText)
    };

    private readonly DbcTable _spells;
    private readonly TextBox _query = Ui.Clearable(new TextBox
    {
        Watermark = Tr.T("FIND_REPLACE.WHICH_SPELLS_SPELL_LIST"),
        Width = 520
    });
    private readonly AutoCompleteBox _column = new AutoCompleteBox
    {
        Width = 320,
        FilterMode = AutoCompleteFilterMode.ContainsOrdinal,
        Watermark = Tr.T("FIND_REPLACE.COLUMN_SUCH_STARTRECOVERYTIME")
    };
    private readonly ComboBox _operation = new ComboBox { Width = 180 };
    private readonly TextBox _value = new TextBox { Width = 200, Watermark = Tr.T("FIND_REPLACE.VALUE_0X_HEX") };
    private readonly TextBox _replacement = new TextBox { Width = 200, Watermark = Tr.T("FIND_REPLACE.REPLACE") };
    private readonly TextBlock _status = new TextBlock { Classes = { "hint" }, TextWrapping = TextWrapping.Wrap };
    private readonly ListBox _preview = new ListBox();
    private List<BulkChange> _changes = new List<BulkChange>();
    private int _columnIndex = -1;

    public FindReplaceWindow(DbcTable spells, string query)
    {
        _spells = spells;
        Title = Tr.T("FIND_REPLACE.FIND_REPLACE_ACROSS_SPELLS");
        Width = 860;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _query.Text = query;
        _column.ItemsSource = spells.Definition.Columns.Select(column => column.Name).ToList();
        _operation.ItemsSource = Operations.Select(operation => operation.Label).ToList();
        _operation.SelectedIndex = 0;
        _operation.SelectionChanged += (_, _) => _replacement.IsVisible = Chosen() == BulkOperation.ReplaceText;
        _replacement.IsVisible = false;

        Button preview = Ui.Button(Tr.T("FIND_REPLACE.PREVIEW"), Preview);
        Button apply = new Button { Content = Tr.T("COMMON.APPLY"), Classes = { "accent" }, IsDefault = true };
        apply.Click += (_, _) => ApplyChanges();
        Button cancel = new Button { Content = Tr.T("COMMON.CANCEL"), IsCancel = true };
        cancel.Click += (_, _) => Close(0);

        StackPanel top = new StackPanel { Margin = new Thickness(20, 16, 20, 8), Spacing = 6 };
        top.Children.Add(Ui.Row(Tr.T("FIND_REPLACE.SPELLS"), _query));
        top.Children.Add(Ui.Row(Tr.T("FIND_REPLACE.COLUMN"), _column));
        top.Children.Add(Ui.Row(Tr.T("FIND_REPLACE.CHANGE"), _operation, _value, _replacement));
        top.Children.Add(Ui.Horizontal(preview, _status));
        StackPanel buttons = Ui.Horizontal(apply, cancel);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(20, 10);

        DockPanel root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(new Border { Margin = new Thickness(20, 0), Child = _preview });
        Content = root;
    }

    private BulkOperation Chosen()
    {
        return Operations[Math.Max(0, _operation.SelectedIndex)].Operation;
    }

    private void Preview()
    {
        _columnIndex = _spells.Definition.IndexOf((_column.Text ?? string.Empty).Trim());
        if (_columnIndex < 0)
        {
            _status.Text = Tr.T("FIND_REPLACE.CHOOSE_COLUMN_LIST");
            return;
        }

        Func<int, bool> matches = SpellSearch.Build(_spells, (_query.Text ?? string.Empty).Trim());
        List<int> rows = Enumerable.Range(0, _spells.Rows.Count).Where(matches).ToList();
        _changes = BulkEdit.Preview(_spells, rows, _columnIndex, Chosen(), _value.Text ?? string.Empty,
                                    _replacement.Text ?? string.Empty);
        int name = _spells.Definition.IndexOf("Name_Lang_enUS");
        _preview.ItemsSource = _changes.Take(PREVIEW_ROWS)
                                       .Select(change => change.Key + "  " +
                                                         (name >= 0 ? _spells.GetString(change.Row, name) : "") +
                                                         ":   " + change.Old + "  →  " + change.New)
                                       .ToList();
        _status.Text = Tr.Count("FIND_REPLACE.SPELLS_MATCH", rows.Count) + "; " +
                       Tr.Count("FIND_REPLACE.WOULD_CHANGE", _changes.Count) +
                       (_changes.Count > PREVIEW_ROWS ? " " + Tr.T("FIND_REPLACE.FIRST_LISTED", ("rows", PREVIEW_ROWS))
                                                      : string.Empty);
    }

    private void ApplyChanges()
    {
        Preview();
        if (_changes.Count == 0 || _columnIndex < 0)
            return;
        Close(BulkEdit.Apply(_spells, _columnIndex, _changes));
    }
}
