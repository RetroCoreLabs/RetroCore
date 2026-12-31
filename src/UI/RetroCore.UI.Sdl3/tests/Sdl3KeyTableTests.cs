//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using SDL3;

namespace RetroCore.UI.Sdl3.Tests
{
    /// <summary>
    /// The whole key table retrocore-cli and GraphicsMachineRunner share, row by row.
    /// </summary>
    [TestFixture]
    public sealed class Sdl3KeyTableTests
    {
        private static readonly Dictionary<SDL.Keycode, HostKey> Expected = new Dictionary<SDL.Keycode, HostKey>
        {
            [SDL.Keycode.Escape] = HostKey.Escape,
            [SDL.Keycode.Return] = HostKey.Return,
            [SDL.Keycode.Backspace] = HostKey.Back,
            [SDL.Keycode.Tab] = HostKey.Tab,
            [SDL.Keycode.Space] = HostKey.Space,
            [SDL.Keycode.Delete] = HostKey.Delete,
            [SDL.Keycode.Insert] = HostKey.Insert,
            [SDL.Keycode.Home] = HostKey.Home,
            [SDL.Keycode.End] = HostKey.End,
            [SDL.Keycode.Pageup] = HostKey.PageUp,
            [SDL.Keycode.Pagedown] = HostKey.PageDown,
            [SDL.Keycode.PrintScreen] = HostKey.PrintScreen,
            [SDL.Keycode.ScrollLock] = HostKey.Scroll,
            [SDL.Keycode.Pause] = HostKey.Pause,
            [SDL.Keycode.Capslock] = HostKey.CapsLock,
            [SDL.Keycode.NumLockClear] = HostKey.NumLock,
            [SDL.Keycode.Left] = HostKey.Left,
            [SDL.Keycode.Right] = HostKey.Right,
            [SDL.Keycode.Up] = HostKey.Up,
            [SDL.Keycode.Down] = HostKey.Down,
            [SDL.Keycode.LShift] = HostKey.LeftShift,
            [SDL.Keycode.RShift] = HostKey.RightShift,
            [SDL.Keycode.LCtrl] = HostKey.LeftCtrl,
            [SDL.Keycode.RCtrl] = HostKey.RightCtrl,
            [SDL.Keycode.LAlt] = HostKey.LeftAlt,
            [SDL.Keycode.RAlt] = HostKey.RightAlt,
            [SDL.Keycode.LGUI] = HostKey.LWin,
            [SDL.Keycode.RGUI] = HostKey.RWin,
            [SDL.Keycode.Application] = HostKey.Apps,
            [SDL.Keycode.A] = HostKey.A,
            [SDL.Keycode.B] = HostKey.B,
            [SDL.Keycode.C] = HostKey.C,
            [SDL.Keycode.D] = HostKey.D,
            [SDL.Keycode.E] = HostKey.E,
            [SDL.Keycode.F] = HostKey.F,
            [SDL.Keycode.G] = HostKey.G,
            [SDL.Keycode.H] = HostKey.H,
            [SDL.Keycode.I] = HostKey.I,
            [SDL.Keycode.J] = HostKey.J,
            [SDL.Keycode.K] = HostKey.K,
            [SDL.Keycode.L] = HostKey.L,
            [SDL.Keycode.M] = HostKey.M,
            [SDL.Keycode.N] = HostKey.N,
            [SDL.Keycode.O] = HostKey.O,
            [SDL.Keycode.P] = HostKey.P,
            [SDL.Keycode.Q] = HostKey.Q,
            [SDL.Keycode.R] = HostKey.R,
            [SDL.Keycode.S] = HostKey.S,
            [SDL.Keycode.T] = HostKey.T,
            [SDL.Keycode.U] = HostKey.U,
            [SDL.Keycode.V] = HostKey.V,
            [SDL.Keycode.W] = HostKey.W,
            [SDL.Keycode.X] = HostKey.X,
            [SDL.Keycode.Y] = HostKey.Y,
            [SDL.Keycode.Z] = HostKey.Z,
            [SDL.Keycode.Alpha0] = HostKey.D0,
            [SDL.Keycode.Alpha1] = HostKey.D1,
            [SDL.Keycode.Alpha2] = HostKey.D2,
            [SDL.Keycode.Alpha3] = HostKey.D3,
            [SDL.Keycode.Alpha4] = HostKey.D4,
            [SDL.Keycode.Alpha5] = HostKey.D5,
            [SDL.Keycode.Alpha6] = HostKey.D6,
            [SDL.Keycode.Alpha7] = HostKey.D7,
            [SDL.Keycode.Alpha8] = HostKey.D8,
            [SDL.Keycode.Alpha9] = HostKey.D9,
            [SDL.Keycode.F1] = HostKey.F1,
            [SDL.Keycode.F2] = HostKey.F2,
            [SDL.Keycode.F3] = HostKey.F3,
            [SDL.Keycode.F4] = HostKey.F4,
            [SDL.Keycode.F5] = HostKey.F5,
            [SDL.Keycode.F6] = HostKey.F6,
            [SDL.Keycode.F7] = HostKey.F7,
            [SDL.Keycode.F8] = HostKey.F8,
            [SDL.Keycode.F9] = HostKey.F9,
            [SDL.Keycode.F10] = HostKey.F10,
            [SDL.Keycode.F11] = HostKey.F11,
            [SDL.Keycode.F12] = HostKey.F12,
            [SDL.Keycode.Kp0] = HostKey.NumPad0,
            [SDL.Keycode.Kp1] = HostKey.NumPad1,
            [SDL.Keycode.Kp2] = HostKey.NumPad2,
            [SDL.Keycode.Kp3] = HostKey.NumPad3,
            [SDL.Keycode.Kp4] = HostKey.NumPad4,
            [SDL.Keycode.Kp5] = HostKey.NumPad5,
            [SDL.Keycode.Kp6] = HostKey.NumPad6,
            [SDL.Keycode.Kp7] = HostKey.NumPad7,
            [SDL.Keycode.Kp8] = HostKey.NumPad8,
            [SDL.Keycode.Kp9] = HostKey.NumPad9,
            [SDL.Keycode.KpPeriod] = HostKey.Decimal,
            [SDL.Keycode.KpDivide] = HostKey.Divide,
            [SDL.Keycode.KpMultiply] = HostKey.Multiply,
            [SDL.Keycode.KpMinus] = HostKey.Subtract,
            [SDL.Keycode.KpPlus] = HostKey.Add,
            [SDL.Keycode.KpEnter] = HostKey.NumPadEnter,
            [SDL.Keycode.Minus] = HostKey.OemMinus,
            [SDL.Keycode.Equals] = HostKey.OemPlus,
            [SDL.Keycode.Comma] = HostKey.OemComma,
            [SDL.Keycode.Period] = HostKey.OemPeriod,
            [SDL.Keycode.Slash] = HostKey.Oem2,
            [SDL.Keycode.Semicolon] = HostKey.Oem1,
            [SDL.Keycode.Apostrophe] = HostKey.Oem7,
            [SDL.Keycode.LeftBracket] = HostKey.Oem4,
            [SDL.Keycode.RightBracket] = HostKey.Oem6,
            [SDL.Keycode.Backslash] = HostKey.Oem5,
            [SDL.Keycode.Grave] = HostKey.Oem3,
            [(SDL.Keycode)0xE5] = HostKey.NordicAA,
            [(SDL.Keycode)0xE6] = HostKey.NordicAE,
            [(SDL.Keycode)0xF8] = HostKey.NordicOE,
            // AltGr on a layout with a third sign on its keys.
            [SDL.Keycode.Mode] = HostKey.RightAlt,
        };

        /// <summary>
        /// Each key of the table gives its machine key; every other key SDL names gives none.
        /// </summary>
        [Test]
        public void EveryKey_BecomesItsMachineKey()
        {
            Dictionary<SDL.Keycode, HostKey> all = new Dictionary<SDL.Keycode, HostKey>(Expected);
            SDL.Keycode[] named = Enum.GetValues<SDL.Keycode>();
            for (int i = 0; i < named.Length; i++)
            {
                all.TryAdd(named[i], HostKey.None);
            }

            SDL.Keycode[] keys = new SDL.Keycode[all.Count];
            all.Keys.CopyTo(keys, 0);
            StringBuilder wrong = new StringBuilder();
            for (int i = 0; i < keys.Length; i++)
            {
                HostKey got = Sdl3KeyTranslation.Translate(keys[i]);
                if (got != all[keys[i]]) wrong.AppendLine($"{keys[i]}: {got}, expected {all[keys[i]]}");
            }
            Assert.That(keys.Length, Is.GreaterThan(Expected.Count), "SDL names keys that are not in the table");
            Assert.That(wrong.ToString(), Is.Empty);
        }
    }
}
