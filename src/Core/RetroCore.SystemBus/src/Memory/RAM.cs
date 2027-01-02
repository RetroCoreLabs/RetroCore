//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace RetroCore.SystemBus.Memory
{
    /// <summary>
    /// Generic RAM chip — fixed-size byte[] backing store. Use for slow-path
    /// RAM scenarios (banked RAM, VRAM with write-triggers, DMA-backed RAM).
    /// Fast-path RAM should be declared via <see cref="MachineBuilder.Memory"/>
    /// + <c>MemoryBuilder.Ram(...)</c> so the bus dispatches directly to
    /// the byte[] without device-list traversal.
    /// </summary>
    public class RAM : MemoryBase
    {
        private readonly byte[] memory;

        /// <summary>Direct access to the backing byte array — used by machines that need to DMA into the RAM or snapshot it.</summary>
        public byte[] RawData => memory;

        /// <summary>
        /// Compute the backing-array index for a CPU address exactly as
        /// <see cref="Read"/> / <see cref="Write"/> do (address-mask folded in).
        /// Used by <see cref="Paging.PagedMemoryMapper"/>'s page-dispatch table to
        /// snapshot a RAM page as a (byte[], baseOffset) pair at (re)build time so
        /// the per-access read/write is a plain array index with no virtual call.
        /// </summary>
        /// <param name="address">CPU address.</param>
        /// <returns>The index into <see cref="RawData"/> that the address resolves to.</returns>
        internal uint IndexFor(uint address) => FilterAddress(address);

        /// <summary>Backing-array length — used by the dispatch table to validate that a whole 256-byte page lands inside the array.</summary>
        internal int RawLength => memory.Length;

        /// <summary>True when a data-bus mask is active (narrow chip). Such a RAM cannot use the direct-array fast path because reads must mask the data.</summary>
        internal bool HasDataMask => _dataBitsMask > 0;

        /// <summary>Construct with pre-loaded data. <paramref name="ramData"/> contents are copied into a fresh buffer.</summary>
        public RAM(uint startAddress, uint length, byte[] ramData, string name) : base(startAddress, length, name)
        {
            memory = new byte[length];
            ramData.CopyTo(memory, 0);
        }

        /// <summary>Construct an empty RAM of the given size at the given base address.</summary>
        public RAM(uint startAddress, uint length, string name) : base(startAddress, length, name)
        {
            memory = new byte[length];
        }

        /// <summary>Construct with explicit end address and a mask-size hint.</summary>
        public RAM(uint startAddress, uint stopAddress, uint ramSize, string name) : base(startAddress, stopAddress, ramSize, name)
        {
            memory = new byte[ramSize];
        }

        /// <summary>Fill the RAM with <paramref name="value"/>. Default = 0.</summary>
        public void ClearMemory(byte value = 0)
        {
            for (int i = 0; i < memory.Length; i++) memory[i] = value;
        }

        /// <summary>Load <paramref name="data"/> into the RAM starting at <paramref name="offset"/>. Returns true on success.</summary>
        public bool Load(uint offset, byte[] data)
        {
            if (memory == null) return false;
            for (int i = 0; i < data.Length; i++)
            {
                if (offset + i > memory.Length) return false;
                memory[i + offset] = data[i];
            }
            return true;
        }

        /// <inheritdoc/>
        public override byte Read(uint address)
        {
            uint index = FilterAddress(address);
            if (index >= memory.Length) return 0xFF;
            byte d = memory[index];
            if (_dataBitsMask > 0) d = (byte)(d & _dataBitsMask);
            return d;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Takes the byte from the memory itself: a class that adds a trace or a check to <see cref="Read"/> does not see it.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadFast(address);

        /// <summary>Non-virtual inlined read used by tight bridge loops.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadFast(uint address)
        {
            uint index = FilterAddress(address);
            if (index >= memory.Length) return 0xFF;
            byte d = memory[index];
            if (_dataBitsMask > 0) d = (byte)(d & _dataBitsMask);
            return d;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // Intentionally blank — clearing RAM on reset hides warm-boot regressions.
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            address = FilterAddress(address);
            try
            {
                memory[address] = value;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Exception in RAM.Write: {ex}");
                throw;
            }
        }

        /// <summary>
        /// The one lock every test-and-set on this memory takes, whoever does it: an ND-500
        /// CPU's TSET, an octobus station's X5SEM take, the NUCLEUS port lock. It belongs to
        /// the memory and not to a port, because several ports (one MpmWindow per station, one
        /// CPU per station) address the same cells.
        /// </summary>
        /// <remarks>
        /// It is ONE object for the whole process (<see cref="AnyTestAndSetLock"/>), not one per
        /// memory: the ND-100's TSET and TSETP reach the shared memory through the ND-100's own
        /// memory system and do not hold the RAM object they end up in. One lock for every
        /// machine in the process costs nothing - a test-and-set is a few instructions long.
        /// </remarks>
        public object TestAndSetLock => AnyTestAndSetLock;

        /// <summary>The lock behind every <see cref="TestAndSetLock"/>; see there.</summary>
        public static readonly object AnyTestAndSetLock = new object();

        /// <summary>
        /// Stores <paramref name="value"/> and returns the byte that was there, as ONE operation
        /// no other thread can come between. This is the memory half of a test-and-set cycle.
        /// </summary>
        /// <param name="address">Address of the cell, as given to <see cref="Read"/> and <see cref="Write"/>.</param>
        /// <param name="value">The byte to store.</param>
        /// <returns>The byte that was in the cell; 0xFF for an address outside this memory.</returns>
        /// <remarks>
        /// A read followed by a write is not enough even under a lock: a semaphore is released
        /// with an ordinary store that takes no lock, and a release that lands between the read
        /// and the write is overwritten - the cell stays set with no owner. Measured in nd500x
        /// 11-OCT-2026 with four ND-5000 CPUs on one byte semaphore.
        /// </remarks>
        public virtual byte Exchange(uint address, byte value)
        {
            address = FilterAddress(address);
            if (address >= memory.Length)
                return 0xFF;
            byte old = System.Threading.Interlocked.Exchange(ref memory[address], value);
            if (_dataBitsMask > 0)
                old = (byte)(old & _dataBitsMask);
            return old;
        }

        /// <summary>Non-virtual inlined write used by tight bridge loops.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteFast(uint address, byte value)
        {
            uint index = FilterAddress(address);
            if (index < memory.Length) memory[index] = value;
        }
    }
}
