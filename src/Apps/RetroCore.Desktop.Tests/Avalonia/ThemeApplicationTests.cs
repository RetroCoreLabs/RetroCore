//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using RetroCore.Desktop.Themes;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Validates that a theme actually reaches the application's resources.
    ///
    /// <para>Applying a theme is only half the job: the brushes must WIN over the static resource
    /// dictionaries <c>App.axaml</c> merges (<c>DebugSemanticBrushes.axaml</c>,
    /// <c>SuiteBrushes.axaml</c>). If a static dictionary shadowed a themed key, the app would keep
    /// its old colours after a theme switch and nothing but a human eye would notice.</para>
    /// </summary>
    [TestFixture]
    public class ThemeApplicationTests
    {
        /// <summary>Resolve a brush key from application resources.</summary>
        /// <param name="key">Resource key to look up.</param>
        /// <returns>The resolved brush, or <see langword="null"/> when the key is missing.</returns>
        private static ISolidColorBrush? Resolve(string key)
        {
            Application? app = Application.Current;
            if (app == null) return null;
            if (!app.Resources.TryGetResource(key, app.ActualThemeVariant, out object? value)) return null;
            return value as ISolidColorBrush;
        }

        /// <summary>Every brush key the UI binds to must exist once a theme is applied.</summary>
        [AvaloniaTest]
        public void EveryThemedBrushKeyResolves()
        {
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);

            string[] required =
            {
                "WindowBackgroundBrush", "PanelBackgroundBrush", "SectionBackgroundBrush",
                "TextBoxBackgroundBrush", "BorderBrush", "FocusBorderBrush",
                "PrimaryTextBrush", "SecondaryTextBrush", "DisabledTextBrush",
                "AccentBrush", "AccentHoverBrush", "SecondaryButtonBrush",
                "SecondaryButtonBorderBrush", "ErrorBrush", "SuccessBrush", "WarningBrush",
                "SectionHeader1Brush", "ControlBackgroundBrush",
            };

            List<string> missing = new List<string>();
            for (int i = 0; i < required.Length; i++)
            {
                if (Resolve(required[i]) == null) missing.Add(required[i]);
            }

            Assert.That(missing, Is.Empty,
                "These brush keys did not resolve, so any control binding them renders unstyled: "
                + string.Join(", ", missing));
        }

        /// <summary>
        /// The applied theme's colour must be what the app actually resolves — proving no statically
        /// merged dictionary is shadowing the themed key.
        /// </summary>
        [AvaloniaTest]
        public void AppliedThemeColoursWinOverStaticDictionaries()
        {
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            Color darkBackground = Resolve("WindowBackgroundBrush")!.Color;

            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Light, persist: false);
            Color lightBackground = Resolve("WindowBackgroundBrush")!.Color;

            Assert.That(lightBackground, Is.Not.EqualTo(darkBackground),
                "Switching Dark -> Light did not change WindowBackgroundBrush. A statically merged "
                + "dictionary is shadowing the theme, so the app cannot be re-coloured at runtime.");

            Assert.That(lightBackground, Is.EqualTo(BuiltInThemes.Light.WindowBackground),
                "The resolved brush must be the theme's own colour.");
        }

        /// <summary>Every built-in theme must apply cleanly and colour the window background.</summary>
        [AvaloniaTest]
        public void EveryBuiltInThemeAppliesAndColoursTheWindow()
        {
            for (int i = 0; i < BuiltInThemes.All.Length; i++)
            {
                ThemeDefinition theme = BuiltInThemes.All[i];

                Assert.DoesNotThrow(() => ThemeManager.Instance.ApplyTheme(theme, persist: false),
                    "Theme '" + theme.Id + "' threw while being applied.");

                ISolidColorBrush? background = Resolve("WindowBackgroundBrush");
                Assert.That(background, Is.Not.Null, "Theme '" + theme.Id + "' left no window background.");
                Assert.That(background!.Color, Is.EqualTo(theme.WindowBackground),
                    "Theme '" + theme.Id + "' did not take effect.");
            }
        }

        /// <summary>
        /// Text must stay readable against its background in every theme — a light-on-light or
        /// dark-on-dark pairing is an unreadable screen, and only a measurement catches it.
        /// </summary>
        [AvaloniaTest]
        public void EveryThemeKeepsTextReadableAgainstItsBackground()
        {
            List<string> unreadable = new List<string>();

            for (int i = 0; i < BuiltInThemes.All.Length; i++)
            {
                ThemeDefinition theme = BuiltInThemes.All[i];
                ThemeManager.Instance.ApplyTheme(theme, persist: false);

                Color bg = Resolve("WindowBackgroundBrush")!.Color;
                Color fg = Resolve("PrimaryTextBrush")!.Color;

                // Relative luminance gap — a crude but effective readability floor.
                double gap = System.Math.Abs(Luminance(fg) - Luminance(bg));
                if (gap < 0.25) unreadable.Add(theme.Id + " (gap " + gap.ToString("F2") + ")");
            }

            Assert.That(unreadable, Is.Empty,
                "Primary text is too close in brightness to the window background in: "
                + string.Join(", ", unreadable));
        }

        /// <summary>Perceived brightness of a colour, 0..1.</summary>
        /// <param name="c">The colour.</param>
        /// <returns>Relative luminance.</returns>
        private static double Luminance(Color c)
        {
            return (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
        }
    }
}
