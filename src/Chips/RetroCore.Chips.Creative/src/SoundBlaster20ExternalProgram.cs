//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Creative
{
    /// <summary>
    /// The DSP's program space above its 4 KB mask ROM, 1000h-FFFFh, where the 8051 fetches from
    /// outside the chip: nothing on the board answers there, so a read fails loudly.
    /// </summary>
    /// <remarks>
    /// <para>EA (pin 31) is tied to +5 V, so 0000h-0FFFh come from the internal ROM and higher
    /// addresses are fetched over P0 and P2 with PSEN (MCS-51 User's Manual 272383-002, page 3-9).
    /// PSEN (pin 29) is not connected on the board (SnarkBarker board file, U13), so no memory
    /// answers and what P0 carries then is not known.</para>
    /// <para>The DSP 2.02 program reaches it once: the ROM checksum command (F4h) sums 0000h to
    /// 1000h with MOVC, one byte too far (sbv202.asm, cmd_checksum, and Sb202Spec.md, "ROM
    /// checksum"). That read throws <see cref="SoundBlaster20NotModeledException"/>.</para>
    /// </remarks>
    // Addresses with nothing fitted: no maker, part number or year is stated.
    // The 8051 is U13, "805X", in the parts list of the Snark Barker (SnarkBarker.csv). The size of its ROM and the PSEN pin
    // stand in the remarks above with their sources.
    [Chip(0,
        Name = "DSP program space outside the chip (1000h-FFFFh)",
        Description = "Where the 8051 of the Sound Blaster DSP would fetch a program from outside the chip; nothing on the card answers there, so a read is refused.")]
    public sealed class SoundBlaster20ExternalProgram : IMemoryDevice
    {
        // ── Properties ──

        /// <inheritdoc/>
        public string Name => "Sound Blaster DSP external program space";

        /// <inheritdoc/>
        public string ChipType => nameof(SoundBlaster20ExternalProgram);

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress => SoundBlaster20.DspRomSize;

        /// <inheritdoc/>
        public uint EndAddress => 0xFFFF;

        /// <inheritdoc/>
        public uint Size => 0x10000 - SoundBlaster20.DspRomSize;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        // ── Public methods ──

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= SoundBlaster20.DspRomSize && address <= 0xFFFF;

        /// <inheritdoc/>
        /// <exception cref="SoundBlaster20NotModeledException">
        /// Always: nothing on the board answers an external program fetch.
        /// </exception>
        public byte ReadByte(uint address)
        {
            throw new SoundBlaster20NotModeledException("the DSP read program memory at " + address.ToString("X4")
                + "h, outside its 4 KB ROM; PSEN is not connected on the board, so what the 8051 reads there is not known"
                + " (the ROM checksum command F4h does this).");
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The debugger's view: FFh, so a disassembly of this space does not stop the machine.
        /// It is not what the 8051 would read.
        /// </remarks>
        public byte PeekByte(uint address) => 0xFF;

        /// <inheritdoc/>
        /// <remarks>
        /// The 8051 cannot write program memory; only the debugger gets here, and it changes nothing.
        /// </remarks>
        public void WriteByte(uint address, byte value)
        {
        }

        /// <inheritdoc/>
        public void Reset()
        {
        }
    }
}
