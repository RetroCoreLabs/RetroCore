//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using SDL3;

namespace RetroCore.UI.Sdl2
{
    /// <summary>
    /// SDL keycode / modifier → generic <see cref="HostKey"/> /
    /// <see cref="KeyModifiers"/> translation. The boundary that turns
    /// SDL-typed events into generic enum values; everything downstream
    /// (machines, command modules, overlay state) deals only in the
    /// generic enums and never references SDL.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each host has its own translator: this one for the SDL3 host,
    /// a future <c>AvaloniaKeyTranslation</c> for the Avalonia host,
    /// etc. Per-host duplication of the table is deliberate — the
    /// table IS the SDL boundary, sharing it across hosts would mean
    /// other hosts pretend to be SDL.
    /// </para>
    /// <para>
    /// The map is built once at startup; lookup is an O(1) dictionary
    /// hit and allocates nothing per call.
    /// </para>
    /// </remarks>
    public static class Sdl2KeyTranslation
    {
        private static readonly Dictionary<SDL.Keycode, HostKey> _map = BuildMap();

        /// <summary>Translate an SDL keycode to its <see cref="HostKey"/> equivalent. Unknown keys map to <see cref="HostKey.None"/>.</summary>
        /// <param name="sdl">SDL keycode from <c>e.Key.Key</c>.</param>
        /// <returns>The matching <see cref="HostKey"/>, or <see cref="HostKey.None"/>.</returns>
        public static HostKey Translate(SDL.Keycode sdl)
        {
            return _map.TryGetValue(sdl, out HostKey host) ? host : HostKey.None;
        }

        /// <summary>Translate an SDL modifier mask to its <see cref="KeyModifiers"/> flags.</summary>
        /// <param name="mod">SDL modifier mask from <c>e.Key.Mod</c>.</param>
        /// <returns>The matching <see cref="KeyModifiers"/> flags.</returns>
        public static KeyModifiers TranslateModifiers(SDL.Keymod mod)
        {
            KeyModifiers result = KeyModifiers.None;
            if ((mod & SDL.Keymod.Shift) != 0) result |= KeyModifiers.Shift;
            if ((mod & SDL.Keymod.Ctrl) != 0) result |= KeyModifiers.Control;
            if ((mod & SDL.Keymod.LAlt) != 0) result |= KeyModifiers.Alt;
            // Mode is AltGr on a layout that has a third sign on its keys; RAlt is the same key elsewhere.
            if ((mod & (SDL.Keymod.RAlt | SDL.Keymod.Mode)) != 0) result |= KeyModifiers.AltGr;
            if ((mod & SDL.Keymod.GUI) != 0) result |= KeyModifiers.Meta;
            if ((mod & SDL.Keymod.Caps) != 0) result |= KeyModifiers.CapsLock;
            if ((mod & SDL.Keymod.Num) != 0) result |= KeyModifiers.NumLock;
            return result;
        }

        private static Dictionary<SDL.Keycode, HostKey> BuildMap()
        {
            Dictionary<SDL.Keycode, HostKey> m = new Dictionary<SDL.Keycode, HostKey>(256);

            // Control cluster
            m[SDL.Keycode.Escape] = HostKey.Escape;
            m[SDL.Keycode.Return] = HostKey.Return;
            m[SDL.Keycode.Backspace] = HostKey.Back;
            m[SDL.Keycode.Tab] = HostKey.Tab;
            m[SDL.Keycode.Space] = HostKey.Space;
            m[SDL.Keycode.Delete] = HostKey.Delete;
            m[SDL.Keycode.Insert] = HostKey.Insert;
            m[SDL.Keycode.Home] = HostKey.Home;
            m[SDL.Keycode.End] = HostKey.End;
            m[SDL.Keycode.Pageup] = HostKey.PageUp;
            m[SDL.Keycode.Pagedown] = HostKey.PageDown;
            m[SDL.Keycode.PrintScreen] = HostKey.PrintScreen;
            m[SDL.Keycode.ScrollLock] = HostKey.Scroll;
            m[SDL.Keycode.Pause] = HostKey.Pause;
            m[SDL.Keycode.Capslock] = HostKey.CapsLock;
            m[SDL.Keycode.NumLockClear] = HostKey.NumLock;

            // Arrows
            m[SDL.Keycode.Left] = HostKey.Left;
            m[SDL.Keycode.Right] = HostKey.Right;
            m[SDL.Keycode.Up] = HostKey.Up;
            m[SDL.Keycode.Down] = HostKey.Down;

            // Modifiers
            m[SDL.Keycode.LShift] = HostKey.LeftShift;
            m[SDL.Keycode.RShift] = HostKey.RightShift;
            m[SDL.Keycode.LCtrl] = HostKey.LeftCtrl;
            m[SDL.Keycode.RCtrl] = HostKey.RightCtrl;
            m[SDL.Keycode.LAlt] = HostKey.LeftAlt;
            m[SDL.Keycode.RAlt] = HostKey.RightAlt;
            // AltGr: SDL3 names the key so on a layout with a third sign on its keys.
            m[SDL.Keycode.Mode] = HostKey.RightAlt;
            m[SDL.Keycode.LGUI] = HostKey.LWin;
            m[SDL.Keycode.RGUI] = HostKey.RWin;
            m[SDL.Keycode.Application] = HostKey.Apps;

            // Letters A-Z
            m[SDL.Keycode.A] = HostKey.A;
            m[SDL.Keycode.B] = HostKey.B;
            m[SDL.Keycode.C] = HostKey.C;
            m[SDL.Keycode.D] = HostKey.D;
            m[SDL.Keycode.E] = HostKey.E;
            m[SDL.Keycode.F] = HostKey.F;
            m[SDL.Keycode.G] = HostKey.G;
            m[SDL.Keycode.H] = HostKey.H;
            m[SDL.Keycode.I] = HostKey.I;
            m[SDL.Keycode.J] = HostKey.J;
            m[SDL.Keycode.K] = HostKey.K;
            m[SDL.Keycode.L] = HostKey.L;
            m[SDL.Keycode.M] = HostKey.M;
            m[SDL.Keycode.N] = HostKey.N;
            m[SDL.Keycode.O] = HostKey.O;
            m[SDL.Keycode.P] = HostKey.P;
            m[SDL.Keycode.Q] = HostKey.Q;
            m[SDL.Keycode.R] = HostKey.R;
            m[SDL.Keycode.S] = HostKey.S;
            m[SDL.Keycode.T] = HostKey.T;
            m[SDL.Keycode.U] = HostKey.U;
            m[SDL.Keycode.V] = HostKey.V;
            m[SDL.Keycode.W] = HostKey.W;
            m[SDL.Keycode.X] = HostKey.X;
            m[SDL.Keycode.Y] = HostKey.Y;
            m[SDL.Keycode.Z] = HostKey.Z;

            // Main-row digits
            m[SDL.Keycode.Alpha0] = HostKey.D0;
            m[SDL.Keycode.Alpha1] = HostKey.D1;
            m[SDL.Keycode.Alpha2] = HostKey.D2;
            m[SDL.Keycode.Alpha3] = HostKey.D3;
            m[SDL.Keycode.Alpha4] = HostKey.D4;
            m[SDL.Keycode.Alpha5] = HostKey.D5;
            m[SDL.Keycode.Alpha6] = HostKey.D6;
            m[SDL.Keycode.Alpha7] = HostKey.D7;
            m[SDL.Keycode.Alpha8] = HostKey.D8;
            m[SDL.Keycode.Alpha9] = HostKey.D9;

            // Function keys (F12 included — hosts that want to use it as
            // an overlay-toggle shortcut intercept the HostKey value
            // before forwarding to the machine).
            m[SDL.Keycode.F1] = HostKey.F1;
            m[SDL.Keycode.F2] = HostKey.F2;
            m[SDL.Keycode.F3] = HostKey.F3;
            m[SDL.Keycode.F4] = HostKey.F4;
            m[SDL.Keycode.F5] = HostKey.F5;
            m[SDL.Keycode.F6] = HostKey.F6;
            m[SDL.Keycode.F7] = HostKey.F7;
            m[SDL.Keycode.F8] = HostKey.F8;
            m[SDL.Keycode.F9] = HostKey.F9;
            m[SDL.Keycode.F10] = HostKey.F10;
            m[SDL.Keycode.F11] = HostKey.F11;
            m[SDL.Keycode.F12] = HostKey.F12;

            // Numeric keypad
            m[SDL.Keycode.Kp0] = HostKey.NumPad0;
            m[SDL.Keycode.Kp1] = HostKey.NumPad1;
            m[SDL.Keycode.Kp2] = HostKey.NumPad2;
            m[SDL.Keycode.Kp3] = HostKey.NumPad3;
            m[SDL.Keycode.Kp4] = HostKey.NumPad4;
            m[SDL.Keycode.Kp5] = HostKey.NumPad5;
            m[SDL.Keycode.Kp6] = HostKey.NumPad6;
            m[SDL.Keycode.Kp7] = HostKey.NumPad7;
            m[SDL.Keycode.Kp8] = HostKey.NumPad8;
            m[SDL.Keycode.Kp9] = HostKey.NumPad9;
            m[SDL.Keycode.KpPeriod] = HostKey.Decimal;
            m[SDL.Keycode.KpDivide] = HostKey.Divide;
            m[SDL.Keycode.KpMultiply] = HostKey.Multiply;
            m[SDL.Keycode.KpMinus] = HostKey.Subtract;
            m[SDL.Keycode.KpPlus] = HostKey.Add;
            // Numpad Enter is its own key. Until 2026-12-09 it was turned into the main Return
            // here, because most 8-bit machines only register HostKey.Return; that left a machine
            // with a separate keypad ENTER (the TDV 2200's set-up menu) unable to press it. The
            // rule now lives in one place, MachineInputHelper.MachineKeyFor: a machine whose key
            // list does not claim keypad Enter still gets Return from it.
            m[SDL.Keycode.KpEnter] = HostKey.NumPadEnter;

            // Punctuation / OEM — US ANSI mapping
            m[SDL.Keycode.Minus] = HostKey.OemMinus;
            m[SDL.Keycode.Equals] = HostKey.OemPlus;
            m[SDL.Keycode.Comma] = HostKey.OemComma;
            m[SDL.Keycode.Period] = HostKey.OemPeriod;
            m[SDL.Keycode.Slash] = HostKey.Oem2;
            m[SDL.Keycode.Semicolon] = HostKey.Oem1;
            m[SDL.Keycode.Apostrophe] = HostKey.Oem7;
            m[SDL.Keycode.LeftBracket] = HostKey.Oem4;
            m[SDL.Keycode.RightBracket] = HostKey.Oem6;
            m[SDL.Keycode.Backslash] = HostKey.Oem5;
            m[SDL.Keycode.Grave] = HostKey.Oem3;

            // Nordic layout — SDL reports Unicode codepoints for unshifted
            // Nordic keys directly on Windows (SDLK_å = 0xE5 etc.).
            m[(SDL.Keycode)0xE5] = HostKey.NordicAA;   // å
            m[(SDL.Keycode)0xE6] = HostKey.NordicAE;   // æ
            m[(SDL.Keycode)0xF8] = HostKey.NordicOE;   // ø

            return m;
        }
    }
}
