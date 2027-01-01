//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Common;
using RetroIO.Storage.Core;

namespace RetroCore.Machines.Amiga.Floppy
{
    // The motor of a drive started or stopped.
    internal delegate void FloppyMotorChanged(int drive, bool on);

    // The clocks of a 68000 (two in a colour clock) since power-on.
    internal delegate long ProcessorClocks();

    // One 3.5 inch double density drive as the board sees it: control lines from CIA-B port B, status
    // lines to CIA-A port A, and one bit cell of the turning track at a time. Amiga Hardware Reference
    // Manual, chapter 8 and appendix E. It counts time in bit cells: 7 colour clocks each, 5 turns a
    // second, so the 101,344 cells RetroIO makes for a track are one turn.
    internal sealed class AmigaFloppyDrive
    {
        // The ready line goes low half a second after the motor starts: 3,546,895 colour clocks a second, 7 in
        // a cell. Commodore asks for "500ms motor spinup" ("Amiga Floppy Drives", Amiga Mail volume 1), and a
        // program must "wait for one half second (500ms), or for the DSKRDY* line to go low" (Hardware Reference
        // Manual, table 8-5). The makers say the same: motor start time 500 ms (Panasonic JU-253 brochure),
        // "0.5 seconds is the required start up time" (Chinon F-354C specification, section 5).
        public const int ReadyCells = 3546895 / 7 / 2;

        // A ready drive holds its ready line low this long after its motor is turned off: "changed to FALSE within
        // 0.3 msec" (TEAC FD-35HFN specification, section 8.3.13). The longest time that allows is a choice: the
        // papers of the Amiga's own drives give none. Two clocks of the 68000 in a colour clock.
        public const int ReadyHoldClocks = (int)(3546895L * 2 * 3 / 10000);

        // Cells in one turn when no disk is in the drive.
        public const int EmptyTurnCells = 12668 * 8;

        private const int Step = 0x01;
        private const int DirectionOut = 0x02;
        private const int LowerSide = 0x04;
        private const int FirstSelect = 0x08;
        private const int MotorOff = 0x80;

        private const byte Changed = 0x04;
        private const byte Protected = 0x08;
        private const byte TrackZero = 0x10;
        private const byte Ready = 0x20;
        private const byte AllHigh = 0x3C;

        // The head can go a little past the 80 cylinders of a disk.
        private const int LastCylinder = 83;

        private readonly int _number;
        private readonly int _select;
        private readonly FloppyMotorChanged _motorChanged;
        private readonly ProcessorClocks _clocks;
        private readonly bool _hasIdentity;
        private long _readyHeldUntil;
        private byte _lines = 0xFF;

        private IFloppyTrackImage? _disk;
        // A drive says "changed" from the moment it gets power, until a step with a disk in it.
        private bool _changed = true;
        private long _cellsUpToSpeed;

        // The turn now under the head; null when it must be read from the disk first.
        private FloppyTrack? _track;
        private int _trackCylinder;
        private int _trackSide;
        private int _position;
        private bool _written;

        public AmigaFloppyDrive(int number, FloppyMotorChanged motorChanged, ProcessorClocks clocks, bool hasIdentity)
        {
            _hasIdentity = hasIdentity;
            _clocks = clocks;
            _motorChanged = motorChanged;
            _number = number;
            _select = FirstSelect << number;
        }

        // Where the head is. A reset does not move it.
        public int Cylinder { get; private set; }

        // 0 is the lower head, whose tracks come first in an image file.
        public int Side => (_lines & LowerSide) != 0 ? 0 : 1;

        public bool MotorOn { get; private set; }

        public bool Selected => (_lines & _select) == 0;

        public bool HasDisk => _disk != null;

        // True when the cells under the head reach Paula.
        public bool GivesCells => MotorOn && Selected;

        private bool IsReady => MotorOn && _cellsUpToSpeed >= ReadyCells;

        // CIA-B port B. The head moves when STEP goes from low to high while the drive is selected, in
        // the direction the line had before that write (not in the Commodore manuals).
        public void SetControlLines(byte lines)
        {
            byte before = _lines;
            bool wasSelected = Selected;
            if (wasSelected && (before & Step) == 0 && (lines & Step) != 0) MoveHead((before & DirectionOut) != 0);
            _lines = lines;

            // The drive looks at the motor line only when its select line goes low, and keeps what it saw.
            // Low just before counts as well (not in the Commodore manuals).
            if (!wasSelected && Selected) SetMotor((before & lines & MotorOff) == 0);
        }

        // Bits 5 to 2 of CIA-A port A, low when true, all high while not selected.
        public byte StatusLines()
        {
            if (!Selected) return AllHigh;
            int lines = AllHigh;
            if (_changed) lines &= ~Changed;
            // An empty drive reads as write protected.
            if (_disk == null || _disk.IsReadOnly) lines &= ~Protected;
            if (Cylinder == 0) lines &= ~TrackZero;
            // With the motor off this line carries the identity of the drive: always low for a 3.5 inch
            // drive. The inside drive of the A500 has no identity and goes high after a moment.
            if (MotorOn ? IsReady : _hasIdentity || _clocks() < _readyHeldUntil) lines &= ~Ready;
            return (byte)lines;
        }

        // The RESET line stops the motor.
        public void Reset()
        {
            _lines = 0xFF;
            SetMotor(false);
            // A cold reset starts the clocks again at zero.
            _readyHeldUntil = 0;
        }

        public void Insert(IFloppyTrackImage disk)
        {
            Eject();
            _disk = disk;
        }

        // The image is not disposed: its stream belongs to whoever mounted it.
        public void Eject()
        {
            StoreTrack();
            _track = null;
            if (_disk == null) return;
            _disk = null;
            _changed = true;
            _cellsUpToSpeed = 0;
        }

        // The disk turns with nobody listening.
        public void Turn(long cells)
        {
            if (!MotorOn) return;
            CountSpeed(cells);
            int length = _track == null ? EmptyTurnCells : _track.BitCount;
            _position = (int)((_position + cells) % length);
        }

        // The cell under the head. A missing disk gives no flux changes.
        public bool ReadCell()
        {
            FloppyTrack? track = CurrentTrack();
            return track != null && (track.Bits[_position >> 3] & (0x80 >> (_position & 7))) != 0;
        }

        // The write gate is open. A protected disk keeps what it has.
        public void WriteCell(bool one)
        {
            FloppyTrack? track = CurrentTrack();
            if (track == null || _disk!.IsReadOnly) return;
            int bit = 0x80 >> (_position & 7);
            if (one) track.Bits[_position >> 3] |= (byte)bit;
            else track.Bits[_position >> 3] &= (byte)~bit;
            _written = true;
        }

        // Goes on to the next cell. True when a new turn starts, which is the index pulse.
        public bool NextCell()
        {
            CountSpeed(1);
            _position++;
            if (_position < (_track == null ? EmptyTurnCells : _track.BitCount)) return false;
            _position = 0;
            return true;
        }

        // Puts a written track in the image. An .adf only holds whole AmigaDOS tracks; the image refuses
        // others, and they stay under the head until the head goes to another track.
        public void StoreTrack()
        {
            if (!_written || _track == null || _disk == null) return;
            _written = false;
            try
            {
                if (!_disk.WriteTrack(_trackCylinder, _trackSide, _track))
                    Logger.Log("[Amiga] DF" + _number + ": the image cannot hold what was written on cylinder " + _trackCylinder + ", side " + _trackSide + ".", Logger.LogLevel.Warning);
            }
            catch (IOException ex)
            {
                Logger.Log("[Amiga] DF" + _number + ": the disk image could not be written: " + ex.Message, Logger.LogLevel.Error);
            }
        }

        private void MoveHead(bool outward)
        {
            // Only a step with a disk in the drive ends "changed".
            if (_disk != null) _changed = false;
            if (outward)
            {
                if (Cylinder > 0) Cylinder--;
            }
            else if (Cylinder < LastCylinder)
            {
                Cylinder++;
            }
        }

        private void SetMotor(bool on)
        {
            if (on == MotorOn) return;
            bool wasReady = IsReady;
            MotorOn = on;
            _cellsUpToSpeed = 0;
            if (!on)
            {
                if (wasReady) _readyHeldUntil = _clocks() + ReadyHoldClocks;
                StoreTrack();
            }
            _motorChanged(_number, on);
        }

        private void CountSpeed(long cells)
        {
            if (_disk != null && _cellsUpToSpeed < ReadyCells) _cellsUpToSpeed += cells;
        }

        // The track under the head, read from the disk when the head or the side has changed.
        private FloppyTrack? CurrentTrack()
        {
            if (_disk == null) return null;
            int side = Side;
            if (_track != null && _trackCylinder == Cylinder && _trackSide == side) return _track;
            StoreTrack();
            FloppyTrack track = _disk.ReadTrack(Cylinder, side);
            _track = track;
            _trackCylinder = Cylinder;
            _trackSide = side;
            // The angle of the disk does not change when the head moves.
            _position %= track.BitCount;
            return track;
        }
    }
}
