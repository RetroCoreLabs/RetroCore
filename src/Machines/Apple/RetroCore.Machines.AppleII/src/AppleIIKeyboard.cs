//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The keyboard of the Apple II family at <c>$C000</c> (the character and its strobe) and <c>$C010</c>
    /// (clears the strobe; on a //e also tells whether a key is down). See <see cref="IsMappedAddress"/> for
    /// the addresses around them.
    ///
    /// <list type="bullet">
    ///   <item><description>7-bit ASCII in bits 0..6, bit 7 = strobe (1 = new key waiting).</description></item>
    ///   <item><description>Reading <c>$C000</c> returns the data without clearing strobe.</description></item>
    ///   <item><description>Reading or writing any address in <c>$C010..$C01F</c> that is the keyboard's clears the strobe.</description></item>
    ///   <item><description>On a //e a read of <c>$C010</c> returns "any key down" in bit 7.</description></item>
    /// </list>
    ///
    /// <para>Typical 6502 usage pattern:</para>
    /// <code>
    /// GETKEY:  LDA $C000      ; read keyboard
    ///          BPL GETKEY     ; wait for strobe (bit 7 set)
    ///          AND #$7F       ; mask off strobe, get ASCII
    ///          STA $C010      ; clear strobe
    ///          RTS
    /// </code>
    ///
    /// <para>Ported from the legacy <c>Emulated.HW\Apple\Keyboard\AppleIIKeyboard.cs</c>, and changed since.</para>
    /// </summary>
    [Chip(0,
        Name = "Apple II keyboard",
        Description = "Keyboard register and its strobe at $C000 and $C010",
        Manufacturer = "Apple Computer")]
    [ChipRegisterMap(typeof(AppleIIKeyboardRegister))]
    public sealed class AppleIIKeyboard : IMemoryDevice
    {
        // How long the key of a typed or pasted character counts as down: a twentieth of a second, the
        // length of a quick key press. The host tells no end of such a character.
        private const long TypedKeyCycles = (long)(AppleIIClock.CpuHz / 20);

        private byte _keyboardRegister;
        private readonly bool[] _down = new bool[256];   // by host key
        private int _keysDown;
        private long _typedUntil = long.MinValue;
        private System.Func<long>? _cpuCycles;
        private ushort _memoryType;

        /// <summary>
        /// The soft switches of the machine. A read of <c>$C000</c> is the keyboard's, but a write to it
        /// is the switch that turns 80STORE off on a //e (Apple IIe Technical Reference Manual,
        /// Table 2-10), so the keyboard passes the write on.
        /// </summary>
        public AppleIISoftSwitches? SoftSwitches { get; set; }

        /// <summary>Current keyboard data byte as the CPU would read it from <c>$C000</c> (ASCII + strobe).</summary>
        public byte KeyboardRegister => _keyboardRegister;

        /// <summary>
        /// True while a key is down, or shortly after a typed or pasted character (see
        /// <see cref="SetKeyboardInput"/>).
        /// </summary>
        public bool AnyKeyDown => _keysDown > 0 || (_cpuCycles != null && _cpuCycles() < _typedUntil);

        /// <summary>
        /// Sets where the keyboard reads the time from; without it a typed character does not count as a key
        /// that is down.
        /// </summary>
        /// <param name="cycles">Gives the time in CPU cycles.</param>
        public void SetCpuCycleSource(System.Func<long> cycles) => _cpuCycles = cycles;

        // Bit 7 of $C010: "1 if a key is down, and 0 if no key is down" (Apple IIe Technical Reference Manual,
        // page 12), with the character in the other bits ("Understanding the Apple IIe", chapter 7). The ][ has
        // only the strobe there and answers nothing.
        private byte ReadAnyKeyDown()
        {
            if (HasWholeGroups) return SoftSwitches!.ByteOnTheBus();
            return (byte)((_keyboardRegister & 0x7F) | (AnyKeyDown ? 0x80 : 0x00));
        }

        /// <summary>
        /// When <c>true</c> the encoder delivers lowercase letters (//e and
        /// later, which have a Caps-Lock'able full keyboard). On the ][ / ][+ the
        /// keyboard is uppercase-only, so letters always fold to A-Z. The Apple II
        /// keyboard is an ASCII ENCODER (not a scanned matrix); this flag selects
        /// the per-model encoder map rather than a different matrix.
        /// </summary>
        public bool AllowLowercase { get; set; }

        /// <summary>
        /// When <c>true</c> the full //e key complement is available — all four
        /// arrows, Delete ($7F), Tab, and the numeric keypad (//e Platinum). On
        /// the ][ / ][+ only ←/→ (Ctrl-H / Ctrl-U) exist; the other keys are not
        /// generated.
        /// </summary>
        public bool FullKeyboard { get; set; }

        /// <summary>
        /// Caps-Lock latch (//e only). On the //e, Caps Lock forces letters to
        /// uppercase regardless of Shift; releasing it lets unshifted letters be
        /// lowercase. Only consulted when <see cref="AllowLowercase"/> is set
        /// (the ][ / ][+ are always uppercase). Toggled by the host Caps-Lock key.
        /// </summary>
        public bool CapsLock { get; set; }

        // ── IChip ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public string Name => "AppleIIKeyboard";

        /// <inheritdoc/>
        public string ChipType => "AppleIIKeyboard";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        // ── IMemoryDevice ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => 0xC000;

        /// <inheritdoc/>
        public uint EndAddress => 0xC01F;

        /// <inheritdoc/>
        public uint Size => 0x20;

        /// <summary>
        /// On a //e only <c>$C000</c> and <c>$C010</c>: the other addresses are the switches of the memory and
        /// the display and their state. On a ][ the board selects the keyboard for the whole groups
        /// <c>$C000-$C00F</c> and <c>$C010-$C01F</c> (Apple II Reference Manual, page 98).
        /// </summary>
        public bool IsMappedAddress(uint address)
            => address == 0xC000 || address == 0xC010 || (address >= 0xC000 && address <= 0xC01F && HasWholeGroups);

        private bool HasWholeGroups => SoftSwitches != null && !SoftSwitches.IIeMemoryManagement;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>Reset the keyboard — clears the waiting character and its strobe. A key that is held down stays down.</summary>
        public void Reset()
        {
            _keyboardRegister = 0;
            _typedUntil = long.MinValue;
        }

        /// <summary>
        /// Reads a byte for a debugger: the strobe of the waiting key stays set.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address)
        {
            uint offset = address & 0x00FF;
            if (offset < 0x10) return _keyboardRegister;
            return ReadAnyKeyDown();
        }

        /// <summary>
        /// Bus-facing read. <paramref name="address"/> is the full 16-bit address
        /// the CPU issued. Only the low byte matters (<c>$00</c> for data read,
        /// <c>$10..$1F</c> for strobe clear + IIe+ any-key-down).
        /// </summary>
        public byte ReadByte(uint address)
        {
            uint offset = address & 0x00FF;

            if (offset < 0x10)
            {
                // $C000 — return keyboard data with strobe. Does NOT clear the strobe.
                return _keyboardRegister;
            }

            if (offset >= 0x10 && offset <= 0x1F)
            {
                _keyboardRegister &= 0x7F;
                return ReadAnyKeyDown();
            }

            return 0;
        }

        /// <summary>Bus-facing write. Any write into <c>$C010..$C01F</c> clears the strobe; a write to <c>$C000</c> goes to <see cref="SoftSwitches"/>.</summary>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address & 0x00FF;
            if (offset >= 0x10 && offset <= 0x1F)
            {
                _keyboardRegister &= 0x7F;
            }
            else if (offset == 0x00)
            {
                SoftSwitches?.Write(address, value);
            }
        }

        /// <summary>
        /// Types a character: the text the host gives, not one of its keys. Bit 7, the strobe, is set, and for a
        /// twentieth of a second a key is down.
        /// </summary>
        /// <param name="ascii">7-bit ASCII value (bit 7 is forced on by the hardware strobe).</param>
        public void SetKeyboardInput(byte ascii)
        {
            _keyboardRegister = (byte)(ascii | 0x80);
            if (_cpuCycles != null) _typedUntil = _cpuCycles() + TypedKeyCycles;
        }

        /// <summary>
        /// A key of the host goes down. One that the Apple has sends its character; one that it does not have does
        /// nothing.
        /// </summary>
        /// <param name="key">The host key.</param>
        /// <param name="shift">True while SHIFT is down.</param>
        /// <param name="control">True while CONTROL is down.</param>
        public void HostKeyDown(HostKey key, bool shift, bool control = false)
        {
            byte ascii = HostKeyToAscii(key, shift);
            if (ascii == 0) return;     // the Apple has no such key
            if (control) ascii = WithControl(ascii);
            _keyboardRegister = (byte)(ascii | 0x80);
            int index = (int)key;
            if (index < _down.Length && !_down[index])
            {
                _down[index] = true;
                _keysDown++;
            }
        }

        /// <summary>A key of the host goes up. The last character stays readable.</summary>
        /// <param name="key">The host key.</param>
        public void HostKeyUp(HostKey key)
        {
            int index = (int)key;
            if (index < _down.Length && _down[index])
            {
                _down[index] = false;
                _keysDown--;
            }
        }

        /// <summary>
        /// What a key gives while CONTROL is down. On a //e: Apple IIe Technical Reference Manual, Table 2-3. The
        /// ][ changes its letters only, with ^, ] and @ being the shifted N, M and P (Apple II Reference Manual,
        /// Table 2, page 7).
        /// </summary>
        /// <param name="ascii">The character without CONTROL.</param>
        /// <returns>The control code, or the same character for a key that CONTROL does not change.</returns>
        public byte WithControl(byte ascii)
        {
            if (ascii >= 'a' && ascii <= 'z') return (byte)(ascii & 0x1F);
            if (ascii >= 'A' && ascii <= 'Z') return (byte)(ascii & 0x1F);
            switch ((char)ascii)
            {
                case '@': case '^': case ']':
                    return (byte)(ascii & 0x1F);
            }
            if (!FullKeyboard) return ascii;
            return (char)ascii switch
            {
                '2' => 0x00,
                '6' => 0x1E,
                '-' or '_' => 0x1F,
                '[' or '{' => 0x1B,
                '\\' or '|' => 0x1C,
                '}' => 0x1D,
                _ => ascii,
            };
        }

        private byte HostKeyToAscii(HostKey key, bool shift)
        {
            // Letters. //e (AllowLowercase) delivers lowercase unless Shift OR
            // Caps Lock forces uppercase; the ][ / ][+ encoder is uppercase-only.
            if (key >= HostKey.A && key <= HostKey.Z)
            {
                int upper = 'A' + (key - HostKey.A);
                if (AllowLowercase && !shift && !CapsLock) return (byte)(upper + 0x20);
                if (!FullKeyboard && shift)
                {
                    if (key == HostKey.N) return (byte)'^';
                    if (key == HostKey.M) return (byte)']';
                    if (key == HostKey.P) return (byte)'@';
                }
                return (byte)upper;
            }

            // Digits and the shifted-symbol row.
            if (key >= HostKey.D0 && key <= HostKey.D9)
            {
                int digit = key - HostKey.D0;
                if (!shift)
                {
                    return (byte)('0' + digit);
                }
                // Shift + digit → US symbol row: ) ! @ # $ % ^ & * (
                return digit switch
                {
                    0 => (byte)')',
                    1 => (byte)'!',
                    2 => (byte)'@',
                    3 => (byte)'#',
                    4 => (byte)'$',
                    5 => (byte)'%',
                    6 => (byte)'^',
                    7 => (byte)'&',
                    8 => (byte)'*',
                    9 => (byte)'(',
                    _ => 0,
                };
            }

            // Keys present on every Apple II encoder.
            switch (key)
            {
                case HostKey.Space: return (byte)' ';
                case HostKey.Return: return 0x0D;   // CR
                case HostKey.Escape: return 0x1B;
                // Backspace maps to the Apple II "left-arrow" cell = Ctrl-H ($08);
                // Monitor / Applesoft treat $08 as "delete character left".
                case HostKey.Back: return 0x08;
                case HostKey.Left: return 0x08;     // ← = Ctrl-H (all models)
                case HostKey.Right: return 0x15;    // → = Ctrl-U (all models)
            }

            byte symbol = SymbolKeyToAscii(key, shift);
            if (symbol != 0) return symbol;

            // //e-only keys: up/down arrows, Tab, and the forward-Delete key.
            // The ][ / ][+ keyboard has none of these.
            if (FullKeyboard)
            {
                switch (key)
                {
                    case HostKey.Up: return 0x0B;     // ↑ = Ctrl-K
                    case HostKey.Down: return 0x0A;   // ↓ = Ctrl-J
                    case HostKey.Tab: return 0x09;
                    case HostKey.Delete: return 0x7F; // forward-delete (//e Monitor)

                    // Numeric keypad (//e Platinum). The keypad keys emit the same
                    // ASCII as the main row — there is no separate keypad code on
                    // the Apple II encoder.
                    case HostKey.NumPad0: return (byte)'0';
                    case HostKey.NumPad1: return (byte)'1';
                    case HostKey.NumPad2: return (byte)'2';
                    case HostKey.NumPad3: return (byte)'3';
                    case HostKey.NumPad4: return (byte)'4';
                    case HostKey.NumPad5: return (byte)'5';
                    case HostKey.NumPad6: return (byte)'6';
                    case HostKey.NumPad7: return (byte)'7';
                    case HostKey.NumPad8: return (byte)'8';
                    case HostKey.NumPad9: return (byte)'9';
                    case HostKey.Multiply: return (byte)'*';
                    case HostKey.Add: return (byte)'+';
                    case HostKey.Subtract: return (byte)'-';
                    case HostKey.Decimal: return (byte)'.';
                    case HostKey.Divide: return (byte)'/';
                    case HostKey.NumPadEnter: return 0x0D;  // CR
                }
            }

            return 0;
        }

        // The keys right of the letters, as they lie on a US keyboard.
        private static byte SymbolKeyToAscii(HostKey key, bool shift)
        {
            char symbol = key switch
            {
                HostKey.OemMinus => shift ? '_' : '-',
                HostKey.OemPlus => shift ? '+' : '=',
                HostKey.OemComma => shift ? '<' : ',',
                HostKey.OemPeriod => shift ? '>' : '.',
                HostKey.Oem1 => shift ? ':' : ';',
                HostKey.Oem2 => shift ? '?' : '/',
                HostKey.Oem3 => shift ? '~' : '`',
                HostKey.Oem4 => shift ? '{' : '[',
                HostKey.Oem5 => shift ? '|' : '\\',
                HostKey.Oem6 => shift ? '}' : ']',
                HostKey.Oem7 => shift ? '"' : '\'',
                _ => '\0',
            };
            return (byte)symbol;
        }
    }
}
