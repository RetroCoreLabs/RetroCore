//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia;
using Avalonia.Media;

namespace RetroCore.Desktop.Themes
{
    /// <summary>
    /// Looks up a theme brush from code, for the windows built in C# rather than AXAML.
    /// </summary>
    /// <remarks>
    /// <para>An AXAML control writes <c>{DynamicResource PrimaryTextBrush}</c> and re-resolves it
    /// whenever the theme changes. A control built in code has no such binding, so several windows
    /// simply hardcoded their colours — which is why they stayed the same shade whatever theme was
    /// applied, and why some of them were unreadable on a light theme.</para>
    /// <para>Every brush key here is one <see cref="ThemeManager"/> publishes into
    /// <c>Application.Resources</c>.</para>
    /// <para><b>Live theme changes.</b> The brush handed out is the app's one brush for that key,
    /// and <see cref="ThemeManager.ApplyTheme"/> recolours that same brush instead of replacing it.
    /// So a control built in code that was given <see cref="PrimaryText"/> follows a theme picked
    /// in Preferences while its window is open, with no handler of its own. Before, every theme
    /// change made new brushes, and open code-built windows kept the old colours until reopened.
    /// The fallback brush (no application running) is a fixed colour and does not follow.</para>
    /// </remarks>
    public static class ThemeBrushes
    {
        /// <summary>
        /// Resolve a theme brush, falling back to a fixed colour.
        /// </summary>
        /// <param name="key">Resource key, e.g. <c>PrimaryTextBrush</c>.</param>
        /// <param name="fallback">Colour to use when the resource is absent.</param>
        /// <returns>The brush to paint with; never <see langword="null"/>.</returns>
        /// <remarks>
        /// The fallback is not decoration. A code-built control given a null brush renders
        /// invisible rather than merely off-theme, so a mistyped key would produce a blank window
        /// instead of an obviously wrong colour — much harder to spot.
        /// </remarks>
        public static IBrush Get(string key, Color fallback)
        {
            Application? app = Application.Current;
            if (app != null
                && app.Resources.TryGetResource(key, app.ActualThemeVariant, out object? value)
                && value is IBrush brush)
            {
                return brush;
            }

            return new SolidColorBrush(fallback);
        }

        /// <summary>Main body text.</summary>
        public static IBrush PrimaryText => Get("PrimaryTextBrush", Color.FromRgb(0xE0, 0xE0, 0xE0));

        /// <summary>Captions, units, and other supporting text.</summary>
        public static IBrush SecondaryText => Get("SecondaryTextBrush", Color.FromRgb(0x90, 0x90, 0x90));

        /// <summary>Text for a control that cannot be used.</summary>
        public static IBrush DisabledText => Get("DisabledTextBrush", Color.FromRgb(0x60, 0x60, 0x60));

        /// <summary>Highlight colour for values and headings.</summary>
        public static IBrush Accent => Get("AccentBrush", Color.FromRgb(0xFF, 0xD4, 0x79));

        /// <summary>Window ground.</summary>
        public static IBrush WindowBackground => Get("WindowBackgroundBrush", Color.FromRgb(0x1E, 0x1E, 0x1E));

        /// <summary>Toolbars, status bars and other chrome strips.</summary>
        public static IBrush PanelBackground => Get("PanelBackgroundBrush", Color.FromRgb(0x2D, 0x2D, 0x30));

        /// <summary>Grouped content inside a window.</summary>
        public static IBrush SectionBackground => Get("SectionBackgroundBrush", Color.FromRgb(0x25, 0x25, 0x26));

        /// <summary>Hairlines and separators.</summary>
        public static IBrush Border => Get("BorderBrush", Color.FromRgb(0x3F, 0x3F, 0x46));

        /// <summary>Failure text and indicators.</summary>
        public static IBrush Error => Get("ErrorBrush", Color.FromRgb(0xFF, 0x53, 0x70));

        /// <summary>Caution text and indicators.</summary>
        public static IBrush Warning => Get("WarningBrush", Color.FromRgb(0xE8, 0xC3, 0x4A));

        /// <summary>Success text and indicators.</summary>
        public static IBrush Success => Get("SuccessBrush", Color.FromRgb(0x3F, 0xB9, 0x50));
    }
}
