//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Motorola.ACIA.MC6850;

namespace RetroCore.Machines.AtariST
{
    /// <summary>
    /// Atari ST board glue that decodes the keyboard + MIDI MC6850 ACIA register
    /// window at <c>$FFFC00-$FFFC07</c> onto the two (pure, silicon-only)
    /// <see cref="MC6850ACIA"/> chips.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An MC6850 has exactly two registers selected by one pin, <b>RS</b>
    /// (status/control when RS=0, data when RS=1). Which CPU address line drives
    /// RS — and therefore how far apart the two registers land in the memory map —
    /// is a <b>board wiring decision, not a property of the chip</b>. The Atari ST
    /// hangs both ACIAs off the UPPER byte of the 16-bit data bus and wires RS to
    /// address line <b>A1</b>, so the registers are 2 bytes apart with the odd
    /// in-between byte undriven:
    /// </para>
    /// Register map (RS = A1, chip-select = A2):
    ///  - <c>$FFFC00</c> — keyboard ACIA status (read) / control (write).
    ///  - <c>$FFFC02</c> — keyboard ACIA receive (read) / transmit (write) data.
    ///  - <c>$FFFC04</c> — MIDI ACIA status (read) / control (write).
    ///  - <c>$FFFC06</c> — MIDI ACIA receive (read) / transmit (write) data.
    ///  - odd bytes (<c>$FFFC01/03/05/07</c>) — the chips sit on the upper byte
    ///    only; the lower byte is not driven, so they mirror the even register.
    /// <para>
    /// This decoder is installed on the bus instead of the ACIAs themselves; it
    /// translates the ST's A1-spaced address back to the chip's natural,
    /// consecutive RS offsets and forwards the access. The chips keep a clean
    /// 2-register silicon model (status at base+0, data at base+1) and remain
    /// independently scheduled, so <c>chip.read</c> / <c>chip.list</c> still see
    /// them directly. (Earlier the spacing was baked into the chip as a
    /// "registerStride" knob — that leaked a board concern into the silicon model,
    /// so it now lives here, in the machine, where the wiring belongs.)
    /// </para>
    /// </remarks>
    // Board logic, not a chip with a part number: no maker, part number or year is stated.
    // The four addresses $FFFC00, $FFFC02, $FFFC04 and $FFFC06: Atari ST Internals (Abacus Software), pages 47 and 62 (figure
    // 1.7-1, I/O assignments). That A1 picks the register follows from those addresses; the upper byte of the bus rests on
    // the code.
    [Chip(0,
        Name = "ACIA address decoder $FFFC00-$FFFC07",
        Description = "Board logic that puts the two MC6850 chips, keyboard and MIDI, on the upper byte of the bus with address line A1 as their register select.")]
    public sealed class AtariSTAciaDecoder : ChipBase, IMemoryDevice
    {
        /// <summary>The keyboard (IKBD) ACIA — accessed at $FFFC00 (status) / $FFFC02 (data).</summary>
        private readonly MC6850ACIA _keyboard;

        /// <summary>The MIDI ACIA — accessed at $FFFC04 (status) / $FFFC06 (data).</summary>
        private readonly MC6850ACIA _midi;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        /// <summary>
        /// Construct the ST ACIA address decoder over the 8-byte window
        /// <c>$FFFC00-$FFFC07</c>.
        /// </summary>
        /// <param name="keyboard">The keyboard ACIA (status at <c>$FFFC00</c>, data at <c>$FFFC02</c>).</param>
        /// <param name="midi">The MIDI ACIA (status at <c>$FFFC04</c>, data at <c>$FFFC06</c>).</param>
        /// <param name="startAddress">First byte of the decoded window (default <c>0xFFFC00</c>).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public AtariSTAciaDecoder(
            MC6850ACIA keyboard, MC6850ACIA midi,
            uint startAddress = 0xFFFC00, string name = "ACIA-decoder")
        {
            Name = name;
            _keyboard = keyboard;
            _midi = midi;
            _startAddress = startAddress;
            _endAddress = startAddress + 8 - 1; // $FFFC00-$FFFC07
        }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            ResolveTarget(address, out MC6850ACIA chip, out uint chipAddr);
            return chip.ReadByte(chipAddr);
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            // Forward debug-safe reads so chip.read --live vs peek semantics are
            // preserved (the keyboard ACIA data read dequeues + clears RDRF).
            ResolveTarget(address, out MC6850ACIA chip, out uint chipAddr);
            return chip.PeekByte(chipAddr);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            ResolveTarget(address, out MC6850ACIA chip, out uint chipAddr);
            chip.WriteByte(chipAddr, value);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // The ACIAs own their own Reset() (driven from the machine's cascade);
            // the decoder is stateless, so nothing to reset here.
        }

        /// <summary>
        /// Translate an ST bus address in <c>$FFFC00-$FFFC07</c> to the target ACIA
        /// and the chip-relative register address (status at chip base+0, data at
        /// base+1). A2 selects the chip (keyboard vs MIDI); A1 selects the register
        /// (RS); A0 is ignored (the chips are on the upper byte, the lower byte
        /// mirrors the even register).
        /// </summary>
        /// <param name="address">Bus address inside the decoded window.</param>
        /// <param name="chip">The selected ACIA.</param>
        /// <param name="chipAddr">The chip-relative register address (chip base + RS).</param>
        private void ResolveTarget(uint address, out MC6850ACIA chip, out uint chipAddr)
        {
            uint offset = address - _startAddress;   // 0..7
            chip = (offset & 0x04) != 0 ? _midi : _keyboard; // A2 = chip select
            uint rs = (offset & 0x02) != 0 ? 1u : 0u;        // A1 = register select (0=status/ctrl, 1=data)
            chipAddr = chip.StartAddress + rs;
        }
    }
}
