//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum.Snapshot
{
    /// <summary>
    /// The state of a ZX Spectrum at one moment, as a saved game file holds it: processor, memory, paging, border and
    /// sound chip.
    /// </summary>
    /// <remarks>
    /// Memory is kept as the eight 16 KB banks of the 128K. A 48K machine uses three of them, with the numbers the 128K
    /// gives the same addresses: bank 5 at <c>$4000</c>, bank 2 at <c>$8000</c> and bank 0 at <c>$C000</c> (the zx-state
    /// File Format 1.5, ZXSTRAMPAGE: "For 48k Spectrums ... pages 5, 2 (0x8000 - 0xbfff) and 0 (0xc000 - 0xffff) are
    /// saved"). A 16K machine uses bank 5 alone ("For 16k Spectrums, only page 5 (0x4000 - 0x7fff) is saved").
    /// </remarks>
    public sealed class SpectrumSnapshot
    {
        /// <summary>
        /// Bytes in one memory bank.
        /// </summary>
        public const int BankSize = 0x4000;

        /// <summary>
        /// Number of memory banks of a 128K.
        /// </summary>
        public const int BankCount = 8;

        /// <summary>
        /// Number of registers of the sound chip that a file holds.
        /// </summary>
        public const int SoundRegisterCount = 16;

        /// <summary>
        /// Value of <see cref="FrameTState"/> when the file does not say where in the frame it was made.
        /// </summary>
        public const int FrameTStateUnknown = -1;

        private readonly byte[]?[] _banks = new byte[BankCount][];

        /// <summary>
        /// Makes an empty state for a model: every register 0 and no memory bank.
        /// </summary>
        /// <param name="model">
        /// The model the state belongs to.
        /// </param>
        public SpectrumSnapshot(SpectrumSnapshotModel model)
        {
            Model = model;
            SoundRegisters = new byte[SoundRegisterCount];
            FrameTState = FrameTStateUnknown;
        }

        /// <summary>
        /// Gets the model the state belongs to.
        /// </summary>
        public SpectrumSnapshotModel Model { get; }

        /// <summary>
        /// Gets or sets the register pair AF.
        /// </summary>
        public ushort AF { get; set; }

        /// <summary>
        /// Gets or sets the register pair BC.
        /// </summary>
        public ushort BC { get; set; }

        /// <summary>
        /// Gets or sets the register pair DE.
        /// </summary>
        public ushort DE { get; set; }

        /// <summary>
        /// Gets or sets the register pair HL.
        /// </summary>
        public ushort HL { get; set; }

        /// <summary>
        /// Gets or sets the second register pair AF'.
        /// </summary>
        public ushort AltAF { get; set; }

        /// <summary>
        /// Gets or sets the second register pair BC'.
        /// </summary>
        public ushort AltBC { get; set; }

        /// <summary>
        /// Gets or sets the second register pair DE'.
        /// </summary>
        public ushort AltDE { get; set; }

        /// <summary>
        /// Gets or sets the second register pair HL'.
        /// </summary>
        public ushort AltHL { get; set; }

        /// <summary>
        /// Gets or sets the index register IX.
        /// </summary>
        public ushort IX { get; set; }

        /// <summary>
        /// Gets or sets the index register IY.
        /// </summary>
        public ushort IY { get; set; }

        /// <summary>
        /// Gets or sets the stack pointer.
        /// </summary>
        public ushort SP { get; set; }

        /// <summary>
        /// Gets or sets the program counter.
        /// </summary>
        public ushort PC { get; set; }

        /// <summary>
        /// Gets or sets the interrupt vector register I.
        /// </summary>
        public byte I { get; set; }

        /// <summary>
        /// Gets or sets the refresh register R, all eight bits.
        /// </summary>
        public byte R { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether interrupt flip-flop 1 is set (interrupts on).
        /// </summary>
        public bool IFF1 { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether interrupt flip-flop 2 is set.
        /// </summary>
        public bool IFF2 { get; set; }

        /// <summary>
        /// Gets or sets the interrupt mode: 0, 1 or 2.
        /// </summary>
        public int InterruptMode { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the instruction before the state was made keeps an interrupt away for
        /// one instruction more (EI, or a prefix that another prefix made useless).
        /// </summary>
        public bool InterruptHeldOff { get; set; }

        /// <summary>
        /// Gets or sets the border colour, 0 to 7.
        /// </summary>
        public int Border { get; set; }

        /// <summary>
        /// Gets or sets the value last written to port <c>$7FFD</c>, the paging port of the 128 and the +2; 0 on a
        /// 16K and a 48K.
        /// </summary>
        public byte Port7FFD { get; set; }

        /// <summary>
        /// Gets or sets the add-on the file was saved with that this program does not build and that the reader left
        /// out, such as "the ZX Interface 1"; null when there was none. The game is loaded without it, so what the
        /// game does with the add-on will not work.
        /// </summary>
        public string? DroppedAddOn { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the file holds the registers of the sound chip.
        /// </summary>
        public bool HasSoundRegisters { get; set; }

        /// <summary>
        /// Gets or sets the register of the sound chip that is selected, as last written to port <c>$FFFD</c>.
        /// </summary>
        public byte SoundRegisterSelected { get; set; }

        /// <summary>
        /// Gets the 16 register values of the sound chip.
        /// </summary>
        public byte[] SoundRegisters { get; }

        /// <summary>
        /// Gets or sets the T-state of the frame at which the state was made, 0 for the first one with the interrupt
        /// line low, or <see cref="FrameTStateUnknown"/>.
        /// </summary>
        public int FrameTState { get; set; }

        /// <summary>
        /// Gets a value indicating whether the model has the eight banks and the paging port <c>$7FFD</c>: the
        /// ZX Spectrum 128 and the ZX Spectrum +2.
        /// </summary>
        public bool HasPaging => Model == SpectrumSnapshotModel.Spectrum128K || Model == SpectrumSnapshotModel.SpectrumPlus2;

        /// <summary>
        /// Gets a value indicating whether the model has memory at <c>$4000</c> to <c>$7FFF</c> only: the
        /// ZX Spectrum 16K.
        /// </summary>
        public bool Is16K => Model == SpectrumSnapshotModel.Spectrum16K;

        /// <summary>
        /// Gets the bank that is at <c>$C000</c>: the low three bits of <see cref="Port7FFD"/> on a machine with paging,
        /// bank 0 on a 48K, and no bank (-1) on a 16K.
        /// </summary>
        public int TopBank => HasPaging ? Port7FFD & 0x07 : Is16K ? -1 : 0;

        /// <summary>
        /// Says whether the state holds a memory bank.
        /// </summary>
        /// <param name="bank">
        /// The bank, 0 to 7.
        /// </param>
        /// <returns>
        /// True when the bank is there.
        /// </returns>
        public bool HasBank(int bank) => _banks[bank] != null;

        /// <summary>
        /// Gives a memory bank, and makes it of zeros when the state has none yet.
        /// </summary>
        /// <param name="bank">
        /// The bank, 0 to 7.
        /// </param>
        /// <returns>
        /// The 16384 bytes of the bank.
        /// </returns>
        public byte[] Bank(int bank)
        {
            byte[]? memory = _banks[bank];
            if (memory == null)
            {
                memory = new byte[BankSize];
                _banks[bank] = memory;
            }
            return memory;
        }

        /// <summary>
        /// Puts 16384 bytes in place as a memory bank.
        /// </summary>
        /// <param name="bank">
        /// The bank, 0 to 7.
        /// </param>
        /// <param name="memory">
        /// The bytes; they are copied.
        /// </param>
        /// <exception cref="ArgumentException">
        /// <paramref name="memory"/> is not 16384 bytes long.
        /// </exception>
        public void SetBank(int bank, ReadOnlySpan<byte> memory)
        {
            if (memory.Length != BankSize)
            {
                throw new ArgumentException("A memory bank is 16384 bytes long, not " + memory.Length + ".", nameof(memory));
            }
            memory.CopyTo(Bank(bank));
        }

        /// <summary>
        /// Reads a byte as the processor of the saved machine would see it.
        /// </summary>
        /// <param name="address">
        /// The address, <c>$4000</c> to <c>$FFFF</c>.
        /// </param>
        /// <returns>
        /// The byte, or 0 for an address in the ROM, in a bank the state does not hold, or above the memory of a 16K.
        /// </returns>
        public byte ReadMemory(int address)
        {
            int bank = BankAt(address);
            if (bank < 0) return 0;
            byte[]? memory = _banks[bank];
            return memory == null ? (byte)0 : memory[address & (BankSize - 1)];
        }

        /// <summary>
        /// Writes a byte as the processor of the saved machine would.
        /// </summary>
        /// <param name="address">
        /// The address, <c>$4000</c> to <c>$FFFF</c>; a write below <c>$4000</c> (ROM) or above the memory of a 16K
        /// does nothing.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteMemory(int address, byte value)
        {
            int bank = BankAt(address);
            if (bank >= 0) Bank(bank)[address & (BankSize - 1)] = value;
        }

        /// <summary>
        /// Gives the bank that is at an address.
        /// </summary>
        /// <param name="address">
        /// The address, 0 to <c>$FFFF</c>.
        /// </param>
        /// <returns>
        /// 5 for <c>$4000</c>, 2 for <c>$8000</c>, <see cref="TopBank"/> for <c>$C000</c>, and -1 for the ROM and for
        /// the addresses from <c>$8000</c> of a 16K, which has no memory there.
        /// </returns>
        public int BankAt(int address)
        {
            switch ((address >> 14) & 3)
            {
                case 1: return 5;
                case 2: return Is16K ? -1 : 2;
                case 3: return TopBank;
                default: return -1;
            }
        }
    }
}
