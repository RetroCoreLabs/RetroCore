//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Apple.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.Common;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The Apple II SCSI Card: an NCR 5380, 8 KB of RAM and a ROM that ProDOS and the start of the computer use to
    /// reach hard disks.
    /// </summary>
    /// <remarks>
    /// <para>Source of the parts: Apple Tech Info Library article 2075, "Apple II SCSI Card: Product Description": the
    /// 5380, 8 banks of 1 KB of RAM, ROM in banks of 1 KB and pseudo-DMA. Source of the addresses: the ROM
    /// 341-0437-A itself, which is a 16 KB part and so holds 16 banks.</para>
    /// <para>The slot's page is the first page of the ROM. <c>$C800-$CBFF</c> is the RAM bank and <c>$CC00-$CFFF</c>
    /// the ROM bank. Of the sixteen addresses the first eight are the registers of the 5380. The others:</para>
    /// <list type="bullet">
    ///   <item><description><c>$C088</c> plus the slot: a byte of pseudo-DMA.</description></item>
    ///   <item><description><c>$C089</c>: the switches with the card's own SCSI number, one bit for each number.</description></item>
    ///   <item><description><c>$C08A</c>: bits 0 to 3 choose the ROM bank, bits 4 to 6 the RAM bank.</description></item>
    ///   <item><description><c>$C08B</c>: a write resets the 5380.</description></item>
    ///   <item><description><c>$C08D</c>: written before a transfer. The 5380 is told of the transfer too, so nothing is
    ///     left to do here.</description></item>
    ///   <item><description><c>$C08E</c>: bit 7 is the DRQ line of the 5380.</description></item>
    /// </list>
    /// </remarks>
    [Chip(0,
        Name = "Apple II SCSI Card",
        Description = "Bank select, switches and pseudo-DMA of the card; its 5380 is a chip of its own",
        Manufacturer = "Apple Computer")]
    [ChipIndirectRegisterMap(typeof(AppleIIScsiCardRegister))]
    public sealed class AppleIIScsiCard : IAppleIICard, IChip, IIndirectRegisterFile, IChipHost
    {
        /// <summary>The size of the ROM, 341-0437-A.</summary>
        public const int RomSize = 0x4000;

        /// <summary>The name of the disks in the list of drives.</summary>
        public const string StorageSlot = "scsi";

        /// <summary>How many disks there can be: numbers 0 to 6; the card itself is number 7.</summary>
        public const int DiskCount = CardId;

        private const int CardId = 7;
        private const byte CardIdSwitches = 1 << CardId;
        private const int BankSize = 0x400;
        private const int RamBanks = 8;
        private const int BlockSize = 512;
        private const byte DataRequest = 0x80;

        // Addresses above the eight registers of the 5380.
        private const byte RegPseudoDma = 0x08;
        private const byte RegSwitches = 0x09;
        private const byte RegBanks = 0x0A;
        private const byte RegResetChip = 0x0B;
        private const byte RegDataRequest = 0x0E;

        private readonly byte[] _rom;
        private readonly byte[] _ram = new byte[RamBanks * BankSize];
        private readonly StorageSlotRegistry _slots;
        private readonly MachineStorageManager _storage;
        private readonly SCSIBus _bus = new SCSIBus();
        private readonly NCR5380SCSI _chip;
        private readonly MacScsiController _clocked;
        private readonly ScsiTargets _drives;
        private AppleIISlot? _slot;
        private int _romBank;
        private int _ramBank;

        /// <summary>Makes the card.</summary>
        /// <param name="rom">Its ROM, 341-0437-A.</param>
        /// <param name="slots">The machine's list of drives; the disks are in it while the card is plugged in.</param>
        /// <param name="storage">Holds the files of the disks.</param>
        /// <exception cref="ArgumentException">The ROM is not 16,384 bytes long.</exception>
        public AppleIIScsiCard(byte[] rom, StorageSlotRegistry slots, MachineStorageManager storage)
        {
            if (rom.Length != RomSize) throw new ArgumentException("The ROM of the Apple II SCSI Card has 16,384 bytes.", nameof(rom));
            _rom = rom;
            SlotRom = rom.AsSpan(0, 0x100).ToArray();
            _slots = slots;
            _storage = storage;
            // The chip is told the rate its bus is stepped at, so it can count the waits of the
            // NCR manual in bus clocks.
            _chip = new NCR5380SCSI(_bus, CardId, (int)AppleIIClock.CpuHz);
            _clocked = new MacScsiController(_chip, _bus);
            SCSIConfigurableHDDRegistration.Register();
            _drives = new ScsiTargets(_bus, DiskCount);
            _drives.WireStorageCallbacks(StorageSlot, _storage.ReadBlock, _storage.WriteBlock, _storage.IsMounted, _storage.GetDeviceInfo);
        }

        /// <inheritdoc/>
        public string Name => "Apple II SCSI Card";

        /// <summary>What kind of chip this is.</summary>
        public string ChipType => "Apple II SCSI Card";

        /// <summary>Gets or sets whether the card is in use.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public byte[]? SlotRom { get; }

        /// <summary>None: the 2 KB are banks of RAM and ROM, see <see cref="ReadExpansion"/>.</summary>
        public byte[]? ExpansionRom => null;

        /// <inheritdoc/>
        public bool HasExpansion => true;

        /// <inheritdoc/>
        public void PlugIn(AppleIISlot slot)
        {
            _slot = slot;
            slot.Schedule(_clocked, AppleIIClock.CpuHz, Name);
            _slots.RegisterSlot(
                new StorageSlotDescriptor(StorageSlot, MachineMediaType.HardDisks, DiskCount, "SCSI hard disk (slot " + slot.Number + ")",
                    new[] { ".hdv", ".po", ".img", ".hda" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    using MemoryStream bytes = new MemoryStream();
                    stream.CopyTo(bytes);
                    return _storage.MountFromData(StorageSlot, unit, name ?? "disk.hdv", bytes.ToArray(), readOnly) && Insert(unit, readOnly);
                },
                mountFileHandler: (unit, path, readOnly) => DriveFile.Mount(_storage, StorageSlot, unit, path, readOnly, _ => Attach(unit), () => Detach(unit)),
                unmountHandler: unit =>
                {
                    Eject(unit);
                    return true;
                },
                isMountedHandler: unit => _storage.IsMounted(StorageSlot, unit));
            _slots.SetMountNote(StorageSlot, unit => DriveFile.WriteProtectNote(_storage, StorageSlot, unit));
        }

        /// <inheritdoc/>
        public void PullOut()
        {
            if (_slot == null) return;
            for (int unit = 0; unit < DiskCount; unit++) Eject(unit);
            _slots.UnregisterSlot(StorageSlot);
            _slot.Unschedule(_clocked);
            _slot = null;
        }

        /// <inheritdoc/>
        public byte ReadIo(byte reg, byte openBus)
        {
            if (reg < NCR5380SCSI.Window) return _chip.ReadRegister(reg);
            return reg == RegPseudoDma ? _chip.DmaRead() : ReadOwn(reg, openBus);
        }

        /// <inheritdoc/>
        public byte PeekIo(byte reg)
        {
            if (reg < NCR5380SCSI.Window) return _chip.ReadRegister(reg, peek: true);
            return reg == RegPseudoDma ? (byte)0 : ReadOwn(reg, 0);
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            // The register that holds the banks cannot be read by a program.
            if (registerIndex == RegBanks) return (byte)(((_ramBank / BankSize) << 4) | (_romBank / BankSize));
            return registerIndex >= NCR5380SCSI.Window && registerIndex <= 0x0F ? PeekIo((byte)registerIndex) : (byte)0;
        }

        /// <summary>
        /// The 5380 of the card.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => new object[] { _chip };

        private byte ReadOwn(byte reg, byte openBus) => reg switch
        {
            RegSwitches => CardIdSwitches,
            RegDataRequest => (byte)((openBus & ~DataRequest) | (_chip.DrqAsserted ? DataRequest : 0)),
            _ => openBus,
        };

        /// <inheritdoc/>
        public void WriteIo(byte reg, byte value)
        {
            if (reg < NCR5380SCSI.Window)
            {
                _chip.WriteRegister(reg, value);
                return;
            }
            switch (reg)
            {
                case RegPseudoDma:
                    _chip.DmaWrite(value);
                    break;
                case RegBanks:
                    _romBank = (value & 0x0F) * BankSize;
                    _ramBank = ((value >> 4) & (RamBanks - 1)) * BankSize;
                    break;
                case RegResetChip:
                    _clocked.Reset();
                    break;
            }
        }

        /// <inheritdoc/>
        public byte ReadExpansion(int offset, byte openBus)
            => offset < BankSize ? _ram[_ramBank + offset] : _rom[_romBank + offset - BankSize];

        /// <inheritdoc/>
        public void WriteExpansion(int offset, byte value)
        {
            if (offset < BankSize) _ram[_ramBank + offset] = value;
        }

        /// <summary>The RAM loses what it held.</summary>
        public void PowerOn() => Array.Clear(_ram);

        /// <summary>The RESET line goes to the 5380.</summary>
        public void Reset() => _clocked.Reset();

        private bool Insert(int unit, bool readOnly) => DriveFile.Insert(_storage, StorageSlot, unit, readOnly, _ => Attach(unit), () => Detach(unit));

        // Puts a drive with the disk on the bus.
        private bool Attach(int unit)
        {
            long size = _storage.GetDeviceSize(StorageSlot, unit);
            if (size == 0 || size % BlockSize != 0)
            {
                Logger.Log("[Apple II] A hard disk file must hold whole blocks of 512 bytes, and nothing before them.", Logger.LogLevel.Error);
                return false;
            }
            _clocked.Wake();
            _drives.Create(unit, SCSIDevicePresets.GetPreset("GenericDisk")!);
            return true;
        }

        private void Detach(int unit)
        {
            _clocked.Wake();
            _drives.Remove(unit);
        }

        private void Eject(int unit)
        {
            DriveFile.Eject(_storage, StorageSlot, unit, () => Detach(unit));
        }
    }
}
