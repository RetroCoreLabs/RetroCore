//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.AppleI
{
    /// <summary>
    /// Apple I keyboard — the "keyboard half" of the PIA at <c>$D010</c> /
    /// <c>$D011</c>. Mirrors the real 6820 PIA behaviour as used in WozMon and
    /// Integer BASIC:
    /// <list type="bullet">
    ///   <item><description><c>$D010</c> read — returns the latched ASCII code with bit 7 set. Acknowledges the keypress (clears the ready flag at <c>$D011</c>).</description></item>
    ///   <item><description><c>$D011</c> read — bit 7 set when a key is waiting to be read, clear otherwise.</description></item>
    /// </list>
    ///
    /// <para>Host keys are converted to the Apple I's 64-character set:
    /// uppercase only, CR = <c>$0D</c>. Keys outside the Apple I's alphabet are
    /// ignored.</para>
    /// </summary>
    [Chip(0, Name = "Apple I Keyboard", PartNumber = "MOS 6820 (keyboard half)",
          Manufacturer = "Apple Computer", Year = 1976,
          Description = "Keyboard half of the Apple I PIA at $D010/$D011 — ASCII latch + ready flag.")]
    public sealed class AppleIKeyboard : IChip
    {
        private byte _latchedAscii;       // Most recent ASCII, bit 7 set.
        private bool _ready;              // True when $D011 bit 7 should read as 1.

        /// <summary>Friendly identifier for the Cli chip browser.</summary>
        public string Name => "Apple I Keyboard";

        /// <summary>Chip-family identifier.</summary>
        public string ChipType => "PIA";

        /// <summary>Always enabled — the Apple I has no way to disconnect the keyboard side of the PIA.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>True when the CPU has a pending keystroke to read.</summary>
        public bool Ready => _ready;

        /// <summary>Reset the keyboard — drops any latched keypress.</summary>
        public void Reset()
        {
            _latchedAscii = 0;
            _ready = false;
        }

        /// <summary>
        /// Handle a PIA-window read. <paramref name="address"/> is normalised
        /// to <c>$D010..$D013</c> by <see cref="AppleIPia"/>.
        /// </summary>
        public byte Read(uint address)
        {
            switch (address & 0x0003)
            {
                case 0x00:  // $D010 — data: return latched ASCII and ack the key.
                    {
                        byte data = _latchedAscii;
                        _ready = false;
                        return data;
                    }
                case 0x01:  // $D011 — control: bit 7 = ready.
                    return (byte)(_ready ? 0x80 : 0x00);
            }
            return 0;
        }

        /// <summary>
        /// Non-mutating peek of the keyboard data latch — returns the
        /// currently-latched ASCII byte (with bit 7 set as the silicon
        /// convention demands) without acknowledging the ready flag. Used by
        /// the Cli chip browser so inspecting <c>$D010</c> doesn't drop the
        /// pending keypress.
        /// </summary>
        public byte PeekData() => _latchedAscii;

        /// <summary>PIA writes. WozMon writes $A7 to $D011 on boot to configure the PIA — we accept and ignore.</summary>
        public void Write(uint address, byte value)
        {
            // no-op: real 6820 would latch control bits; WozMon init writes are
            // harmless to ignore.
        }

        /// <summary>
        /// Push an ASCII keypress into the latch. Bit 7 is forced on — that
        /// matches the silicon convention and is what WozMon tests after
        /// reading <c>$D010</c>.
        /// </summary>
        public void PressAscii(byte ascii)
        {
            _latchedAscii = (byte)(ascii | 0x80);
            _ready = true;
        }

        /// <summary>Forward a host <see cref="HostKey"/> press — translates to Apple I uppercase ASCII and calls <see cref="PressAscii"/>. Returns true when the key was delivered, false when ignored.</summary>
        public bool HostKeyDown(HostKey key, bool shift)
        {
            byte ascii = HostKeyToAppleI(key, shift);
            if (ascii == 0) return false;
            PressAscii(ascii);
            return true;
        }

        /// <summary>No-op on key up — the Apple I keyboard has no concept of release.</summary>
        public void HostKeyUp(HostKey key)
        {
        }

        private static byte HostKeyToAppleI(HostKey key, bool shift)
        {
            // Letters — Apple I is uppercase-only.
            if (key >= HostKey.A && key <= HostKey.Z)
            {
                return (byte)('A' + (key - HostKey.A));
            }

            // Digits and the shifted-symbol row (US layout).
            if (key >= HostKey.D0 && key <= HostKey.D9)
            {
                int digit = key - HostKey.D0;
                if (!shift) return (byte)('0' + digit);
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

            return key switch
            {
                HostKey.Space => (byte)' ',
                HostKey.Return => 0x0D,   // CR — WozMon reads this as line terminator.
                HostKey.Escape => 0x1B,
                HostKey.Back => 0x5F,      // backspace — WozMon uses '_' to delete.
                _ => 0,
            };
        }
    }
}
