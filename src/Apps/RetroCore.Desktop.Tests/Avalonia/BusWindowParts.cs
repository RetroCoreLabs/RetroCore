//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>What the tests of the Bus Activity window need to look at what a user sees.</summary>
    internal static class BusWindowParts
    {
        /// <summary>Reads, draws and lets the window lay itself out.</summary>
        /// <param name="window">The window.</param>
        public static void Refresh(BusActivityWindow window)
        {
            window.RefreshNow();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }

        /// <summary>Gives every part of a kind below a control.</summary>
        /// <typeparam name="T">The kind.</typeparam>
        /// <param name="root">The control.</param>
        /// <returns>The parts.</returns>
        public static List<T> Of<T>(Visual root)
            where T : class
        {
            List<T> parts = new List<T>();
            using IEnumerator<Visual> all = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is T part) parts.Add(part);
            }
            return parts;
        }

        /// <summary>Gives every text in sight.</summary>
        /// <param name="root">Where to look.</param>
        /// <returns>The texts.</returns>
        public static List<string> Texts(Visual root)
        {
            List<string> words = new List<string>();
            List<TextBlock> texts = Of<TextBlock>(root);
            for (int i = 0; i < texts.Count; i++)
            {
                if (texts[i].IsEffectivelyVisible && !string.IsNullOrEmpty(texts[i].Text)) words.Add(texts[i].Text!);
            }
            return words;
        }

        /// <summary>Clicks the first button in sight with these words on it.</summary>
        /// <param name="window">The window.</param>
        /// <param name="words">The words.</param>
        public static void Click(Window window, string words)
        {
            List<Button> buttons = Of<Button>(window);
            for (int i = 0; i < buttons.Count; i++)
            {
                if (!buttons[i].IsEffectivelyVisible || !Texts(buttons[i]).Contains(words)) continue;
                buttons[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                return;
            }
            Assert.Fail("no button " + words);
        }

        /// <summary>Checks that each text stands out from the nearest ground behind it: 4.5 to 1, WCAG 2.1 AA.</summary>
        /// <param name="window">The window.</param>
        /// <param name="when">What is shown.</param>
        /// <param name="least">How many texts must be there, so an empty window does not pass.</param>
        public static void AssertReadable(Window window, string when, int least)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            List<TextBlock> texts = Of<TextBlock>(window);
            int seen = 0;
            for (int i = 0; i < texts.Count; i++)
            {
                if (!texts[i].IsEffectivelyVisible || string.IsNullOrEmpty(texts[i].Text) || !texts[i].IsEffectivelyEnabled) continue;
                // The grey words in an empty field are the field's own.
                if (texts[i].Name == "PART_Placeholder" || texts[i].Name == "PART_Watermark") continue;
                Color ground = Colors.Transparent;
                for (Visual? at = texts[i]; at != null && ground.A < 255; at = global::Avalonia.VisualTree.VisualExtensions.GetVisualParent(at))
                {
                    IBrush? brush = at is Border border ? border.Background
                        : at is global::Avalonia.Controls.Presenters.ContentPresenter presenter ? presenter.Background
                        : at is Window top ? top.Background : null;
                    if (brush is ISolidColorBrush solid && solid.Color.A == 255 && solid.Opacity == 1) ground = solid.Color;
                }
                seen++;
                Color text = ((ISolidColorBrush)texts[i].Foreground!).Color;
                Assert.That(UiContrast.Of(text, ground), Is.GreaterThanOrEqualTo(4.5), when + ": " + texts[i].Text + " is " + text + " on " + ground);
            }
            Assert.That(seen, Is.GreaterThanOrEqualTo(least), when);
        }

        /// <summary>Checks that no button, box or list runs out of the window or is made narrower than it needs.</summary>
        /// <param name="window">The window.</param>
        /// <param name="when">What is shown.</param>
        /// <param name="least">How many must be there.</param>
        public static void AssertInside(Window window, string when, int least)
        {
            Rect inside = new Rect(window.ClientSize);
            List<Control> parts = Of<Control>(window);
            int seen = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                Control part = parts[i];
                if (!(part is Button || part is ComboBox || part is CheckBox) || part.TemplatedParent != null || !part.IsEffectivelyVisible) continue;
                // What is in a list or a page that scrolls may be out of sight.
                if (global::Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ScrollViewer>(part) != null) continue;
                seen++;
                Point corner = global::Avalonia.VisualExtensions.TranslatePoint(part, new Point(part.Bounds.Width, part.Bounds.Height), window)!.Value;
                string what = when + ": " + part.GetType().Name + " " + string.Join(" ", Texts(part));
                Assert.That(corner.X <= inside.Right && corner.Y <= inside.Bottom, Is.True, what + " ends at " + corner + " in " + inside);
                Assert.That(part.Bounds.Width + 0.5, Is.GreaterThanOrEqualTo(part.DesiredSize.Width - part.Margin.Left - part.Margin.Right), what);
            }
            Assert.That(seen, Is.GreaterThanOrEqualTo(least), when);
        }
    }
}
