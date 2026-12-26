using Avalonia;
using Avalonia.Styling;

using RetroCore.Desktop.Themes;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>
    /// The custom Avalonia theme variants (UI-spec §7) and which one belongs with each RetroCore
    /// theme. Dark and Light come from the Fluent theme; Amber and the rest are custom
    /// <see cref="ThemeVariant"/>s that inherit Dark fallbacks, so the semantic <c>Debug.*</c> and
    /// suite brushes repaint while the base Fluent controls fall back to Dark.
    /// </summary>
    /// <remarks>
    /// <para><b>This class does not pick or store a theme</b></para>
    /// <para>There is one theme in the app. It is chosen in Preferences and owned by
    /// <see cref="ThemeManager"/>, which is the only writer of
    /// <see cref="Application.RequestedThemeVariant"/> and asks <see cref="VariantFor"/> which variant
    /// goes with the theme it applies. Every window, the debugger included, follows it.</para>
    /// <para>The debugger used to have its own theme: a View menu with Dark, Light and Amber, a
    /// <c>Theme</c> key in its <c>prefs.json</c> and in every saved layout, and an <c>Apply</c> method
    /// here that wrote the variant from that saved theme each time the debugger opened. That put
    /// Fluent's control templates in one theme and the RetroCore brushes in another, which is how the
    /// Storage window's buttons went white on white. The menu, the saved keys and the method are gone.
    /// An old <c>prefs.json</c> or layout file that still has a <c>Theme</c> key loads as before; the
    /// key is ignored and is not written back.</para>
    /// <para>The variants keep living here, under the debugger's namespace, because the
    /// <c>Debug.*</c> and suite brush dictionaries are keyed on them in AXAML
    /// (<c>{x:Static svc:ThemeService.Amber}</c>).</para>
    /// </remarks>
    public static class ThemeService
    {
        /// <summary>The custom Retro Amber variant (inherits Dark fallbacks).</summary>
        /// <remarks>
        /// The variants have the same names as RetroFrame's, so one variant finds RetroFrame's
        /// brushes and these dictionaries alike (Avalonia compares variants by name).
        /// </remarks>
        public static readonly ThemeVariant Amber = new ThemeVariant("AmberCrt", ThemeVariant.Dark);

        /// <summary>
        /// The neutral Dark theme. It inherits Dark; plain Dark is RetroFrame's Retro Dark, so this
        /// one has a name of its own.
        /// </summary>
        public static readonly ThemeVariant NeutralDark = new ThemeVariant("NeutralDark", ThemeVariant.Dark);

        // The rest of the suite's catalogue. Each inherits Dark so the base Fluent control
        // templates keep rendering; only the semantic Debug.* brushes change per variant.
        // Ids match RetroCommander, RetroServe and RetroTerm so a theme choice means the same
        // thing in every app.

        /// <summary>Solarized Dark (Ethan Schoonover's palette).</summary>
        public static readonly ThemeVariant SolarizedDark = new ThemeVariant("SolarizedDark", ThemeVariant.Dark);

        /// <summary>Nord (the arctic palette).</summary>
        public static readonly ThemeVariant Nord = new ThemeVariant("Nord", ThemeVariant.Dark);

        /// <summary>Retro Green, the P1 phosphor.</summary>
        public static readonly ThemeVariant RetroGreen = new ThemeVariant("RetroGreen", ThemeVariant.Dark);

        /// <summary>Synthwave '84.</summary>
        public static readonly ThemeVariant Synthwave = new ThemeVariant("Synthwave", ThemeVariant.Dark);

        /// <summary>High Contrast, for accessibility.</summary>
        public static readonly ThemeVariant HighContrast = new ThemeVariant("HighContrast", ThemeVariant.Dark);

        /// <summary>
        /// The Avalonia theme variant that belongs with a RetroCore theme.
        /// </summary>
        /// <param name="theme">
        /// The theme being applied.
        /// </param>
        /// <returns>
        /// <see cref="ThemeVariant.Light"/> for a light theme; for a dark theme the catalogue's own
        /// variant when it has one (so the per-variant <c>Debug.*</c> and suite brushes follow it),
        /// otherwise <see cref="ThemeVariant.Dark"/>.
        /// </returns>
        /// <remarks>
        /// Every custom variant here inherits Dark, so Fluent's control templates draw them as Dark.
        /// That is only right for a theme whose ground is dark; a light theme always gets Light, or
        /// its buttons would come out light-on-light.
        /// </remarks>
        public static ThemeVariant VariantFor(ThemeDefinition theme)
        {
            // A theme built from RetroFrame's colour set carries RetroFrame's own variant.
            if (theme.Variant != null)
            {
                return theme.Variant;
            }

            if (ThemeManager.IsLightTheme(theme))
            {
                return ThemeVariant.Light;
            }

            return theme.Id switch
            {
                "dark" => NeutralDark,
                "amber-crt" => Amber,
                "solarized-dark" => SolarizedDark,
                "nord" => Nord,
                "retro-green" => RetroGreen,
                "synthwave" => Synthwave,
                "high-contrast" => HighContrast,
                _ => ThemeVariant.Dark,
            };
        }
    }
}
