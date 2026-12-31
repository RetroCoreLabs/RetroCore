//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Desktop.Controls;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// What the on-screen keyboards of all machines look like when drawn: the print on each key is
    /// measured by its ink, not by the box around the text.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class KeyboardDrawingTests
    {
        // One of each keyboard. The Amiga's other models and countries are in AmigaKeyboardPictureTests.
        private static readonly System.Type[] s_machines =
        {
            typeof(RetroCore.Machines.BBCMicro.BBCMicroMachine),
            typeof(RetroCore.Machines.AppleII.AppleIIPlusMachine),
            typeof(RetroCore.Machines.AppleII.AppleIIeMachine),
            typeof(RetroCore.Machines.Amiga.Amiga500Machine),
            typeof(RetroCore.Machines.C64.C64Machine),
            typeof(RetroCore.Machines.C128.C128Machine),
            typeof(RetroCore.Machines.CommodoreLCD.CommodoreLcdMachine),
            typeof(RetroCore.Machines.Dragon.Dragon32Machine),
            typeof(RetroCore.Machines.Dragon.Dragon64Machine),
            typeof(RetroCore.Machines.TDV2200.TDV2200Machine),
            typeof(RetroCore.Machines.TDV2215.TDV2215Machine),
            typeof(RetroCore.Machines.ZXSpectrum.ZXSpectrumMachine),
            typeof(RetroCore.Machines.Coco.Coco2Machine),
            typeof(RetroCore.Machines.Coco.Coco3Machine),
            typeof(RetroCore.Machines.Tiki100.Tiki100Machine),
        };

        [AvaloniaTest]
        public void EveryPrint_IsInsideItsKeyAndTouchesNoOther([ValueSource(nameof(s_machines))] System.Type machine)
        {
            KeyboardLayout layout = LayoutOf(machine);
            VirtualKeyboardControl control = new VirtualKeyboardControl();
            control.SetLayout(layout);
            Window window = new Window { Content = control, Width = control.NaturalWidth, Height = control.NaturalHeight };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                WriteableBitmap? picture = window.CaptureRenderedFrame();
                Assert.That(picture, Is.Not.Null);
                string path = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, "keyboard-" + machine.Name + ".png");
                picture!.Save(path, PngBitmapEncoderOptions.Default);
                TestContext.Out.WriteLine(path);

                StringBuilder faults = new StringBuilder();
                int measured = 0;
                List<Button> buttons = ButtonsOf(control);
                for (int b = 0; b < buttons.Count; b++)
                {
                    KeyDefinition key = (KeyDefinition)buttons[b].Tag!;
                    List<(string Name, Rect Ink)> prints = PrintsOf(buttons[b]);
                    measured += prints.Count;
                    Rect cap = new Rect(buttons[b].Bounds.Size);
                    for (int i = 0; i < prints.Count; i++)
                    {
                        if (!cap.Contains(prints[i].Ink)) faults.AppendLine(NameOf(key) + ": '" + prints[i].Name + "' runs off the key: " + prints[i].Ink + " in " + cap.Size);
                        for (int j = i + 1; j < prints.Count; j++)
                        {
                            if (prints[i].Ink.Intersects(prints[j].Ink)) faults.AppendLine(NameOf(key) + ": '" + prints[i].Name + "' runs into '" + prints[j].Name + "'");
                        }
                    }
                }
                List<TextBlock> texts = TextsOf(control);
                for (int i = 0; i < texts.Count; i++)
                {
                    // Letters with a tail reach below the text block, which cuts them off when it clips.
                    Rect? ink = InkOf(texts[i]);
                    if (texts[i].ClipToBounds && ink != null && ink.Value.Bottom > texts[i].Bounds.Height + 0.1) faults.AppendLine("'" + texts[i].Text + "' is cut off at the foot");
                }
                List<TextBlock> beside = TextsBesideTheKeys(control);
                for (int i = 0; i < beside.Count; i++)
                {
                    Rect first = OnTheKeyboard(beside[i], control);
                    for (int j = i + 1; j < beside.Count; j++)
                    {
                        if (first.Intersects(OnTheKeyboard(beside[j], control))) faults.AppendLine("beside the keys '" + beside[i].Text + "' runs into '" + beside[j].Text + "'");
                    }
                }
                Assert.That(measured, Is.GreaterThan(30), "prints found");
                Assert.That(faults.ToString(), Is.Empty);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void NoTwoKeys_LieOverEachOther([ValueSource(nameof(s_machines))] System.Type machine)
        {
            AssertNoKeyLiesOverAnother(LayoutOf(machine));
        }

        /// <summary>
        /// Checks that every key has its own place, by asking which key is under a grid of points.
        /// </summary>
        /// <param name="layout">
        /// The keyboard.
        /// </param>
        internal static void AssertNoKeyLiesOverAnother(KeyboardLayout layout)
        {
            VirtualKeyboardControl control = new VirtualKeyboardControl();
            control.SetLayout(layout);
            Window window = new Window { Content = control, Width = control.NaturalWidth, Height = control.NaturalHeight };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                List<Button> buttons = ButtonsOf(control);
                List<(string Name, Geometry Outline, Matrix ToKey)> caps = new List<(string, Geometry, Matrix)>();
                for (int i = 0; i < buttons.Count; i++)
                {
                    global::Avalonia.Controls.Shapes.Path cap = (global::Avalonia.Controls.Shapes.Path)((Canvas)buttons[i].Content!).Children[0];
                    caps.Add((NameOf((KeyDefinition)buttons[i].Tag!), cap.Data!, window.TransformToVisual(cap)!.Value));
                }
                SortedSet<string> faults = new SortedSet<string>();
                for (double y = 1; y < window.Height; y += 3)
                {
                    for (double x = 1; x < window.Width; x += 3)
                    {
                        string? under = null;
                        for (int i = 0; i < caps.Count; i++)
                        {
                            if (!caps[i].Outline.FillContains(new Point(x, y).Transform(caps[i].ToKey))) continue;
                            if (under != null) faults.Add(under + " and " + caps[i].Name);
                            under = caps[i].Name;
                        }
                    }
                }
                Assert.That(caps, Has.Count.GreaterThan(30), "keys drawn");
                Assert.That(string.Join("\n", faults), Is.Empty, layout.Id);
            }
            finally
            {
                window.Close();
            }
        }

        // The two grounds a print can have: the key's own colour, or the theme's.
        [AvaloniaTest]
        public void PrintWithoutAColour_CanBeReadOnItsKey_InEveryTheme([Values("Light", "Dark")] string theme)
        {
            RetroCore.Desktop.Themes.ThemeDefinition before = RetroCore.Desktop.Themes.ThemeManager.Instance.CurrentTheme;
            RetroCore.Desktop.Themes.ThemeManager.Instance.ApplyTheme(theme == "Light" ? RetroCore.Desktop.Themes.BuiltInThemes.Light : RetroCore.Desktop.Themes.BuiltInThemes.Dark, persist: false);
            string?[] colours = { null, "function", "break", "#EBEBE1", "#D2A046", "#8C5F37", "#202020" };
            KeyDefinition[] keys = new KeyDefinition[colours.Length + 1];
            for (int i = 0; i < colours.Length; i++) keys[i] = Plain(i, colours[i], null);
            keys[colours.Length] = Plain(colours.Length, "#202020", new KeyShape(topColor: "#F5F5F0"));
            VirtualKeyboardControl control = new VirtualKeyboardControl();
            control.SetLayout(new KeyboardLayout("test", "Test", new[] { new KeyboardSection("Main", 0, 0, keys) }));
            Window window = new Window { Content = control };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                List<Button> buttons = ButtonsOf(control);
                for (int i = 0; i < buttons.Count; i++)
                {
                    Canvas face = (Canvas)buttons[i].Content!;
                    Color ground = default;
                    Color ink = default;
                    for (int c = 0; c < face.Children.Count; c++)
                    {
                        // The round top, when there is one, comes after the outline.
                        if (face.Children[c] is global::Avalonia.Controls.Shapes.Path cap && cap.Classes.Contains("keycap")) ground = Over(cap.Fill, window.Background);
                        if (face.Children[c] is TextBlock text) ink = ((ISolidColorBrush)text.Foreground!).Color;
                    }
                    double contrast = Contrast(ink, ground);
                    TestContext.Out.WriteLine(theme + " key " + i + ": print " + ink + " on " + ground + ", contrast " + contrast.ToString("F1", CultureInfo.InvariantCulture));
                    Assert.That(contrast, Is.GreaterThan(3), "key " + i + ", print " + ink + " on " + ground);
                }
            }
            finally
            {
                window.Close();
                RetroCore.Desktop.Themes.ThemeManager.Instance.ApplyTheme(before, persist: false);
            }
        }

        private static KeyDefinition Plain(int column, string? colour, KeyShape? shape) =>
            new KeyDefinition(0, column, 1, 1, KeyCategory.Alphanumeric, KeyRenderMode.Text, colour, KeyModifier.None,
                new[] { new KeyLegend("A") }, new[] { KeyOutput.Char('a') }, -1, -1, shape: shape);

        // The colour seen when a brush, which may be partly clear, lies over the window.
        private static Color Over(IBrush? brush, IBrush? window)
        {
            ISolidColorBrush top = (ISolidColorBrush)brush!;
            Color below = window is ISolidColorBrush solid ? solid.Color : Colors.White;
            double part = top.Color.A / 255.0 * top.Opacity;
            return Color.FromRgb(Mix(top.Color.R, below.R, part), Mix(top.Color.G, below.G, part), Mix(top.Color.B, below.B, part));
        }

        private static byte Mix(byte top, byte below, double part) => (byte)((top * part) + (below * (1 - part)));

        // WCAG 2 contrast: 1 for the same colour, 21 for black on white.
        private static double Contrast(Color a, Color b)
        {
            double first = Luminance(a);
            double second = Luminance(b);
            return (System.Math.Max(first, second) + 0.05) / (System.Math.Min(first, second) + 0.05);
        }

        private static double Luminance(Color c) => (0.2126 * Linear(c.R)) + (0.7152 * Linear(c.G)) + (0.0722 * Linear(c.B));

        private static double Linear(byte part) =>
            part / 255.0 <= 0.04045 ? part / 255.0 / 12.92 : System.Math.Pow(((part / 255.0) + 0.055) / 1.055, 2.4);

        private static KeyboardLayout LayoutOf(System.Type machine)
        {
            object made = System.Activator.CreateInstance(machine)!;
            try
            {
                return ((IVirtualKeyboardMachine)made).GetKeyboardLayout();
            }
            finally
            {
                (made as System.IDisposable)?.Dispose();
            }
        }

        private static List<Button> ButtonsOf(Visual root)
        {
            List<Button> found = new List<Button>();
            List<Visual> pending = new List<Visual> { root };
            for (int i = 0; i < pending.Count; i++)
            {
                if (pending[i] is Button button && button.Tag is KeyDefinition) found.Add(button);
                pending.AddRange(pending[i].GetVisualChildren());
            }
            return found;
        }

        // Every text, drawn symbol, character graphic and lamp on a key, with the rectangle its ink covers.
        private static List<(string Name, Rect Ink)> PrintsOf(Button button)
        {
            List<(string, Rect)> prints = new List<(string, Rect)>();
            Canvas face = (Canvas)button.Content!;
            for (int i = 0; i < face.Children.Count; i++)
            {
                Control child = face.Children[i];
                Rect ink;
                string name = child.GetType().Name;
                if (child is TextBlock text)
                {
                    name = text.Text ?? string.Empty;
                    Rect? found = InkOf(text);
                    if (found == null) continue;
                    ink = found.Value;
                }
                else if (child is global::Avalonia.Controls.Shapes.Path path)
                {
                    if (path.Classes.Contains("keycap") || path.Classes.Contains("keyveil") || path.Classes.Contains("keygloss") || path.Classes.Contains("keystroke")) continue;
                    name = path.Name ?? "symbol";
                    ink = path.Data!.Bounds;
                }
                else
                {
                    ink = new Rect(child.Bounds.Size);
                }
                Matrix place = child.TransformToVisual(button)!.Value;
                prints.Add((name.Replace("\n", " "), ink.TransformToAABB(place)));
            }
            return prints;
        }

        // The rectangle the ink of a text covers, in the text block's own coordinates.
        private static Rect? InkOf(TextBlock text)
        {
            FormattedText drawn = new FormattedText(text.Text ?? string.Empty, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(text.FontFamily, text.FontStyle, text.FontWeight), text.FontSize, Brushes.Black)
            {
                TextAlignment = text.TextAlignment,
            };
            if (!double.IsNaN(text.LineHeight)) drawn.LineHeight = text.LineHeight;
            Geometry? outline = drawn.BuildGeometry(default);
            if (outline == null || outline.Bounds.Width <= 0) return null;
            Rect ink = outline.Bounds;
            // A text block wider than its text sets the text in the middle.
            if (!double.IsNaN(text.Width) && text.TextAlignment == TextAlignment.Center) ink = ink.Translate(new Vector((text.Width - drawn.Width) / 2, 0));
            return ink;
        }

        private static Rect OnTheKeyboard(TextBlock text, Visual keyboard) =>
            InkOf(text)!.Value.TransformToAABB(text.TransformToVisual(keyboard)!.Value);

        private static List<TextBlock> TextsOf(Visual root)
        {
            List<TextBlock> found = new List<TextBlock>();
            List<Visual> pending = new List<Visual> { root };
            for (int i = 0; i < pending.Count; i++)
            {
                if (pending[i] is TextBlock text && !string.IsNullOrWhiteSpace(text.Text)) found.Add(text);
                pending.AddRange(pending[i].GetVisualChildren());
            }
            return found;
        }

        // The texts above and below the keys and at the lamps.
        private static List<TextBlock> TextsBesideTheKeys(Visual root)
        {
            List<TextBlock> found = TextsOf(root);
            for (int i = found.Count - 1; i >= 0; i--)
            {
                if (found[i].FindAncestorOfType<Button>() != null) found.RemoveAt(i);
            }
            return found;
        }

        private static string NameOf(KeyDefinition key) =>
            key.Id ?? (key.Legends.Count == 0 ? "key without print" : key.Legends[0].Text.Replace("\n", " "));
    }
}
