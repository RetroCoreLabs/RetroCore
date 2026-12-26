//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus.Memory
{
    /// <summary>
    /// Abstract base class for 32-bit-word-addressed memory (used by the
    /// ND-100 memory model, which returns a 32-bit word per read). Parallel
    /// hierarchy to <see cref="MemoryBase"/> — the two are intentionally
    /// distinct so hot-path byte-access code doesn't pay for word packing it
    /// doesn't need.
    /// </summary>
    public abstract class MemoryBase32
    {
        /// <summary>Base address the chip is mapped at.</summary>
        protected uint _startAddress;

        /// <summary>Size of the mapped region in bytes.</summary>
        protected uint _length;

        /// <summary>Human-readable identifier.</summary>
        protected string _memoryName = string.Empty;

        /// <summary>First physical address owned by this chip (inclusive).</summary>
        public uint StartAddress => _startAddress;

        /// <summary>Size in bytes of the mapped region.</summary>
        public uint Length => _length;

        /// <summary>Human-readable chip identifier.</summary>
        public string MemoryName => _memoryName;

        /// <summary>Construct at <paramref name="startAddress"/> with <paramref name="length"/> bytes.</summary>
        protected MemoryBase32(uint startAddress, uint length, string name)
        {
            _memoryName = name;
            _startAddress = startAddress;
            _length = length;
        }

        /// <summary>Reset the chip to power-on state.</summary>
        public abstract void Reset();

        /// <summary>Read one 32-bit word.</summary>
        public abstract uint Read(uint address);

        /// <summary>Write one byte into the word at <paramref name="address"/>. Returns true on success.</summary>
        public abstract bool Write(uint address, byte value);

        /// <summary>Offset-0 read (ignores absolute mapping).</summary>
        public uint ReadZ(uint address) => Read(address + _startAddress);

        /// <summary>Offset-0 write (ignores absolute mapping).</summary>
        public bool WriteZ(uint address, byte value) => Write(address + _startAddress, value);

        /// <summary>True when <paramref name="address"/> falls inside the mapped region.</summary>
        public virtual bool IsMappedAddress(uint address) => address >= _startAddress && address <= _startAddress + _length - 1;

        /// <summary>Reposition a relocatable chip.</summary>
        public void ResetStartAddress(uint romStartAddress) => _startAddress = romStartAddress;
    }
}
