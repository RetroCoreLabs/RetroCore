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

        /// <summary>Non-virtual inlined write used by tight bridge loops.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteFast(uint address, byte value)
        {
            uint index = FilterAddress(address);
            if (index < memory.Length) memory[index] = value;
        }
    }
}
