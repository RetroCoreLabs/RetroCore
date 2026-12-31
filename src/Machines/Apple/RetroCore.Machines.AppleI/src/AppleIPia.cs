//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleI
{
    /// <summary>
    /// Apple I 6820 PIA router. The Apple I PIA only decodes address bits
    /// 0..1 of the <c>$D000-$DFFF</c> page, so the four real PIA registers at
    /// <c>$D010-$D013</c> alias through the entire 4 KB window — every fourth
    /// byte in the page lands on the same register. This chip claims the full
    /// 4 KB window, masks <c>addr bitand 3</c>, and forwards to the keyboard /
    /// display halves:
    /// <list type="bullet">
    ///   <item><description>bits 00 / 01 -> <see cref="AppleIKeyboard"/> ($D010 KBD, $D011 KBDCR)</description></item>
    ///   <item><description>bits 10 / 11 -> <see cref="AppleIDisplay"/> ($D012 DSP, $D013 DSPCR)</description></item>
    /// </list>
    ///
    /// <para>Design rationale — keeping <see cref="AppleIKeyboard"/> and
    /// <see cref="AppleIDisplay"/> as separate <c>[Chip]</c>-decorated objects
    /// preserves the rich existing Cli chip-browser metadata on each half
    /// (part number, manufacturer, description). The <see cref="AppleIPia"/>
    /// itself is the only memory-mapped device — the keyboard + display
    /// register themselves with the bus through <c>RegisterDevice</c> for
    /// chip-discovery purposes but never sit in the memory mapper directly.
    /// This matches how the silicon was actually wired: one PIA package with
    /// two functional halves, all decode logic external.</para>
    /// </summary>
    [Chip(0, Name = "Apple I PIA",
          PartNumber = "MOS 6820",
          Manufacturer = "MOS Technology",
          Year = 1976,
          Description = "Peripheral Interface Adapter — keyboard + display halves at $D010-$D013, decoded only on bits 0..1 so aliases through the entire $D000-$DFFF page.")]
    [ChipRegisterMap(typeof(AppleIPiaRegister), BaseOffset = 0x10)]
    public sealed class AppleIPia : IMemoryDevice
    {
        private const uint WindowStart = 0xD000;
        private const uint WindowEnd = 0xDFFF;
        private const uint WindowSize = 0x1000;

        // Normalised register base — every access masks (addr & 3) and ORs in 0xD010 before dispatch.
        private const uint RegisterBase = 0xD010;

        private readonly AppleIKeyboard _keyboard;
        private readonly AppleIDisplay _display;

        /// <summary>Construct the PIA router around an existing keyboard + display pair.</summary>
        public AppleIPia(AppleIKeyboard keyboard, AppleIDisplay display)
        {
            _keyboard = keyboard;
            _display = display;
        }

        /// <inheritdoc/>
        public string Name => "Apple I PIA";

        /// <inheritdoc/>
        public string ChipType => "PIA";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <summary>Reset the PIA — delegates to the keyboard + display halves so their latches clear together.</summary>
        public void Reset()
        {
            _keyboard.Reset();
            _display.Reset();
        }

        /// <inheritdoc/>
        public uint StartAddress => WindowStart;

        /// <inheritdoc/>
        public uint EndAddress => WindowEnd;

        /// <inheritdoc/>
        public uint Size => WindowSize;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
        {
            uint masked = address & 0xFFFF;
            return masked >= WindowStart && masked <= WindowEnd;
        }

        /// <summary>
        /// Read a PIA register. The Apple I only decodes bits 0..1 of the
        /// incoming address inside the <c>$D000-$DFFF</c> page; we normalise
        /// to <c>$D010-$D013</c> before dispatching. The keyboard data read
        /// at <c>$D010</c> has the side-effect of acking the ready flag —
        /// callers wanting a non-mutating read should use <see cref="PeekByte"/>.
        /// </summary>
        public byte ReadByte(uint address)
        {
            uint reg = RegisterBase + (address & 0x0003);
            return (address & 0x0003) switch
            {
                0x00 => _keyboard.Read(reg),    // $D010 — KBD data (acks ready)
                0x01 => _keyboard.Read(reg),    // $D011 — KBD control (ready flag)
                0x02 => _display.Read(reg),     // $D012 — DSP data
                0x03 => _display.Read(reg),     // $D013 — DSP control
                _ => (byte)0,
            };
        }

        /// <summary>
        /// Non-mutating peek for debug tooling — used by the Cli chip browser
        /// so inspecting <c>$D010</c> doesn't accidentally clear the keyboard
        /// ready flag. Returns the same value <see cref="ReadByte"/> would
        /// without the ack-on-read side effect.
        /// </summary>
        public byte PeekByte(uint address)
        {
            // Display + keyboard control reads are pure; only $D010 has a side effect.
            switch (address & 0x0003)
            {
                case 0x01:
                    return (byte)(_keyboard.Ready ? 0x80 : 0x00);
                case 0x02:
                case 0x03:
                    return 0;     // Display always reports "ready" (bit 7 = 0).
                case 0x00:
                default:
                    return _keyboard.PeekData();
            }
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint reg = RegisterBase + (address & 0x0003);
            switch (address & 0x0003)
            {
                case 0x00:
                case 0x01:
                    _keyboard.Write(reg, value);
                    break;
                case 0x02:
                case 0x03:
                    _display.Write(reg, value);
                    break;
            }
        }
    }
}
