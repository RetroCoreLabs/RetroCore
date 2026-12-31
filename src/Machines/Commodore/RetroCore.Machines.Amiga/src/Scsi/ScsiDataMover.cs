//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.SCSI.WD33C93;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Machines.Amiga.Scsi
{
    // A WD33C93 and the Commodore chip that moves its data to and from memory: the part that the DMAC of the
    // A590 and the SDMAC of the Amiga 3000 have in common (amiga-internals, chips/wd33c93). The two put the same
    // registers at other places and have the bits of the control register two places apart.
    internal abstract class ScsiDataMover : ChipBase, IWakeableDevice, ISCSIHostAdapter, IStorageCallbackReceiver, IChipHost
    {
        public const int DiskAddresses = 7;

        // ISTR, the same in both chips.
        protected const int ScsiLine = 0x80;
        protected const int ScsiInterrupt = 0x40;
        protected const int EndOfTransfer = 0x20;
        protected const int InterruptPending = 0x10;
        protected const int BufferEmpty = 0x01;

        private readonly SCSIBus _bus = new SCSIBus();
        private readonly WD33C93A _scsi;
        private readonly ScsiTargets _targets;
        private readonly uint _memoryLines;
        private readonly int _resetPorts;
        private readonly int _interruptEnable;
        private readonly int _toDevice;
        private SystemBus.SystemBus _memory = null!;
        private DeviceWake? _wake;
        private int _halfWord = -1;        // the byte of a word that waits for its other half
        private bool _interrupt;

        /// <summary>
        /// Builds the pair with no disks.
        /// </summary>
        /// <param name="scsiClockHz">
        /// The clock of the SCSI chip.
        /// </param>
        /// <param name="memoryLines">
        /// The address lines of the chip, as a mask.
        /// </param>
        /// <param name="controlShift">
        /// How far the bits of the control register lie above those of the SDMAC.
        /// </param>
        protected ScsiDataMover(int scsiClockHz, uint memoryLines, int controlShift)
        {
            _memoryLines = memoryLines;
            _resetPorts = 0x10 << controlShift;
            _interruptEnable = 0x04 << controlShift;
            _toDevice = 0x02 << controlShift;
            _scsi = new WD33C93A(_bus, scsiClockHz);
            _scsi.OnInterruptChanged += ScsiInterruptChanged;
            _scsi.OnDmaRequestChanged += ScsiAsksForData;
            _targets = new ScsiTargets(_bus, DiskAddresses);
        }

        // The INT2 line; true is asserted.
        public event ExpansionInterruptRaiser? OnInterruptChanged;

        public SCSIBus Bus => _bus;

        public WD33C93A Scsi => _scsi;

        public IReadOnlyList<object> ChipsOnBoard => new object[] { _scsi };

        // The bus the data goes over. Must be called before the first transfer.
        public void ConnectMemory(SystemBus.SystemBus memory) => _memory = memory;

        protected int Status { get; private set; }

        protected int Control { get; private set; }

        protected uint Address { get; set; }

        protected bool IsMoving { get; private set; }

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

        protected void Wake() => _wake?.Invoke();

        // The RESET line of the bus.
        public override void Reset()
        {
            Wake();
            Control = 0;
            Address = 0;
            ResetPortDevices();
        }

        private void ResetPortDevices()
        {
            Status = 0;
            IsMoving = false;
            _halfWord = -1;
            for (int i = 0; i < _targets.Count; i++) _targets.Get(i)?.DeviceReset();
            _scsi.Reset();
            UpdateInterrupt();
        }

        // ── Registers ───────────────────────────────────────────────────────

        // What ISTR reads as.
        protected virtual int StatusWord => Status | (_scsi.InterruptRequest ? ScsiLine : 0) | (WantsInterrupt() ? InterruptPending : 0);

        protected void StartMoving()
        {
            Status &= ~BufferEmpty;
            IsMoving = true;
            MoveData();
        }

        // No more words are moved; the status stays.
        protected void HoldMoving() => IsMoving = false;

        protected void StopMoving()
        {
            IsMoving = false;
            _halfWord = -1;
            Status &= ~(EndOfTransfer | BufferEmpty);
            UpdateInterrupt();
        }

        // The SCSI chip's line is looked at, not its edge: while it is up INTS comes back.
        protected void ClearInterrupts()
        {
            Status = _scsi.InterruptRequest ? ScsiInterrupt : 0;
            UpdateInterrupt();
        }

        protected virtual void Flush()
        {
            WriteLastByte();
            Status |= BufferEmpty;
        }

        protected void WriteControl(int value)
        {
            bool reset = (value & _resetPorts) != 0 && (Control & _resetPorts) == 0;
            Control = value & 0xFF;
            if (reset) ResetPortDevices();
            else UpdateInterrupt();
            MoveData();
        }

        // ── Interrupt ───────────────────────────────────────────────────────

        // Kept until the SCSI chip's status is read or CINT is touched.
        private void ScsiInterruptChanged(bool asserted)
        {
            if (asserted) Status |= ScsiInterrupt;
            else Status &= ~ScsiInterrupt;
            UpdateInterrupt();
        }

        private bool WantsInterrupt() => (Control & _interruptEnable) != 0 && (Status & (ScsiInterrupt | EndOfTransfer)) != 0;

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

        // Words between memory and the SCSI chip while both sides are ready. The bus time taken from the
        // processor is not counted.
        private void MoveData()
        {
            if (!IsMoving || _scsi.DmaIsInput == ((Control & _toDevice) != 0)) return;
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
            Address += 2;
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
            Address += 2;
            _halfWord = (byte)word;
            return (byte)(word >> 8);
        }

        // A transfer to memory of an odd number of bytes: the last one is still in the chip.
        private void WriteLastByte()
        {
            if (_halfWord < 0 || (Control & _toDevice) != 0) return;
            _memory.WriteMemory(MemoryAddress, (byte)_halfWord);
            _halfWord = -1;
            Address += 2;
        }

        private uint MemoryAddress => Address & _memoryLines;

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
