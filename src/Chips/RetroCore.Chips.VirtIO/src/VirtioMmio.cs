//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO) Version 1.2, OASIS Committee Specification 01:
//   section 4.2 "Virtio Over MMIO" (register layout 4.2.2), 2.1 (device status field),
//   2.7 (split virtqueues: descriptor table, available ring, used ring).
//

using System;
using System.Buffers.Binary;
using System.Numerics;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// The virtio-mmio transport, version 2 (no legacy interface), with split virtqueues.
    /// </summary>
    /// <remarks>
    /// One transport is one register window; the device behind it is an
    /// <see cref="IVirtioDevice"/>, or none. With no device the window still answers with the
    /// magic value and device ID 0, which tells the driver to ignore it, as QEMU's empty
    /// virtio-mmio slots do.
    /// <para><b>Requests</b></para>
    /// A write to QueueNotify walks every descriptor chain made available since the last one,
    /// hands each to the device and puts it on the used ring, then raises the used-buffer
    /// interrupt unless the driver set VIRTQ_AVAIL_F_NO_INTERRUPT. The device answers at once:
    /// the request is done when the store to QueueNotify retires.
    /// <para>
    /// A device can also leave a chain waiting: when <see cref="IVirtioDevice.Process"/> returns
    /// <see cref="NotNow"/> the chain stays first on the available ring and the walk stops. The
    /// device then has the machine call <see cref="ServeQueue"/> when it has something to put
    /// in it, as a network card does with its receive buffers.
    /// </para>
    /// <para><b>Features</b></para>
    /// FEATURES_OK stays set when the driver accepted only offered bits. A driver that leaves
    /// out VIRTIO_F_VERSION_1 is still accepted: the spec lets a device refuse it (section 2.2)
    /// but does not make it, and xv6 runs that way on QEMU.
    /// <para><b>Errors</b></para>
    /// A descriptor index past the queue size, a chain longer than the queue, an indirect
    /// descriptor (not offered), a readable buffer after a writable one, or a guest memory
    /// access that fails sets DEVICE_NEEDS_RESET, raises the configuration-change interrupt
    /// once DRIVER_OK is set, and stops the queue until the driver resets the device
    /// (section 2.1.2).
    /// <para><b>Bus access</b></para>
    /// The bus delivers single bytes, lowest address first. A register write acts when its top
    /// byte arrives, so a 32-bit store is one register write; a narrower store to a register is
    /// ignored, which the spec allows (registers are 32-bit only). The configuration space at
    /// 0x100 takes any width, one byte at a time.
    /// </remarks>
    // Version 2 of the MMIO transport is the one VIRTIO 1.0 defines; its Committee
    // Specification 01 is dated 31 August 2014.
    [Chip(Name = "virtio-mmio",
        Description = "VirtIO over MMIO transport, version 2",
        Manufacturer = "OASIS VIRTIO",
        PartNumber = "virtio-mmio v2",
        Year = 2014)]
    [ChipRegisterMap(typeof(VirtioMmioRegister), RegionName = "virtio-mmio registers", RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
    [ChipRegisterMap(typeof(VirtioNetConfigRegister), BaseOffset = 0x100, RegionName = NetRegion)]
    [ChipRegisterMap(typeof(VirtioBlkConfigRegister), BaseOffset = 0x100, RegionName = BlkRegion, RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
    [ChipRegisterMap(typeof(VirtioGpuConfigRegister), BaseOffset = 0x100, RegionName = GpuRegion, RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
    [ChipRegisterMap(typeof(VirtioInputConfigRegister), BaseOffset = 0x100, RegionName = InputRegion)]
    public sealed class VirtioMmio : ChipBase, IMemoryDevice, IRegisterRegionFilter
    {
        // Names of the register maps of the configuration space, one for each kind of device.
        private const string NetRegion = "Network card";
        private const string BlkRegion = "Disc";
        private const string GpuRegion = "Display";
        private const string InputRegion = "Keyboard or mouse";

        private readonly uint _start;
        private readonly IVirtioDevice? _device;
        private readonly VirtioDmaRead _read;
        private readonly VirtioDmaWrite _write;
        private readonly VirtqChain? _chain;
        private readonly int _queues;
        private readonly uint[] _queueNum;
        private readonly bool[] _queueReady;
        private readonly ulong[] _descArea;
        private readonly ulong[] _driverArea;
        private readonly ulong[] _deviceArea;
        private readonly ushort[] _lastAvail;
        private readonly ushort[] _usedIdx;
        private uint _status;
        private uint _deviceFeaturesSel;
        private uint _driverFeaturesSel;
        private ulong _driverFeatures;
        private uint _queueSel;
        private uint _interruptStatus;
        private uint _shmSel;
        private uint _writeLatch;
        private bool _line;
        private ushort _memoryType;

        // True while a queue is being walked. The walk shares one chain object, so a request to
        // walk a queue that arrives during a walk (a device whose transmit makes a frame arrive
        // at once) is recorded in _walkAgain, one bit per queue, and served when the walk ends.
        private bool _walking;
        private uint _walkAgain;

        /// <summary>
        /// Size of the register window, as QEMU's virt device tree gives each virtio-mmio slot.
        /// </summary>
        public const uint WindowSize = 0x1000;

        /// <summary>
        /// "virt" in little-endian ASCII.
        /// </summary>
        public const uint MagicValue = 0x7472_6976;

        /// <summary>
        /// The register layout version: 2, the non-legacy interface.
        /// </summary>
        public const uint Version = 2;

        /// <summary>
        /// The vendor ID QEMU reports ("QEMU" in little-endian ASCII), which drivers do not check
        /// beyond xv6's match.
        /// </summary>
        public const uint VendorId = 0x554D_4551;

        /// <summary>
        /// VIRTIO_F_VERSION_1: the device follows version 1 of the spec or later (bit 32).
        /// </summary>
        public const ulong FeatureVersion1 = 1ul << 32;

        /// <summary>
        /// Device status bit ACKNOWLEDGE.
        /// </summary>
        public const uint StatusAcknowledge = 1;

        /// <summary>
        /// Device status bit DRIVER.
        /// </summary>
        public const uint StatusDriver = 2;

        /// <summary>
        /// Device status bit DRIVER_OK.
        /// </summary>
        public const uint StatusDriverOk = 4;

        /// <summary>
        /// Device status bit FEATURES_OK.
        /// </summary>
        public const uint StatusFeaturesOk = 8;

        /// <summary>
        /// Device status bit DEVICE_NEEDS_RESET.
        /// </summary>
        public const uint StatusNeedsReset = 64;

        /// <summary>
        /// Device status bit FAILED.
        /// </summary>
        public const uint StatusFailed = 128;

        /// <summary>
        /// What <see cref="IVirtioDevice.Process"/> returns to leave the chain on the available
        /// ring for later: nothing is written to the used ring and the walk of that queue stops.
        /// </summary>
        public const uint NotNow = uint.MaxValue;

        /// <summary>
        /// Interrupt status bit: the device used a buffer.
        /// </summary>
        public const uint InterruptUsedBuffer = 1;

        /// <summary>
        /// Interrupt status bit: the configuration changed (or the device needs a reset).
        /// </summary>
        public const uint InterruptConfigChange = 2;

        // Register offsets (section 4.2.2).
        private const uint RegMagic = 0x000;
        private const uint RegVersion = 0x004;
        private const uint RegDeviceId = 0x008;
        private const uint RegVendorId = 0x00C;
        private const uint RegDeviceFeatures = 0x010;
        private const uint RegDeviceFeaturesSel = 0x014;
        private const uint RegDriverFeatures = 0x020;
        private const uint RegDriverFeaturesSel = 0x024;
        private const uint RegQueueSel = 0x030;
        private const uint RegQueueNumMax = 0x034;
        private const uint RegQueueNum = 0x038;
        private const uint RegQueueReady = 0x044;
        private const uint RegQueueNotify = 0x050;
        private const uint RegInterruptStatus = 0x060;
        private const uint RegInterruptAck = 0x064;
        private const uint RegStatus = 0x070;
        private const uint RegQueueDescLow = 0x080;
        private const uint RegQueueDescHigh = 0x084;
        private const uint RegQueueDriverLow = 0x090;
        private const uint RegQueueDriverHigh = 0x094;
        private const uint RegQueueDeviceLow = 0x0A0;
        private const uint RegQueueDeviceHigh = 0x0A4;
        private const uint RegShmSel = 0x0AC;
        private const uint RegShmLenLow = 0x0B0;
        private const uint RegShmBaseHigh = 0x0BC;
        private const uint RegConfigGeneration = 0x0FC;
        private const uint ConfigBase = 0x100;

        // Descriptor flags and the available-ring flag (section 2.7).
        private const ushort DescNext = 1;
        private const ushort DescWrite = 2;
        private const ushort DescIndirect = 4;
        private const ushort AvailNoInterrupt = 1;

        /// <summary>
        /// Raised when the interrupt line changes level.
        /// </summary>
        public event VirtioInterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Builds a transport at <paramref name="start"/>.
        /// </summary>
        /// <param name="start">
        /// Base address of the register window.
        /// </param>
        /// <param name="device">
        /// The device behind it, or null for an empty slot.
        /// </param>
        /// <param name="read">
        /// Guest memory read, for the virtqueues and the buffers.
        /// </param>
        /// <param name="write">
        /// Guest memory write, for the used ring and the device-writable buffers.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when the device has more than 32 queues.
        /// </exception>
        public VirtioMmio(uint start, IVirtioDevice? device, VirtioDmaRead read, VirtioDmaWrite write)
        {
            Name = "virtio-mmio";
            _start = start;
            _device = device;
            _read = read;
            _write = write;
            _queues = device == null ? 0 : device.QueueCount;
            if (_queues > 32)
            {
                throw new ArgumentException("A device has at most 32 queues on this transport.", nameof(device));
            }
            _queueNum = new uint[_queues];
            _queueReady = new bool[_queues];
            _descArea = new ulong[_queues];
            _driverArea = new ulong[_queues];
            _deviceArea = new ulong[_queues];
            _lastAvail = new ushort[_queues];
            _usedIdx = new ushort[_queues];
            if (device != null) _chain = new VirtqChain(device.QueueSizeMax, read, write);
        }

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _start + WindowSize - 1;

        /// <inheritdoc/>
        public uint Size => WindowSize;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// The device behind the transport, or null.
        /// </summary>
        public IVirtioDevice? Device => _device;

        /// <summary>
        /// The device status register as the driver last wrote it, with FEATURES_OK cleared when
        /// the features were refused and DEVICE_NEEDS_RESET set after an error.
        /// </summary>
        public uint Status => _status;

        /// <summary>
        /// The interrupt status register.
        /// </summary>
        public uint InterruptStatus => _interruptStatus;

        /// <summary>
        /// True while the interrupt line is high.
        /// </summary>
        public bool IsInterruptAsserted => _line;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _start < WindowSize;

        /// <summary>
        /// Walks the chains waiting on a queue again, as a notify from the driver would.
        /// </summary>
        /// <param name="queue">
        /// The queue index.
        /// </param>
        /// <remarks>
        /// For a device that answered <see cref="NotNow"/> and now has data: the machine calls
        /// this when the device says so. Nothing happens for a queue that is not ready, or while
        /// the device needs a reset.
        /// </remarks>
        public void ServeQueue(int queue)
        {
            Notify((uint)queue);
        }

        /// <summary>
        /// Says whether the device in the slot has the registers of a map.
        /// </summary>
        /// <param name="regionName">
        /// The region name of the map, or null for the registers every slot has.
        /// </param>
        /// <returns>
        /// True for the transport registers and for the configuration space of the kind of device in the slot (its
        /// device ID, VIRTIO 1.2 section 5).
        /// </returns>
        public bool HasRegisterRegion(string? regionName)
        {
            uint id = _device?.DeviceId ?? 0;
            return regionName switch
            {
                NetRegion => id == 1,
                BlkRegion => id == VirtioBlk.BlockDeviceId,
                GpuRegion => id == VirtioGpu.GpuDeviceId,
                InputRegion => id == VirtioInput.InputDeviceId,
                _ => true,
            };
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _start;
            if (offset >= ConfigBase)
            {
                return _device == null ? (byte)0 : _device.ReadConfig(offset - ConfigBase);
            }
            uint value = ReadRegister(offset & ~3u);
            return (byte)(value >> (int)((offset & 3) * 8));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _start;
            if (offset >= ConfigBase)
            {
                _device?.WriteConfig(offset - ConfigBase, value);
                return;
            }
            int shift = (int)((offset & 3) * 8);
            _writeLatch = (_writeLatch & ~(0xFFu << shift)) | ((uint)value << shift);
            if ((offset & 3) != 3) return;   // act once the whole register has arrived
            WriteRegister(offset & ~3u, _writeLatch);
        }

        /// <summary>
        /// A device reset: status, features, queues and interrupt status back to 0.
        /// </summary>
        public override void Reset()
        {
            DeviceReset();
            _writeLatch = 0;
        }

        private uint ReadRegister(uint register)
        {
            switch (register)
            {
                case RegMagic: return MagicValue;
                case RegVersion: return Version;
                case RegDeviceId: return _device == null ? 0u : _device.DeviceId;
                case RegVendorId: return VendorId;
            }
            if (_device == null) return 0;
            switch (register)
            {
                case RegDeviceFeatures:
                    return _deviceFeaturesSel < 2 ? (uint)(_device.DeviceFeatures >> (int)(32 * _deviceFeaturesSel)) : 0u;
                case RegQueueNumMax:
                    return _queueSel < (uint)_queues ? _device.QueueSizeMax : 0u;
                case RegQueueNum:
                    return _queueSel < (uint)_queues ? _queueNum[_queueSel] : 0u;
                case RegQueueReady:
                    return _queueSel < (uint)_queues && _queueReady[_queueSel] ? 1u : 0u;
                case RegInterruptStatus:
                    return _interruptStatus;
                case RegStatus:
                    return _status;
                case RegQueueDescLow: return (uint)QueueField(_descArea);
                case RegQueueDescHigh: return (uint)(QueueField(_descArea) >> 32);
                case RegQueueDriverLow: return (uint)QueueField(_driverArea);
                case RegQueueDriverHigh: return (uint)(QueueField(_driverArea) >> 32);
                case RegQueueDeviceLow: return (uint)QueueField(_deviceArea);
                case RegQueueDeviceHigh: return (uint)(QueueField(_deviceArea) >> 32);
                case RegShmSel: return _shmSel;
                case RegConfigGeneration: return 0;
            }
            // No shared memory regions: every length and base reads all ones (section 4.2.2).
            if (register >= RegShmLenLow && register <= RegShmBaseHigh) return 0xFFFF_FFFFu;
            return 0;
        }

        private void WriteRegister(uint register, uint value)
        {
            if (_device == null) return;
            switch (register)
            {
                case RegDeviceFeaturesSel:
                    _deviceFeaturesSel = value;
                    return;
                case RegDriverFeatures:
                    // Only while the driver negotiates: after FEATURES_OK the set is fixed.
                    if ((_status & StatusFeaturesOk) != 0 || _driverFeaturesSel > 1) return;
                    int shift = (int)(32 * _driverFeaturesSel);
                    _driverFeatures = (_driverFeatures & ~(0xFFFF_FFFFul << shift)) | ((ulong)value << shift);
                    return;
                case RegDriverFeaturesSel:
                    _driverFeaturesSel = value;
                    return;
                case RegQueueSel:
                    _queueSel = value;
                    return;
                case RegQueueNum:
                    if (QueueWritable()) _queueNum[_queueSel] = value;
                    return;
                case RegQueueReady:
                    if (_queueSel < (uint)_queues) _queueReady[_queueSel] = (value & 1) != 0;
                    return;
                case RegQueueNotify:
                    Notify(value & 0xFFFF);
                    return;
                case RegInterruptAck:
                    _interruptStatus &= ~value;
                    UpdateLine();
                    return;
                case RegStatus:
                    WriteStatus(value);
                    return;
                case RegQueueDescLow: SetLow(_descArea, value); return;
                case RegQueueDescHigh: SetHigh(_descArea, value); return;
                case RegQueueDriverLow: SetLow(_driverArea, value); return;
                case RegQueueDriverHigh: SetHigh(_driverArea, value); return;
                case RegQueueDeviceLow: SetLow(_deviceArea, value); return;
                case RegQueueDeviceHigh: SetHigh(_deviceArea, value); return;
                case RegShmSel:
                    _shmSel = value;
                    return;
            }
        }

        // Writing 0 resets the device. Setting FEATURES_OK checks the driver's features: a bit the
        // device did not offer leaves FEATURES_OK clear, so the driver's read-back sees the refusal.
        private void WriteStatus(uint value)
        {
            if (value == 0)
            {
                DeviceReset();
                return;
            }
            uint keep = _status & StatusNeedsReset;
            if ((value & StatusFeaturesOk) != 0 && (_status & StatusFeaturesOk) == 0)
            {
                if ((_driverFeatures & ~_device!.DeviceFeatures) != 0)
                {
                    value &= ~StatusFeaturesOk;
                }
                else
                {
                    _device.AcceptFeatures(_driverFeatures);
                }
            }
            _status = (value & 0xFFu) | keep;
        }

        private void DeviceReset()
        {
            _status = 0;
            _deviceFeaturesSel = 0;
            _driverFeaturesSel = 0;
            _driverFeatures = 0;
            _queueSel = 0;
            _shmSel = 0;
            Array.Clear(_queueNum);
            Array.Clear(_queueReady);
            Array.Clear(_descArea);
            Array.Clear(_driverArea);
            Array.Clear(_deviceArea);
            Array.Clear(_lastAvail);
            _walkAgain = 0;
            Array.Clear(_usedIdx);
            _interruptStatus = 0;
            UpdateLine();
            _device?.Reset();
        }

        // The queue fields may change only while the selected queue is not ready (section 4.2.2.2).
        private bool QueueWritable() => _queueSel < (uint)_queues && !_queueReady[_queueSel];

        private ulong QueueField(ulong[] field) => _queueSel < (uint)_queues ? field[_queueSel] : 0ul;

        private void SetLow(ulong[] field, uint value)
        {
            if (QueueWritable()) field[_queueSel] = (field[_queueSel] & 0xFFFF_FFFF_0000_0000ul) | value;
        }

        private void SetHigh(ulong[] field, uint value)
        {
            if (QueueWritable()) field[_queueSel] = (field[_queueSel] & 0xFFFF_FFFFul) | ((ulong)value << 32);
        }

        // Serves every chain made available on the queue since the last notify, then any queue
        // whose walk was asked for meanwhile.
        private void Notify(uint queue)
        {
            if (queue >= (uint)_queues) return;
            if (_walking)
            {
                _walkAgain |= 1u << (int)queue;
                return;
            }
            _walking = true;
            Walk(queue);
            while (_walkAgain != 0)
            {
                int next = BitOperations.TrailingZeroCount(_walkAgain);
                _walkAgain &= ~(1u << next);
                Walk((uint)next);
            }
            _walking = false;
        }

        // One pass over the chains made available on a queue.
        private void Walk(uint queue)
        {
            if (queue >= (uint)_queues || !_queueReady[queue] || (_status & StatusNeedsReset) != 0) return;
            uint size = _queueNum[queue];
            if (size == 0 || size > _device!.QueueSizeMax)
            {
                Fail();
                return;
            }
            ulong avail = _driverArea[queue];
            ulong used = _deviceArea[queue];
            Span<byte> word = stackalloc byte[8];

            // Available ring: flags u16, idx u16, ring[size] u16 (section 2.7.6).
            if (!_read(avail, word.Slice(0, 4)))
            {
                Fail();
                return;
            }
            ushort availFlags = BinaryPrimitives.ReadUInt16LittleEndian(word);
            ushort availIdx = BinaryPrimitives.ReadUInt16LittleEndian(word.Slice(2));
            bool usedAny = false;

            while (_lastAvail[queue] != availIdx)
            {
                ulong slot = avail + 4 + 2ul * (uint)(_lastAvail[queue] % size);
                if (!_read(slot, word.Slice(0, 2)))
                {
                    Fail();
                    return;
                }
                ushort head = BinaryPrimitives.ReadUInt16LittleEndian(word);
                if (!WalkChain(queue, head, size))
                {
                    Fail();
                    return;
                }
                uint written = _device.Process((int)queue, _chain!);
                if (_chain!.Faulted)
                {
                    Fail();
                    return;
                }
                if (written == NotNow)
                {
                    break;   // the chain stays available; ServeQueue walks it again
                }

                // Used ring: flags u16, idx u16, ring[size] of { id u32, len u32 } (section 2.7.8).
                // The element goes in before idx moves past it.
                BinaryPrimitives.WriteUInt32LittleEndian(word, head);
                BinaryPrimitives.WriteUInt32LittleEndian(word.Slice(4), written);
                ulong element = used + 4 + 8ul * (uint)(_usedIdx[queue] % size);
                _usedIdx[queue]++;
                _lastAvail[queue]++;
                if (!_write(element, word))
                {
                    Fail();
                    return;
                }
                BinaryPrimitives.WriteUInt16LittleEndian(word, _usedIdx[queue]);
                if (!_write(used + 2, word.Slice(0, 2)))
                {
                    Fail();
                    return;
                }
                usedAny = true;
            }

            if (usedAny && (availFlags & AvailNoInterrupt) == 0)
            {
                _interruptStatus |= InterruptUsedBuffer;
                UpdateLine();
            }
        }

        // Collects the chain that starts at head. False for an index past the queue, a loop or a
        // chain longer than the queue, an indirect descriptor, or a readable buffer after a
        // writable one.
        private bool WalkChain(uint queue, ushort head, uint size)
        {
            VirtqChain chain = _chain!;
            chain.Clear();
            Span<byte> desc = stackalloc byte[16];
            uint index = head;
            for (uint n = 0; n < size; n++)
            {
                if (index >= size) return false;
                // Descriptor: addr u64, len u32, flags u16, next u16 (section 2.7.5).
                if (!_read(_descArea[queue] + 16ul * index, desc)) return false;
                ulong address = BinaryPrimitives.ReadUInt64LittleEndian(desc);
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(desc.Slice(8));
                ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(desc.Slice(12));
                ushort next = BinaryPrimitives.ReadUInt16LittleEndian(desc.Slice(14));
                if ((flags & DescIndirect) != 0) return false;
                if (!chain.Add(address, length, (flags & DescWrite) != 0)) return false;
                if ((flags & DescNext) == 0) return true;
                index = next;
            }
            return false;
        }

        // DEVICE_NEEDS_RESET, and the configuration-change interrupt once the driver is running.
        private void Fail()
        {
            _status |= StatusNeedsReset;
            if ((_status & StatusDriverOk) != 0)
            {
                _interruptStatus |= InterruptConfigChange;
                UpdateLine();
            }
        }

        private void UpdateLine()
        {
            bool level = _interruptStatus != 0;
            if (level == _line) return;
            _line = level;
            OnInterruptChanged?.Invoke(level);
        }
    }
}
