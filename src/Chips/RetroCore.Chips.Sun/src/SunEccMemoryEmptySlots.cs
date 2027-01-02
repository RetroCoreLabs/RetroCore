//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /*
        The part of the SPARCstation 10 / 20 memory slot address space where no module answers:
        a SIMM slot with no SIMM in it, and the second window of a slot (the slot's address plus
        0x80000000) when the slot holds a memory SIMM or nothing. The ECC memory controller
        (EMC / SMC) decodes PA 0x0_00000000 to 0x0_1FFFFFFF as eight slots of 64 MB, slot n at
        n * 0x4000000; the second window of slot n is at 0x80000000 + n * 0x4000000, where a
        video SIMM (VSIMM) has its registers.

        What is known, and where from:
          - The slot size and order: the real OBP 2.25 PROM of both machines (PROM offset
            0x55E94) probes the slots from PA 0x1C000000 down to 0 in 64 MB steps.
          - That neither kind of access is answered with an error: in that probe the PROM runs
            with traps on (PSR.ET = 1), its trap table at PROM offset 0, and %g5 = 0, and its
            data_access_exception handler (PROM offset 0x4954) returns quietly only when the
            trap type equals %g5; any other goes to the error report at PROM offset 0x5EE0. The
            SuperSPARC takes a bus error, time-out or uncorrectable error reply on a load as a
            data_access_exception (Viking manual, Sun 800-4510-02, 4.11.11.3 and 8.9.1). Every
            real SS10 / SS20 has empty slots and goes through this probe, so these accesses are
            not answered with an error.
          - What a read returns: 0, and a write is lost. This is NOT confirmed by a Sun
            document (Sun-4m BUGS.md rows). The PROM needs only that the bytes it writes do not read back and that the byte it reads at window
            offset 0x80001000 is not a VSIMM ID (0xF1, 0xF2, 0xF3 or 0xFD).
    */

    /// <summary>
    /// An address range of the SS10 / SS20 memory slot space where no module answers: reads
    /// return 0 and writes are lost, with no error. See the file comment for the sources.
    /// </summary>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // No Sun document gives this: the text rests on what was read in the boot PROM, as the file comment tells.
    [Chip(0,
        Name = "Empty memory slots (SS10/SS20)",
        Description = "Addresses of the memory slots of a SPARCstation 10 or 20 where no module is fitted: a read gives 0 and a write is lost, with no error.")]
    public sealed class SunEccMemoryEmptySlots : ChipBase, IMemoryDevice
    {
        private readonly uint _start;
        private readonly uint _end;

        /// <summary>
        /// Creates the range <paramref name="start"/> to <paramref name="end"/>.
        /// </summary>
        /// <param name="start">
        /// The first bus address of the range (PA bits 31:0 in PA space 0).
        /// </param>
        /// <param name="end">
        /// The last bus address of the range, inclusive.
        /// </param>
        /// <param name="name">
        /// The name shown for the range on the bus.
        /// </param>
        public SunEccMemoryEmptySlots(uint start, uint end, string name)
        {
            _start = start;
            _end = end;
            Name = name;
        }

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _end;

        /// <inheritdoc/>
        public uint Size => _end - _start + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public override void Reset()
        {
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

        /// <summary>
        /// Reads a byte where no module answers.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// 0 (not confirmed by a Sun document; see the file comment).
        /// </returns>
        public byte ReadByte(uint address) => 0;

        /// <summary>
        /// Reads a byte for the debugger: the same as a CPU read, which has no side effect.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// 0.
        /// </returns>
        public override byte PeekByte(uint address) => 0;

        /// <summary>
        /// Writes a byte where no module answers: the byte is lost.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
        }
    }
}
