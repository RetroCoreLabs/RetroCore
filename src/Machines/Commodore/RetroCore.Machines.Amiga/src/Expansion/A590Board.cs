//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.SCSI.WD33C93;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The board tells of its interrupt line, /INT2.
    internal delegate void A590InterruptChanged(bool asserted);

    /// <summary>
    /// Commodore's A590 hard disk unit, the same electronics as the A2091 card: a WD33C93 SCSI chip,
    /// Commodore's DMAC that moves the data by itself, and a boot ROM.
    /// </summary>
    /// <remarks>
    /// Registers: "A2091 and A590 SCSI controllers" of the Amiga hardware pages, from the published
    /// drivers for the board. This is the board with the newer DMAC (product 3), whose transfer count
    /// cannot be read back and stops nothing. The XT disk port reads as with no disk on it.
    /// </remarks>
    [Chip(0,
        Name = "A590",
        Description = "SCSI hard disk unit with DMA and boot ROM",
        Manufacturer = "Commodore",
        PartNumber = "A590",
        Year = 1989)]
    [ChipIndirectRegisterMap(typeof(A590Register), RegisterWidthBytes = 2)]
    internal sealed class A590Board : ChipBase, IAutoconfigCard, IWakeableDevice, ISCSIHostAdapter, IStorageCallbackReceiver, IChipHost, IIndirectRegisterFile
    {
        public const int RomBytes = 0x4000;
        public const int DiskAddresses = 7;

        /// <summary>
        /// The product number of the memory in the unit's sockets, which shows up as a card of its own.
        /// </summary>
        public const byte MemoryProduct = 0x0A;

        /// <summary>
        /// The clock of the SCSI chip: that of the expansion bus.
        /// </summary>
        /// <remarks>
        /// Not in a document. Boot ROM 7.0 writes $17 in the timeout register, which is time x clock / 80
        /// rounded up: for the 250 ms the SCSI standard asks for, that is a clock of 7.04 to 7.36 MHz.
        /// </remarks>
        public const int ScsiClockHz = 7_093_790;

        private const byte Product = 0x03;
        private const uint RomOffset = 0x2000;

        private const uint IstrOffset = 0x40;
        private const uint ControlOffset = 0x42;
        private const uint AddressHighOffset = 0x84;
        private const uint AddressLowOffset = 0x86;
        private const uint ScsiOffset = 0x90;
        private const uint XtOffset = 0xA0;
        private const uint SwitchesOffset = 0xC0;
        private const uint StartOffset = 0xE0;
        private const uint StopOffset = 0xE2;
        private const uint ClearOffset = 0xE4;
        private const uint FlushOffset = 0xE8;

        // CNTR
        private const int ResetPorts = 0x40;
        private const int InterruptEnable = 0x10;
        private const int ToDevice = 0x08;

        // ISTR
        private const int ScsiLine = 0x80;
        private const int ScsiInterrupt = 0x40;
        private const int EndOfTransfer = 0x20;
        private const int InterruptPending = 0x10;
        private const int BufferEmpty = 0x01;

        private readonly SystemBus.SystemBus _memory;
        private readonly SCSIBus _bus = new SCSIBus();
        private readonly WD33C93A _scsi;
        private readonly ScsiTargets _targets;
        private readonly byte[] _rom = new byte[RomBytes];
        private DeviceWake? _wake;
        private int _status;
        private int _control;
        private uint _address;
        private bool _moving;
        private int _halfWord = -1;        // the byte of a word that waits for its other half
        private bool _interrupt;

        public A590Board(SystemBus.SystemBus memory)
        {
            Name = "A590";
            _memory = memory;
            _scsi = new WD33C93A(_bus, ScsiClockHz);
            _scsi.OnInterruptChanged += ScsiInterruptChanged;
            _scsi.OnDmaRequestChanged += ScsiAsksForData;
            _targets = new ScsiTargets(_bus, DiskAddresses);
            SetRom(Array.Empty<byte>(), false);
        }

        public event A590InterruptChanged? OnInterruptChanged;

        public override string ChipType => "A590";

        public byte[] Identity { get; private set; } = Array.Empty<byte>();

        public bool HasRegisters => true;

        public SCSIBus Bus => _bus;

        public WD33C93A Scsi => _scsi;

        public IReadOnlyList<object> ChipsOnBoard => new object[] { _scsi };

        /// <summary>
        /// Puts a boot ROM in the unit, or none: then the first switch of the unit is off and Kickstart
        /// is not told of a ROM.
        /// </summary>
        /// <param name="image">
        /// The 16 KB of the ROM, or empty.
        /// </param>
        /// <param name="memoryFollows">
        /// True when the memory sockets are filled, so that the memory is the next card.
        /// </param>
        public void SetRom(byte[] image, bool memoryFollows)
        {
            if (image.Length != 0 && image.Length != RomBytes)
                throw new ArgumentException("A boot ROM of the A590 is 16 KB, not " + image.Length + " bytes.", nameof(image));
            Array.Fill(_rom, (byte)0xFF);
            image.CopyTo(_rom, 0);
            byte type = (byte)(AutoconfigIdentity.ZorroII | AutoconfigIdentity.SizeCode(0x10000));
            if (image.Length != 0) type |= AutoconfigIdentity.RomVector;
            if (memoryFollows) type |= AutoconfigIdentity.NextOnSameBoard;
            Identity = AutoconfigIdentity.Build(type, Product, AutoconfigIdentity.Commodore, (ushort)RomOffset);
        }

        // ── Clock and reset ─────────────────────────────────────────────────

        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        // The SCSI chip and the disks are all on the bus and all count in its clocks.
        public override void Clock(in SchedulerTick tick) => _bus.Run(tick.Clocks);

        public override void Tick() => _bus.Clock();

        public long ClocksUntilWork()
        {
            long idle = _bus.ClocksUntilWork();
            return idle == long.MaxValue ? IWakeableDevice.NoWorkUntilWoken : idle;
        }

        private void Wake() => _wake?.Invoke();

        // The RESET line of the expansion bus.
        public override void Reset()
        {
            Wake();
            _control = 0;
            _address = 0;
            ResetPortDevices();
        }

        public void Place(uint address)
        {
        }

        public void Unplace() => Reset();

        private void ResetPortDevices()
        {
            _status = 0;
            _moving = false;
            _halfWord = -1;
            for (int i = 0; i < _targets.Count; i++) _targets.Get(i)?.DeviceReset();
            _scsi.Reset();
            UpdateInterrupt();
        }

        // ── Registers ───────────────────────────────────────────────────────

        public ushort Read16(uint offset)
        {
            if (offset < AutoconfigIdentity.Bytes || offset >= RomOffset) return (ushort)(PeekByte(offset) << 8 | PeekByte(offset + 1));
            Wake();
            ushort value = Peek16(offset);
            switch (offset & ~1u)
            {
                case ScsiOffset:
                case ScsiOffset + 2:
                    value = _scsi.Read((offset & 2) != 0);
                    break;
                default:
                    Strobe(offset);
                    break;
            }
            return value;
        }

        public byte ReadByte(uint offset)
        {
            // The DMAC answers with whole words. The two SCSI ports are on the low half of the bus; a
            // byte read of the high half must not reach the chip.
            if (IsScsiPort(offset) && (offset & 1) == 0) return 0;
            ushort word = Read16(offset & ~1u);
            return (byte)((offset & 1) == 0 ? word >> 8 : word);
        }

        public byte PeekByte(uint offset)
        {
            if (offset < AutoconfigIdentity.Bytes) return Identity[offset];
            // The address lines above the ROM's own 14 are not looked at, so it repeats.
            if (offset >= RomOffset) return _rom[offset & (RomBytes - 1)];
            ushort word = Peek16(offset);
            return (byte)((offset & 1) == 0 ? word >> 8 : word);
        }

        public void Write16(uint offset, ushort value)
        {
            Wake();
            switch (offset & ~1u)
            {
                case ControlOffset:
                    WriteControl(value);
                    break;
                case AddressHighOffset:
                    _address = (_address & 0xFFFF) | (uint)value << 16;
                    break;
                case AddressLowOffset:
                    _address = (_address & 0xFFFF0000) | (value & 0xFFFEu);
                    break;
                case ScsiOffset:
                case ScsiOffset + 2:
                    _scsi.Write((offset & 2) != 0, (byte)value);
                    break;
                default:
                    Strobe(offset);
                    break;
            }
        }

        // A byte goes to the registers that are used in bytes: the SCSI ports, the strobes and the low
        // half of the control register, which holds all its bits.
        public void WriteByte(uint offset, byte value)
        {
            bool low = (offset & 1) != 0;
            if (offset >= StartOffset || (low && (IsScsiPort(offset) || (offset & ~1u) == ControlOffset))) Write16(offset & ~1u, value);
        }

        private static bool IsScsiPort(uint offset) => (offset & ~3u) == ScsiOffset;

        private ushort Peek16(uint offset)
        {
            switch (offset & ~1u)
            {
                case IstrOffset: return (ushort)(_status | LinePart() | (WantsInterrupt() ? InterruptPending : 0));
                case ControlOffset: return (ushort)_control;
                case ScsiOffset: return _scsi.Peek(false);
                case ScsiOffset + 2: return _scsi.Peek(true);
                case XtOffset:
                case XtOffset + 2:
                case XtOffset + 4:
                case XtOffset + 6:
                    return 0x00FF;
                // The switches of the unit read as 1; which position that is, is not known.
                case SwitchesOffset: return 0x00FF;
                case SwitchesOffset + 2:
                case SwitchesOffset + 4:
                case SwitchesOffset + 6:
                    return 0xFFFF;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        public ushort PeekIndirectRegister16(int channel, int registerIndex) => (ushort)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The number is the offset from the place the card is given. The strobes at $E0 to $E8 are never touched.
        /// </remarks>
        public uint PeekIndirectRegister32(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < IstrOffset || registerIndex > SwitchesOffset) return 0;
            return registerIndex == AddressHighOffset ? _address : Peek16((uint)registerIndex);
        }

        private int LinePart() => _scsi.InterruptRequest ? ScsiLine : 0;

        // The strobes act on a read and on a write, whatever the value.
        private void Strobe(uint offset)
        {
            switch (offset & ~1u)
            {
                case StartOffset:
                    _status &= ~BufferEmpty;
                    _moving = true;
                    MoveData();
                    break;
                case StopOffset:
                    _moving = false;
                    _halfWord = -1;
                    _status &= ~(EndOfTransfer | BufferEmpty);
                    UpdateInterrupt();
                    break;
                case ClearOffset:
                    // The SCSI chip's line is looked at, not its edge: while it is up INTS comes back.
                    _status = _scsi.InterruptRequest ? ScsiInterrupt : 0;
                    UpdateInterrupt();
                    break;
                case FlushOffset:
                    // The bit stays when it is read. Boot ROM 7.0 waits for it at $E941CE, and its interrupt
                    // handler, called for every level 2 interrupt, may read the register first ($E93C38).
                    WriteLastByte();
                    _status |= BufferEmpty;
                    break;
            }
        }

        private void WriteControl(int value)
        {
            bool reset = (value & ResetPorts) != 0 && (_control & ResetPorts) == 0;
            _control = value & 0xFF;
            if (reset) ResetPortDevices();
            else UpdateInterrupt();
            MoveData();
        }

        // ── Interrupt ───────────────────────────────────────────────────────

        // The DMAC keeps the chip's interrupt until the chip's status is read or CINT is touched.
        private void ScsiInterruptChanged(bool asserted)
        {
            if (asserted) _status |= ScsiInterrupt;
            else _status &= ~ScsiInterrupt;
            UpdateInterrupt();
        }

        private bool WantsInterrupt() => (_control & InterruptEnable) != 0 && (_status & (ScsiInterrupt | EndOfTransfer)) != 0;

        private void UpdateInterrupt()
        {
            bool wanted = WantsInterrupt();
            if (wanted == _interrupt) return;
            _interrupt = wanted;
            OnInterruptChanged?.Invoke(wanted);
        }

        // ── DMA ─────────────────────────────────────────────────────────────

        private void ScsiAsksForData(bool asserted)
        {
            if (asserted) MoveData();
        }

        // Words between memory and the SCSI chip while both sides are ready. The bus time the DMAC takes
        // from the processor is not counted.
        private void MoveData()
        {
            if (!_moving || _scsi.DmaIsInput == ((_control & ToDevice) != 0)) return;
            while (_scsi.DmaRequest)
            {
                if (_scsi.DmaIsInput) StoreByte(_scsi.ReadDma());
                else _scsi.WriteDma(FetchByte());
            }
        }

        private void StoreByte(byte value)
        {
            if (_halfWord < 0)
            {
                _halfWord = value;
                return;
            }
            _memory.WriteMemory16(MemoryAddress, (ushort)(_halfWord << 8 | value));
            _halfWord = -1;
            _address += 2;
        }

        private byte FetchByte()
        {
            if (_halfWord >= 0)
            {
                byte low = (byte)_halfWord;
                _halfWord = -1;
                return low;
            }
            ushort word = _memory.ReadMemory16(MemoryAddress);
            _address += 2;
            _halfWord = (byte)word;
            return (byte)(word >> 8);
        }

        // A transfer to memory of an odd number of bytes: the last one is still in the DMAC.
        private void WriteLastByte()
        {
            if (_halfWord < 0 || (_control & ToDevice) != 0) return;
            _memory.WriteMemory(MemoryAddress, (byte)_halfWord);
            _halfWord = -1;
            _address += 2;
        }

        // The expansion bus has 24 address lines.
        private uint MemoryAddress => _address & 0xFFFFFE;

        // ── Disks ───────────────────────────────────────────────────────────

        public int MaxSCSIDevices => DiskAddresses;

        public int StorageSlotCount => DiskAddresses;

        public SCSIFullDevice? GetSCSIDevice(int scsiId) => _targets.Get(scsiId);

        public void CreateSCSIDevice(int scsiId, SCSIDeviceConfig config)
        {
            Wake();
            _targets.Create(scsiId, config);
        }

        public void RemoveSCSIDevice(int scsiId)
        {
            Wake();
            _targets.Remove(scsiId);
        }

        public void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo)
        {
            _targets.WireStorageCallbacks(controllerId, readBlock, writeBlock, isMounted, deviceInfo);
        }
    }
}
