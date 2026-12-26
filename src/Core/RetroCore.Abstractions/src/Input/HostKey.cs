//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// UI-neutral "physical key" enum covering a full 105-key PC keyboard
    /// including Nordic layout extensions.  Every UI (SDL2 runner, Avalonia
    /// host, console front-end, remote/headless) maps its native key event
    /// to a <see cref="HostKey"/> value before handing it to an emulated
    /// machine's <c>KeyboardMapper</c>.  This keeps the emulation core free
    /// of UI toolkit dependencies (SDL2, Avalonia.Input, WinForms.Keys, etc.)
    /// and lets the same machine run under multiple front-ends without changes.
    ///
    /// <para><b>Design:</b> values identify <i>physical key positions</i>
    /// (role-based) rather than the Unicode character produced.  The OEM
    /// slots (<see cref="Oem1"/>..<see cref="Oem102"/>) correspond to the
    /// common OEM scancodes used by Windows and are where locale-specific
    /// keys (Nordic Æ / Ø / Å, German ß / ü, French ç, etc.) land.  The
    /// <c>Nordic*</c> aliases are provided as convenience names for
    /// the Nordic keyboard layout positions — they share numeric values
    /// with the corresponding Oem entries.</para>
    ///
    /// <para><b>Numeric values:</b> modelled on Avalonia's <c>Key</c> enum so
    /// an Avalonia host can <c>(HostKey)avaloniaKey</c> for most keys and
    /// only needs a small override table for corner cases.</para>
    /// </summary>
    public enum HostKey
    {
        /// <summary>No key / unknown key.</summary>
        None = 0,

        // ── Control keys ────────────────────────────────────────────────

        /// <summary>Cancel / Break.</summary>
        Cancel = 1,
        /// <summary>Backspace.</summary>
        Back = 2,
        /// <summary>Tab.</summary>
        Tab = 3,
        /// <summary>Line feed.</summary>
        LineFeed = 4,
        /// <summary>Clear.</summary>
        Clear = 5,
        /// <summary>Return / Enter (main keyboard).</summary>
        Return = 6,
        /// <summary>Enter alias for <see cref="Return"/>.</summary>
        Enter = Return,
        /// <summary>Pause / Break.</summary>
        Pause = 7,
        /// <summary>Caps Lock.</summary>
        CapsLock = 8,
        /// <summary>Escape.</summary>
        Escape = 9,
        /// <summary>Image Mode Conversion (IME).</summary>
        ImeConvert = 10,
        /// <summary>IME No Conversion.</summary>
        ImeNonConvert = 11,
        /// <summary>IME Accept.</summary>
        ImeAccept = 12,
        /// <summary>IME Mode Change.</summary>
        ImeModeChange = 13,
        /// <summary>Space bar.</summary>
        Space = 14,
        /// <summary>Page Up.</summary>
        PageUp = 15,
        /// <summary>Prior (alias for Page Up).</summary>
        Prior = PageUp,
        /// <summary>Page Down.</summary>
        PageDown = 16,
        /// <summary>Next (alias for Page Down).</summary>
        Next = PageDown,
        /// <summary>End.</summary>
        End = 17,
        /// <summary>Home.</summary>
        Home = 18,

        // ── Arrow cluster ───────────────────────────────────────────────

        /// <summary>Left arrow.</summary>
        Left = 19,
        /// <summary>Up arrow.</summary>
        Up = 20,
        /// <summary>Right arrow.</summary>
        Right = 21,
        /// <summary>Down arrow.</summary>
        Down = 22,

        /// <summary>Select.</summary>
        Select = 23,
        /// <summary>Print.</summary>
        Print = 24,
        /// <summary>Execute.</summary>
        Execute = 25,
        /// <summary>PrintScreen / SysRq.</summary>
        PrintScreen = 26,
        /// <summary>Snapshot (alias for Print Screen).</summary>
        Snapshot = PrintScreen,
        /// <summary>Insert.</summary>
        Insert = 27,
        /// <summary>Delete (forward delete).</summary>
        Delete = 28,
        /// <summary>Help.</summary>
        Help = 29,

        // ── Number row (0-9) ────────────────────────────────────────────

        /// <summary>Number '0' on the main row.</summary>
        D0 = 30,
        /// <summary>Number '1' on the main row.</summary>
        D1 = 31,
        /// <summary>Number '2' on the main row.</summary>
        D2 = 32,
        /// <summary>Number '3' on the main row.</summary>
        D3 = 33,
        /// <summary>Number '4' on the main row.</summary>
        D4 = 34,
        /// <summary>Number '5' on the main row.</summary>
        D5 = 35,
        /// <summary>Number '6' on the main row.</summary>
        D6 = 36,
        /// <summary>Number '7' on the main row.</summary>
        D7 = 37,
        /// <summary>Number '8' on the main row.</summary>
        D8 = 38,
        /// <summary>Number '9' on the main row.</summary>
        D9 = 39,

        // ── Letter keys (A-Z) ───────────────────────────────────────────

#pragma warning disable CA1720
        /// <summary>Letter 'A' — physical key position in the ANSI layout.</summary>
        A = 44,
        /// <summary>Letter 'B'.</summary>
        B = 45,
        /// <summary>Letter 'C'.</summary>
        C = 46,
        /// <summary>Letter 'D'.</summary>
        D = 47,
        /// <summary>Letter 'E'.</summary>
        E = 48,
        /// <summary>Letter 'F'.</summary>
        F = 49,
        /// <summary>Letter 'G'.</summary>
        G = 50,
        /// <summary>Letter 'H'.</summary>
        H = 51,
        /// <summary>Letter 'I'.</summary>
        I = 52,
        /// <summary>Letter 'J'.</summary>
        J = 53,
        /// <summary>Letter 'K'.</summary>
        K = 54,
        /// <summary>Letter 'L'.</summary>
        L = 55,
        /// <summary>Letter 'M'.</summary>
        M = 56,
        /// <summary>Letter 'N'.</summary>
        N = 57,
        /// <summary>Letter 'O'.</summary>
        O = 58,
        /// <summary>Letter 'P'.</summary>
        P = 59,
        /// <summary>Letter 'Q'.</summary>
        Q = 60,
        /// <summary>Letter 'R'.</summary>
        R = 61,
        /// <summary>Letter 'S'.</summary>
        S = 62,
        /// <summary>Letter 'T'.</summary>
        T = 63,
        /// <summary>Letter 'U'.</summary>
        U = 64,
        /// <summary>Letter 'V'.</summary>
        V = 65,
        /// <summary>Letter 'W'.</summary>
        W = 66,
        /// <summary>Letter 'X'.</summary>
        X = 67,
        /// <summary>Letter 'Y'.</summary>
        Y = 68,
        /// <summary>Letter 'Z'.</summary>
        Z = 69,
#pragma warning restore CA1720

        // ── Windows / Meta / Application ────────────────────────────────

        /// <summary>Left Windows / Super / Meta key.</summary>
        LWin = 70,
        /// <summary>Right Windows / Super / Meta key.</summary>
        RWin = 71,
        /// <summary>Application / Menu / Context-menu key.</summary>
        Apps = 72,
        /// <summary>Sleep.</summary>
        Sleep = 73,

        // ── Numeric keypad ──────────────────────────────────────────────

        /// <summary>Numeric keypad '0'.</summary>
        NumPad0 = 74,
        /// <summary>Numeric keypad '1'.</summary>
        NumPad1 = 75,
        /// <summary>Numeric keypad '2'.</summary>
        NumPad2 = 76,
        /// <summary>Numeric keypad '3'.</summary>
        NumPad3 = 77,
        /// <summary>Numeric keypad '4'.</summary>
        NumPad4 = 78,
        /// <summary>Numeric keypad '5'.</summary>
        NumPad5 = 79,
        /// <summary>Numeric keypad '6'.</summary>
        NumPad6 = 80,
        /// <summary>Numeric keypad '7'.</summary>
        NumPad7 = 81,
        /// <summary>Numeric keypad '8'.</summary>
        NumPad8 = 82,
        /// <summary>Numeric keypad '9'.</summary>
        NumPad9 = 83,
        /// <summary>Numeric keypad '*'.</summary>
        Multiply = 84,
        /// <summary>Numeric keypad '+'.</summary>
        Add = 85,
        /// <summary>Separator (comma / period depending on locale) on the keypad.</summary>
        Separator = 86,
        /// <summary>Numeric keypad '-'.</summary>
        Subtract = 87,
        /// <summary>Numeric keypad '.' / decimal.</summary>
        Decimal = 88,
        /// <summary>Numeric keypad '/'.</summary>
        Divide = 89,
        /// <summary>Numeric keypad Enter.</summary>
        NumPadEnter = 90,

        // ── Function keys ───────────────────────────────────────────────

        /// <summary>F1.</summary>
        F1 = 91,
        /// <summary>F2.</summary>
        F2 = 92,
        /// <summary>F3.</summary>
        F3 = 93,
        /// <summary>F4.</summary>
        F4 = 94,
        /// <summary>F5.</summary>
        F5 = 95,
        /// <summary>F6.</summary>
        F6 = 96,
        /// <summary>F7.</summary>
        F7 = 97,
        /// <summary>F8.</summary>
        F8 = 98,
        /// <summary>F9.</summary>
        F9 = 99,
        /// <summary>F10.</summary>
        F10 = 100,
        /// <summary>F11.</summary>
        F11 = 101,
        /// <summary>F12.</summary>
        F12 = 102,
        /// <summary>F13.</summary>
        F13 = 103,
        /// <summary>F14.</summary>
        F14 = 104,
        /// <summary>F15.</summary>
        F15 = 105,
        /// <summary>F16.</summary>
        F16 = 106,
        /// <summary>F17.</summary>
        F17 = 107,
        /// <summary>F18.</summary>
        F18 = 108,
        /// <summary>F19.</summary>
        F19 = 109,
        /// <summary>F20.</summary>
        F20 = 110,
        /// <summary>F21.</summary>
        F21 = 111,
        /// <summary>F22.</summary>
        F22 = 112,
        /// <summary>F23.</summary>
        F23 = 113,
        /// <summary>F24.</summary>
        F24 = 114,

        // ── Locks ────────────────────────────────────────────────────────

        /// <summary>Num Lock.</summary>
        NumLock = 115,
        /// <summary>Scroll Lock.</summary>
        Scroll = 116,

        // ── Modifiers ────────────────────────────────────────────────────

        /// <summary>Left Shift.</summary>
        LeftShift = 117,
        /// <summary>Right Shift.</summary>
        RightShift = 118,
        /// <summary>Left Control.</summary>
        LeftCtrl = 119,
        /// <summary>Right Control.</summary>
        RightCtrl = 120,
        /// <summary>Left Alt.</summary>
        LeftAlt = 121,
        /// <summary>Right Alt / AltGr.</summary>
        RightAlt = 122,

        // ── Browser / Media (Windows special keys) ──────────────────────

        /// <summary>Browser Back.</summary>
        BrowserBack = 123,
        /// <summary>Browser Forward.</summary>
        BrowserForward = 124,
        /// <summary>Browser Refresh.</summary>
        BrowserRefresh = 125,
        /// <summary>Browser Stop.</summary>
        BrowserStop = 126,
        /// <summary>Browser Search.</summary>
        BrowserSearch = 127,
        /// <summary>Browser Favourites.</summary>
        BrowserFavorites = 128,
        /// <summary>Browser Home.</summary>
        BrowserHome = 129,
        /// <summary>Volume Mute.</summary>
        VolumeMute = 130,
        /// <summary>Volume Down.</summary>
        VolumeDown = 131,
        /// <summary>Volume Up.</summary>
        VolumeUp = 132,
        /// <summary>Media Next Track.</summary>
        MediaNextTrack = 133,
        /// <summary>Media Previous Track.</summary>
        MediaPreviousTrack = 134,
        /// <summary>Media Stop.</summary>
        MediaStop = 135,
        /// <summary>Media Play / Pause.</summary>
        MediaPlayPause = 136,
        /// <summary>Launch Mail.</summary>
        LaunchMail = 137,
        /// <summary>Select Media.</summary>
        SelectMedia = 138,
        /// <summary>Launch Application 1.</summary>
        LaunchApplication1 = 139,
        /// <summary>Launch Application 2.</summary>
        LaunchApplication2 = 140,

        // ── OEM / punctuation keys (landing-spots for locale-specific keys) ──
        // On a Nordic keyboard (Norwegian / Danish / Swedish / Finnish):
        //   Oem1      — Æ / Ä (right of L)
        //   OemPlus   — + / ? (right of 0)
        //   OemComma  — , / ;
        //   OemMinus  — - / _
        //   OemPeriod — . / :
        //   Oem2      — ' / *  (Swedish/Finnish) or the backslash key position
        //   Oem3      — | / §  (left of '1')
        //   Oem4      — ¨ / ^  (right of Å)
        //   Oem5      — ' / *  (right of Ø — Norwegian/Danish)
        //   Oem6      — Å      (right of P)
        //   Oem7      — Ø / Ö (right of L in Norwegian/Danish / below Ö in Swedish/Finnish)
        //   Oem102    — < / > (between LeftShift and Z)
        // See the <see cref="Nordic"/> nested class below for friendlier aliases.

        /// <summary>OEM 1 — on Nordic layout: Æ / Ä.</summary>
        Oem1 = 141,
        /// <summary>OEM Plus — '+' on ANSI, '+ / ?' on Nordic (right of '0').</summary>
        OemPlus = 142,
        /// <summary>OEM Comma — ',' on ANSI, ', / ;' on Nordic.</summary>
        OemComma = 143,
        /// <summary>OEM Minus — '-' on ANSI, '- / _' on Nordic.</summary>
        OemMinus = 144,
        /// <summary>OEM Period — '.' on ANSI, '. / :' on Nordic.</summary>
        OemPeriod = 145,
        /// <summary>OEM 2 — '/' on ANSI, "'" / '*' on Swedish/Finnish.</summary>
        Oem2 = 146,
        /// <summary>OEM 3 — backtick on ANSI, '| / §' on Nordic (left of '1').</summary>
        Oem3 = 147,
        /// <summary>OEM 4 — '[' on ANSI, '¨ / ^' dead key on Nordic (right of Å).</summary>
        Oem4 = 148,
        /// <summary>OEM 5 — '\' on ANSI, "' / *" on Norwegian/Danish (right of Ø).</summary>
        Oem5 = 149,
        /// <summary>OEM 6 — ']' on ANSI, Å on Nordic (right of P).</summary>
        Oem6 = 150,
        /// <summary>OEM 7 — single-quote on ANSI, Ø (Nor/Dan) / Ö (Swe/Fin) right of L.</summary>
        Oem7 = 151,
        /// <summary>OEM 8 — rare layout-specific key.</summary>
        Oem8 = 152,
        /// <summary>OEM 102 — the less-than / greater-than key between LeftShift and Z (ISO layouts).</summary>
        Oem102 = 153,

        // ── Nordic-specific keys ────────────────────────────────────────
        // These are distinct from the ANSI Oem* slots above because the
        // same HostKey may bind to different matrix cells depending on
        // layout.  A Tiki-100 keyboard has Ø and @ on separate matrix
        // positions; on a Nordic PC keyboard, the physical key Windows
        // calls Oem7 IS the Ø key — so binding Tiki's Ø cell to
        // <see cref="NordicOE"/> (not <see cref="Oem7"/>) keeps the
        // Nordic-to-machine mapping unambiguous while leaving Oem7 free
        // for the ANSI '@' interpretation.  The front-end (SDL2,
        // Avalonia) picks whichever alias matches the host's keyboard
        // layout when translating native keys to <see cref="HostKey"/>.

        /// <summary>Nordic Å (right of P).</summary>
        NordicAA = 160,
        /// <summary>Nordic Æ / Ä (right of L).</summary>
        NordicAE = 161,
        /// <summary>Nordic Ø / Ö (right of Æ / Ä).</summary>
        NordicOE = 162,
        /// <summary>Nordic ¨ / ^ dead key (right of Å).</summary>
        NordicDiaeresis = 163,
        /// <summary>Nordic ' / * (right of Ø — Nor/Dan) or '/ * (Swe/Fin).</summary>
        NordicAposAsterisk = 164,
        /// <summary>Nordic | / § (left of '1').</summary>
        NordicPipeSection = 165,
        /// <summary>Nordic less-than / greater-than key (between LeftShift and Z).</summary>
        NordicLessGreater = 166,

        // ── Extended numeric keypad (hex / scientific calculators) ───────
        // These keys exist on some extended keyboards. Distinct from the
        // main keypad keys (NumPad0..9, Decimal, Separator, Multiply, etc.)
        // already defined above.

        /// <summary>Numeric keypad '=' key (separate from main keyboard's '=').</summary>
        NumPadEquals = 200,
        /// <summary>Numeric keypad Backspace key (rare; some extended keyboards).</summary>
        NumPadBackspace = 201,
        /// <summary>Numeric keypad Clear key (Mac extended keyboard / some scientific calculators).</summary>
        NumPadClear = 202,
        /// <summary>Numeric keypad 'A' (hex calculator keyboard).</summary>
        NumPadA = 203,
        /// <summary>Numeric keypad 'B' (hex calculator keyboard).</summary>
        NumPadB = 204,
        /// <summary>Numeric keypad 'C' (hex calculator keyboard).</summary>
        NumPadC = 205,
        /// <summary>Numeric keypad 'D' (hex calculator keyboard).</summary>
        NumPadD = 206,
        /// <summary>Numeric keypad 'E' (hex calculator keyboard).</summary>
        NumPadE = 207,
        /// <summary>Numeric keypad 'F' (hex calculator keyboard).</summary>
        NumPadF = 208
    }
}
