//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// The memory space as one kind of CPU access sees it: fetch or data, cached or not.
    /// </summary>
    /// <remarks>
    /// The MMU sorts each translated access to main memory into one of four bus spaces
    /// (<see cref="MicroSparcMmu.BusSpaceFetch"/> and the three after it), because it is the MMU
    /// that knows the page's C bit and the cache enables (5.0.10, 6.0.8). One port sits in each of
    /// those spaces and hands its bytes to <see cref="MicroSparcMemorySystem"/>.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // No document describes this part: it is how the program sorts the accesses to main memory, and the text rests on the code.
    [Chip(0,
        Name = "Main memory port (microSPARC)",
        Description = "Main memory as one kind of processor access reaches it: an instruction fetch or a data access, through the cache or past it.")]
    public sealed class MicroSparcMemoryPort : ChipBase, IMemoryDevice
    {
        private readonly MicroSparcMemorySystem _memory;
        private readonly MicroSparcMemoryAccess _access;

        /// <summary>
        /// Creates a port covering the whole memory space.
        /// </summary>
        /// <param name="memory">
        /// The memory path.
        /// </param>
        /// <param name="access">
        /// The kind of access this space carries.
        /// </param>
        public MicroSparcMemoryPort(MicroSparcMemorySystem memory, MicroSparcMemoryAccess access)
        {
            _memory = memory;
            _access = access;
            Name = $"microSPARC memory ({access})";
        }

        /// <inheritdoc/>
        public uint StartAddress => 0;

        /// <inheritdoc/>
        public uint EndAddress => MicroSparcMemorySystem.MemorySpaceEnd - 1;

        /// <inheritdoc/>
        public uint Size => MicroSparcMemorySystem.MemorySpaceEnd;

        /// <summary>
        /// Memory-type tag.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address < MicroSparcMemorySystem.MemorySpaceEnd;

        /// <summary>
        /// No state of its own; the caches and the data bus belong to the memory path.
        /// </summary>
        public override void Reset() { }

        /// <summary>
        /// Reads one byte of a fetch or a load.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte ReadByte(uint address)
        {
            return _access switch
            {
                MicroSparcMemoryAccess.InstructionFetch => _memory.ReadInstruction(address, cached: false),
                MicroSparcMemoryAccess.InstructionFetchCached => _memory.ReadInstruction(address, cached: true),
                MicroSparcMemoryAccess.Data => _memory.ReadData(address, cached: false),
                MicroSparcMemoryAccess.TableWalk => throw WordsOnly(address),
                MicroSparcMemoryAccess.Dma => _memory.ReadForDma(address),
                _ => _memory.ReadData(address, cached: true),
            };
        }

        /// <summary>
        /// Reads a byte for a debugger: from the cache line that holds it, else from memory. No line is
        /// filled, the data bus keeps what it holds and the processor is charged no clocks.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <returns>
        /// The byte a read would return.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            return _access switch
            {
                MicroSparcMemoryAccess.InstructionFetchCached => _memory.PeekInstruction(address),
                MicroSparcMemoryAccess.DataCached => _memory.PeekData(address),
                _ => _memory.PeekMemory(address),
            };
        }

        /// <summary>
        /// Reads a halfword fetch or load as the one access it is.
        /// </summary>
        /// <remarks>
        /// The SPARC bus is big-endian and the CPU traps a misaligned halfword before it reaches
        /// the bus, so an access that is little-endian or misaligned does not come from the CPU:
        /// it is read byte by byte, as the bus did before it had this method.
        /// </remarks>
        /// <param name="address">
        /// The physical address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the high byte.
        /// </param>
        /// <returns>
        /// The halfword.
        /// </returns>
        public ushort Read16(uint address, bool bigEndian)
        {
            if (!bigEndian || (address & 1) != 0)
            {
                byte b0 = ReadByte(address);
                byte b1 = ReadByte(address + 1);
                return bigEndian ? (ushort)((b0 << 8) | b1) : (ushort)((b1 << 8) | b0);
            }
            return (ushort)ReadAligned(address, 2);
        }

        /// <summary>
        /// Reads a word fetch or load as the one access it is.
        /// </summary>
        /// <remarks>
        /// On the same terms as <see cref="Read16"/>.
        /// </remarks>
        /// <param name="address">
        /// The physical address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the most significant.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        public uint Read32(uint address, bool bigEndian)
        {
            if (!bigEndian || (address & 3) != 0)
            {
                uint b0 = ReadByte(address);
                uint b1 = ReadByte(address + 1);
                uint b2 = ReadByte(address + 2);
                uint b3 = ReadByte(address + 3);
                return bigEndian ? (b0 << 24) | (b1 << 16) | (b2 << 8) | b3 : (b3 << 24) | (b2 << 16) | (b1 << 8) | b0;
            }
            return ReadAligned(address, 4);
        }

        /// <summary>
        /// Writes one byte of a store.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The port carries instruction fetches, which never write.
        /// </exception>
        public void WriteByte(uint address, byte value)
        {
            switch (_access)
            {
                case MicroSparcMemoryAccess.Data:
                    _memory.WriteData(address, value, cached: false);
                    return;
                case MicroSparcMemoryAccess.DataCached:
                    _memory.WriteData(address, value, cached: true);
                    return;
                case MicroSparcMemoryAccess.TableWalk:
                    throw WordsOnly(address);
                case MicroSparcMemoryAccess.Dma:
                    _memory.WriteForDma(address, value);
                    return;
                default:
                    throw new InvalidOperationException($"{Name}: a write at PA 0x{address:X8} on the instruction fetch path.");
            }
        }

        /// <inheritdoc/>
        public void Write16(uint address, ushort value, bool bigEndian)
        {
            if (!bigEndian || (address & 1) != 0)
            {
                WriteByte(address, (byte)(bigEndian ? value >> 8 : value));
                WriteByte(address + 1, (byte)(bigEndian ? value : value >> 8));
                return;
            }
            WriteAligned(address, 2, value);
        }

        /// <inheritdoc/>
        public void Write32(uint address, uint value, bool bigEndian)
        {
            if (!bigEndian || (address & 3) != 0)
            {
                for (int i = 0; i < 4; i++)
                {
                    WriteByte(address + (uint)i, (byte)(value >> (bigEndian ? 24 - 8 * i : 8 * i)));
                }
                return;
            }
            WriteAligned(address, 4, value);
        }

        // A big-endian store of 2 or 4 bytes at an address aligned to its size.
        private void WriteAligned(uint address, int widthBytes, uint value)
        {
            if (_access == MicroSparcMemoryAccess.TableWalk)
            {
                if (widthBytes != 4) throw WordsOnly(address);
                _memory.WriteWordForTableWalk(address, value);
                return;
            }
            if (_access == MicroSparcMemoryAccess.Dma)
            {
                for (int i = 0; i < widthBytes; i++)
                {
                    _memory.WriteForDma(address + (uint)i, (byte)(value >> (8 * (widthBytes - 1 - i))));
                }
                return;
            }
            if (_access != MicroSparcMemoryAccess.Data && _access != MicroSparcMemoryAccess.DataCached)
            {
                throw new InvalidOperationException($"{Name}: a write at PA 0x{address:X8} on the instruction fetch path.");
            }
            _memory.WriteData(address, widthBytes, value, cached: _access == MicroSparcMemoryAccess.DataCached);
        }

        private uint ReadDma(uint address, int widthBytes)
        {
            uint value = 0;
            for (int i = 0; i < widthBytes; i++) value = (value << 8) | _memory.ReadForDma(address + (uint)i);
            return value;
        }

        private InvalidOperationException WordsOnly(uint address)
            => new InvalidOperationException($"{Name}: a table walk at PA 0x{address:X8} that is not a whole word.");

        // A big-endian access of 2 or 4 bytes at an address aligned to its size. Nearly all are cached fetches and
        // loads; the others stand apart, so that they do not make these longer.
        private uint ReadAligned(uint address, int widthBytes)
        {
            if (_access == MicroSparcMemoryAccess.InstructionFetchCached)
            {
                return _memory.ReadInstruction(address, widthBytes, cached: true);
            }
            if (_access == MicroSparcMemoryAccess.DataCached)
            {
                return _memory.ReadData(address, widthBytes, cached: true);
            }
            return ReadPastTheCaches(address, widthBytes);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private uint ReadPastTheCaches(uint address, int widthBytes)
        {
            return _access switch
            {
                MicroSparcMemoryAccess.Data => _memory.ReadData(address, widthBytes, cached: false),
                MicroSparcMemoryAccess.TableWalk => widthBytes == 4 ? _memory.ReadWordForTableWalk(address) : throw WordsOnly(address),
                MicroSparcMemoryAccess.Dma => ReadDma(address, widthBytes),
                _ => _memory.ReadInstruction(address, widthBytes, cached: false),
            };
        }
    }

    /// <summary>
    /// The kinds of access to main memory.
    /// </summary>
    public enum MicroSparcMemoryAccess
    {
        /// <summary>
        /// An instruction fetch the instruction cache does not take.
        /// </summary>
        InstructionFetch,

        /// <summary>
        /// A cacheable instruction fetch.
        /// </summary>
        InstructionFetchCached,

        /// <summary>
        /// A load or store the data cache does not take.
        /// </summary>
        Data,

        /// <summary>
        /// A cacheable load or store.
        /// </summary>
        DataCached,

        /// <summary>
        /// A word the MMU or the IOMMU reads or writes in its tables; never cached.
        /// </summary>
        TableWalk,

        /// <summary>
        /// A byte an SBus master moves.
        /// </summary>
        Dma,
    }
}
