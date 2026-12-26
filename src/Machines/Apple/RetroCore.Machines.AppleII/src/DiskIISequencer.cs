//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The Disk II card's logic state sequencer: the 341-0028 (P6) PROM, a four-bit state latch
    /// and the eight-bit data register, stepped once per sequencer clock by the PROM's own table.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The PROM is the real chip's 256 bytes, loaded from the machine's ROMs folder (never made
    /// up here). Its table is the hardware's whole read and write behaviour: what the register
    /// does on each clock (clear, keep, shift left with 0 or 1, shift right with the write
    /// protect bit, load from the data bus) and the next state, chosen by the state, Q6, Q7, the
    /// register's top bit and the read pulse from the drive.
    /// </para>
    /// <para>
    /// The card wires the PROM's lines in an unusual order. Christer Ericson read the chip on a
    /// real card (by swapping it into the boot PROM's socket) and gives the wiring with the
    /// dump ("P6 ROM dump", retro.co.za): address bit 7 is state bit 0, 6 is state bit 2, 5 is
    /// state bit 3, 4 is the read pulse, 3 is Q7, 2 is Q6, 1 is the register's top bit and 0 is
    /// state bit 1; the four high data bits come out in reverse order. Read that way, the dump
    /// gives the tables of Beneath Apple ProDOS, appendix D, entry for entry. Checked 2026-11-01:
    /// all 256 entries match the book when the pulse line reads 0 for a pulse and 1 for none,
    /// so the line is active low (44 entries differ the other way round).
    /// </para>
    /// <para>
    /// Each entry's low four bits are the register operation. The book names the six the PROM
    /// uses: 0 clear, 8 keep, 9 shift left with 0, A shift right (the write protect bit shifted
    /// in at the top), B load from the bus, D shift left with 1. Read as bits: bit 3 clear means
    /// clear; otherwise bits 0 and 1 pick keep, shift left, shift right or load, and bit 2 is the
    /// bit shifted in on the left. The codes the PROM never holds never occur.
    /// </para>
    /// <para>
    /// The sequencer is clocked by the Apple II's Q3 clock, twice per CPU cycle (the card owner
    /// supplies the clocks).
    /// </para>
    /// </remarks>
    public sealed class DiskIISequencer
    {
        /// <summary>
        /// The size of the 341-0028 PROM.
        /// </summary>
        public const int RomSize = 256;

        private readonly byte[] _rom;

        private int _state;

        private byte _register;

        /// <summary>
        /// Creates the sequencer with the real PROM.
        /// </summary>
        /// <param name="rom">
        /// The 256 bytes of the 341-0028 P6 PROM, as the chip holds them.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The dump is not 256 bytes.
        /// </exception>
        public DiskIISequencer(byte[] rom)
        {
            if (rom == null || rom.Length != RomSize)
            {
                throw new ArgumentException("The Disk II sequencer PROM (341-0028) must be exactly 256 bytes.", nameof(rom));
            }
            _rom = rom;
        }

        /// <summary>
        /// The four-bit state.
        /// </summary>
        public int State => _state;

        /// <summary>
        /// The data register the CPU reads at the card's even addresses.
        /// </summary>
        public byte Register => _register;

        /// <summary>
        /// Clears the state and the register, as power-on does.
        /// </summary>
        public void Reset()
        {
            _state = 0;
            _register = 0;
        }

        /// <summary>
        /// One sequencer clock.
        /// </summary>
        /// <param name="pulse">
        /// True while the drive's read pulse is present.
        /// </param>
        /// <param name="q6">
        /// The Q6 latch.
        /// </param>
        /// <param name="q7">
        /// The Q7 latch.
        /// </param>
        /// <param name="writeProtected">
        /// The drive's write protect sense, shifted in by a shift right.
        /// </param>
        /// <param name="bus">
        /// The byte on the data bus, taken by a load.
        /// </param>
        public void Step(bool pulse, bool q6, bool q7, bool writeProtected, byte bus)
        {
            int s = _state;
            int address = ((s & 1) << 7) | (((s >> 2) & 1) << 6) | (((s >> 3) & 1) << 5)
                | ((pulse ? 0 : 1) << 4) | ((q7 ? 1 : 0) << 3) | ((q6 ? 1 : 0) << 2)
                | ((_register >> 7) << 1) | ((s >> 1) & 1);
            int entry = _rom[address];
            int high = entry >> 4;
            _state = ((high & 1) << 3) | ((high & 2) << 1) | ((high & 4) >> 1) | ((high & 8) >> 3);
            int op = entry & 0x0F;
            if ((op & 0x08) == 0)
            {
                _register = 0;
                return;
            }
            switch (op & 0x03)
            {
                case 1:
                    _register = (byte)((_register << 1) | ((op >> 2) & 1));
                    break;
                case 2:
                    _register = (byte)((writeProtected ? 0x80 : 0) | (_register >> 1));
                    break;
                case 3:
                    _register = bus;
                    break;
            }
        }
    }
}
