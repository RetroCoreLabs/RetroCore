//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using Avalonia;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using RetroCore.Desktop.Themes;
using NUnit.Framework;
using FrameThemes = RetroFrame.Avalonia.Themes.ThemeManager;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The shared frame (RetroFrame: title row, side panel, theme picker) and the RetroCore windows
    /// always show the same theme, whichever of the two was told of it.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class SharedFrameThemeTests
    {
        /// <summary>
        /// Every RetroCore theme is known to RetroFrame, and picking it in Preferences puts the frame
        /// in that theme: same id, same variant, and the frame's window colour is that theme's.
        /// </summary>
        [AvaloniaTest]
        public void EveryThemePickedInPreferences_PutsTheFrameInTheSameTheme()
        {
            try
            {
                for (int i = 0; i < BuiltInThemes.All.Length; i++)
                {
                    ThemeDefinition theme = BuiltInThemes.All[i];
                    ThemeManager.Instance.ApplyTheme(theme, persist: false);

                    string id = theme.Id.Replace("-", string.Empty);
                    Assert.That(FrameThemes.Instance.ActiveThemeId, Is.EqualTo(id).IgnoreCase, theme.Id);
                    global::RetroFrame.Avalonia.Themes.ThemeDefinition? frame = FrameThemes.Instance.Find(id);
                    Assert.That(frame, Is.Not.Null, "RetroFrame has no theme for " + theme.Id);
                    Assert.That(Application.Current!.RequestedThemeVariant, Is.EqualTo(frame!.Variant), theme.Id);
                    Assert.That(Colour("UiWindowBrush"), Is.EqualTo(Color.Parse(frame.Palette.Window)), theme.Id + ": the frame's window colour");
                }
            }
            finally
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            }
        }

        /// <summary>
        /// Every RetroFrame theme has a RetroCore theme, and picking it in the theme picker recolours
        /// the RetroCore brushes.
        /// </summary>
        [AvaloniaTest]
        public void EveryThemePickedInThePicker_RecoloursTheWindows()
        {
            try
            {
                for (int i = 0; i < FrameThemes.Instance.Themes.Count; i++)
                {
                    string id = FrameThemes.Instance.Themes[i].Id;
                    FrameThemes.Instance.Apply(id, persist: false);

                    ThemeDefinition now = ThemeManager.Instance.CurrentTheme;
                    Assert.That(now.Id.Replace("-", string.Empty), Is.EqualTo(id).IgnoreCase, "the RetroCore theme after picking " + id);
                    Assert.That(Colour("WindowBackgroundBrush"), Is.EqualTo(now.WindowBackground), id);
                }
            }
            finally
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            }
        }

        /// <summary>
        /// Every RetroFrame theme, including the ones RetroCore has no hand-made colours for, gives a
        /// RetroCore theme of that name, never the Dark fallback. A theme RetroCore has no colours of
        /// its own for takes them from RetroFrame's colour set for it, and keeps RetroFrame's variant.
        /// </summary>
        [AvaloniaTest]
        public void EveryFrameTheme_GivesARetroCoreThemeOfThatName()
        {
            for (int i = 0; i < FrameThemes.Instance.Themes.Count; i++)
            {
                global::RetroFrame.Avalonia.Themes.ThemeDefinition frame = FrameThemes.Instance.Themes[i];
                ThemeDefinition theme = ThemeManager.Instance.ThemeForFrameId(frame.Id);
                Assert.That(theme.Id.Replace("-", string.Empty), Is.EqualTo(frame.Id).IgnoreCase, "the RetroCore theme for " + frame.Id);
                if (!HasHandMadeColours(frame.Id))
                {
                    Assert.That(theme.WindowBackground, Is.EqualTo(Color.Parse(frame.Palette.Window)), frame.Id + ": window colour from RetroFrame");
                    Assert.That(theme.PrimaryText, Is.EqualTo(Color.Parse(frame.Palette.Text)), frame.Id + ": text colour from RetroFrame");
                    Assert.That(theme.Variant, Is.EqualTo(frame.Variant), frame.Id + ": RetroFrame's variant");
                }
            }
        }

        /// <summary>
        /// The debugger's own colours still follow the Amber theme now that its variant has
        /// RetroFrame's name.
        /// </summary>
        [AvaloniaTest]
        public void TheDebuggersColours_StillFollowTheAmberTheme()
        {
            try
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
                Assert.That(
                    ThemeManager.Instance.CurrentTheme.Id, Is.EqualTo("dark"));
                Assert.That(
                    RetroCore.Desktop.Debugger.Services.ThemeService.Amber,
                    Is.EqualTo(FrameThemes.Instance.Find("AmberCrt")!.Variant),
                    "the debugger's Amber colours are stored under this variant, which must be the one the app uses");
                Assert.That(
                    RetroCore.Desktop.Debugger.Services.ThemeService.VariantFor(BuiltInThemes.Dark).InheritVariant,
                    Is.EqualTo(global::Avalonia.Styling.ThemeVariant.Dark),
                    "Dark must fall back on the plain Dark colours of the debugger and of Fluent");
            }
            finally
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            }
        }

        /// <summary>True when RetroCore has its own hand-made colours for a RetroFrame theme id.</summary>
        /// <param name="frameId">The RetroFrame theme id.</param>
        /// <returns>True for a theme in <see cref="BuiltInThemes.All"/>.</returns>
        private static bool HasHandMadeColours(string frameId)
        {
            for (int i = 0; i < BuiltInThemes.All.Length; i++)
            {
                if (string.Equals(BuiltInThemes.All[i].Id.Replace("-", string.Empty), frameId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>The colour a brush key resolves to now.</summary>
        /// <param name="key">The resource key.</param>
        /// <returns>The colour.</returns>
        private static Color Colour(string key)
        {
            Application app = Application.Current!;
            Assert.That(app.TryGetResource(key, app.RequestedThemeVariant, out object? value), Is.True, "no " + key);
            return ((ISolidColorBrush)value!).Color;
        }
    }
}
