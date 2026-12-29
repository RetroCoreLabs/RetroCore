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
using RetroCore.Tools.GraphicsMachineRunner;
using SDL2;

namespace RetroCore.UI.Sdl2.Tests
{
    /// <summary>
    /// GraphicsMachineRunner has an SDL2 window and shares the key table with retrocore-cli, which takes
    /// SDL3 keys. Every SDL2 key must still become the machine key it was when the table took SDL2 keys.
    /// </summary>
    [TestFixture]
    public sealed class Sdl2KeyNumbersTests
    {
        // The table as it was for SDL2 keys, row by row.
        private static readonly Dictionary<SDL.SDL_Keycode, HostKey> Expected = new Dictionary<SDL.SDL_Keycode, HostKey>
        {
            [SDL.SDL_Keycode.SDLK_ESCAPE] = HostKey.Escape,
            [SDL.SDL_Keycode.SDLK_RETURN] = HostKey.Return,
            [SDL.SDL_Keycode.SDLK_BACKSPACE] = HostKey.Back,
            [SDL.SDL_Keycode.SDLK_TAB] = HostKey.Tab,
            [SDL.SDL_Keycode.SDLK_SPACE] = HostKey.Space,
            [SDL.SDL_Keycode.SDLK_DELETE] = HostKey.Delete,
            [SDL.SDL_Keycode.SDLK_INSERT] = HostKey.Insert,
            [SDL.SDL_Keycode.SDLK_HOME] = HostKey.Home,
            [SDL.SDL_Keycode.SDLK_END] = HostKey.End,
            [SDL.SDL_Keycode.SDLK_PAGEUP] = HostKey.PageUp,
            [SDL.SDL_Keycode.SDLK_PAGEDOWN] = HostKey.PageDown,
            [SDL.SDL_Keycode.SDLK_PRINTSCREEN] = HostKey.PrintScreen,
            [SDL.SDL_Keycode.SDLK_SCROLLLOCK] = HostKey.Scroll,
            [SDL.SDL_Keycode.SDLK_PAUSE] = HostKey.Pause,
            [SDL.SDL_Keycode.SDLK_CAPSLOCK] = HostKey.CapsLock,
            [SDL.SDL_Keycode.SDLK_NUMLOCKCLEAR] = HostKey.NumLock,
            [SDL.SDL_Keycode.SDLK_LEFT] = HostKey.Left,
            [SDL.SDL_Keycode.SDLK_RIGHT] = HostKey.Right,
            [SDL.SDL_Keycode.SDLK_UP] = HostKey.Up,
            [SDL.SDL_Keycode.SDLK_DOWN] = HostKey.Down,
            [SDL.SDL_Keycode.SDLK_LSHIFT] = HostKey.LeftShift,
            [SDL.SDL_Keycode.SDLK_RSHIFT] = HostKey.RightShift,
            [SDL.SDL_Keycode.SDLK_LCTRL] = HostKey.LeftCtrl,
            [SDL.SDL_Keycode.SDLK_RCTRL] = HostKey.RightCtrl,
            [SDL.SDL_Keycode.SDLK_LALT] = HostKey.LeftAlt,
            [SDL.SDL_Keycode.SDLK_RALT] = HostKey.RightAlt,
            [SDL.SDL_Keycode.SDLK_LGUI] = HostKey.LWin,
            [SDL.SDL_Keycode.SDLK_RGUI] = HostKey.RWin,
            [SDL.SDL_Keycode.SDLK_APPLICATION] = HostKey.Apps,
            [SDL.SDL_Keycode.SDLK_a] = HostKey.A,
            [SDL.SDL_Keycode.SDLK_b] = HostKey.B,
            [SDL.SDL_Keycode.SDLK_c] = HostKey.C,
            [SDL.SDL_Keycode.SDLK_d] = HostKey.D,
            [SDL.SDL_Keycode.SDLK_e] = HostKey.E,
            [SDL.SDL_Keycode.SDLK_f] = HostKey.F,
            [SDL.SDL_Keycode.SDLK_g] = HostKey.G,
            [SDL.SDL_Keycode.SDLK_h] = HostKey.H,
            [SDL.SDL_Keycode.SDLK_i] = HostKey.I,
            [SDL.SDL_Keycode.SDLK_j] = HostKey.J,
            [SDL.SDL_Keycode.SDLK_k] = HostKey.K,
            [SDL.SDL_Keycode.SDLK_l] = HostKey.L,
            [SDL.SDL_Keycode.SDLK_m] = HostKey.M,
            [SDL.SDL_Keycode.SDLK_n] = HostKey.N,
            [SDL.SDL_Keycode.SDLK_o] = HostKey.O,
            [SDL.SDL_Keycode.SDLK_p] = HostKey.P,
            [SDL.SDL_Keycode.SDLK_q] = HostKey.Q,
            [SDL.SDL_Keycode.SDLK_r] = HostKey.R,
            [SDL.SDL_Keycode.SDLK_s] = HostKey.S,
            [SDL.SDL_Keycode.SDLK_t] = HostKey.T,
            [SDL.SDL_Keycode.SDLK_u] = HostKey.U,
            [SDL.SDL_Keycode.SDLK_v] = HostKey.V,
            [SDL.SDL_Keycode.SDLK_w] = HostKey.W,
            [SDL.SDL_Keycode.SDLK_x] = HostKey.X,
            [SDL.SDL_Keycode.SDLK_y] = HostKey.Y,
            [SDL.SDL_Keycode.SDLK_z] = HostKey.Z,
            [SDL.SDL_Keycode.SDLK_0] = HostKey.D0,
            [SDL.SDL_Keycode.SDLK_1] = HostKey.D1,
            [SDL.SDL_Keycode.SDLK_2] = HostKey.D2,
            [SDL.SDL_Keycode.SDLK_3] = HostKey.D3,
            [SDL.SDL_Keycode.SDLK_4] = HostKey.D4,
            [SDL.SDL_Keycode.SDLK_5] = HostKey.D5,
            [SDL.SDL_Keycode.SDLK_6] = HostKey.D6,
            [SDL.SDL_Keycode.SDLK_7] = HostKey.D7,
            [SDL.SDL_Keycode.SDLK_8] = HostKey.D8,
            [SDL.SDL_Keycode.SDLK_9] = HostKey.D9,
            [SDL.SDL_Keycode.SDLK_F1] = HostKey.F1,
            [SDL.SDL_Keycode.SDLK_F2] = HostKey.F2,
            [SDL.SDL_Keycode.SDLK_F3] = HostKey.F3,
            [SDL.SDL_Keycode.SDLK_F4] = HostKey.F4,
            [SDL.SDL_Keycode.SDLK_F5] = HostKey.F5,
            [SDL.SDL_Keycode.SDLK_F6] = HostKey.F6,
            [SDL.SDL_Keycode.SDLK_F7] = HostKey.F7,
            [SDL.SDL_Keycode.SDLK_F8] = HostKey.F8,
            [SDL.SDL_Keycode.SDLK_F9] = HostKey.F9,
            [SDL.SDL_Keycode.SDLK_F10] = HostKey.F10,
            [SDL.SDL_Keycode.SDLK_F11] = HostKey.F11,
            [SDL.SDL_Keycode.SDLK_F12] = HostKey.F12,
            [SDL.SDL_Keycode.SDLK_KP_0] = HostKey.NumPad0,
            [SDL.SDL_Keycode.SDLK_KP_1] = HostKey.NumPad1,
            [SDL.SDL_Keycode.SDLK_KP_2] = HostKey.NumPad2,
            [SDL.SDL_Keycode.SDLK_KP_3] = HostKey.NumPad3,
            [SDL.SDL_Keycode.SDLK_KP_4] = HostKey.NumPad4,
            [SDL.SDL_Keycode.SDLK_KP_5] = HostKey.NumPad5,
            [SDL.SDL_Keycode.SDLK_KP_6] = HostKey.NumPad6,
            [SDL.SDL_Keycode.SDLK_KP_7] = HostKey.NumPad7,
            [SDL.SDL_Keycode.SDLK_KP_8] = HostKey.NumPad8,
            [SDL.SDL_Keycode.SDLK_KP_9] = HostKey.NumPad9,
            [SDL.SDL_Keycode.SDLK_KP_PERIOD] = HostKey.Decimal,
            [SDL.SDL_Keycode.SDLK_KP_DIVIDE] = HostKey.Divide,
            [SDL.SDL_Keycode.SDLK_KP_MULTIPLY] = HostKey.Multiply,
            [SDL.SDL_Keycode.SDLK_KP_MINUS] = HostKey.Subtract,
            [SDL.SDL_Keycode.SDLK_KP_PLUS] = HostKey.Add,
            [SDL.SDL_Keycode.SDLK_KP_ENTER] = HostKey.NumPadEnter,
            [SDL.SDL_Keycode.SDLK_MINUS] = HostKey.OemMinus,
            [SDL.SDL_Keycode.SDLK_EQUALS] = HostKey.OemPlus,
            [SDL.SDL_Keycode.SDLK_COMMA] = HostKey.OemComma,
            [SDL.SDL_Keycode.SDLK_PERIOD] = HostKey.OemPeriod,
            [SDL.SDL_Keycode.SDLK_SLASH] = HostKey.Oem2,
            [SDL.SDL_Keycode.SDLK_SEMICOLON] = HostKey.Oem1,
            [SDL.SDL_Keycode.SDLK_QUOTE] = HostKey.Oem7,
            [SDL.SDL_Keycode.SDLK_LEFTBRACKET] = HostKey.Oem4,
            [SDL.SDL_Keycode.SDLK_RIGHTBRACKET] = HostKey.Oem6,
            [SDL.SDL_Keycode.SDLK_BACKSLASH] = HostKey.Oem5,
            [SDL.SDL_Keycode.SDLK_BACKQUOTE] = HostKey.Oem3,
            [(SDL.SDL_Keycode)0xE5] = HostKey.NordicAA,
            [(SDL.SDL_Keycode)0xE6] = HostKey.NordicAE,
            [(SDL.SDL_Keycode)0xF8] = HostKey.NordicOE,
        };

        /// <summary>
        /// Each key of the table gives its machine key; every other key SDL2 names gives none.
        /// </summary>
        [Test]
        public void EverySdl2Key_BecomesTheMachineKeyItWas()
        {
            // AltGr on a layout with a third sign on its keys. The SDL2 table had no row for it; it is
            // the right Alt key since the table takes SDL3 keys.
            Dictionary<SDL.SDL_Keycode, HostKey> all = new Dictionary<SDL.SDL_Keycode, HostKey>(Expected)
            {
                [SDL.SDL_Keycode.SDLK_MODE] = HostKey.RightAlt,
            };
            SDL.SDL_Keycode[] named = Enum.GetValues<SDL.SDL_Keycode>();
            for (int i = 0; i < named.Length; i++)
            {
                all.TryAdd(named[i], HostKey.None);
            }

            SDL.SDL_Keycode[] keys = new SDL.SDL_Keycode[all.Count];
            all.Keys.CopyTo(keys, 0);
            StringBuilder wrong = new StringBuilder();
            for (int i = 0; i < keys.Length; i++)
            {
                HostKey got = Sdl2KeyTranslation.Translate(Sdl2KeyNumbers.ToSdl3(keys[i]));
                if (got != all[keys[i]]) wrong.AppendLine($"{keys[i]}: {got}, expected {all[keys[i]]}");
            }
            Assert.That(keys.Length, Is.GreaterThan(Expected.Count), "SDL2 names keys that are not in the table");
            Assert.That(wrong.ToString(), Is.Empty);
        }
    }
}
