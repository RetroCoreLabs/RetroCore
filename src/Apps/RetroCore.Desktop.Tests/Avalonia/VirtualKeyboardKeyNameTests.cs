//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using RetroCore.Abstractions.Input;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Themes;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Keyboard > "Show key names on hover": a drawn key shows its name (such as the 4580
    /// position A49) and the PC keys that press it, only while the choice is on (Ronny, 2026-12-19).
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class VirtualKeyboardKeyNameTests
    {
        /// <summary>
        /// Off: no hover text. On: the key name and its PC keys. Off again: gone, on the open keyboard.
        /// </summary>
        [AvaloniaTest]
        public void KeyNameShowsOnHoverOnlyWhileTheChoiceIsOn()
        {
            bool before = ThemeManager.Instance.KeyNamesOnHover;
            ThemeManager.Instance.KeyNamesOnHover = false;
            Window window = new Window();
            try
            {
                PcKey[] pcKeys = { new PcKey(HostKey.Tab), new PcKey(HostKey.Tab, KeyModifiers.Control) };
                KeyLegend[] legends = { new KeyLegend("09", LegendPosition.Center) };
                KeyOutput[] outputs = { KeyOutput.Host(HostKey.Tab) };
                KeyDefinition key = new KeyDefinition(0, 0, 1, 1, KeyCategory.Alphanumeric, KeyRenderMode.Text, null,
                    KeyModifier.None, legends, outputs, -1, -1, null, "A49", pcKeys);
                KeyDefinition[] keys = { key };
                KeyboardSection[] sections = { new KeyboardSection("Main", 0, 0, keys) };
                VirtualKeyboardControl control = new VirtualKeyboardControl();
                control.SetLayout(new KeyboardLayout("test", "Test", sections));
                window.Content = control;
                window.Show();

                Button button = FindKeyButton(control, key);
                Assert.That(ToolTip.GetTip(button), Is.Null, "no hover text while the choice is off");

                ThemeManager.Instance.KeyNamesOnHover = true;
                Assert.That(ToolTip.GetTip(button), Is.EqualTo("Key A49\nPC: Tab, Control+Tab"), "hover text once the choice is on");

                ThemeManager.Instance.KeyNamesOnHover = false;
                Assert.That(ToolTip.GetTip(button), Is.Null, "hover text gone once the choice is off again");
            }
            finally
            {
                window.Close();
                ThemeManager.Instance.KeyNamesOnHover = before;
            }
        }

        private static Button FindKeyButton(global::Avalonia.LogicalTree.ILogical root, KeyDefinition key)
        {
            List<global::Avalonia.LogicalTree.ILogical> pending = new List<global::Avalonia.LogicalTree.ILogical> { root };
            for (int i = 0; i < pending.Count; i++)
            {
                if (pending[i] is Button button && ReferenceEquals(button.Tag, key))
                {
                    return button;
                }
                IReadOnlyList<global::Avalonia.LogicalTree.ILogical> children = pending[i].LogicalChildren;
                for (int c = 0; c < children.Count; c++)
                {
                    pending.Add(children[c]);
                }
            }
            Assert.Fail("the key's button was not drawn");
            return null!;
        }
    }
}
