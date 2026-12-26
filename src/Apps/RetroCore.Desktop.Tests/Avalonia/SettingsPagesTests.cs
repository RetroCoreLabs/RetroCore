//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using RetroCore.Desktop.Themes;
using RetroCore.Desktop.Views;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// RetroCore's own pages of the Settings tab (Display, Terminal, MCP, DAP), drawn headlessly in a
    /// plain test window: the controls exist, nothing is stored before Save, Cancel throws changes
    /// away, and the pages paint in the theme's colours.
    /// </summary>
    /// <remarks>
    /// These pages were the separate Preferences window until 2026-12-03, when Ronny ordered that
    /// window removed and Save and Cancel added to Settings; the window's tests moved here.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class SettingsPagesTests
    {
        /// <summary>Shows the pages in a test window painted with the theme's control ground, as the tab paints them.</summary>
        /// <param name="pages">The pages.</param>
        /// <returns>The window.</returns>
        private static Window Show(SettingsPages pages)
        {
            Window window = new Window { Width = 480, Height = 560, Content = pages };
            window.Bind(Window.BackgroundProperty, window.GetResourceObservable("ControlBackgroundBrush"));
            window.Show();
            return window;
        }

        /// <summary>The pages load without throwing: a bad style selector or missing resource throws here.</summary>
        [AvaloniaTest]
        public void Pages_LoadWithoutThrowing()
        {
            Assert.DoesNotThrow(() =>
            {
                Window window = Show(new SettingsPages());
                window.Close();
            });
        }

        /// <summary>Each page RetroCore adds is there, by name; Appearance is RetroFrame's own page now.</summary>
        [AvaloniaTest]
        public void Pages_AreDisplayTerminalMcpDap()
        {
            SettingsPages pages = new SettingsPages();
            List<string> titles = new List<string>();
            IReadOnlyList<RetroFrame.Avalonia.Controls.SettingsSection> sections = pages.TakePages();
            for (int i = 0; i < sections.Count; i++)
            {
                titles.Add(sections[i].Title);
                Assert.That(sections[i].Content, Is.Not.Null, sections[i].Title + " has its page");
            }

            // Storage (where the files are, and Move home) added 2026-12-04 on Ronny's order.
            Assert.That(titles, Is.EqualTo(new[] { "Display", "Terminal", "MCP", "DAP", "Storage" }));
        }

        /// <summary>The MCP page has its switch and a port box limited to real ports.</summary>
        [AvaloniaTest]
        public void McpPage_HasEnableAndPortControls()
        {
            SettingsPages pages = new SettingsPages();
            CheckBox? enabled = pages.FindControl<CheckBox>("McpEnabledCheck");
            NumericUpDown? port = pages.FindControl<NumericUpDown>("McpPortUpDown");
            Assert.That(enabled, Is.Not.Null);
            Assert.That(port, Is.Not.Null);
            Assert.That(port!.Minimum, Is.EqualTo(1));
            Assert.That(port.Maximum, Is.EqualTo(65535));
        }

        /// <summary>
        /// A Display change is stored only by Save, and only then is the shell told (so the picture
        /// follows); Cancel puts the stored choice back in the controls.
        /// </summary>
        [AvaloniaTest]
        public void DisplayPage_StoresOnSave_AndCancelPutsItBack()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreSettingsDisplay");
            string noLegacy = System.IO.Path.Combine(temp.Path, "no-such-legacy.json");
            RetroCore.Desktop.Hosting.Config.RetroCoreConfigService config =
                new RetroCore.Desktop.Hosting.Config.RetroCoreConfigService(temp.Path, noLegacy);

            SettingsPages pages = new SettingsPages();
            Window window = Show(pages);
            try
            {
                ComboBox combo = pages.FindControl<ComboBox>("ScalingCombo")!;
                CheckBox smooth = pages.FindControl<CheckBox>("SmoothCheck")!;
                Assert.That(combo.IsEnabled, Is.False, "with no config attached a choice could not be stored, so it must not look usable");

                int changes = 0;
                pages.UseDisplayConfig(config, () => changes++);
                Assert.That(combo.IsEnabled, Is.True);
                Assert.That(combo.SelectedIndex, Is.EqualTo(2), "a fresh config shows integer scaling");
                Assert.That(smooth.IsChecked, Is.False, "a fresh config shows sharp pixels");
                Assert.That(pages.HasChanges, Is.False, "filling the controls is not a change");

                combo.SelectedIndex = 1;
                smooth.IsChecked = true;
                Assert.That(pages.HasChanges, Is.True);
                Assert.That(changes, Is.Zero, "nothing reaches the shell before Save");
                Assert.That(Reread(temp.Path, noLegacy).GetDisplayScaling(), Is.EqualTo(RetroCore.Desktop.Controls.DisplayScalingMode.Integer), "nothing is stored before Save");

                pages.Cancel();
                Assert.That(combo.SelectedIndex, Is.EqualTo(2), "Cancel shows the stored choice again");
                Assert.That(smooth.IsChecked, Is.False);
                Assert.That(pages.HasChanges, Is.False);

                combo.SelectedIndex = 1;
                smooth.IsChecked = true;
                Assert.That(pages.Save(out string? restart), Is.Null);
                Assert.That(restart, Is.Null, "the display follows at once, no restart");
                Assert.That(changes, Is.EqualTo(1), "Save tells the shell once");
                Assert.That(Reread(temp.Path, noLegacy).GetDisplayScaling(), Is.EqualTo(RetroCore.Desktop.Controls.DisplayScalingMode.Stretch), "the second entry is Stretch");
                Assert.That(Reread(temp.Path, noLegacy).GetDisplaySmoothing(), Is.True);
                Assert.That(pages.HasChanges, Is.False);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The MCP switch changes the theme manager only on Save, and the restart line names it; a
        /// custom terminal colour that is not a colour stops the save with a plain message.
        /// </summary>
        [AvaloniaTest]
        public void McpAndTerminal_StoreOnSave_AndABadColourIsRefused()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreSettingsMcp");
            ThemeManager tm = ThemeManager.Instance;
            bool mcpBefore = tm.McpEnabled;
            string colourBefore = tm.TerminalColourId;
            int foregroundBefore = tm.TerminalCustomForeground;
            int backgroundBefore = tm.TerminalCustomBackground;
            SettingsPages pages = new SettingsPages();
            Window window = Show(pages);
            try
            {
                CheckBox mcp = pages.FindControl<CheckBox>("McpEnabledCheck")!;
                mcp.IsChecked = !mcpBefore;
                Assert.That(tm.McpEnabled, Is.EqualTo(mcpBefore), "nothing changes before Save");

                ComboBox colours = pages.FindControl<ComboBox>("TerminalColourCombo")!;
                for (int i = 0; i < TerminalColourChoice.All.Length; i++)
                {
                    if (TerminalColourChoice.All[i].Id == TerminalColourChoice.CustomId) colours.SelectedIndex = i;
                }
                pages.FindControl<TextBox>("ForegroundHex")!.Text = "not a colour";
                string? problem = pages.Save(out string? restart);
                Assert.That(problem, Does.Contain("foreground"), "a bad colour is refused in plain words");
                Assert.That(tm.McpEnabled, Is.EqualTo(mcpBefore), "a refused save stores nothing of the MCP page");

                pages.FindControl<TextBox>("ForegroundHex")!.Text = "#33FF33";
                Assert.That(pages.Save(out restart), Is.Null);
                Assert.That(tm.McpEnabled, Is.EqualTo(!mcpBefore), "Save stores it");
                Assert.That(tm.TerminalColourId, Is.EqualTo(TerminalColourChoice.CustomId));
                Assert.That(restart, Does.Contain("MCP server"), "the MCP server changes only at the next launch, and the restart line says so");
            }
            finally
            {
                window.Close();
                tm.McpEnabled = mcpBefore;
                tm.TerminalColourId = colourBefore;
                tm.TerminalCustomForeground = foregroundBefore;
                tm.TerminalCustomBackground = backgroundBefore;
            }
        }

        /// <summary>The pages paint more than a flat rectangle: a page whose styles failed paints one colour.</summary>
        [AvaloniaTest]
        public void Pages_RenderMoreThanOneColour()
        {
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            Window window = Show(new SettingsPages());
            WriteableBitmap frame = window.CaptureRenderedFrame()!;
            Assert.That(frame, Is.Not.Null, "no rendered frame at all");
            uint[] pixels = ReadPixels(frame);
            HashSet<uint> distinct = new HashSet<uint>();
            for (int i = 0; i < pixels.Length; i++)
            {
                distinct.Add(pixels[i]);
                if (distinct.Count > 8) break;
            }

            Assert.That(distinct.Count, Is.GreaterThan(2), "the pages painted almost one flat colour (" + distinct.Count + ")");
            window.Close();
        }

        /// <summary>The pages paint the applied theme: Light is brighter than Dark.</summary>
        [AvaloniaTest]
        public void Pages_PaintTheAppliedThemeBackground()
        {
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Light, persist: false);
            Window window = Show(new SettingsPages());
            uint[] light = ReadPixels(window.CaptureRenderedFrame()!);
            window.Close();

            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            Window window2 = Show(new SettingsPages());
            uint[] dark = ReadPixels(window2.CaptureRenderedFrame()!);
            window2.Close();

            double lightMean = MeanBrightness(light);
            double darkMean = MeanBrightness(dark);
            Assert.That(lightMean, Is.GreaterThan(darkMean + 0.15),
                "Light did not render brighter than Dark (light=" + lightMean.ToString("F2") + " dark=" + darkMean.ToString("F2") + ")");
        }

        private static RetroCore.Desktop.Hosting.Config.RetroCoreConfigService Reread(string root, string noLegacy)
        {
            return new RetroCore.Desktop.Hosting.Config.RetroCoreConfigService(root, noLegacy);
        }

        private static uint[] ReadPixels(WriteableBitmap frame)
        {
            int w = frame.PixelSize.Width;
            int h = frame.PixelSize.Height;
            uint[] result = new uint[w * h];

            using (global::Avalonia.Platform.ILockedFramebuffer buffer = frame.Lock())
            {
                unsafe
                {
                    for (int y = 0; y < h; y++)
                    {
                        byte* row = (byte*)buffer.Address + (y * buffer.RowBytes);
                        for (int x = 0; x < w; x++)
                        {
                            byte* px = row + (x * 4);
                            result[(y * w) + x] =
                                (uint)((px[3] << 24) | (px[2] << 16) | (px[1] << 8) | px[0]);
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>Mean perceived brightness of a frame, 0..1.</summary>
        /// <param name="pixels">Packed BGRA pixels.</param>
        /// <returns>Average brightness.</returns>
        private static double MeanBrightness(uint[] pixels)
        {
            double total = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                uint p = pixels[i];
                double r = (p >> 16) & 0xFF;
                double g = (p >> 8) & 0xFF;
                double b = p & 0xFF;
                total += ((0.2126 * r) + (0.7152 * g) + (0.0722 * b)) / 255.0;
            }
            return pixels.Length == 0 ? 0 : total / pixels.Length;
        }
    }
}
