//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace RetroCore.SystemBus.Memory
{
    /// <summary>
    /// Generic ROM chip — fixed-size read-only byte[] backing store. Writes
    /// are silently discarded (with an assertion in debug builds). Use for
    /// slow-path ROM scenarios; fast-path ROM should be declared via
    /// <see cref="MachineBuilder.Memory"/> + <c>MemoryBuilder.ROM(...)</c>
    /// so the bus dispatches directly.
    /// </summary>
    public class ROM : MemoryBase
    {
        private readonly byte[] memory;

        /// <summary>Direct access to the backing byte array.</summary>
        public byte[] RawData => memory;

        /// <summary>Construct with ROM data and an explicit base address. If <paramref name="romSize"/> is zero the size is taken from <paramref name="romData"/>.Length.</summary>
        public ROM(uint startAddress, uint romSize, byte[] romData, string romName)
            : base(startAddress, ((romSize == 0) && romData != null) ? (uint)romData.Length : romSize, romName)
        {
            memory = new byte[_length];
            romData?.CopyTo(memory, 0);
        }

        /// <summary>Construct with explicit start + end addresses. Size defaults to <paramref name="romData"/>.Length when <paramref name="romSize"/> is zero.</summary>
        public ROM(uint startAddress, uint stopAddress, uint romSize, byte[] romData, string name)
            : base(startAddress, stopAddress, ((romSize == 0) && romData != null) ? (uint)romData.Length : romSize, name)
        {
            memory = new byte[_length];
            romData?.CopyTo(memory, 0);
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
            // Nothing to reset on ROM.
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            Debug.Assert(false, "Write to ROM ignored.");
        }
    }
}
