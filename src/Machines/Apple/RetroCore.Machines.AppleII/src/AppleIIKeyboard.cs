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
    /// Apple II keyboard interface — ported from the legacy
    /// <c>Emulated.HW\Apple\Keyboard\AppleIIKeyboard.cs</c> with only namespacing
    /// changes. Mapped at <c>$C000</c> (keyboard data + strobe bit) and
    /// <c>$C010..$C01F</c> (strobe clear / any-key-down on IIe+).
    ///
    /// <para>Hardware behaviour preserved verbatim from the legacy port:</para>
    /// <list type="bullet">
    ///   <item><description>7-bit ASCII in bits 0..6, bit 7 = strobe (1 = new key waiting).</description></item>
    ///   <item><description>Reading <c>$C000</c> returns the data without clearing strobe.</description></item>
    ///   <item><description>Reading or writing any address in <c>$C010..$C01F</c> clears the strobe.</description></item>
    ///   <item><description>On Apple IIe+ <c>$C010</c> read returns "any key down" in bit 7.</description></item>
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
    /// </summary>
    public sealed class AppleIIKeyboard : IMemoryDevice
    {
        private byte _keyboardRegister;
        private bool _anyKeyDown;
        private ushort _memoryType;

        /// <summary>
        /// The soft switches of the machine. A read of <c>$C000</c> is the keyboard's, but a write to it
        /// is the switch that turns 80STORE off on a //e (Apple IIe Technical Reference Manual,
        /// Table 2-10), so the keyboard passes the write on.
        /// </summary>
        public AppleIISoftSwitches? SoftSwitches { get; set; }

        /// <summary>Current keyboard data byte as the CPU would read it from <c>$C000</c> (ASCII + strobe).</summary>
        public byte KeyboardRegister => _keyboardRegister;

        /// <summary>True while any host key is physically held down — mirrors Apple IIe+ <c>$C010</c> bit 7.</summary>
        public bool AnyKeyDown => _anyKeyDown;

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
        public uint EndAddress => 0xC010;

        /// <inheritdoc/>
        public uint Size => 0x11;

        /// <summary>
        /// Claims only <c>$C000</c> (keyboard data read) and <c>$C010</c>
        /// (strobe clear + any-key-down). On a real Apple IIe the other
        /// I/O-page addresses <c>$C001..$C00F</c> drive soft-switch control
        /// pairs and <c>$C011..$C01F</c> return soft-switch status bits — the
        /// keyboard must NOT shadow them, otherwise <c>STA $C007</c>
        /// (SETINTCXROM) and <c>BIT $C01x</c> status reads are silently
        /// swallowed. The Apple II+ firmware only ever reads <c>$C000</c> and
        /// writes <c>$C010</c>, so the narrowed range also works for II+.
        /// </summary>
        public bool IsMappedAddress(uint address) => address == 0xC000 || address == 0xC010;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>Reset the keyboard — clears pending character, strobe bit, and any-key-down flag.</summary>
        public void Reset()
        {
            _keyboardRegister = 0;
            _anyKeyDown = false;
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
            if (offset == 0x00) return _keyboardRegister;
            return offset >= 0x10 && offset <= 0x1F && _anyKeyDown ? (byte)0x80 : (byte)0x00;
        }

        /// <summary>
        /// Bus-facing read. <paramref name="address"/> is the full 16-bit address
        /// the CPU issued. Only the low byte matters (<c>$00</c> for data read,
        /// <c>$10..$1F</c> for strobe clear + IIe+ any-key-down).
        /// </summary>
        public byte ReadByte(uint address)
        {
            uint offset = address & 0x00FF;

            if (offset == 0x00)
            {
                // $C000 — return keyboard data with strobe. Does NOT clear the strobe.
                return _keyboardRegister;
            }

            if (offset >= 0x10 && offset <= 0x1F)
            {
                // $C010..$C01F — clear strobe and return "any key down" (IIe+).
                byte result = (byte)(_anyKeyDown ? 0x80 : 0x00);
                _keyboardRegister &= 0x7F;
                return result;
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

        /// <summary>Deliver an ASCII byte as if the user pressed a key on the Apple II keyboard. Bit 7 (strobe) is set automatically.</summary>
        /// <param name="ascii">7-bit ASCII value (bit 7 is forced on by the hardware strobe).</param>
        public void SetKeyboardInput(byte ascii)
        {
            _keyboardRegister = (byte)(ascii | 0x80);
            _anyKeyDown = true;
        }

        /// <summary>Signal that the user has released the current key — clears the any-key-down flag (IIe+ uses this to drive <c>$C010</c> bit 7).</summary>
        public void ClearKeyDown()
        {
            _anyKeyDown = false;
        }

        /// <summary>
        /// Translate a host <see cref="HostKey"/> press into an Apple II ASCII
        /// character and deliver it to the keyboard register. The Apple II
        /// keyboard is uppercase-only on pre-IIe silicon; this mapping mirrors
        /// that convention (letters go uppercase regardless of shift).
        /// </summary>
        public void HostKeyDown(HostKey key, bool shift)
        {
            byte ascii = HostKeyToAscii(key, shift);
            if (ascii != 0)
            {
                SetKeyboardInput(ascii);
            }
            else
            {
                _anyKeyDown = true;
            }
        }

        /// <summary>Signal the host has released <paramref name="key"/> — drops the any-key-down flag. ASCII is not re-sent.</summary>
        public void HostKeyUp(HostKey key)
        {
            ClearKeyDown();
        }

        private byte HostKeyToAscii(HostKey key, bool shift)
        {
            // Letters. //e (AllowLowercase) delivers lowercase unless Shift OR
            // Caps Lock forces uppercase; the ][ / ][+ encoder is uppercase-only.
            if (key >= HostKey.A && key <= HostKey.Z)
            {
                int upper = 'A' + (key - HostKey.A);
                if (AllowLowercase && !shift && !CapsLock) return (byte)(upper + 0x20);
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
    }
}
