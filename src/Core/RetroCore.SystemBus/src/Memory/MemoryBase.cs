//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Abstractions.Chips;
using RetroCore.Common;

namespace RetroCore.SystemBus.Memory
{
    /// <summary>
    /// Abstract base class for 16/24/32-bit-addressed memory chips. Every
    /// concrete chip (<see cref="RAM"/>, <see cref="ROM"/>) derives from this
    /// and implements <see cref="Read"/> / <see cref="Write"/> / <see cref="Reset"/>.
    /// Provides:
    /// <list type="bullet">
    ///   <item><description>Start/end address bookkeeping + optional mirroring.</description></item>
    ///   <item><description>Automatic address-bit masking derived from memory size (simulates authentic hardware where incompletely-decoded ROM/RAM appears mirrored).</description></item>
    ///   <item><description>Data-bit masking for narrow chips (e.g., 4-bit character ROMs).</description></item>
    ///   <item><description><see cref="IMemoryDevice"/> implementation so the chip can be attached to <see cref="SystemBus"/> via <c>AttachMemoryDevice</c>.</description></item>
    /// </list>
    /// </summary>
    public abstract class MemoryBase : IMemoryDevice, IMovableDevice
    {
        /// <summary>Base address the chip is mapped at.</summary>
        protected uint _startAddress;

        /// <summary>Start of optional mirror region.</summary>
        protected uint _mirrorStartAddress;

        /// <summary>End address of the primary region (inclusive).</summary>
        protected uint _endAddress;

        /// <summary>End of optional mirror region.</summary>
        protected uint _mirrorEndAddress;

        /// <summary>Size of the mapped region in bytes.</summary>
        protected uint _length;

        /// <summary>Human-readable identifier.</summary>
        protected string _memoryName = string.Empty;

        /// <summary>Data-bit mask — some chips (4-bit character ROMs) only drive a subset of the bus.</summary>
        protected uint _dataBitsMask = 0;

        /// <summary>Address-bit mask derived from chip size — enables hardware-accurate ROM mirroring.</summary>
        protected uint _addressBitsMask = 0;

        /// <summary>Architecture-specific memory-type tag (used by ND-100 to distinguish KMECCR vs KMPM5 etc.).</summary>
        protected ushort _memoryType = 0;

        private byte _addressBits = 0;
        private bool _enableMirrorAddress;

        /// <inheritdoc/>
        public event AddressesChangedHandler? AddressesChanged;

        /// <summary>First physical address owned by this chip (inclusive).</summary>
        public uint StartAddress => _startAddress;

        /// <summary>Start address of the mirror region.</summary>
        public uint MirrorStartAddress => _mirrorStartAddress;

        /// <summary>Last physical address owned by this chip (inclusive).</summary>
        public uint EndAddress => _endAddress;

        /// <summary>End address of the mirror region.</summary>
        public uint MirrorEndAddress => _mirrorEndAddress;

        /// <summary>Size in bytes of the mapped region.</summary>
        public uint Length => _length;

        /// <summary>Effective address-line width (bits) used for masking reads and writes.</summary>
        public uint AddressBits => _addressBits;

        /// <summary>Human-readable chip identifier.</summary>
        public string MemoryName => _memoryName;

        /// <summary>Toggle for the optional mirror region.</summary>
        public bool EnableMirrorAddress
        {
            get => _enableMirrorAddress;
            set
            {
                _enableMirrorAddress = value;
                OnAddressesChanged();
            }
        }

        /// <summary>Construct with explicit start address and length. End address derived automatically.</summary>
        public MemoryBase(uint startAddress, uint length, string name)
        {
            _memoryName = name;
            _startAddress = startAddress;
            _length = length;
            _endAddress = startAddress + length - 1;
            AutoSetAddressBits(length);
        }

        /// <summary>Construct with explicit start + end addresses plus a length used to compute the address mask (for mirrored chips smaller than their region).</summary>
        public MemoryBase(uint startAddress, uint endAddress, uint length, string name)
        {
            _memoryName = name;
            _startAddress = startAddress;
            _endAddress = endAddress;
            _length = length;
            AutoSetAddressBits(length);
        }

        /// <summary>Configure the optional mirror region — call <see cref="EnableMirrorAddress"/> = true to activate.</summary>
        public void SetMirrorAddress(uint startAddress, uint endAddress)
        {
            _mirrorStartAddress = startAddress;
            _mirrorEndAddress = endAddress;
            EnableMirrorAddress = false;
        }

        /// <summary>Narrow the data bus to <paramref name="bits"/> bits — the mask is applied on every read.</summary>
        public void SetDataBits(byte bits)
        {
            _dataBitsMask = (uint)((1 << bits) - 1);
        }

        /// <summary>Automatically pick the address mask based on the chip size.</summary>
        public void AutoSetAddressBits(uint memorySize)
        {
            int bits = 0;
            uint size = memorySize - 1;
            while (size > 0)
            {
                size >>= 1;
                bits++;
            }
            SetAddressBits((sbyte)bits);
        }

        /// <summary>Manually set the address-bit width. -1 = auto from <see cref="Length"/>.</summary>
        public void SetAddressBits(sbyte addressBits)
        {
            if (addressBits < 0)
            {
                _addressBits = CalculateBits((int)_length);
                _addressBitsMask = (uint)((1 << _addressBits) - 1);
            }
            else
            {
                if (addressBits == 0)
                {
                    _addressBits = 0;
                    _addressBitsMask = 0;
                }
                else
                {
                    _addressBits = (byte)addressBits;
                    if (_length > 0 && CalculateBits((int)_length) != _addressBits)
                    {
                        Debug.Assert(false);
                    }
                    _addressBitsMask = (uint)((1L << _addressBits) - 1);
                }
            }
        }

        /// <summary>Apply the chip's address mask to produce the byte[] index.</summary>
        protected internal uint FilterAddress(uint address)
        {
            if (_addressBitsMask == 0) return address;
            return address & _addressBitsMask;
        }

        /// <summary>Compute how many address lines are needed to index <paramref name="number"/> bytes.</summary>
        internal byte CalculateBits(int number) => (byte)Math.Ceiling(Math.Log(number, 2));

        /// <inheritdoc/>
        public abstract void Reset();

        /// <summary>Read one byte. Derived chips implement the actual storage backing.</summary>
        public abstract byte Read(uint address);

        /// <summary>
        /// Reads one byte for a debug tool, without changing anything in the chip or the memory.
        /// </summary>
        /// <remarks>
        /// Every memory and every display chip writes its own, so that none of them does a real read because somebody
        /// looked. It gives the byte <see cref="Read"/> would give, and leaves out everything else a read does: clearing a
        /// flag, moving on a pointer, writing a trace.
        /// </remarks>
        /// <param name="address">
        /// The address on the bus.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public abstract byte PeekByte(uint address);

        /// <summary>Write one byte. Derived chips implement the actual storage backing.</summary>
        public abstract void Write(uint address, byte value);

        /// <summary>Read byte relative to start (offset 0 = <see cref="StartAddress"/>) without caring about absolute mapping.</summary>
        public byte ReadZ(uint address)
        {
            address = FilterAddress(address);
            return Read(address + _startAddress);
        }

        /// <summary>Write byte relative to start (offset 0 = <see cref="StartAddress"/>).</summary>
        public void WriteZ(uint address, byte value)
        {
            address = FilterAddress(address);
            Write(address + _startAddress, value);
        }

        /// <summary>True when <paramref name="address"/> falls inside the primary region or (when enabled) the mirror region.</summary>
        public bool IsMappedAddress(uint address)
        {
            if (address >= _startAddress && address <= _endAddress) return true;
            if (EnableMirrorAddress && address >= _mirrorStartAddress && address <= _mirrorEndAddress) return true;
            return false;
        }

        /// <summary>Reposition a relocatable chip (e.g., a cartridge moving to a different base address).</summary>
        public void ResetStartAddress(uint romStartAddress)
        {
            _startAddress = romStartAddress;
            OnAddressesChanged();
        }

        /// <summary>Suppress per-device log spam when set.</summary>
        protected bool DisableLog = false;

        /// <summary>Write a debug log line tagged with the chip name.</summary>
        public void Log(string message)
        {
            if (DisableLog) return;
            Logger.Log($"{MemoryName}: {message}", Logger.LogLevel.Device);
        }

        // ── IMemoryDevice ────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint Size => _length;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(address, value);

        /// <inheritdoc/>
        public ushort MemoryType
        {
            get => _memoryType;
            set => _memoryType = value;
        }

        // ── IChip ────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public virtual string Name => _memoryName;

        /// <inheritdoc/>
        public virtual string ChipType => GetType().Name;

        /// <inheritdoc/>
        public virtual bool IsEnabled { get; set; } = true;

        /// <summary>Return the runtime descriptor for this chip.</summary>
        public virtual ChipConfiguration GetConfiguration()
        {
            return new ChipConfiguration
            {
                Name = Name,
                Description = ChipType,
                BaseAddress = _startAddress,
                Size = _length,
                Frequency = 0
            };
        }

        /// <summary>
        /// Tells the bus that the memory answers at other addresses. A method that moves it calls it last.
        /// </summary>
        protected void OnAddressesChanged() => AddressesChanged?.Invoke();
    }
}
