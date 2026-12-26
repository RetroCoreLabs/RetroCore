//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;

namespace RetroCore.SystemBus.Memory
{
    /// <summary>
    /// 32-bit word-addressed RAM chip. Mirror of <see cref="RAM"/> for the
    /// ND-100 / word-addressed machine families.
    /// </summary>
    public class RAM32 : MemoryBase32
    {
        private readonly byte[] memory;

        /// <summary>Construct with pre-loaded data.</summary>
        public RAM32(uint startAddress, uint length, byte[] ramData, string name) : base(startAddress, length, name)
        {
            memory = new byte[length];
            ramData.CopyTo(memory, 0);
        }

        /// <summary>Construct an empty RAM of the given size.</summary>
        public RAM32(uint startAddress, uint length, string name) : base(startAddress, length, name)
        {
            memory = new byte[length];
        }

        /// <summary>Fill the RAM with <paramref name="value"/>.</summary>
        public void ClearMemory(byte value = 0)
        {
            for (int i = 0; i < memory.Length; i++) memory[i] = value;
        }

        /// <inheritdoc/>
        public override uint Read(uint address)
        {
            uint index = address - StartAddress;
            if (index >= memory.Length) return 0;
            return memory[index];
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // Intentionally blank — preserve warm-boot state for easier debugging.
        }

        /// <inheritdoc/>
        public override bool Write(uint address, byte value)
        {
            uint index = address - StartAddress;
            if (index >= memory.Length)
            {
                Debug.WriteLine($"RAM32.Write out of bounds: {address:X8}");
                return false;
            }
            memory[index] = value;
            return true;
        }
    }
}
