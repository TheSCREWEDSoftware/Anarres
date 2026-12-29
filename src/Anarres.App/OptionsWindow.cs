using System.Globalization;
using Anarres.Core.Localization;
using Anarres.Core.Settings;
using Anarres.Core.Spells;
using Anarres.Core.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Anarres.App;

// How Anarres looks and behaves; Save closes with the new options, Cancel with null
public sealed class OptionsWindow : Window
{
    public static readonly string Appearance = Tr.T("OPTIONS.APPEARANCE");
    public static readonly string Integrations = Tr.T("OPTIONS.INTEGRATIONS");
    public static readonly string Spells = Tr.T("OPTIONS.SPELL_EDITOR");
    public static readonly string Tables = Tr.T("OPTIONS.DBC_EDITOR");
    public static readonly string General = Tr.T("OPTIONS.GENERAL");
    public static readonly string Localisation = Tr.T("OPTIONS.SECTION_LANGUAGE");

    private const double WINDOW_WIDTH = 860;
    private const double WINDOW_HEIGHT = 640;
    private const double SIDEBAR_WIDTH = 170;

    private static readonly string[] Sections = { Appearance, Localisation, Integrations, Spells, Tables, General };
    private static readonly string[] LookNames = { Tr.T("OPTIONS.SYSTEM"), Tr.T("OPTIONS.DARK"),
                                                  Tr.T("OPTIONS.LIGHT") };
    private static readonly string[] StartNames = { Tr.T("OPTIONS.EDITOR_USED_LAST"), Tr.T("OPTIONS.SPELL_EDITOR"),
                                                   Tr.T("OPTIONS.DBC_EDITOR") };

    private readonly AppOptions _options;
    private readonly ThemeStore _themeStore = ThemeStore.Default;
    private readonly ListBox _sections = new ListBox { Width = SIDEBAR_WIDTH };
    private readonly ContentControl _page = new ContentControl();
    private readonly Dictionary<string, Control> _pages = new Dictionary<string, Control>();

    private readonly ComboBox _look = new ComboBox { ItemsSource = LookNames, Width = 180 };
    private readonly ComboBox _colours = new ComboBox { Width = 380 };
    private readonly ThemePreview _preview = new ThemePreview { Margin = new Thickness(0, 8, 0, 0) };
    private readonly ComboBox _fontSize = new ComboBox { Width = 120 };
    private readonly ComboBox _font = new ComboBox { Width = 260 };
    private readonly ComboBox _themeSize = new ComboBox { Width = 200 };
    private readonly ComboBox _themeFont = new ComboBox { Width = 260 };
    private readonly TextBlock _themeTextTitle = new TextBlock { FontWeight = Avalonia.Media.FontWeight.SemiBold };
    private Dictionary<string, ThemeText> _themeText = new Dictionary<string, ThemeText>();
    private List<string> _fonts = new List<string>();
    private string? _textTheme;
    private readonly Dictionary<string, ScrollViewer> _scrollers = new Dictionary<string, ScrollViewer>();
    private readonly ComboBox _gridFontSize = new ComboBox { Width = 120 };
    private readonly ComboBox _locale = new ComboBox { ItemsSource = SpellRecord.ClientLocales, Width = 120 };
    private readonly CheckBox _rank = new CheckBox { Content = Tr.T("OPTIONS.SHOW_RANK_BESIDE_EACH") };
    private readonly ComboBox _listLayout = new ComboBox
    {
        ItemsSource = new[] { Tr.T("OPTIONS.NORMAL_ICONS_CARD_HOVER"), Tr.T("OPTIONS.COMPACT_ONE_LINE_PER") },
        Width = 300
    };
    private readonly CheckBox _preview2 = new CheckBox { Content = Tr.T("OPTIONS.SHOW_TOOLTIP_BUFF_PREVIEW") };
    private readonly CheckBox _reopen = new CheckBox { Content = Tr.T("OPTIONS.OPEN_LAST_SPELL_AGAIN") };
    private readonly CheckBox _previewTabs = new CheckBox
    {
        Content = Tr.T("OPTIONS.OPEN_TABLES_PREVIEW_TABS")
    };
    private readonly CheckBox _linkedOnly = new CheckBox
    {
        Content = Tr.T("OPTIONS.ONLY_SHOW_TABLES_LINKS")
    };
    private readonly CheckBox _hideEmpty = new CheckBox
    {
        Content = Tr.T("OPTIONS.HIDE_COLUMNS_ZERO_EMPTY")
    };
    private readonly CheckBox _hex = new CheckBox { Content = Tr.T("OPTIONS.SHOW_FLAGS_MASK_ATTRIBUTES") };
    private readonly CheckBox _namesInCells = new CheckBox
    {
        Content = Tr.T("OPTIONS.WRITE_NAMES_BESIDE_VALUES")
    };
    private readonly ComboBox _start = new ComboBox { ItemsSource = StartNames, Width = 240 };
    private readonly CheckBox _confirm = new CheckBox { Content = Tr.T("OPTIONS.ASK_BEFORE_DELETING_SPELLS") };
    private static readonly string[] CloseNames =
    {
        Tr.T("OPTIONS.EXIT_ANARRES_COMPLETELY"), Tr.T("OPTIONS.MINIMISE_ANARRES_SYSTEM_TRAY")
    };

    private readonly ComboBox _onClose = new ComboBox { ItemsSource = CloseNames, Width = 300 };
    private readonly CheckBox _confirmExit = new CheckBox { Content = Tr.T("OPTIONS.ASK_BEFORE_EXITING") };
    private readonly CheckBox _showSetup = new CheckBox { Content = Tr.T("OPTIONS.SHOW_SETUP_QUESTIONS_WHEN") };
    private readonly CheckBox _checkUpdates = new CheckBox
    {
        Content = Tr.T("UPDATES.OPTION", ("app", "Anarres"))
    };
    private readonly CheckBox _confirmApply = new CheckBox { Content = Tr.T("OPTIONS.SHOW_WHAT_APPLY_WILL") };
    private readonly ComboBox _undo = new ComboBox { Width = 120 };
    private readonly CheckBox _window = new CheckBox { Content = Tr.T("OPTIONS.REMEMBER_WINDOW_SIZE_POSITION") };
    private readonly ProgramPicker _editor = new ProgramPicker(ExternalTools.EditorNames);
    private readonly ProgramPicker _sqlTool = new ProgramPicker(ExternalTools.SqlToolNames);
    private readonly CheckBox _openSql = new CheckBox
    {
        Content = Tr.T("OPTIONS.OPEN_SQL_FILES_TEXT")
    };
    private readonly CheckBox _cache = new CheckBox
    {
        Content = Tr.T("OPTIONS.KEEP_BIG_TABLES_SUCH")
    };
    private readonly TextBlock _cacheSize = new TextBlock
    {
        Classes = { "hint" },
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly ComboBox _language = new ComboBox { Width = 300 };
    private readonly TextBlock _translatedBy = new TextBlock
    {
        Classes = { "hint" },
        TextWrapping = Avalonia.Media.TextWrapping.Wrap
    };
    private Dictionary<string, Theme> _listedThemes = new Dictionary<string, Theme>(StringComparer.OrdinalIgnoreCase);

    public OptionsWindow(AppOptions options, string? section = null)
    {
        _options = options.Copy();
        Title = Tr.T("OPTIONS.OPTIONS");
        Width = WINDOW_WIDTH;
        Height = WINDOW_HEIGHT;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _look.SelectedIndex = (int)_options.Look;
        _fontSize.ItemsSource = AppOptions.FontSizes.Select(Size).ToList();
        _fontSize.SelectedIndex = Math.Max(0, Array.IndexOf(AppOptions.FontSizes, _options.FontSize));
        _themeText = _options.ThemeText.ToDictionary(entry => entry.Key,
                                                     entry => new ThemeText
                                                     {
                                                         FontSize = entry.Value.FontSize,
                                                         FontFamily = entry.Value.FontFamily
                                                     }, StringComparer.OrdinalIgnoreCase);
        _fonts = SystemFonts();
        _font.ItemsSource = new[] { SystemFont }.Concat(_fonts).ToList();
        _font.SelectedIndex = Math.Max(0, _fonts.IndexOf(_options.FontFamily) + 1);
        _themeSize.ItemsSource = new[] { SameForAll }.Concat(AppOptions.FontSizes.Select(Size)).ToList();
        _themeFont.ItemsSource = new[] { SameForAll }.Concat(_fonts).ToList();
        _gridFontSize.ItemsSource = AppOptions.GridFontSizes.Select(Size).ToList();
        _gridFontSize.SelectedIndex = Math.Max(0, Array.IndexOf(AppOptions.GridFontSizes, _options.GridFontSize));
        _locale.SelectedItem = SpellRecord.ClientLocales.Contains(_options.DisplayLocale) ? _options.DisplayLocale
                                                                                    : SpellRecord.ENGLISH;
        _rank.IsChecked = _options.ShowRankInList;
        _listLayout.SelectedIndex = (int)_options.ListLayout;
        _preview2.IsChecked = _options.ShowTooltipPreview;
        _reopen.IsChecked = _options.ReopenLastSpell;
        _hideEmpty.IsChecked = _options.HideEmptyColumns;
        _previewTabs.IsChecked = _options.PreviewTabs;
        _linkedOnly.IsChecked = _options.LinkedTablesOnly;
        _hex.IsChecked = _options.FlagsInHex;
        _namesInCells.IsChecked = _options.NamesInCells;
        _start.SelectedIndex = (int)_options.StartIn;
        _confirm.IsChecked = _options.ConfirmDeletes;
        _confirmApply.IsChecked = _options.ConfirmApply;
        _onClose.SelectedIndex = (int)_options.OnClose;
        _confirmExit.IsChecked = _options.ConfirmExit;
        _showSetup.IsChecked = _options.ShowSetup;
        _checkUpdates.IsChecked = _options.CheckForUpdates;
        _undo.ItemsSource = AppOptions.UndoSteps.Select(steps => steps.ToString("N0", CultureInfo.InvariantCulture))
                                      .ToList();
        _undo.SelectedIndex = Math.Max(0, Array.IndexOf(AppOptions.UndoSteps, _options.MaxUndoSteps));
        _window.IsChecked = _options.RememberWindow;
        _cache.IsChecked = _options.KeepTableCache;
        ShowCacheSize();

        _pages[Appearance] = AppearancePage();
        _pages[Localisation] = LanguagePage();
        _pages[Spells] = Page(Ui.Title(Tr.T("OPTIONS.SPELL_EDITOR")),
                              Ui.Row(Tr.T("OPTIONS.LANGUAGE"), _locale),
                              Ui.Hint(Tr.T("OPTIONS.NAMES_RANKS_HEADING_TOOLTIP")),
                              Ui.Row(Tr.T("OPTIONS.SPELL_LIST"), _listLayout), _rank, _preview2, _reopen);
        _pages[Tables] = Page(Ui.Title(Tr.T("OPTIONS.DBC_EDITOR")),
                              Ui.Row(Tr.T("OPTIONS.GRID_TEXT_SIZE"), _gridFontSize),
                              _previewTabs, _linkedOnly, _hideEmpty, _hex, _namesInCells,
                              Ui.Hint(Tr.T("OPTIONS.HEX_ONLY_HOW_GRID")));
        _editor.Use(_options.TextEditor);
        _sqlTool.Use(_options.SqlTool);
        _openSql.IsChecked = _options.OpenSqlAfterSaving;
        _pages[Integrations] = Page(Ui.Title(Tr.T("OPTIONS.TEXT_EDITOR")),
                                    _editor,
                                    _openSql,
                                    Ui.Hint(Tr.T("OPTIONS.SQL_CSV_FILES_ANARRES")),
                                    Ui.Title(Tr.T("OPTIONS.SQL_TOOL")),
                                    _sqlTool,
                                    Ui.Hint(Tr.T("OPTIONS.TOOLS_OPEN_PROJECT_SQL")));
        _pages[General] = Page(Ui.Title(Tr.T("OPTIONS.GENERAL")),
                               Ui.Row(Tr.T("OPTIONS.START"), _start),
                               _confirm,
                               _confirmApply,
                               Ui.Row(Tr.T("OPTIONS.UNDO_STEPS_PER_TABLE"), _undo),
                               _window,
                               Ui.Row(Tr.T("OPTIONS.WHEN_CLICKING_X"), _onClose),
                               _confirmExit,
                               _showSetup,
                               _checkUpdates,
                               Ui.Title(Tr.T("OPTIONS.LOADING")),
                               _cache,
                               Ui.Hint(Tr.T("OPTIONS.COPY_EACH_BIG_TABLE")),
                               Ui.Horizontal(Ui.Button(Tr.T("OPTIONS.CLEAR_COPIES"), ClearCache), _cacheSize));

        _sections.ItemsSource = Sections;
        _sections.SelectionChanged += (_, _) =>
        {
            if (_sections.SelectedItem is not string name)
                return;
            // One scroll area per page, made once; a new one each time found the page still in the old one (blank)
            if (!_scrollers.TryGetValue(name, out ScrollViewer? scroller))
            {
                scroller = new ScrollViewer
                {
                    Content = _pages[name],
                    Padding = new Thickness(16, 0, 16, 0),
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
                };
                _scrollers[name] = scroller;
            }

            _page.Content = scroller;
        };
        // A page that fails while it's laid out or drawn says why, instead of staying blank
        DispatcherUnhandledExceptionEventHandler failed = (_, e) => ShowFailure(e.Exception);
        Dispatcher.UIThread.UnhandledException += failed;
        Closed += (_, _) => Dispatcher.UIThread.UnhandledException -= failed;
        _sections.SelectedItem = section != null && Sections.Contains(section) ? section : Appearance;

        Button save = new Button { Content = Tr.T("COMMON.SAVE"), IsDefault = true, Classes = { "accent" } };
        Button cancel = new Button { Content = Tr.T("COMMON.CANCEL"), IsCancel = true };
        save.Click += (_, _) => Close(Build());
        cancel.Click += (_, _) => Close(null);
        StackPanel buttons = Ui.Horizontal(save, cancel);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(16, 10);

        Grid body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(16, 16, 0, 0)
        };
        body.Children.Add(_sections);
        Grid.SetColumn(_page, 1);
        body.Children.Add(_page);
        DockPanel root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(body);
        Content = root;
    }

    private Control AppearancePage()
    {
        ListColours(_options.Colours);
        _look.SelectionChanged += (_, _) => ShowPreview();
        _colours.SelectionChanged += (_, _) =>
        {
            ShowPreview();
            ShowThemeText();
        };
        _colours.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((name, _) =>
        {
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            if (name != null && name != AppOptions.BUILT_IN_COLOURS &&
                _listedThemes.TryGetValue(name, out Theme? theme))
                row.Children.Add(ThemePreview.Swatches(theme));
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            return row;
        });

        Button create = Ui.AsyncButton(Tr.T("OPTIONS.NEW_THEME"), NewThemeAsync);
        Button edit = Ui.AsyncButton(Tr.T("OPTIONS.EDIT_THEME"), EditThemeAsync);
        ToolTip.SetTip(edit, Tr.T("OPTIONS.CHANGE_COLOURS_THEME_CHOSEN"));
        Button folder = Ui.Button(Tr.T("OPTIONS.OPEN_THEMES_FOLDER"), () => SystemShell.Open(_themeStore.Folder));
        ShowPreview();
        ShowThemeText();
        return Page(Ui.Title(Tr.T("OPTIONS.THEME")),
                    Ui.Row(Tr.T("OPTIONS.LOOK"), _look),
                    Ui.Row(Tr.T("OPTIONS.COLOURS"), _colours),
                    _preview,
                    Ui.Horizontal(create, edit, folder),
                    Ui.Hint(Tr.T("OPTIONS.COLOURS_OFFERS_BUILT_COLOURS")),
                    Ui.Title(Tr.T("OPTIONS.TEXT_EVERY_THEME")),
                    Ui.Row(Tr.T("OPTIONS.TEXT_SIZE"), _fontSize),
                    Ui.Row(Tr.T("OPTIONS.FONT"), _font),
                    _themeTextTitle,
                    Ui.Row(Tr.T("OPTIONS.TEXT_SIZE"), _themeSize),
                    Ui.Row(Tr.T("OPTIONS.FONT"), _themeFont),
                    Ui.Horizontal(Ui.Button(Tr.T("OPTIONS.USE_THEME_TEXT_EVERY"), UseThemeTextEverywhere)),
                    Ui.Hint(Tr.T("OPTIONS.THEME_OWN_TEXT", ("all", SameForAll))));
    }

    private static readonly string SystemFont = Tr.T("OPTIONS.SYSTEM_DEFAULT");
    private static readonly string SameForAll = Tr.T("OPTIONS.SAME_EVERY_THEME");

    // Fonts installed on this computer, by name
    private static List<string> SystemFonts()
    {
        try
        {
            return Avalonia.Media.FontManager.Current.SystemFonts.Select(family => family.Name)
                           .Where(name => name.Length > 0)
                           .Distinct(StringComparer.OrdinalIgnoreCase)
                           .Order(StringComparer.OrdinalIgnoreCase)
                           .ToList();
        }
        catch (InvalidOperationException)
        {
            return new List<string>();
        }
    }

    private string ThemeKey => _colours.SelectedItem as string ?? AppOptions.BUILT_IN_COLOURS;

    // Keeps the shown theme's own text choices, then shows the newly chosen theme's
    private void ShowThemeText()
    {
        KeepThemeText();
        _textTheme = ThemeKey;
        _themeTextTitle.Text = Tr.T("OPTIONS.TEXT_THEME_ONLY", ("theme", _textTheme));
        ThemeText? text = _themeText.GetValueOrDefault(_textTheme);
        _themeSize.SelectedIndex = text?.FontSize is { } size
                                       ? Math.Max(0, Array.IndexOf(AppOptions.FontSizes, size) + 1)
                                       : 0;
        _themeFont.SelectedIndex = !string.IsNullOrEmpty(text?.FontFamily)
                                       ? Math.Max(0, _fonts.IndexOf(text.FontFamily) + 1)
                                       : 0;
    }

    private void KeepThemeText()
    {
        if (_textTheme == null)
            return;
        _themeText[_textTheme] = new ThemeText
        {
            FontSize = _themeSize.SelectedIndex > 0 ? AppOptions.FontSizes[_themeSize.SelectedIndex - 1] : null,
            FontFamily = _themeFont.SelectedIndex > 0 ? _fonts[_themeFont.SelectedIndex - 1] : null
        };
    }

    private void UseThemeTextEverywhere()
    {
        if (_themeSize.SelectedIndex > 0)
            _fontSize.SelectedIndex = _themeSize.SelectedIndex - 1;
        if (_themeFont.SelectedIndex > 0)
            _font.SelectedIndex = _themeFont.SelectedIndex;
        _themeText.Clear();
        _textTheme = null;
        ShowThemeText();
    }

    // The system's language first, then every language by its own name; who translated it shows below
    private Control LanguagePage()
    {
        Language system = Languages.FromCulture(CultureInfo.CurrentUICulture);
        List<string> labels = new List<string> { Tr.T("OPTIONS.LANGUAGE_SYSTEM", ("language", system.Label)) };
        labels.AddRange(Languages.All.Select(language => language.Label));
        _language.ItemsSource = labels;
        int index = Languages.All.ToList().FindIndex(language => language.Code == _options.Language);
        _language.SelectedIndex = index + 1;
        _language.SelectionChanged += (_, _) => ShowTranslator();
        ShowTranslator();
        return Page(Ui.Title(Tr.T("OPTIONS.INTERFACE_LANGUAGE")),
                    _language,
                    _translatedBy,
                    Ui.Hint(Tr.T("OPTIONS.LANGUAGE_HINT")));
    }

    private Language ChosenLanguage()
    {
        return _language.SelectedIndex > 0 ? Languages.All[_language.SelectedIndex - 1]
                                           : Languages.FromCulture(CultureInfo.CurrentUICulture);
    }

    // A translation's own credit line, in its own language
    private void ShowTranslator()
    {
        string credit = Tr.Table(ChosenLanguage().Code).Get("LANGUAGE.TRANSLATED_BY") ?? string.Empty;
        _translatedBy.Text = credit;
        _translatedBy.IsVisible = credit.Length > 0;
    }

    private static StackPanel Page(params Control[] controls)
    {
        return Ui.Vertical(8, controls);
    }

    private static string Size(double size)
    {
        return Tr.T("OPTIONS.POINTS", ("size", size.ToString(CultureInfo.InvariantCulture)));
    }

    // Built-in colours first, then the presets, then each theme file, with the given one chosen
    private void ListColours(string? chosen)
    {
        _listedThemes = new Dictionary<string, Theme>(StringComparer.OrdinalIgnoreCase);
        foreach (string preset in ThemePresets.Names)
            _listedThemes[preset] = ThemePresets.Find(preset)!;
        // A file named after a preset is your version of it; Dark and Light files are the built-in colours
        foreach (Theme theme in _themeStore.LoadAll())
        {
            if (theme.Name is not (Anarres.Core.Settings.Theme.DARK or Anarres.Core.Settings.Theme.LIGHT))
                _listedThemes[theme.Name] = theme;
        }
        List<string> names = new List<string> { AppOptions.BUILT_IN_COLOURS };
        names.AddRange(_listedThemes.Keys);
        _colours.ItemsSource = names;
        _colours.SelectedItem = names.FirstOrDefault(name => string.Equals(name, chosen,
                                                                           StringComparison.OrdinalIgnoreCase)) ??
                                AppOptions.BUILT_IN_COLOURS;
    }

    private ThemeBase ChosenBase()
    {
        return _look.SelectedIndex == (int)ThemeLook.Light ? ThemeBase.Light : ThemeBase.Dark;
    }

    private Theme? SelectedTheme()
    {
        return _colours.SelectedItem is string name && _listedThemes.TryGetValue(name, out Theme? theme)
                   ? theme
                   : null;
    }

    private void ShowPreview()
    {
        _preview.Show(SelectedTheme() ?? _themeStore.BuiltIn(ChosenBase()));
    }

    // A new theme starts as a copy of the chosen colours
    private async Task NewThemeAsync()
    {
        string? name = (await Dialogs.PromptAsync(this, Tr.T("OPTIONS.NEW_THEME_NAME"),
                                                  Tr.T("OPTIONS.NAME_THEME")))?.Trim();
        if (string.IsNullOrEmpty(name))
            return;
        bool builtIn = name is Anarres.Core.Settings.Theme.DARK or Anarres.Core.Settings.Theme.LIGHT ||
                       name == AppOptions.BUILT_IN_COLOURS;
        if (builtIn || ThemePresets.IsPreset(name) ||
            _themeStore.Find(name) != null)
        {
            await Dialogs.MessageAsync(this, Tr.T("OPTIONS.NEW_THEME_NAME"),
                                       Tr.T("OPTIONS.THERE_ALREADY_THEME_CALLED", ("name", name)));
            return;
        }

        Theme theme = (SelectedTheme() ?? Anarres.Core.Settings.Theme.BuiltIn(ChosenBase())).Copy(name);
        try
        {
            _themeStore.Save(theme);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await Dialogs.MessageAsync(this, Tr.T("OPTIONS.NEW_THEME_NAME"),
                                       Tr.T("OPTIONS.THEME_COULDN_SAVED", ("exception", exception.Message)));
            return;
        }

        ListColours(name);
        await EditThemeAsync();
    }

    // Edits the chosen theme in place; built-in and ready-made ones are saved as your version of them
    private async Task EditThemeAsync()
    {
        string chosen = _colours.SelectedItem as string ?? AppOptions.BUILT_IN_COLOURS;
        Theme theme;
        string about;
        if (chosen == AppOptions.BUILT_IN_COLOURS)
        {
            theme = _themeStore.BuiltIn(ChosenBase()).Copy(ChosenBase() == ThemeBase.Light
                                                               ? Anarres.Core.Settings.Theme.LIGHT
                                                               : Anarres.Core.Settings.Theme.DARK);
            about = Tr.T("OPTIONS.BUILT_COLOURS_LOOK_ABOVE", ("theme", theme.Name));
        }
        else if (ThemePresets.IsPreset(chosen))
        {
            theme = (_themeStore.Find(chosen) ?? ThemePresets.Find(chosen)!).Copy(chosen);
            about = Tr.T("OPTIONS.READY_MADE_THEME", ("chosen", chosen));
        }
        else if (_themeStore.Find(chosen) is { } custom)
        {
            theme = custom;
            about = Tr.T("OPTIONS.YOUR_THEME", ("chosen", chosen));
        }
        else
        {
            return;
        }

        ThemeEditorWindow editor = new ThemeEditorWindow(theme, _themeStore, about);
        await editor.ShowDialog<bool>(this);
        ListColours(chosen);
        ShowPreview();
    }

    private void ShowFailure(Exception exception)
    {
        string? log = CrashLog.Write(exception, "Options page failed");
        _page.Content = new SelectableTextBlock
        {
            Text = Tr.T("OPTIONS.PAGE_NOT_SHOWN", ("reason", exception.Message)) +
                   (log != null ? "\n\n" + Tr.T("OPTIONS.DETAILS_IN", ("log", log)) : string.Empty),
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Thickness(16, 0)
        };
    }

    private void ShowCacheSize()
    {
        long bytes = new DbcCache(DbcCache.DefaultFolder).SizeBytes();
        _cacheSize.Text = Tr.T("OPTIONS.SIZE_IN_FOLDER",
                               ("size", (bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture)),
                               ("folder", DbcCache.DefaultFolder));
    }

    private void ClearCache()
    {
        try
        {
            new DbcCache(DbcCache.DefaultFolder).Clear();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _cacheSize.Text = Tr.T("OPTIONS.SOME_COPIES_USE_STAYED", ("exception", exception.Message));
            return;
        }

        ShowCacheSize();
    }

    private AppOptions Build()
    {
        AppOptions options = _options.Copy();
        options.TextEditor = _editor.Choice();
        options.SqlTool = _sqlTool.Choice();
        options.OpenSqlAfterSaving = _openSql.IsChecked == true;
        options.Look = (ThemeLook)Math.Max(0, _look.SelectedIndex);
        options.Colours = _colours.SelectedItem as string ?? AppOptions.BUILT_IN_COLOURS;
        options.FontSize = AppOptions.FontSizes[Math.Max(0, _fontSize.SelectedIndex)];
        options.FontFamily = _font.SelectedIndex > 0 ? _fonts[_font.SelectedIndex - 1] : string.Empty;
        KeepThemeText();
        options.ThemeText = _themeText.Where(entry => entry.Value.FontSize != null ||
                                                      !string.IsNullOrEmpty(entry.Value.FontFamily))
                                      .ToDictionary(entry => entry.Key, entry => entry.Value,
                                                    StringComparer.OrdinalIgnoreCase);
        options.GridFontSize = AppOptions.GridFontSizes[Math.Max(0, _gridFontSize.SelectedIndex)];
        options.DisplayLocale = _locale.SelectedItem as string ?? SpellRecord.ENGLISH;
        options.ShowRankInList = _rank.IsChecked == true;
        options.ListLayout = (SpellListLayout)Math.Max(0, _listLayout.SelectedIndex);
        options.ShowTooltipPreview = _preview2.IsChecked == true;
        options.ReopenLastSpell = _reopen.IsChecked == true;
        options.HideEmptyColumns = _hideEmpty.IsChecked == true;
        options.PreviewTabs = _previewTabs.IsChecked == true;
        options.LinkedTablesOnly = _linkedOnly.IsChecked == true;
        options.FlagsInHex = _hex.IsChecked == true;
        options.NamesInCells = _namesInCells.IsChecked == true;
        options.StartIn = (StartEditor)Math.Max(0, _start.SelectedIndex);
        options.ConfirmDeletes = _confirm.IsChecked == true;
        options.ConfirmApply = _confirmApply.IsChecked == true;
        options.OnClose = (CloseAction)Math.Max(0, _onClose.SelectedIndex);
        options.ConfirmExit = _confirmExit.IsChecked == true;
        options.ShowSetup = _showSetup.IsChecked == true;
        options.CheckForUpdates = _checkUpdates.IsChecked == true;
        options.MaxUndoSteps = AppOptions.UndoSteps[Math.Max(0, _undo.SelectedIndex)];
        options.RememberWindow = _window.IsChecked == true;
        options.KeepTableCache = _cache.IsChecked == true;
        options.Language = _language.SelectedIndex > 0 ? Languages.All[_language.SelectedIndex - 1].Code
                                                       : string.Empty;
        return options;
    }
}
