//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using RetroCore.Desktop.Themes;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The toolbar and status bar must follow the selected RetroCore theme.
    ///
    /// <para><b>The defect these exist for:</b> both strips were painted with Fluent's
    /// <c>CardBackgroundFillColorDefaultBrush</c>. That brush belongs to the Fluent theme, not to
    /// <see cref="ThemeManager"/>, so applying a RetroCore theme changed the window around them and
    /// left the bars exactly as they were.</para>
    ///
    /// <para>Every existing render test passed throughout, because a window whose toolbar is the
    /// wrong colour still loads, lays out and renders perfectly. Only comparing the colour ACROSS
    /// two themes catches it.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ChromeThemingTests
    {
        /// <summary>Collect every <see cref="Border"/> carrying the <c>chrome</c> class.</summary>
        /// <param name="root">Where to start.</param>
        /// <param name="found">Accumulator.</param>
        private static void CollectChrome(global::Avalonia.LogicalTree.ILogical root, List<Border> found)
        {
            if (root is Border border && border.Classes.Contains("chrome")) found.Add(border);

            IReadOnlyList<global::Avalonia.LogicalTree.ILogical> children = root.LogicalChildren;
            for (int i = 0; i < children.Count; i++) CollectChrome(children[i], found);
        }

        /// <summary>Open the shell under a theme and read its chrome colours.</summary>
        /// <param name="theme">Theme to apply first.</param>
        /// <returns>One colour per chrome strip, in tree order.</returns>
        private static List<Color> ChromeColoursUnder(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);

            List<Color> colours = new List<Color>();
            MainWindow window = new MainWindow();
            try
            {
                window.Show();
                window.Measure(new global::Avalonia.Size(1100, 760));
                window.Arrange(new global::Avalonia.Rect(0, 0, 1100, 760));

                List<Border> chrome = new List<Border>();
                CollectChrome(window, chrome);

                for (int i = 0; i < chrome.Count; i++)
                {
                    if (chrome[i].Background is ISolidColorBrush solid) colours.Add(solid.Color);
                }

                return colours;
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void TheShellActuallyHasChromeStripsToCheck()
        {
            // Without this, the comparison below would "pass" on an empty list and prove nothing.
            List<Color> dark = ChromeColoursUnder(BuiltInThemes.Dark);

            TestContext.Out.WriteLine("chrome strips found: " + dark.Count);
            Assert.That(dark.Count, Is.GreaterThanOrEqualTo(2),
                "Expected at least the toolbar and the status bar to be themed chrome.");
        }

        [AvaloniaTest]
        public void ChromeFollowsTheThemeInsteadOfStayingFluentGrey()
        {
            List<Color> dark = ChromeColoursUnder(BuiltInThemes.Dark);
            List<Color> light = ChromeColoursUnder(BuiltInThemes.Light);

            TestContext.Out.WriteLine("dark : " + string.Join(", ", dark));
            TestContext.Out.WriteLine("light: " + string.Join(", ", light));

            Assert.That(dark.Count, Is.EqualTo(light.Count), "Same window, so the same strips.");
            Assert.That(dark.Count, Is.GreaterThan(0));

            bool anyChanged = false;
            for (int i = 0; i < dark.Count; i++)
            {
                if (dark[i] != light[i]) anyChanged = true;
            }

            Assert.That(anyChanged, Is.True,
                "The toolbar and status bar painted identically under the Dark and Light themes, "
                + "so they are not reading RetroCore's theme brushes at all.");
        }

        [AvaloniaTest]
        public void ChromeUsesThePanelBrushTheThemeDefines()
        {
            // Stronger than "it changed": it must be the brush the theme actually publishes, so a
            // future edit cannot satisfy the test above with some other arbitrary colour.
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);

            global::Avalonia.Application? app = global::Avalonia.Application.Current;
            Assert.That(app, Is.Not.Null);
            Assert.That(app!.Resources.TryGetResource("PanelBackgroundBrush", app.ActualThemeVariant,
                out object? expected), Is.True, "The theme must publish PanelBackgroundBrush.");

            Color expectedColour = ((ISolidColorBrush)expected!).Color;

            List<Color> actual = ChromeColoursUnder(BuiltInThemes.Dark);
            for (int i = 0; i < actual.Count; i++)
            {
                Assert.That(actual[i], Is.EqualTo(expectedColour),
                    "A chrome strip is not painted with the theme's PanelBackgroundBrush.");
            }
        }
    }
}
