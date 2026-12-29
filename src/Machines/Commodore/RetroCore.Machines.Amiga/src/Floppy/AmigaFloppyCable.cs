//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Commodore.Paula;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Machines.Amiga.Floppy
{
    // The lines all drives share: control and status, the data to and from Paula, and the index pulse to
    // the FLAG pin of CIA-B. One clock is one bit cell. It sleeps while no selected drive has its motor
    // on; the cells a drive turns meanwhile are only counted.
    internal sealed class AmigaFloppyCable : IWakeableDevice
    {
        public const int MostDrives = 4;

        // Paula makes one bit cell of 7 colour clocks, and a colour clock is 2 processor clocks
        // (amiga-internals, floppy drive, "Bit rate and track length").
        public const double CpuClocksPerCell = 14.0;

        private readonly Paula8364 _paula;
        private readonly MOS6526 _ciaB;
        private readonly FloppyMotorChanged _motorChanged;
        private readonly ProcessorClocks _clocks;
        private readonly bool _insideHasIdentity;
        private AmigaFloppyDrive[] _drives;
        private DeviceWake? _wake;
        // The drive whose cells reach Paula, or null.
        private AmigaFloppyDrive? _active;
        private bool _writing;

        public AmigaFloppyCable(Paula8364 paula, MOS6526 ciaB, FloppyMotorChanged motorChanged, ProcessorClocks clocks, bool insideHasIdentity)
        {
            _paula = paula;
            _ciaB = ciaB;
            _motorChanged = motorChanged;
            _clocks = clocks;
            _insideHasIdentity = insideHasIdentity;
            _drives = NewDrives(1);
        }

        public int DriveCount => _drives.Length;

        public AmigaFloppyDrive Drive(int number) => _drives[number];

        // Takes all drives away, with their disks, and puts new ones on.
        public void SetDriveCount(int count)
        {
            _wake?.Invoke();
            for (int i = 0; i < _drives.Length; i++) _drives[i].Eject();
            _drives = NewDrives(count);
            FindActive();
        }

        private AmigaFloppyDrive[] NewDrives(int count)
        {
            AmigaFloppyDrive[] drives = new AmigaFloppyDrive[count];
            for (int i = 0; i < count; i++) drives[i] = new AmigaFloppyDrive(i, _motorChanged, _clocks, i > 0 || _insideHasIdentity);
            return drives;
        }

        // Call before a disk goes in or out, so that the time before it is counted for the old disk.
        public void CatchUp() => _wake?.Invoke();

        public void SetControlLines(byte lines)
        {
            _wake?.Invoke();
            for (int i = 0; i < _drives.Length; i++) _drives[i].SetControlLines(lines);
            FindActive();
        }

        // Every selected drive can pull a line low.
        public byte StatusLines()
        {
            int lines = 0xFF;
            for (int i = 0; i < _drives.Length; i++) lines &= _drives[i].StatusLines();
            return (byte)lines;
        }

        public void Reset()
        {
            _wake?.Invoke();
            for (int i = 0; i < _drives.Length; i++) _drives[i].Reset();
            FindActive();
        }

        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        public long ClocksUntilWork() => _active == null ? IWakeableDevice.NoWorkUntilWoken : 0;

        public void Clock(in SchedulerTick tick)
        {
            AmigaFloppyDrive? active = _active;
            for (int i = 0; i < _drives.Length; i++)
            {
                if (_drives[i] != active) _drives[i].Turn(tick.Clocks);
            }
            if (active == null) return;
            for (long i = 0; i < tick.Clocks; i++) OneCell(active);
        }

        private void OneCell(AmigaFloppyDrive drive)
        {
            if (_paula.DiskWriteBit(out bool one))
            {
                drive.WriteCell(one);
                _writing = true;
            }
            else
            {
                if (_writing)
                {
                    _writing = false;
                    drive.StoreTrack();
                }
                _paula.DiskBit(drive.ReadCell());
            }
            if (!drive.NextCell()) return;
            // The pin works on the falling edge.
            _ciaB.SetFlagInput(false);
            _ciaB.SetFlagInput(true);
        }

        // With two drives selected at once only the lowest one is read.
        private void FindActive()
        {
            _active = null;
            for (int i = 0; i < _drives.Length && _active == null; i++)
            {
                if (_drives[i].GivesCells) _active = _drives[i];
            }
        }
    }
}
