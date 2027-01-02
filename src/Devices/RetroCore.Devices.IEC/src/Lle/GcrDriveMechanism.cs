//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.CPU.MOS6502;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// The byte-ready latch of the drive mechanism changed.
    /// </summary>
    /// <param name="ready">
    /// True = a byte passed the head and the drive program has not touched the disk ports since.
    /// </param>
    public delegate void GcrByteReadyLatchChanged(bool ready);

    /// <summary>
    /// The drive went on with another image file for the mounted disk.
    /// </summary>
    /// <param name="leftAsItWas">
    /// The path of the one-sided file, which stays as it was.
    /// </param>
    /// <param name="newFile">
    /// The path of the new two-sided file.
    /// </param>
    public delegate void GcrImageFileChanged(string leftAsItWas, string newFile);

    /// <summary>
    /// The disk mechanism of a 1541 or 1571 as the drive's disk-controller 6522 (VIA2, $1C00)
    /// sees it: the turning disk, the read/write head, the stepper, the motor, the speed zone,
    /// the write-protect sensor, and the byte-ready signal. One class for both drives: the two
    /// boards wire this part the same way.
    /// </summary>
    /// <remarks>
    /// <para><b>VIA2 wiring</b></para>
    /// As the drive ROMs use it (1541-II 251968-03 and 1571 310654-05):
    ///  - Port A ($1C01): the GCR byte under the head when reading; the byte to write when writing (ROM sets DDRA $1C03 to $FF for that).
    ///  - Port B ($1C00) out: bits 0-1 stepper coil, bit 2 motor, bit 3 the light, bits 5-6 speed zone (ROM $F33C-$F35C).
    ///  - Port B in: bit 4 write-protect sensor, 0 = protected (ROM $F57A: <c>LDA $1C00 / AND #$10</c>, zero gives error 8, which DOS reports as 26); bit 7 sync, 0 = a sync mark is under the head (ROM waits with <c>BIT $1C00 / BPL</c>).
    ///  - CB2 (PCR $1C0C bits 5-7): high = read, low = write (ROM $F599: <c>AND #$1F / ORA #$C0</c> before writing, <c>ORA #$E0</c> after).
    ///  - CA2 (PCR bits 1-3): high lets byte-ready reach the CPU's SO pin (the ROM writes $EE to $1C0C before disk work and $EC after; the GEOS drivers do the same).
    ///  - CA1: byte-ready.
    ///
    /// <para><b>Reading</b></para>
    /// <para>The disk turns once in <see cref="GcrSpeedZone.RotationMicroseconds"/>
    /// and the drive takes bits at the rate of the zone the drive program selected. On a track of another
    /// zone they are not the bits that were written (<see cref="GcrTrack.AdvanceAtOtherRate"/>). Each
    /// completed byte is put on port A and signalled as byte-ready.</para>
    ///
    /// <para><b>Writing</b></para>
    /// <para>While CB2 is low the head writes. At every byte border (eight bit
    /// cells, running on from the framing the head had when reading) the byte on the port A
    /// pins is taken over and goes out during the NEXT eight cells; byte-ready is signalled at
    /// that same moment so the drive program can put the next byte on the port. This order is
    /// what the ROM's write loop needs (<c>BVC * / CLV / STA $1C01</c>: the byte is written
    /// after the signal, so it cannot be the one that just went out). Our choices where the
    /// hardware is not known to us: from the switch to write until the first byte border the
    /// track is left as it was; port A pins that are not outputs count as 1; a write-protected
    /// disk is never changed, whatever the drive program does.</para>
    ///
    /// <para><b>The byte-ready latch</b></para>
    /// <para>This latch (<see cref="OnByteReadyLatchChanged"/>) is for the
    /// 1571, whose 2 MHz routines poll it on VIA1 port A bit 7 instead of using the SO pin. It
    /// is set by each byte and dropped by a read of port A, a write of port A, or a read of
    /// port B. The last two are read from the 1571 ROM's write routine ($978C-$97E6): it counts
    /// gap bytes with <c>BIT $180F / BMI / BIT $1C00 / DEY</c> and writes with
    /// <c>BIT $180F / BMI / STA $1C01</c>, which only work when those accesses drop the latch.</para>
    ///
    /// <para><b>Disk change</b></para>
    /// <para>The ROM learns that the disk was swapped from the write-protect
    /// sensor changing: its timer interrupt compares bit 4 of $1C00 with the last value and
    /// sets the "disk changed" flag $1C when they differ (1541-II ROM $F9A2-$F9AF; the timer is
    /// loaded with $3A00 = 14 848 cycles at $F27B). On a real drive the disk's edge passes the
    /// sensor on its way in and out. After a mount or an eject the sensor therefore shows the
    /// opposite of its resting level for <see cref="DiskChangeMicroseconds"/>, then the resting
    /// level: 1 with no disk or a writable disk, 0 with a protected one. The length is our
    /// choice; it only has to be longer than one timer period.</para>
    /// </remarks>
    public sealed class GcrDriveMechanism
    {
        // ── Fields ──

        private readonly MOS6522VIA _via;
        private readonly CpuMOS6502 _cpu;

        private GcrDisk? _disk;
        private IGcrWriteBack? _writeBack;

        // Time owed to the head, in quarter microseconds (the unit in which every zone's bit
        // cell is a whole number).
        private int _quarterMicroseconds;

        private bool _motorOn;

        // The coil pair that has power (port B bits 0-1), the one the head stands at, and the quarter
        // microseconds until the head has followed.
        private int _coilPhase;
        private int _headPhase;
        private int _headMoveLeft;

        // Where the head stands while no disk is in, in half tracks from track 1. While a disk is in, the disk
        // has the place (GcrDisk.HeadHalfTrack).
        private int _emptyHeadHalfTrack = (DirectoryTrack - 1) * 2;

        private int _zone;
        private bool _readMode = true;
        private bool _soEnabled = true;
        private bool _writeProtected;
        private bool _byteReadyLatch;

        // The byte going out through the write head, and how many of its bits are still to go.
        private int _writeShift;
        private int _writeBitsLeft;

        // A pause between two writes this long means a new piece of work begins: 2 seconds, in
        // quarter microseconds. Our choice. Inside one format the head writes a track, reads
        // it back and writes the next, so the gaps are a few turns of the disk (0.2 s each);
        // a person typing the next command takes longer than 2 seconds. Used only to tell the
        // write-back where "before this command" was (GcrImageWriteBack.NoteWritingAfterAPause).
        private const long WritePauseQuarterMicroseconds = 2_000_000L * 4;

        // Quarter microseconds since the head last wrote; starts at the limit (never wrote).
        private long _sinceLastWrite = WritePauseQuarterMicroseconds;

        // True once the refusal to write side two was logged for this disk.
        private bool _secondSideRefusalLogged;

        // Quarter microseconds left of the write-protect sensor's "disk edge passing" pulse.
        private long _diskChangeLeft;

        // ── Constants ──

        /// <summary>
        /// How long the write-protect sensor shows the opposite level after a disk is put in or
        /// taken out (see the class remarks). Our choice.
        /// </summary>
        public const int DiskChangeMicroseconds = 300_000;

        /// <summary>
        /// How long a coil pair must have power before the head stands at it.
        /// </summary>
        /// <remarks>
        /// The drive-emu-check program of the C64 test collection switches the coils once every half
        /// millisecond or less, four times round, and on a real 1541 the head has not moved; fast loaders step
        /// in some milliseconds. The value between is our choice, not measured.
        /// </remarks>
        public const int HeadMoveMicroseconds = 1_000;

        /// <summary>
        /// The directory track, where the head of a new drive stands: the drive ROM believes it is there at
        /// power-on and does not search for track 1 before its first read.
        /// </summary>
        private const int DirectoryTrack = 18;

        private const byte PortBStepperMask = 0x03;
        private const byte PortBMotor = 0x04;
        private const byte PortBLight = 0x08;
        private const byte PortBWriteProtectSense = 0x10;
        private const int PortBZoneShift = 5;
        private const byte PortBSync = 0x80;

        // Port B input pins that carry nothing: pulled high.
        private const byte PortBIdleInputs = 0x6F;

        // ── Events ──

        /// <summary>
        /// Raised when the byte-ready latch is set or dropped (the 1571 puts it on VIA1 port A bit 7).
        /// </summary>
        public event GcrByteReadyLatchChanged? OnByteReadyLatchChanged;

        /// <summary>
        /// Diagnostic: raised with the byte each time the drive program reads the head data port
        /// ($1C01).
        /// </summary>
        public event DriveStepObserved? OnHeadByteRead;

        // ── Constructors ──

        /// <summary>
        /// Connects the mechanism to the drive's disk-controller VIA and to the CPU's SO pin.
        /// </summary>
        /// <param name="diskVia">
        /// The 6522 at $1C00.
        /// </param>
        /// <param name="cpu">
        /// The drive CPU (byte-ready sets its overflow flag through the SO pin).
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// An argument is null.
        /// </exception>
        public GcrDriveMechanism(MOS6522VIA diskVia, CpuMOS6502 cpu)
        {
            _via = diskVia ?? throw new ArgumentNullException(nameof(diskVia));
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

            _via.OnPortBOutput += OnPortBOutput;
            _via.OnCb2Output += OnCb2Output;
            _via.OnCa2Output += OnCa2Output;
            _via.OnPortARead += OnPortARead;
            _via.OnPortAWrite += OnPortAWrite;
            _via.OnPortBRead += OnPortBRead;
        }

        // ── Properties ──

        /// <summary>
        /// The mounted GCR disk, or <c>null</c> when the drive is empty.
        /// </summary>
        public GcrDisk? Disk => _disk;

        /// <summary>
        /// Raised when the mounted disk's one-sided image file was left and the drive went on
        /// with a new two-sided file (<see cref="GcrImageWriteBack.ImageFileChanged"/>).
        /// </summary>
        /// <remarks>
        /// This event stays with the drive across disk changes.
        /// </remarks>
        public event GcrImageFileChanged? ImageFileChanged;

        /// <summary>
        /// The link to the image of the mounted disk, or <c>null</c> when it has none or is a <c>.g64</c>.
        /// </summary>
        public GcrImageWriteBack? WriteBack => _writeBack as GcrImageWriteBack;

        /// <summary>
        /// Whether the drive's light is lit (VIA2 port B bit 3, 1 = lit). Both ROMs clear it and set it
        /// again for the drive in use at the start of each command ($C100-$C113).
        /// </summary>
        public bool LightOn => (_via.PortBOutputRegister & PortBLight) != 0;

        /// <summary>
        /// Whether the drive motor is on (VIA2 port B bit 2). The disk only turns while it is.
        /// </summary>
        public bool MotorOn => _motorOn;

        /// <summary>
        /// True while the head reads (VIA2 CB2 high), false while it writes.
        /// </summary>
        public bool ReadMode => _readMode;

        /// <summary>
        /// The speed zone the drive program selected (VIA2 port B bits 5-6), 0-3.
        /// </summary>
        public int Zone => _zone;

        /// <summary>
        /// True when byte-ready reaches the CPU's SO pin (VIA2 CA2 high).
        /// </summary>
        public bool SoEnabled => _soEnabled;

        /// <summary>
        /// True when the mounted disk is write protected.
        /// </summary>
        public bool WriteProtected => _writeProtected;

        /// <summary>
        /// The head's current 1-based track, or 0 when no disk is mounted.
        /// </summary>
        public int CurrentTrack => _disk?.CurrentTrack ?? 0;

        /// <summary>
        /// Diagnostic: total <see cref="Advance"/> calls.
        /// </summary>
        public long DiagAdvanceCalls { get; private set; }

        /// <summary>
        /// Diagnostic: <see cref="Advance"/> calls that did nothing (motor off or no disk).
        /// </summary>
        public long DiagAdvanceCallsMotorOff { get; private set; }

        /// <summary>
        /// Diagnostic: total bits that passed the head.
        /// </summary>
        public long DiagBitsAdvanced { get; private set; }

        /// <summary>
        /// Diagnostic: most bits that passed the head in a single call.
        /// </summary>
        public int DiagMaxBitsPerCall { get; private set; }

        /// <summary>
        /// Diagnostic: calls after which the sync line showed a sync mark.
        /// </summary>
        public long DiagSyncPresentedCalls { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// Puts a disk in the drive, or takes it out with <c>null</c>. The disk that was in is
        /// saved first (<see cref="GcrImageWriteBack.SaveAll"/>).
        /// </summary>
        /// <remarks>
        /// The head stays where it is: the drive ROM counts its steps from there, also the steps it
        /// made while the drive was empty.
        /// </remarks>
        /// <param name="disk">
        /// The GCR disk, or <c>null</c> to eject.
        /// </param>
        /// <param name="image">
        /// The image the disk was built from; written sectors go back into it, and its
        /// <see cref="CbmDiskImage.IsReadOnly"/> state is the write-protect notch. <c>null</c>
        /// for a disk with no image behind it (writes then stay on the GCR tracks only).
        /// </param>
        public void Mount(GcrDisk? disk, CbmDiskImage? image)
        {
            GcrImageWriteBack? writeBack = disk != null && image != null ? new GcrImageWriteBack(disk, image) : null;
            Mount(disk, writeBack, writeProtected: writeBack != null && image!.IsReadOnly);
        }

        /// <summary>
        /// The same, with the link to the disk's file already made.
        /// </summary>
        /// <param name="disk">
        /// The GCR disk, or <c>null</c> to eject.
        /// </param>
        /// <param name="writeBack">
        /// Where written tracks go, or <c>null</c> when they stay in memory.
        /// </param>
        /// <param name="writeProtected">
        /// Whether the write-protect notch is covered.
        /// </param>
        public void Mount(GcrDisk? disk, IGcrWriteBack? writeBack, bool writeProtected)
        {
            SaveCurrentTrack();
            _writeBack?.SaveAll();

            if (_disk != null)
            {
                _emptyHeadHalfTrack = _disk.HeadHalfTrack;
            }
            _disk = disk;
            if (_writeBack is GcrImageWriteBack old)
            {
                old.ImageFileChanged -= OnImageFileChanged;
            }
            _writeBack = writeBack;
            if (_writeBack is GcrImageWriteBack now)
            {
                now.ImageFileChanged += OnImageFileChanged;
            }
            _secondSideRefusalLogged = false;
            _sinceLastWrite = WritePauseQuarterMicroseconds;
            _writeProtected = disk != null && writeProtected;
            disk?.PlaceHead(_emptyHeadHalfTrack);
            _quarterMicroseconds = 0;
            _writeBitsLeft = 0;
            _diskChangeLeft = DiskChangeMicroseconds * 4L;
            PresentPortB();
        }

        /// <summary>
        /// Chooses the disk side the head uses (the 1571's second head). A track written on the
        /// side being left is saved first.
        /// </summary>
        /// <param name="side">
        /// 0 or 1.
        /// </param>
        public void SelectSide(int side)
        {
            if (_disk == null || _disk.Side == side)
            {
                return;
            }
            SaveCurrentTrack();
            _disk.SelectSide(side);
        }

        /// <summary>
        /// Puts the mechanism in its power-on state: motor off, reading, no byte waiting, no
        /// disk-change pulse running (a drive that is switched on with a disk already in it sees
        /// no disk change). The disk stays in.
        /// </summary>
        public void Reset()
        {
            SaveCurrentTrack();
            _quarterMicroseconds = 0;
            _motorOn = false;
            _readMode = true;
            _soEnabled = true;   // CA2 is an input after a VIA reset and floats high
            _zone = 0;
            _writeBitsLeft = 0;
            _diskChangeLeft = 0;
            SetByteReadyLatch(false);
            PresentPortB();
        }

        /// <summary>
        /// Lets time pass for the mechanism: the disk turns under the head for as long as the
        /// given drive CPU cycles took.
        /// </summary>
        /// <param name="cpuCycles">
        /// Drive CPU cycles that went by.
        /// </param>
        /// <param name="clockMultiplier">
        /// 1 when a drive CPU cycle is one microsecond, 2 when the 1571 runs its CPU at 2 MHz
        /// (a cycle is then half a microsecond; the disk turns no faster for it).
        /// </param>
        public void Advance(int cpuCycles, int clockMultiplier)
        {
            DiagAdvanceCalls++;

            // Time since the head last wrote, for the write-back (see WritePause...). It stops
            // counting at the limit so it cannot run over.
            if (_readMode && _sinceLastWrite < WritePauseQuarterMicroseconds)
            {
                _sinceLastWrite += cpuCycles * 4L / clockMultiplier;
            }

            if (_diskChangeLeft > 0)
            {
                _diskChangeLeft -= cpuCycles * 4L / clockMultiplier;
                if (_diskChangeLeft <= 0)
                {
                    _diskChangeLeft = 0;
                    PresentPortB();
                }
            }

            if (_headMoveLeft > 0)
            {
                _headMoveLeft -= cpuCycles * 4 / clockMultiplier;
                if (_headMoveLeft <= 0)
                {
                    MoveHeadToCoil();
                }
            }

            GcrDisk? disk = _disk;
            if (disk == null || !_motorOn)
            {
                DiagAdvanceCallsMotorOff++;
                return;
            }

            GcrTrack track = disk.CurrentTrackData;

            // One cycle is 4/clockMultiplier quarter microseconds and one bit cell is
            // CellQuarterMicroseconds(zone) of them. Multiplying both by clockMultiplier keeps
            // everything in whole numbers, so no fraction of a bit is ever dropped.
            _quarterMicroseconds += cpuCycles * 4;
            int zoneCell = GcrSpeedZone.CellQuarterMicroseconds(_zone);
            int cell = zoneCell * clockMultiplier;
            if (_quarterMicroseconds < cell)
            {
                return;   // no bit passed, so nothing the drive program can see has changed
            }
            int bits = _quarterMicroseconds / cell;
            _quarterMicroseconds -= bits * cell;
            DiagBitsAdvanced += bits;
            if (bits > DiagMaxBitsPerCall)
            {
                DiagMaxBitsPerCall = bits;
            }

            if (_readMode)
            {
                for (int i = 0; i < bits; i++)
                {
                    if (zoneCell == track.CellQuarterMicroseconds)
                    {
                        track.AdvanceBits(1);
                    }
                    else
                    {
                        track.AdvanceAtOtherRate(zoneCell);
                    }
                    if (track.TakeByteReadyEdge())
                    {
                        // The read circuit drives the port only while the head reads.
                        _via.SetPortAInput(track.LastByte);
                        SignalByteReady();
                    }
                }
            }
            else
            {
                // Side two of a disk whose file can never hold it (a .g64, or more than 35 tracks) is not written:
                // the surface stays as it is, so the ROM's own check after a write fails and
                // it reports an error, where the write would otherwise be lost at the eject.
                bool noSecondSide = disk.Side == 1 && _writeBack != null && _writeBack.SecondSideCannotBeWritten;
                if (noSecondSide && !_secondSideRefusalLogged)
                {
                    _secondSideRefusalLogged = true;
                    RetroCore.Common.Logger.Log(
                        $"GCR disk: the drive tried to write side two of '{_writeBack!.FilePath ?? "(no file)"}'. "
                        + "That file holds one side and cannot become a two-sided one (which is made from 35 tracks of sectors), so side two is not written.",
                        RetroCore.Common.Logger.LogLevel.Warning);
                }
                bool surfaceCanChange = !_writeProtected && !noSecondSide;
                if (surfaceCanChange && zoneCell != track.CellQuarterMicroseconds)
                {
                    track = disk.ChangeRate(_zone);
                }
                for (int i = 0; i < bits; i++)
                {
                    int bit = -1;
                    if (_writeBitsLeft > 0)
                    {
                        if (surfaceCanChange)
                        {
                            bit = (_writeShift >> 7) & 1;
                        }
                        _writeShift <<= 1;
                        _writeBitsLeft--;
                    }
                    track.WriteBit(bit);
                    if (track.TakeByteReadyEdge())
                    {
                        // Byte border: take over what is on the port A pins for the next eight cells.
                        byte direction = _via.PortADirection;
                        _writeShift = (_via.PortAOutputRegister & direction) | (byte)~direction;
                        _writeBitsLeft = 8;
                        SignalByteReady();
                    }
                }
            }

            if (track.SyncFound)
            {
                DiagSyncPresentedCalls++;
            }
            PresentPortB();
        }

        // ── Private methods ──

        // Port B output: motor (bit 2), stepper coils (bits 0-1), speed zone (bits 5-6).
        private void OnPortBOutput(byte data, byte ddr)
        {
            bool motor = (data & PortBMotor) != 0;
            if (_motorOn && !motor)
            {
                SaveCurrentTrack();
            }
            _motorOn = motor;
            _zone = (data >> PortBZoneShift) & 3;

            int phase = data & PortBStepperMask;
            if (phase != _coilPhase)
            {
                _coilPhase = phase;
                _headMoveLeft = HeadMoveMicroseconds * 4;
            }
        }

        // The two stepper bits count up to move the head toward higher track numbers and down to move it
        // toward the rim, one half-track per count (ROM stepping code: it adds or takes 1 from the low two bits
        // of $1C00; the GEOS driver D_DUNK6 does too). Coils switched faster than the head can follow
        // (HeadMoveMicroseconds) count only by where they end.
        private void MoveHeadToCoil()
        {
            _headMoveLeft = 0;
            int delta = (_coilPhase - _headPhase) & PortBStepperMask;
            _headPhase = _coilPhase;
            // delta 2 pulls both ways alike: no move.
            if (!_motorOn || (delta != 1 && delta != 3))
            {
                return;
            }
            int step = delta == 1 ? +1 : -1;
            if (_disk != null)
            {
                SaveCurrentTrack();
                _disk.StepHalfTracks(step);
            }
            else
            {
                _emptyHeadHalfTrack = Math.Clamp(_emptyHeadHalfTrack + step, 0, (GcrDisk.LastHeadTrack - 1) * 2);
            }
        }

        // CB2: high = read, low = write.
        private void OnCb2Output(bool state)
        {
            if (state == _readMode)
            {
                return;
            }
            _readMode = state;
            _writeBitsLeft = 0;
            if (!state)
            {
                // The read circuit lets go of port A; the VIA drives it now.
                _via.SetPortAInput(0xFF);

                // The head starts to write. After a pause this is a new piece of work, and
                // the write-back notes what the image held before it.
                if (_sinceLastWrite >= WritePauseQuarterMicroseconds)
                {
                    _writeBack?.NoteWritingAfterAPause();
                }
                _sinceLastWrite = 0;
            }
            if (state && _disk != null)
            {
                // The head stopped writing: the read circuit starts fresh, and what was written
                // goes into the image now.
                _disk.CurrentTrackData.EndWrite();
                SaveCurrentTrack();
            }
        }

        // CA2: high lets byte-ready through to the SO pin.
        private void OnCa2Output(bool state)
        {
            _soEnabled = state;
        }

        private void OnPortARead(byte value)
        {
            SetByteReadyLatch(false);
            OnHeadByteRead?.Invoke(value);
        }

        private void OnPortAWrite(byte data, byte mask)
        {
            SetByteReadyLatch(false);
        }

        private void OnPortBRead(byte value)
        {
            SetByteReadyLatch(false);
        }

        // A byte passed the head: set the latch, pulse the SO pin when CA2 allows it, pulse CA1.
        private void SignalByteReady()
        {
            SetByteReadyLatch(true);
            if (_soEnabled)
            {
                _cpu.SetOverflow();
            }
            _via.SetCa1(true);
            _via.SetCa1(false);
        }

        private void SetByteReadyLatch(bool ready)
        {
            if (ready == _byteReadyLatch)
            {
                return;
            }
            _byteReadyLatch = ready;
            OnByteReadyLatchChanged?.Invoke(ready);
        }

        // What the drive program reads on port B: sync on bit 7 (0 = sync mark under the head,
        // never while writing), the write-protect sensor on bit 4, the rest pulled high.
        private void PresentPortB()
        {
            bool protectedLevel = _disk != null && _writeProtected;
            if (_diskChangeLeft > 0)
            {
                protectedLevel = !protectedLevel;
            }

            byte pb = PortBIdleInputs;
            if (!protectedLevel)
            {
                pb |= PortBWriteProtectSense;
            }
            bool sync = _disk != null && _motorOn && _readMode && _disk.CurrentTrackData.SyncFound;
            if (!sync)
            {
                pb |= PortBSync;
            }
            _via.SetPortBInput(pb);
        }

        // Passes the write-back's news of a new image file on to whoever listens to the drive.
        private void OnImageFileChanged(string leftAsItWas, string newFile)
        {
            ImageFileChanged?.Invoke(leftAsItWas, newFile);
        }

        // Puts the track under the head into the image when the head changed it.
        private void SaveCurrentTrack()
        {
            if (_disk != null && _writeBack != null)
            {
                _writeBack.SaveTrack(_disk.Side, _disk.CurrentTrack);
            }
        }
    }
}
