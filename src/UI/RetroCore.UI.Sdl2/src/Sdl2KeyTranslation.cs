//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using SDL2;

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
    /// Each host has its own translator: this one for the SDL2 host,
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
        private static readonly Dictionary<SDL.SDL_Keycode, HostKey> _map = BuildMap();

        /// <summary>Translate an SDL keycode to its <see cref="HostKey"/> equivalent. Unknown keys map to <see cref="HostKey.None"/>.</summary>
        /// <param name="sdl">SDL keycode from <c>e.key.keysym.sym</c>.</param>
        /// <returns>The matching <see cref="HostKey"/>, or <see cref="HostKey.None"/>.</returns>
        public static HostKey Translate(SDL.SDL_Keycode sdl)
        {
            return _map.TryGetValue(sdl, out HostKey host) ? host : HostKey.None;
        }

        /// <summary>Translate an SDL modifier mask to its <see cref="KeyModifiers"/> flags.</summary>
        /// <param name="mod">SDL modifier mask from <c>e.key.keysym.mod</c>.</param>
        /// <returns>The matching <see cref="KeyModifiers"/> flags.</returns>
        public static KeyModifiers TranslateModifiers(SDL.SDL_Keymod mod)
        {
            KeyModifiers result = KeyModifiers.None;
            if ((mod & SDL.SDL_Keymod.KMOD_SHIFT) != 0) result |= KeyModifiers.Shift;
            if ((mod & SDL.SDL_Keymod.KMOD_CTRL) != 0) result |= KeyModifiers.Control;
            if ((mod & SDL.SDL_Keymod.KMOD_LALT) != 0) result |= KeyModifiers.Alt;
            if ((mod & SDL.SDL_Keymod.KMOD_RALT) != 0) result |= KeyModifiers.AltGr;
            if ((mod & SDL.SDL_Keymod.KMOD_GUI) != 0) result |= KeyModifiers.Meta;
            if ((mod & SDL.SDL_Keymod.KMOD_CAPS) != 0) result |= KeyModifiers.CapsLock;
            if ((mod & SDL.SDL_Keymod.KMOD_NUM) != 0) result |= KeyModifiers.NumLock;
            return result;
        }

        private static Dictionary<SDL.SDL_Keycode, HostKey> BuildMap()
        {
            Dictionary<SDL.SDL_Keycode, HostKey> m = new Dictionary<SDL.SDL_Keycode, HostKey>(256);

            // Control cluster
            m[SDL.SDL_Keycode.SDLK_ESCAPE] = HostKey.Escape;
            m[SDL.SDL_Keycode.SDLK_RETURN] = HostKey.Return;
            m[SDL.SDL_Keycode.SDLK_BACKSPACE] = HostKey.Back;
            m[SDL.SDL_Keycode.SDLK_TAB] = HostKey.Tab;
            m[SDL.SDL_Keycode.SDLK_SPACE] = HostKey.Space;
            m[SDL.SDL_Keycode.SDLK_DELETE] = HostKey.Delete;
            m[SDL.SDL_Keycode.SDLK_INSERT] = HostKey.Insert;
            m[SDL.SDL_Keycode.SDLK_HOME] = HostKey.Home;
            m[SDL.SDL_Keycode.SDLK_END] = HostKey.End;
            m[SDL.SDL_Keycode.SDLK_PAGEUP] = HostKey.PageUp;
            m[SDL.SDL_Keycode.SDLK_PAGEDOWN] = HostKey.PageDown;
            m[SDL.SDL_Keycode.SDLK_PRINTSCREEN] = HostKey.PrintScreen;
            m[SDL.SDL_Keycode.SDLK_SCROLLLOCK] = HostKey.Scroll;
            m[SDL.SDL_Keycode.SDLK_PAUSE] = HostKey.Pause;
            m[SDL.SDL_Keycode.SDLK_CAPSLOCK] = HostKey.CapsLock;
            m[SDL.SDL_Keycode.SDLK_NUMLOCKCLEAR] = HostKey.NumLock;

            // Arrows
            m[SDL.SDL_Keycode.SDLK_LEFT] = HostKey.Left;
            m[SDL.SDL_Keycode.SDLK_RIGHT] = HostKey.Right;
            m[SDL.SDL_Keycode.SDLK_UP] = HostKey.Up;
            m[SDL.SDL_Keycode.SDLK_DOWN] = HostKey.Down;

            // Modifiers
            m[SDL.SDL_Keycode.SDLK_LSHIFT] = HostKey.LeftShift;
            m[SDL.SDL_Keycode.SDLK_RSHIFT] = HostKey.RightShift;
            m[SDL.SDL_Keycode.SDLK_LCTRL] = HostKey.LeftCtrl;
            m[SDL.SDL_Keycode.SDLK_RCTRL] = HostKey.RightCtrl;
            m[SDL.SDL_Keycode.SDLK_LALT] = HostKey.LeftAlt;
            m[SDL.SDL_Keycode.SDLK_RALT] = HostKey.RightAlt;
            m[SDL.SDL_Keycode.SDLK_LGUI] = HostKey.LWin;
            m[SDL.SDL_Keycode.SDLK_RGUI] = HostKey.RWin;
            m[SDL.SDL_Keycode.SDLK_APPLICATION] = HostKey.Apps;

            // Letters A-Z
            m[SDL.SDL_Keycode.SDLK_a] = HostKey.A;
            m[SDL.SDL_Keycode.SDLK_b] = HostKey.B;
            m[SDL.SDL_Keycode.SDLK_c] = HostKey.C;
            m[SDL.SDL_Keycode.SDLK_d] = HostKey.D;
            m[SDL.SDL_Keycode.SDLK_e] = HostKey.E;
            m[SDL.SDL_Keycode.SDLK_f] = HostKey.F;
            m[SDL.SDL_Keycode.SDLK_g] = HostKey.G;
            m[SDL.SDL_Keycode.SDLK_h] = HostKey.H;
            m[SDL.SDL_Keycode.SDLK_i] = HostKey.I;
            m[SDL.SDL_Keycode.SDLK_j] = HostKey.J;
            m[SDL.SDL_Keycode.SDLK_k] = HostKey.K;
            m[SDL.SDL_Keycode.SDLK_l] = HostKey.L;
            m[SDL.SDL_Keycode.SDLK_m] = HostKey.M;
            m[SDL.SDL_Keycode.SDLK_n] = HostKey.N;
            m[SDL.SDL_Keycode.SDLK_o] = HostKey.O;
            m[SDL.SDL_Keycode.SDLK_p] = HostKey.P;
            m[SDL.SDL_Keycode.SDLK_q] = HostKey.Q;
            m[SDL.SDL_Keycode.SDLK_r] = HostKey.R;
            m[SDL.SDL_Keycode.SDLK_s] = HostKey.S;
            m[SDL.SDL_Keycode.SDLK_t] = HostKey.T;
            m[SDL.SDL_Keycode.SDLK_u] = HostKey.U;
            m[SDL.SDL_Keycode.SDLK_v] = HostKey.V;
            m[SDL.SDL_Keycode.SDLK_w] = HostKey.W;
            m[SDL.SDL_Keycode.SDLK_x] = HostKey.X;
            m[SDL.SDL_Keycode.SDLK_y] = HostKey.Y;
            m[SDL.SDL_Keycode.SDLK_z] = HostKey.Z;

            // Main-row digits
            m[SDL.SDL_Keycode.SDLK_0] = HostKey.D0;
            m[SDL.SDL_Keycode.SDLK_1] = HostKey.D1;
            m[SDL.SDL_Keycode.SDLK_2] = HostKey.D2;
            m[SDL.SDL_Keycode.SDLK_3] = HostKey.D3;
            m[SDL.SDL_Keycode.SDLK_4] = HostKey.D4;
            m[SDL.SDL_Keycode.SDLK_5] = HostKey.D5;
            m[SDL.SDL_Keycode.SDLK_6] = HostKey.D6;
            m[SDL.SDL_Keycode.SDLK_7] = HostKey.D7;
            m[SDL.SDL_Keycode.SDLK_8] = HostKey.D8;
            m[SDL.SDL_Keycode.SDLK_9] = HostKey.D9;

            // Function keys (F12 included — hosts that want to use it as
            // an overlay-toggle shortcut intercept the HostKey value
            // before forwarding to the machine).
            m[SDL.SDL_Keycode.SDLK_F1] = HostKey.F1;
            m[SDL.SDL_Keycode.SDLK_F2] = HostKey.F2;
            m[SDL.SDL_Keycode.SDLK_F3] = HostKey.F3;
            m[SDL.SDL_Keycode.SDLK_F4] = HostKey.F4;
            m[SDL.SDL_Keycode.SDLK_F5] = HostKey.F5;
            m[SDL.SDL_Keycode.SDLK_F6] = HostKey.F6;
            m[SDL.SDL_Keycode.SDLK_F7] = HostKey.F7;
            m[SDL.SDL_Keycode.SDLK_F8] = HostKey.F8;
            m[SDL.SDL_Keycode.SDLK_F9] = HostKey.F9;
            m[SDL.SDL_Keycode.SDLK_F10] = HostKey.F10;
            m[SDL.SDL_Keycode.SDLK_F11] = HostKey.F11;
            m[SDL.SDL_Keycode.SDLK_F12] = HostKey.F12;

            // Numeric keypad
            m[SDL.SDL_Keycode.SDLK_KP_0] = HostKey.NumPad0;
            m[SDL.SDL_Keycode.SDLK_KP_1] = HostKey.NumPad1;
            m[SDL.SDL_Keycode.SDLK_KP_2] = HostKey.NumPad2;
            m[SDL.SDL_Keycode.SDLK_KP_3] = HostKey.NumPad3;
            m[SDL.SDL_Keycode.SDLK_KP_4] = HostKey.NumPad4;
            m[SDL.SDL_Keycode.SDLK_KP_5] = HostKey.NumPad5;
            m[SDL.SDL_Keycode.SDLK_KP_6] = HostKey.NumPad6;
            m[SDL.SDL_Keycode.SDLK_KP_7] = HostKey.NumPad7;
            m[SDL.SDL_Keycode.SDLK_KP_8] = HostKey.NumPad8;
            m[SDL.SDL_Keycode.SDLK_KP_9] = HostKey.NumPad9;
            m[SDL.SDL_Keycode.SDLK_KP_PERIOD] = HostKey.Decimal;
            m[SDL.SDL_Keycode.SDLK_KP_DIVIDE] = HostKey.Divide;
            m[SDL.SDL_Keycode.SDLK_KP_MULTIPLY] = HostKey.Multiply;
            m[SDL.SDL_Keycode.SDLK_KP_MINUS] = HostKey.Subtract;
            m[SDL.SDL_Keycode.SDLK_KP_PLUS] = HostKey.Add;
            // Numpad Enter is its own key. Until 2026-12-09 it was turned into the main Return
            // here, because most 8-bit machines only register HostKey.Return; that left a machine
            // with a separate keypad ENTER (the TDV 2200's set-up menu) unable to press it. The
            // rule now lives in one place, MachineInputHelper.MachineKeyFor: a machine whose key
            // list does not claim keypad Enter still gets Return from it.
            m[SDL.SDL_Keycode.SDLK_KP_ENTER] = HostKey.NumPadEnter;

            // Punctuation / OEM — US ANSI mapping
            m[SDL.SDL_Keycode.SDLK_MINUS] = HostKey.OemMinus;
            m[SDL.SDL_Keycode.SDLK_EQUALS] = HostKey.OemPlus;
            m[SDL.SDL_Keycode.SDLK_COMMA] = HostKey.OemComma;
            m[SDL.SDL_Keycode.SDLK_PERIOD] = HostKey.OemPeriod;
            m[SDL.SDL_Keycode.SDLK_SLASH] = HostKey.Oem2;
            m[SDL.SDL_Keycode.SDLK_SEMICOLON] = HostKey.Oem1;
            m[SDL.SDL_Keycode.SDLK_QUOTE] = HostKey.Oem7;
            m[SDL.SDL_Keycode.SDLK_LEFTBRACKET] = HostKey.Oem4;
            m[SDL.SDL_Keycode.SDLK_RIGHTBRACKET] = HostKey.Oem6;
            m[SDL.SDL_Keycode.SDLK_BACKSLASH] = HostKey.Oem5;
            m[SDL.SDL_Keycode.SDLK_BACKQUOTE] = HostKey.Oem3;

            // Nordic layout — SDL reports Unicode codepoints for unshifted
            // Nordic keys directly on Windows (SDLK_å = 0xE5 etc.).
            m[(SDL.SDL_Keycode)0xE5] = HostKey.NordicAA;   // å
            m[(SDL.SDL_Keycode)0xE6] = HostKey.NordicAE;   // æ
            m[(SDL.SDL_Keycode)0xF8] = HostKey.NordicOE;   // ø

            return m;
        }
    }
}
