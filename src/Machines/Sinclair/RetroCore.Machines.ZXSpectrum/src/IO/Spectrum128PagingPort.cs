//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.ZXSpectrum.IO
{
    /// <summary>
    /// The ZX Spectrum 128K memory-paging port $7FFD. Decodes any port with
    /// A1 = 0 and A15 = 0 and A14 = 1 — i.e. <c>(port AND 0xC002) == 0x4000</c>.
    /// </summary>
    /// <remarks>
    /// $7FFD write bits:
    /// <code>
    ///   0-2  RAM bank (0-7) paged into $C000-$FFFF
    ///   3    screen select: 0 = bank 5, 1 = bank 7 (shadow screen)
    ///   4    ROM select: 0 = ROM 0 (editor), 1 = ROM 1 (48K BASIC)
    ///   5    paging lock: once set, further writes ignored until reset
    /// </code>
    /// The decoded values are handed to the machine through a named delegate; the
    /// port object holds no machine state itself.
    /// </remarks>
    [Chip(0,
        Name = "Spectrum 128 paging",
        Description = "Memory paging port $7FFD of the ZX Spectrum 128",
        Manufacturer = "Sinclair",
        PartNumber = "ZX128")]
    [ChipIndirectRegisterMap(typeof(Spectrum128PagingRegister))]
    public sealed class Spectrum128PagingPort : ChipBase, IIODevice, IIndirectRegisterFile
    {
        /// <summary>
        /// Raised on a $7FFD write (before the lock is applied) with the decoded fields.
        /// </summary>
        /// <param name="ramBank">
        /// RAM bank 0-7 for $C000.
        /// </param>
        /// <param name="screenBank7">
        /// True when the shadow screen (bank 7) is selected.
        /// </param>
        /// <param name="rom1">
        /// True to select ROM 1 (48K BASIC); false = ROM 0 (editor).
        /// </param>
        /// <param name="lockPaging">
        /// True when bit 5 (paging lock) is set.
        /// </param>
        public delegate void PagingWriteHandler(int ramBank, bool screenBank7, bool rom1, bool lockPaging);

        /// <summary>
        /// Fires on each accepted $7FFD write.
        /// </summary>
        public event PagingWriteHandler? OnPagingWrite;

        /// <summary>
        /// Gives the byte that is on the data bus when the port is read.
        /// </summary>
        /// <returns>
        /// The byte the processor reads.
        /// </returns>
        public delegate byte DataBusReadHandler();

        /// <summary>
        /// Gets or sets what a read of the port gives. The port has nothing to read, so the processor gets whatever
        /// else is on the data bus; the machine knows what that is.
        /// </summary>
        /// <remarks>
        /// Null reads as $FF.
        /// </remarks>
        public DataBusReadHandler? OnRead { get; set; }

        private bool _locked;
        private byte _last;

        /// <summary>
        /// Construct the paging port.
        /// </summary>
        /// <param name="name">
        /// The name tools and the log show for the port.
        /// </param>
        public Spectrum128PagingPort(string name = "ZX128-Paging") { Name = name; }

        /// <inheritdoc/>
        public override void Reset()
        {
            _locked = false;
            _last = 0;
        }

        /// <summary>
        /// Most recent value written to $7FFD (for diagnostics / tests).
        /// </summary>
        public byte LastValue => _last;

        /// <summary>
        /// True once the guest has locked paging (bit 5).
        /// </summary>
        public bool IsLocked => _locked;

        // ── IIODevice ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartPort => 0x0000;

        /// <inheritdoc/>
        public uint EndPort => 0xFFFF;

        /// <summary>
        /// $7FFD decode: A1 = 0, A14 = 1, A15 = 0.
        /// </summary>
        /// <param name="port">
        /// The address on the bus during the port cycle.
        /// </param>
        /// <returns>
        /// True when the address is one this port answers.
        /// </returns>
        public bool IsMappedPort(uint port) => (port & 0xC002) == 0x4000;

        /// <summary>
        /// The paging port is write-only; a read gives what <see cref="OnRead"/> says, or $FF.
        /// </summary>
        /// <param name="port">
        /// The address on the bus during the port cycle.
        /// </param>
        /// <returns>
        /// The byte the processor gets.
        /// </returns>
        public byte ReadPort(uint port) => OnRead != null ? OnRead() : (byte)0xFF;

        /// <inheritdoc/>
        public override byte PeekPort(uint port) => 0xFF;

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            if (_locked) return;
            _last = value;

            int ramBank = value & 0x07;
            bool screenBank7 = (value & 0x08) != 0;
            bool rom1 = (value & 0x10) != 0;
            bool lockPaging = (value & 0x20) != 0;

            OnPagingWrite?.Invoke(ramBank, screenBank7, rom1, lockPaging);

            if (lockPaging) _locked = true;
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex == (int)Spectrum128PagingRegister.Paging ? _last : (byte)0;
        }
    }
}
