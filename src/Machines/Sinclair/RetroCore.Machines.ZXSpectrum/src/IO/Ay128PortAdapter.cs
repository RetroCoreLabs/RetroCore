//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.GeneralInstruments;

namespace RetroCore.Machines.ZXSpectrum.IO
{
    /// <summary>
    /// Maps the ZX Spectrum 128K's split AY-3-8912 port decode onto the reused
    /// <see cref="AY38910"/> chip:
    /// <code>
    ///   $FFFD  (port &amp; 0xC002) == 0xC000  register select (write) / read selected register
    ///   $BFFD  (port &amp; 0xC002) == 0x8000  register data (write)
    /// </code>
    /// The AY itself uses contiguous offsets (0 = address latch, 1 = data); this
    /// adapter is the thin glue so the one shared AY implementation serves both the
    /// Spectrum's masked decode and the Tiki-100's contiguous wiring.
    /// </summary>
    // Board logic, not a chip with a part number: no maker, part number or year is stated.
    // "Port address BFFDh (49149) drives the sound chip's data registers. Port address FFFDh (65533) in output writes a
    // register address, and in input reads a register": ZX Spectrum +3 manual, chapter 8, part 23. The chip is IC32, an
    // AY-3-8912A, in the parts list of the ZX Spectrum 128 Service Manual.
    [Chip(0,
        Name = "AY-3-8912 port decode ($FFFD, $BFFD)",
        Description = "The port decode of the ZX Spectrum 128 for its sound chip: $FFFD picks a register or reads it, $BFFD writes it.")]
    public sealed class Ay128PortAdapter : ChipBase, IIODevice
    {
        private const uint SelectMask = 0xC000;   // $FFFD
        private const uint DataMask = 0x8000;     // $BFFD

        private readonly AY38910 _ay;

        /// <summary>Wrap an <see cref="AY38910"/> for the Spectrum 128K port decode.</summary>
        public Ay128PortAdapter(AY38910 ay, string name = "AY-3-8912-Ports")
        {
            _ay = ay;
            Name = name;
        }

        /// <inheritdoc/>
        public override void Reset() { /* the AY chip is reset via the mixer / its own Reset */ }

        // ── IIODevice ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartPort => 0x0000;

        /// <inheritdoc/>
        public uint EndPort => 0xFFFF;

        /// <summary>Claims $FFFD (register select) and $BFFD (data); both have A1 = 0 (odd low byte, never the even ULA ports).</summary>
        public bool IsMappedPort(uint port)
        {
            uint masked = port & 0xC002;
            return masked == SelectMask || masked == DataMask;
        }

        /// <summary>Reading $FFFD returns the currently-selected AY register.</summary>
        public byte ReadPort(uint port)
        {
            if ((port & 0xC002) == SelectMask) return _ay.Read(1);
            return 0xFF;
        }

        /// <inheritdoc/>
        public override byte PeekPort(uint port) => ((port & 0xC002) == SelectMask) ? _ay.Peek(1) : (byte)0xFF;

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            uint masked = port & 0xC002;
            if (masked == SelectMask) _ay.Write(0, value);        // register select
            else if (masked == DataMask) _ay.Write(1, value);     // register data
        }
    }
}
