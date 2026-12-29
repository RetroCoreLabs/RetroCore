using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace RetroCore.Desktop.Themes;

/// <summary>
/// Manages the application theme, the only one in the app. Publishes one brush per theme key
/// into Application.Resources.MergedDictionaries and recolours those same brushes when the theme
/// changes. Persists the selected theme ID to disk.
/// </summary>
public sealed class ThemeManager
{
    private static ThemeManager? s_instance;
    public static ThemeManager Instance => s_instance ??= new ThemeManager();

    /// <summary>The app's one dictionary of theme brushes; see <see cref="ApplyTheme"/>.</summary>
    private ResourceDictionary? _currentDictionary;

    /// <summary>The application whose resources hold <see cref="_currentDictionary"/>.</summary>
    private Application? _dictionaryOwner;

    /// <summary>The application RetroFrame's theme manager was last connected to.</summary>
    private Application? _frameOwner;
    private ThemeDefinition _currentTheme;

    /// <summary>The saved theme choice (RetroFrame's line: mode, light theme, dark theme), or null.</summary>
    private string? _savedChoice;

    /// <summary>True while RetroFrame is being told of a theme, so its answer is not taken for a new pick.</summary>
    private bool _tellingFrame;

    // ── MCP Settings ────────────────────────────────────────────────

    /// <summary>
    /// Start the localhost MCP server with the app, so an LLM can drive the CLI. Takes effect on
    /// the next start; use the <c>mcp.start</c> / <c>mcp.stop</c> commands to change it live.
    /// </summary>
    public bool McpEnabled { get; set; }

    /// <summary>
    /// MCP server port (localhost only). This setting is the ONLY source — nothing overrides it.
    /// </summary>
    public int McpPort { get; set; } = 46000;

    // ── Virtual keyboard ────────────────────────────────────────────

    /// <summary>
    /// Told when the "Show key names on hover" choice changes.
    /// </summary>
    /// <param name="show">
    /// True when the drawn keyboard shows each key's name and PC keys on hover.
    /// </param>
    public delegate void KeyNamesOnHoverChangedHandler(bool show);

    /// <summary>
    /// Raised when <see cref="KeyNamesOnHover"/> changes, so an open drawn keyboard follows at once.
    /// </summary>
    public event KeyNamesOnHoverChangedHandler? KeyNamesOnHoverChanged;

    private bool _keyNamesOnHover;

    /// <summary>
    /// Whether the drawn (virtual) keyboard shows, on hover, each key's name on the machine's own
    /// keyboard (such as the 4580 position A49) and the PC keys that press it (key
    /// <c>keyboard-key-names</c>, off by default). Set from the Keyboard menu.
    /// </summary>
    public bool KeyNamesOnHover
    {
        get => _keyNamesOnHover;
        set
        {
            if (_keyNamesOnHover == value) return;
            _keyNamesOnHover = value;
            KeyNamesOnHoverChanged?.Invoke(value);
        }
    }

    // ── Mouse ───────────────────────────────────────────────────────

    /// <summary>
    /// Told when <see cref="MouseTake"/> changes.
    /// </summary>
    /// <param name="take">The new choice.</param>
    public delegate void MouseTakeChangedHandler(RetroCore.Hosting.Machines.Input.MouseTake take);

    /// <summary>
    /// Raised when <see cref="MouseTake"/> changes, so the running machine follows at once.
    /// </summary>
    public event MouseTakeChangedHandler? MouseTakeChanged;

    private RetroCore.Hosting.Machines.Input.MouseTake _mouseTake;

    /// <summary>
    /// When the machine takes the mouse (key <c>mouse-capture</c>, on a click when nothing is saved).
    /// Set in Settings, Machines; <c>mouse.capture</c> changes it for this run only.
    /// </summary>
    public RetroCore.Hosting.Machines.Input.MouseTake MouseTake
    {
        get => _mouseTake;
        set
        {
            if (_mouseTake == value) return;
            _mouseTake = value;
            MouseTakeChanged?.Invoke(value);
        }
    }

    // ── Run speed ───────────────────────────────────────────────────

    /// <summary>
    /// Run the machine as fast as the host can instead of at its rated clock (key
    /// <c>full-speed</c>). The Machine menu's "Full speed" item and the <c>--full-speed</c>
    /// start flag set it too; <c>machine.speed</c> changes it for this run only.
    /// </summary>
    public bool FullSpeed { get; set; }

    /// <summary>
    /// How fast machines run when not at full speed, in percent of their rated clock (key
    /// <c>speed-percent</c>, default 100). The Machine > Speed window and the <c>--speed</c> start
    /// flag set it too; <c>machine.speed 150</c> changes it for this run only.
    /// </summary>
    public int SpeedPercent { get; set; } = RetroCore.Machines.Base.MachineBase.DefaultSpeedPercent;

    /// <summary>
    /// How much memory RetroCore may use before the running machine is paused, in megabytes (key
    /// <c>memory-limit-mb</c>, default 4096). Preferences > Machines and the <c>--memory-limit</c>
    /// start flag set it too; <c>memory.limit 8192</c> changes it for this run only.
    /// </summary>
    public int MemoryLimitMegabytes { get; set; } = RetroCore.Common.Memory.MemoryLimitMonitor.DefaultLimitMegabytes;

    // ── Online media ────────────────────────────────────────────────

    /// <summary>
    /// The user's own Demozoo API key (key <c>demozoo-key</c>), or empty for none.
    /// </summary>
    /// <remarks>
    /// Demozoo's API needs a key from 1 November 2026. Each user makes one under their Demozoo
    /// account; none is shipped (Ronny, 2026-10-31). <c>--demozoo-key</c> gives one for a single
    /// run instead. The host hands it to the media catalogue at start-up
    /// (<c>MediaCatalogueRegistry.SetHostSiteParameter</c>).
    /// </remarks>
    public string DemozooApiKey { get; set; } = string.Empty;

    // ── Logging ─────────────────────────────────────────────────────

    /// <summary>
    /// Where the emulator log goes besides the log window (key <c>log-to</c>): any of console,
    /// trace, file, nats separated by commas, or <c>off</c>.
    /// </summary>
    /// <remarks>
    /// <c>--log-to</c> gives one for a single run; the Log Messages window and <c>log.dest</c>
    /// change it live, and the window saves its choice here.
    /// </remarks>
    public string LogTo { get; set; } = "off";

    /// <summary>
    /// The file the file log destination writes to (key <c>log-file</c>), or empty for
    /// file-trace.txt in the Logs folder of RetroCore's hidden data folder.
    /// </summary>
    public string LogFile { get; set; } = string.Empty;

    /// <summary>
    /// The NATS server for the nats log destination (key <c>nats-server</c>), or empty for
    /// nats://localhost:4222.
    /// </summary>
    public string NatsServer { get; set; } = string.Empty;

    /// <summary>
    /// The NATS topic log lines are published on (key <c>nats-subject</c>), or empty for LOG.
    /// </summary>
    public string NatsSubject { get; set; } = string.Empty;

    // ── DAP Settings ────────────────────────────────────────────────

    /// <summary>
    /// Start the localhost DAP server with the app, so a debugger such as VS Code can attach.
    /// </summary>
    /// <remarks>
    /// <para><b>Default ON</b>, unlike MCP. Attaching a debugger is the ordinary way to work on a
    /// machine here, and a listener nobody connects to costs nothing.</para>
    ///
    /// <para>Moved out of the View menu on 11 September 2026. It was a menu item that toggled a
    /// server and silently wrote the port it happened to bind; it belongs beside the MCP server in
    /// Preferences, where the port is visible and editable rather than implied.</para>
    /// </remarks>
    public bool DapEnabled { get; set; } = true;

    /// <summary>
    /// DAP server port (localhost only).
    /// </summary>
    /// <remarks>
    /// 4712 is the protocol package's own default, so an unconfigured RetroCore and an
    /// unconfigured client agree without either being told.
    /// </remarks>
    public int DapPort { get; set; } = 4712;

    // ── Terminal settings (console machines) ────────────────────────

    /// <summary>
    /// Colour scheme for the console surface a serial-only machine is drawn on.
    /// </summary>
    /// <remarks>
    /// Stored as the <see cref="TerminalColourChoice"/> id rather than a
    /// <c>ColorStyle</c> value, because the preset enum's names do not describe what they paint
    /// (<c>WhiteOnBlack</c> renders black on white; <c>OrangeOnBlack</c> renders cyan). Keeping the
    /// host's own vocabulary means a future correction to that enum cannot silently repaint every
    /// user's saved terminal.
    /// </remarks>
    public string TerminalColourId { get; set; } = TerminalColourChoice.DefaultId;

    /// <summary>Custom foreground, packed 0xAARRGGBB. Used only when <see cref="TerminalColourId"/> is <c>custom</c>.</summary>
    public int TerminalCustomForeground { get; set; } = unchecked((int)0xFF33FF33);

    /// <summary>Custom background, packed 0xAARRGGBB. Used only when <see cref="TerminalColourId"/> is <c>custom</c>.</summary>
    public int TerminalCustomBackground { get; set; } = unchecked((int)0xFF000000);

    public ThemeDefinition CurrentTheme => _currentTheme;

    public event Action? ThemeChanged;

    private ThemeManager()
    {
        _currentTheme = BuiltInThemes.Dark;
    }

    /// <summary>
    /// Loads saved preferences from disk and applies the saved theme.
    /// Call once during App.OnFrameworkInitializationCompleted.
    /// </summary>
    public void Initialize()
    {
        LoadPreferences();
        _ = Application.Current ?? throw new InvalidOperationException("There is no application to theme.");
        // The user themes: one file per theme in HOME\Settings\Themes, loaded before the first window
        // (house UI guide section 17). RetroFrame's theme manager reads and writes them itself; a file
        // it cannot read is skipped and named in what it returns, which goes to the log.
        LoadUserThemes();
        JoinFrame(Application.Current);
        ApplyColours(ThemeForFrameId(RetroFrame.Avalonia.Themes.ThemeManager.Instance.ActiveThemeId));
    }

    /// <summary>
    /// The RetroCore theme that goes with a RetroFrame theme id.
    /// </summary>
    /// <param name="frameId">
    /// A RetroFrame theme id, such as <c>AmberCrt</c>.
    /// </param>
    /// <returns>
    /// The hand-made theme of that name; for a RetroFrame theme RetroCore has no hand-made colours
    /// for (RetroFrame's newer built-in themes, a user's own theme), one built from RetroFrame's
    /// colour set for it; Dark for an id RetroFrame does not know either.
    /// </returns>
    public ThemeDefinition ThemeForFrameId(string frameId)
    {
        for (int i = 0; i < BuiltInThemes.All.Length; i++)
        {
            if (string.Equals(FrameIdOf(BuiltInThemes.All[i]), frameId, StringComparison.OrdinalIgnoreCase))
                return BuiltInThemes.All[i];
        }
        RetroFrame.Avalonia.Themes.ThemeDefinition? frame = RetroFrame.Avalonia.Themes.ThemeManager.Instance.Find(frameId);
        if (frame != null) return FrameThemeColours.From(frame);
        return BuiltInThemes.Dark;
    }

    /// <summary>
    /// The RetroFrame id of a RetroCore theme: the same name without dashes (RetroFrame compares ids
    /// without regard to capitals).
    /// </summary>
    /// <param name="theme">
    /// The theme.
    /// </param>
    /// <returns>
    /// The id RetroFrame's theme manager knows it by.
    /// </returns>
    internal static string FrameIdOf(ThemeDefinition theme)
    {
        return theme.Id.Replace("-", string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// Switches to the specified theme and persists the choice.
    /// </summary>
    /// <param name="theme">
    /// The theme to apply.
    /// </param>
    /// <param name="persist">
    /// True to write the choice to the preferences file, which is what the app wants.
    /// Pass false to re-colour without touching disk — the headless test app does this,
    /// because a test run must never overwrite the user's real preferences. Mirrors
    /// RetroCommanderUI.Themes.ThemeManager.Apply(themeId, persist).
    /// </param>
    /// <remarks>
    /// <para><b>Why the brushes are recoloured rather than replaced</b></para>
    /// <para>Each theme key (<c>PrimaryTextBrush</c>, <c>SectionBackgroundBrush</c>, ...) is ONE
    /// <see cref="SolidColorBrush"/> for the life of the app, and a theme change sets the colour of
    /// that brush. It used to build a fresh dictionary of fresh brushes every time. An AXAML control
    /// writes <c>{DynamicResource PrimaryTextBrush}</c> and is told when the key's value changes, so
    /// it picked the new brush up. A control built in C# does not: it is handed the brush object
    /// (through <see cref="ThemeBrushes"/>) when it is created and keeps that object. With fresh
    /// brushes on every change, every window built in code that was already open kept the old
    /// theme's text, stripe and line colours until it was closed and opened again.</para>
    /// <para>With one brush per key, whoever holds the brush, AXAML or C#, sees the new colour, and
    /// Avalonia repaints because a brush's colour change is a render change. No window needs to
    /// listen to <see cref="ThemeChanged"/> to stay in step, so a new window cannot forget to.</para>
    /// </remarks>
    public void ApplyTheme(ThemeDefinition theme, bool persist = true)
    {
        _currentTheme = theme;

        var app = Application.Current;
        if (app == null) return;

        // The shared frame (title row, side panel, bottom row, theme picker) takes its colours from
        // RetroFrame's theme manager, so it is told first; the two can never show different themes.
        JoinFrame(app);
        _tellingFrame = true;
        try
        {
            RetroFrame.Avalonia.Themes.ThemeManager.Instance.Apply(FrameIdOf(theme), persist: false);
        }
        finally
        {
            _tellingFrame = false;
        }

        ApplyColours(theme);

        if (persist)
        {
            SavePreferences();
        }
    }

    /// <summary>
    /// Connects RetroFrame's theme manager to this one, once per application.
    /// </summary>
    /// <param name="app">
    /// The running application.
    /// </param>
    /// <remarks>
    /// RetroFrame's picker sets the theme through RetroFrame; <see cref="OnFrameThemeApplied"/> then
    /// recolours the RetroCore brushes to match.
    /// </remarks>
    private void JoinFrame(Application app)
    {
        if (ReferenceEquals(_frameOwner, app)) return;
        _frameOwner = app;

        RetroFrame.Avalonia.Themes.ThemeManager frame = RetroFrame.Avalonia.Themes.ThemeManager.Instance;
        frame.Applied -= OnFrameThemeApplied;
        frame.Initialize(app, _savedChoice, OnFrameChoiceMade);
        frame.Applied += OnFrameThemeApplied;
    }

    /// <summary>
    /// Saves a choice made in the theme picker, in Settings or by a command.
    /// </summary>
    /// <param name="choice">
    /// RetroFrame's line for the whole choice.
    /// </param>
    /// <remarks>
    /// Never in a test run: a test that clicks the picker must not write the user's preferences.
    /// </remarks>
    private void OnFrameChoiceMade(string choice)
    {
        // RetroFrame saves before it raises Applied, so the theme is taken over here first.
        _currentTheme = ThemeForFrameId(RetroFrame.Avalonia.Themes.ThemeManager.Instance.ActiveThemeId);
        if (!Hosting.RetroCoreHost.SuppressBackgroundServices)
        {
            SavePreferences();
        }
    }

    /// <summary>
    /// Recolours the RetroCore brushes when RetroFrame changed the theme (the picker, or Windows
    /// switching between light and dark while the choice is to follow it).
    /// </summary>
    /// <param name="themeId">
    /// The RetroFrame id of the theme now in use.
    /// </param>
    private void OnFrameThemeApplied(string themeId)
    {
        if (_tellingFrame) return;
        ApplyColours(ThemeForFrameId(themeId));
    }

    /// <summary>
    /// Makes a theme the current one: its colours in the app's brushes, and its variant.
    /// </summary>
    /// <param name="theme">
    /// The theme.
    /// </param>
    private void ApplyColours(ThemeDefinition theme)
    {
        _currentTheme = theme;

        Application? app = Application.Current;
        if (app == null) return;

        // Recolour the app's one set of theme brushes, creating them on first use.
        _currentDictionary ??= new ResourceDictionary();
        FillDictionary(_currentDictionary, theme);
        if (!ReferenceEquals(_dictionaryOwner, app))
        {
            // A dictionary can sit in only one application's resources. The shipping app has one
            // Application for its whole life, but the headless test runner builds a new one per
            // test, so the dictionary is taken out of the old one before going into the new one.
            _dictionaryOwner?.Resources.MergedDictionaries.Remove(_currentDictionary);
            app.Resources.MergedDictionaries.Add(_currentDictionary);
            _dictionaryOwner = app;
        }

        // Set the Avalonia theme variant for the Fluent base in the same step as the brushes, so
        // the control templates and the RetroCore brushes can never be two different themes.
        // RequestedThemeVariant is written here and by RetroFrame's theme manager, which is always
        // told the same theme (its variant for a theme IS the one VariantFor gives); nothing else in
        // the app writes it. No window has a theme of its own (the debugger's menu and saved theme
        // were removed).
        app.RequestedThemeVariant = RetroCore.Desktop.Debugger.Services.ThemeService.VariantFor(theme);

        ThemeChanged?.Invoke();
    }

    /// <summary>
    /// Finds a theme by ID. Returns Dark if not found.
    /// </summary>
    public ThemeDefinition GetThemeById(string id)
    {
        for (int i = 0; i < BuiltInThemes.All.Length; i++)
        {
            if (string.Equals(BuiltInThemes.All[i].Id, id, StringComparison.OrdinalIgnoreCase))
                return BuiltInThemes.All[i];
        }
        return BuiltInThemes.Dark;
    }

    /// <summary>
    /// Whether a theme has a light window ground.
    /// </summary>
    /// <param name="theme">
    /// The theme to test.
    /// </param>
    /// <returns>
    /// True when the window background is bright.
    /// </returns>
    internal static bool IsLightTheme(ThemeDefinition theme)
    {
        // Simple heuristic: if the window background is bright, it's a light theme
        return theme.WindowBackground.R + theme.WindowBackground.G + theme.WindowBackground.B > 384;
    }

    /// <summary>
    /// Sets every theme brush in the dictionary to a theme's colours.
    /// </summary>
    /// <param name="dict">
    /// The app's theme dictionary. A key already in it keeps its brush object and only that brush's
    /// colour changes; a key not yet in it gets a new brush.
    /// </param>
    /// <param name="t">
    /// The theme whose colours to use.
    /// </param>
    /// <remarks>
    /// Keeping the brush object is the whole point; see <see cref="ApplyTheme"/>.
    /// </remarks>
    private static void FillDictionary(ResourceDictionary dict, ThemeDefinition t)
    {
        void Add(string key, Color color)
        {
            if (dict.TryGetValue(key, out object? existing) && existing is SolidColorBrush brush)
            {
                brush.Color = color;
            }
            else
            {
                dict[key] = new SolidColorBrush(color);
            }
        }

        // Backgrounds
        Add("WindowBackgroundBrush", t.WindowBackground);
        Add("PanelBackgroundBrush", t.PanelBackground);
        Add("ControlBackgroundBrush", t.WindowBackground);
        Add("SectionBackgroundBrush", t.SectionBackground);
        Add("TextBoxBackgroundBrush", t.TextBoxBackground);
        Add("HoverBackgroundBrush", t.HoverBackground);
        Add("SelectedBackgroundBrush", t.SelectedBackground);

        // Borders
        Add("BorderBrush", t.Border);
        Add("FocusBorderBrush", t.FocusBorder);

        // Text
        Add("PrimaryTextBrush", t.PrimaryText);
        Add("SecondaryTextBrush", t.SecondaryText);
        Add("DisabledTextBrush", t.DisabledText);

        // Accent / Buttons
        Add("AccentBrush", t.Accent);
        Add("AccentHoverBrush", t.AccentHover);
        Add("SecondaryButtonBrush", t.SecondaryButton);
        Add("SecondaryButtonBorderBrush", t.SecondaryButtonBorder);
        Add("ErrorBrush", t.Error);
        Add("SuccessBrush", t.Success);
        Add("WarningBrush", t.Warning);

        // Section headers
        Add("SectionHeader1Brush", t.SectionHeader1);
        Add("SectionHeader2Brush", t.SectionHeader2);
        Add("SectionHeader3Brush", t.SectionHeader3);
        Add("SectionHeader4Brush", t.SectionHeader4);

        // Status indicators
        Add("TransferIndicatorBrush", t.TransferIndicator);
        Add("RecordIndicatorBrush", t.RecordIndicator);

        // Error panels
        Add("ErrorPanelBackgroundBrush", t.ErrorPanelBackground);
        Add("ErrorPanelBorderBrush", t.ErrorPanelBorder);
        Add("ErrorPanelTextBrush", t.ErrorPanelText);

        // Code/syntax
        Add("CodeKeywordBrush", t.CodeKeyword);
        Add("CodeStringBrush", t.CodeString);

        // The same colours published a second time under RetroCommander's key names, so this
        // app can include the suite's shared Styles\FluentTheme.axaml unchanged and get the
        // identical control vocabulary rather than a second set of styles that drifts. Only
        // nineteen of RetroTerm's twenty-nine map across; the code-syntax, section-header and
        // indicator colours have no counterpart there and stay RetroTerm's own.
        Add("FluentBackgroundPrimaryBrush", t.WindowBackground);
        Add("FluentBackgroundSecondaryBrush", t.SectionBackground);
        Add("FluentSurfaceAltBrush", t.PanelBackground);
        Add("FluentBorderLightBrush", t.Border);
        Add("FluentBorderDarkBrush", t.SecondaryButtonBorder);
        Add("FluentAccentBlueBrush", t.FocusBorder);
        Add("FluentTextPrimaryBrush", t.PrimaryText);
        Add("FluentTextSecondaryBrush", t.SecondaryText);
        Add("FluentSelectionHighlightBrush", t.SelectedBackground);
        Add("FluentHoverHighlightBrush", t.HoverBackground);
        Add("FluentSidebarBackgroundBrush", t.SectionBackground);
        Add("FluentSidebarSeparatorBrush", t.Border);
        Add("FluentWarningBackgroundBrush", t.SectionBackground);
        Add("FluentWarningBorderBrush", t.Warning);
        Add("FluentSuccessBackgroundBrush", t.SectionBackground);
        Add("FluentSuccessBorderBrush", t.Success);
        Add("FluentErrorBackgroundBrush", t.ErrorPanelBackground);
        Add("FluentErrorBorderBrush", t.ErrorPanelBorder);
        Add("FluentErrorTextBrush", t.ErrorPanelText);
    }

    // ── Persistence ──────────────────────────────────────────────────

    /// <summary>The name of the preferences file (the theme and the other program-wide choices).</summary>
    public const string PreferencesFileName = "preferences.txt";

    /// <summary>
    /// Gets the user theme files that could not be read at start, one plain line each ("name.json:
    /// why"); empty when all were read. The main window shows them in its status text.
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<string> UserThemeProblems { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Loads the user themes from <c>DATAROOT\Themes</c> (RetroFrame's <c>AppFolders.Themes</c>) into
    /// RetroFrame's theme manager (which makes the folder). Only when this process was given its
    /// folders (<c>RetroCorePaths.HasGivenFolders</c>: the real app's data root through
    /// <c>RetroCoreHome</c>, or a test's own temporary folders); otherwise nothing is made in the
    /// user's folders.
    /// </summary>
    private void LoadUserThemes()
    {
        if (!RetroCore.Abstractions.Paths.RetroCorePaths.HasGivenFolders)
        {
            return;
        }
        UserThemeProblems = RetroFrame.Avalonia.Themes.ThemeManager.Instance.LoadUserThemes(
            RetroCore.Abstractions.Paths.RetroCorePaths.GetThemesRoot());
    }

    /// <summary>
    /// Gets the preferences file: at the top of the data root, beside config.json and the user
    /// themes folder <c>Themes</c>. Moved there from <c>%APPDATA%\RetroCore</c> on 2026-12-04 (Ronny's
    /// decision, house UI guide section 17).
    /// </summary>
    private static string PreferencesPath
    {
        get { return Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetSettingsRoot(), PreferencesFileName); }
    }

    /// <summary>
    /// Gets the old preferences file in the folder RetroCore used before (RetroFrame's
    /// <c>AppFolders.Old</c>: <c>%APPDATA%\RetroCore</c>), read while the new one does not exist yet
    /// (never copied, never deleted; the next save writes the new one), or null when there is no
    /// home of this process (a test run that gave its own folders, which must not read the user's file).
    /// </summary>
    private static string? LegacyPreferencesPath
    {
        get
        {
            string? old = RetroCore.Hosting.Machines.Config.RetroCoreHome.Current?.Folders.Old;
            return old == null ? null : Path.Combine(old, PreferencesFileName);
        }
    }

    /// <summary>
    /// Chooses the preferences file to read: the new one when it exists, else the old one when that
    /// exists (the first start after the move; the next save writes the new one), else the new one.
    /// </summary>
    /// <param name="newPath">The preferences file in the settings folder.</param>
    /// <param name="legacyPath">The old file, or null.</param>
    /// <returns>The file to read.</returns>
    public static string PreferencesPathToRead(string newPath, string? legacyPath)
    {
        // The rule is shared with retrocore-cli, which reads the same file (AppSettings).
        return RetroCore.Hosting.Machines.Config.AppSettings.PreferencesPathToRead(newPath, legacyPath);
    }

    /// <summary>
    /// Persists all preferences to disk. Called automatically on theme change,
    /// but can also be called explicitly when other settings change.
    /// </summary>
    public void SavePreferences()
    {
        try
        {
            string dir = Path.GetDirectoryName(PreferencesPath)!;
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            // Simple key=value format
            using var writer = new StreamWriter(PreferencesPath);
            writer.WriteLine($"theme={_currentTheme.Id}");
            if (_frameOwner != null)
            {
                // The whole choice: light, dark or follow Windows, and the theme of each. The line
                // above is kept for older versions of the program, which read only that.
                _savedChoice = RetroFrame.Avalonia.Themes.ThemeManager.Instance.SavedChoice;
            }
            if (!string.IsNullOrEmpty(_savedChoice))
            {
                writer.WriteLine($"theme-choice={_savedChoice}");
            }
            writer.WriteLine($"mcp-enabled={McpEnabled}");
            writer.WriteLine($"mcp-port={McpPort}");
            writer.WriteLine($"full-speed={FullSpeed}");
            writer.WriteLine($"keyboard-key-names={KeyNamesOnHover}");
            writer.WriteLine($"{RetroCore.Hosting.Machines.Input.MouseTakes.PreferenceKey}={RetroCore.Hosting.Machines.Input.MouseTakes.Word(MouseTake)}");
            writer.WriteLine($"speed-percent={SpeedPercent}");
            writer.WriteLine($"memory-limit-mb={MemoryLimitMegabytes}");
            writer.WriteLine($"demozoo-key={DemozooApiKey}");
            writer.WriteLine($"log-to={LogTo}");
            writer.WriteLine($"log-file={LogFile}");
            writer.WriteLine($"nats-server={NatsServer}");
            writer.WriteLine($"nats-subject={NatsSubject}");
            writer.WriteLine($"dap-enabled={DapEnabled}");
            writer.WriteLine($"dap-port={DapPort}");
            writer.WriteLine($"terminal-colour={TerminalColourId}");
            writer.WriteLine($"terminal-fg={TerminalCustomForeground:X8}");
            writer.WriteLine($"terminal-bg={TerminalCustomBackground:X8}");
        }
        catch
        {
            // Non-critical — ignore write failures
        }
    }

    /// <summary>
    /// Parse an 8-digit hex ARGB value from the preferences file.
    /// </summary>
    /// <param name="text">Hex text, with or without a leading <c>#</c>.</param>
    /// <param name="argb">The parsed value, packed 0xAARRGGBB.</param>
    /// <returns><see langword="true"/> when the text was a usable colour.</returns>
    /// <remarks>
    /// The alpha is forced opaque. A hand-edited file with <c>00</c> alpha would otherwise produce
    /// an invisible terminal that looks exactly like a broken emulator.
    /// </remarks>
    private static bool TryParseArgb(string text, out int argb)
    {
        argb = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string hex = text.Trim().TrimStart('#');
        if (hex.Length != 6 && hex.Length != 8) return false;

        if (!uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out uint value))
        {
            return false;
        }

        argb = unchecked((int)(value | 0xFF000000u));
        return true;
    }

    private void LoadPreferences()
    {
        try
        {
            string readFrom = PreferencesPathToRead(PreferencesPath, LegacyPreferencesPath);
            if (!File.Exists(readFrom)) return;

            string? oldTheme = null;
            string? choice = null;
            string[] lines = File.ReadAllLines(readFrom);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int eq = line.IndexOf('=');
                if (eq < 0) continue;

                string key = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();

                if (key == "theme")
                {
                    _currentTheme = GetThemeById(value);
                    oldTheme = FrameIdOf(_currentTheme);
                }
                else if (key == "theme-choice" && value.Length > 0)
                    choice = value;
                else if (key == "mcp-enabled")
                    McpEnabled = string.Equals(value, "True", StringComparison.OrdinalIgnoreCase);
                else if (key == "mcp-port" && int.TryParse(value, out var mp) && mp > 0 && mp <= 65535)
                    McpPort = mp;
                else if (key == "full-speed")
                    FullSpeed = string.Equals(value, "True", StringComparison.OrdinalIgnoreCase);
                else if (key == "keyboard-key-names")
                    KeyNamesOnHover = string.Equals(value, "True", StringComparison.OrdinalIgnoreCase);
                else if (key == RetroCore.Hosting.Machines.Input.MouseTakes.PreferenceKey && RetroCore.Hosting.Machines.Input.MouseTakes.TryParse(value, out RetroCore.Hosting.Machines.Input.MouseTake take))
                    MouseTake = take;
                else if (key == "speed-percent" && int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int sp) && sp > 0)
                    SpeedPercent = RetroCore.Machines.Base.MachineBase.ClampSpeedPercent(sp);
                else if (key == "memory-limit-mb" && RetroCore.Common.Memory.MemoryLimitMonitor.TryParseLimit(value, out int ml))
                    MemoryLimitMegabytes = ml;
                else if (key == "demozoo-key")
                    DemozooApiKey = value;
                else if (key == "log-to" && RetroCore.Common.Logger.TryParseDestinations(value, out _))
                    LogTo = value;
                else if (key == "log-file")
                    LogFile = value;
                else if (key == "nats-server")
                    NatsServer = value;
                else if (key == "nats-subject")
                    NatsSubject = value;
                else if (key == "dap-enabled")
                    DapEnabled = string.Equals(value, "True", StringComparison.OrdinalIgnoreCase);
                else if (key == "dap-port" && int.TryParse(value, out var dp) && dp > 0 && dp <= 65535)
                    DapPort = dp;
                else if (key == "terminal-colour" && TerminalColourChoice.IsKnownId(value))
                    TerminalColourId = value;
                else if (key == "terminal-fg" && TryParseArgb(value, out int tfg))
                    TerminalCustomForeground = tfg;
                else if (key == "terminal-bg" && TryParseArgb(value, out int tbg))
                    TerminalCustomBackground = tbg;
            }

            // A file from before the theme picker has only "theme": that theme, always.
            _savedChoice = choice ?? oldTheme;
        }
        catch
        {
            // Non-critical — use defaults
        }
    }
}
