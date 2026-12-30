//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The Apple Disk II 5.25" floppy controller card (slot 6 by convention). Its
    /// slot ROM is the REAL 341-0027 P5 boot PROM (supplied as a dump — never
    /// synthesised); the card hardware is emulated here.
    ///
    /// <para><b>Device I/O</b> ($C0E0-$C0EF for slot 6 — the 16 soft switches):</para>
    /// <list type="bullet">
    ///   <item><description>reg 0-7: stepper PHASE0-3 off/on (drives the head across half-tracks).</description></item>
    ///   <item><description>reg 8 / 9: drive motor off / on.</description></item>
    ///   <item><description>reg 10 / 11: select drive 1 / drive 2.</description></item>
    ///   <item><description>reg 12 ($C0EC): Q6L — shift; in read mode the sequencer builds the bytes off the turning disk.</description></item>
    ///   <item><description>reg 13 / 14 / 15: Q6H (load) / Q7L (read mode) / Q7H (write mode).</description></item>
    /// </list>
    ///
    /// <para><b>Read model</b>: every disk is read the way the hardware reads it, so a card needs
    /// the real 341-0028 P6 sequencer PROM (the second constructor) to hold a disk at all. A
    /// <c>.woz</c> bit-stream image is mounted with <see cref="MountWoz"/>; a sector image
    /// (<c>.dsk</c>, <c>.do</c>, <c>.po</c>) is first turned into the bits a drive leaves on the
    /// disk (<see cref="WozImage.FromSectorImage"/>) and then mounted the same way. The disk turns
    /// under the head one bit cell at a time (<see cref="DiskIIWozDrive"/>), the PROM's state
    /// machine (<see cref="DiskIISequencer"/>) is clocked twice per CPU cycle and builds the bytes
    /// from the read pulses, and every even address returns its data register. The sequencer is
    /// caught up to the CPU's cycle count on each card access, and it runs with an empty drive
    /// too. Every disk is write protected: writing is not modelled yet (Nuget/BUGS.md), and
    /// <c>.nib</c> images are not read.</para>
    ///
    /// <para>A card built with the boot ROM only (the first constructor) moves the head and the
    /// motor but cannot hold a disk; <see cref="MountDisk"/> and <see cref="MountWoz"/> refuse.</para>
    /// </summary>
    public sealed class DiskIICard : IAppleIICard
    {
        private const int QuarterTracks = DiskIIGcr.Tracks * 4;   // 140

        // The refusal when a disk is mounted on a card without the sequencer PROM.
        private const string NoSequencerMessage =
            "This Disk II card has no sequencer PROM (341-0028, the P6 chip), so it cannot read a disk.";

        private readonly byte[] _bootRom;   // real 341-0027 P5 ROM (256 bytes)

        // The real P6 sequencer, the CPU's cycle count and its clock. Null / 0 on a card built
        // without the P6 PROM, which then holds no disk.
        private readonly DiskIISequencer? _sequencer;
        private readonly CpuCycleSource? _cycles;
        private readonly int _cpuClockHz;

        // Mechanism state.
        private int _phases;        // bit n = PHASE n energized
        private int _quarterTrack;  // 0..139 (track = _quarterTrack / 4)
        private bool _motorOn;
        private int _drive;         // 0 = drive 1, 1 = drive 2
        private bool _q6, _q7;      // data-register latches

        // The mounted disk (null when none), the CPU cycle the sequencer has been run up to,
        // the cycle the motor was switched off (the platter turns on for one second after, as
        // the drive's own timer keeps the motor powered) and the last byte the CPU wrote to the
        // card, which stands for the data bus when the sequencer loads its register.
        private DiskIIWozDrive? _woz;
        private long _lastCycle;
        private long _motorOffCycle = long.MinValue / 2;
        private byte _busByte;

        /// <summary>
        /// Raised when the drive motor turns on or off — the host wires this to the drive "in use"
        /// lamp (lit while the motor spins, covering read and write, dark when idle).
        /// </summary>
        /// <param name="on"><c>true</c> when the motor is spinning.</param>
        public delegate void MotorChangedHandler(bool on);

        /// <summary>
        /// Gives the CPU's cycle count, so the sequencer can be run up to the moment of an access.
        /// </summary>
        /// <returns>
        /// The CPU cycles run so far.
        /// </returns>
        public delegate long CpuCycleSource();

        /// <summary>Fires on a motor on/off transition (not per disk access).</summary>
        public event MotorChangedHandler? MotorChanged;

        /// <summary>Construct the card with the real Disk II boot ROM.</summary>
        /// <param name="bootRom">The 256-byte 341-0027 P5 boot PROM dump.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="bootRom"/> is not 256 bytes.</exception>
        public DiskIICard(byte[] bootRom)
        {
            if (bootRom == null || bootRom.Length != 256)
                throw new ArgumentException("Disk II boot ROM must be exactly 256 bytes (341-0027).", nameof(bootRom));
            _bootRom = bootRom;
        }

        /// <summary>
        /// Constructs the card with the real boot ROM and the real sequencer PROM, so it can also
        /// read <c>.woz</c> bit-stream disks.
        /// </summary>
        /// <param name="bootRom">
        /// The 256-byte 341-0027 P5 boot PROM dump.
        /// </param>
        /// <param name="sequencerRom">
        /// The 256-byte 341-0028 P6 sequencer PROM dump.
        /// </param>
        /// <param name="cycles">
        /// The CPU's cycle count.
        /// </param>
        /// <param name="cpuClockHz">
        /// The CPU clock; the sequencer runs at twice it.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when either dump is not 256 bytes.
        /// </exception>
        public DiskIICard(byte[] bootRom, byte[] sequencerRom, CpuCycleSource cycles, int cpuClockHz)
            : this(bootRom)
        {
            if (cpuClockHz <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cpuClockHz));
            }
            _sequencer = new DiskIISequencer(sequencerRom);
            _cycles = cycles ?? throw new ArgumentNullException(nameof(cycles));
            _cpuClockHz = cpuClockHz;
            _lastCycle = cycles();
        }

        /// <inheritdoc/>
        public string Name => "Disk II Controller";

        /// <inheritdoc/>
        public byte[]? SlotRom => _bootRom;

        /// <inheritdoc/>
        public byte[]? ExpansionRom => null;

        /// <summary>Current physical track the head is over (0..34).</summary>
        public int Track => _quarterTrack / 4;

        /// <summary>Current half-track position (0..69).</summary>
        public int HalfTrack => _quarterTrack / 2;

        /// <summary>Current quarter-track position (0..139).</summary>
        public int QuarterTrack => _quarterTrack;

        /// <summary>True while the drive motor is spinning.</summary>
        public bool MotorOn => _motorOn;

        /// <summary>True when a disk image is mounted on drive 1.</summary>
        public bool HasDisk => _woz != null;

        /// <summary>
        /// True when the card holds the sequencer PROM, which every disk is read through.
        /// </summary>
        public bool HasSequencerRom => _sequencer != null;

        /// <summary>
        /// The mounted disk's drive, or null when none is mounted.
        /// </summary>
        public DiskIIWozDrive? WozDrive => _woz;

        /// <summary>
        /// The sequencer, or null on a card built without the P6 PROM.
        /// </summary>
        public DiskIISequencer? Sequencer => _sequencer;

        /// <summary>
        /// Mounts a 5.25" sector image on drive 1, write protected, as the disk it stands for.
        /// </summary>
        /// <remarks>
        /// The image (a <c>.dsk</c>/<c>.do</c> DOS-order image or a <c>.po</c> ProDOS-order image,
        /// both a flat 143,360-byte run of 16 x 256-byte sectors x 35 tracks) is turned into the
        /// bits a drive leaves on the disk by <see cref="WozImage.FromSectorImage"/>, then read
        /// through the sequencer like a <c>.woz</c> disk.
        /// </remarks>
        /// <param name="image">
        /// The raw sector-image bytes.
        /// </param>
        /// <param name="prodosOrder">
        /// True for ProDOS (<c>.po</c>) sector order; false for DOS 3.3 (<c>.dsk</c>/<c>.do</c>).
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the card was built without the sequencer PROM.
        /// </exception>
        /// <exception cref="System.IO.InvalidDataException">
        /// Thrown when the image is not 143,360 bytes.
        /// </exception>
        public void MountDisk(byte[] image, bool prodosOrder)
        {
            if (_sequencer == null)
            {
                throw new InvalidOperationException(NoSequencerMessage);
            }
            MountWoz(WozImage.FromSectorImage(image, prodosOrder));
        }

        /// <summary>
        /// Mounts a <c>.woz</c> bit-stream disk on drive 1, write protected.
        /// </summary>
        /// <param name="image">
        /// The parsed disk.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the card was built without the sequencer PROM.
        /// </exception>
        public void MountWoz(WozImage image)
        {
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }
            if (_sequencer == null || _cycles == null)
            {
                throw new InvalidOperationException(NoSequencerMessage);
            }
            // Run the sequencer up to now with the drive as it was, then put the disk in.
            CatchUp();
            _woz = new DiskIIWozDrive(image, _cpuClockHz);
            _woz.MoveHead(_quarterTrack);
        }

        /// <summary>
        /// Ejects the mounted image, leaving the drive empty.
        /// </summary>
        /// <remarks>
        /// <see cref="HasDisk"/> then reports <c>false</c>; the sequencer keeps running with no read
        /// pulses until another disk is mounted.
        /// </remarks>
        public void Eject()
        {
            if (_sequencer != null)
            {
                CatchUp();
            }
            _woz = null;
        }

        /// <inheritdoc/>
        public byte ReadIo(byte reg, byte openBus)
        {
            byte register = Access(reg, isWrite: false, 0);
            // Address line 0 low puts the data register on the bus.
            return (reg & 1) == 0 ? register : openBus;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The data register as the last access left it. A read runs the disk on to this moment and
        /// works a switch; a look does neither.
        /// </remarks>
        public byte PeekIo(byte reg) => _sequencer != null && (reg & 1) == 0 ? _sequencer.Register : (byte)0;

        /// <inheritdoc/>
        public void WriteIo(byte reg, byte value) => Access(reg, isWrite: true, value);

        /// <summary>
        /// The RESET line: motor off, all switches off. The head stays where it is, and DOS still knows from
        /// memory on which track that was.
        /// </summary>
        public void Reset()
        {
            _phases = 0;
            SetMotor(false);
            _drive = 0;
            _q6 = _q7 = false;
            _motorOffCycle = long.MinValue / 2;
            _busByte = 0;
            if (_sequencer != null && _cycles != null)
            {
                _sequencer.Reset();
                _lastCycle = _cycles();
            }
        }

        // Flip the motor and raise MotorChanged on a real transition only (so the host LED is driven
        // by status changes, not polled). Drives the "in use" lamp.
        private void SetMotor(bool on)
        {
            if (on == _motorOn) return;
            _motorOn = on;
            MotorChanged?.Invoke(on);
        }

        // Apply a soft-switch access and, on an even address, return the sequencer's data
        // register. Every access (read OR write) flips its switch.
        private byte Access(int reg, bool isWrite, byte value)
        {
            // Run the disk and the sequencer up to this access with the switches as they were,
            // then flip the switch.
            bool live = _sequencer != null;
            if (live)
            {
                CatchUp();
                if (isWrite)
                {
                    _busByte = value;
                }
            }

            switch (reg & 0x0F)
            {
                case 0: case 1: case 2: case 3:
                case 4: case 5: case 6: case 7:
                    SetPhase(reg >> 1, (reg & 1) != 0);
                    _woz?.MoveHead(_quarterTrack);
                    break;
                case 8:
                    if (_motorOn)
                    {
                        _motorOffCycle = _lastCycle;
                    }
                    SetMotor(false);
                    break;
                case 9: SetMotor(true); break;
                case 10: _drive = 0; break;
                case 11: _drive = 1; break;
                case 12: _q6 = false; break;   // Q6L — data shift
                case 13: _q6 = true; break;    // Q6H — load (write)
                case 14: _q7 = false; break;   // Q7L — read mode
                case 15: _q7 = true; break;    // Q7H — write mode
            }

            // Every even address puts the sequencer's data register on the bus. A card without
            // the sequencer PROM holds no disk, so there is nothing to read.
            if (live)
            {
                return !isWrite && (reg & 1) == 0 ? _sequencer!.Register : (byte)0;
            }
            return 0;
        }

        // Run the disk and the sequencer from the last cycle run up to the CPU's cycle count now,
        // two sequencer clocks per CPU cycle. A mounted disk turns while drive 1's motor is on, and
        // for one second after it is switched off; the rest of the clocks, and every clock with
        // the drive empty, run with no read pulse.
        private void CatchUp()
        {
            long now = _cycles!();
            if (now <= _lastCycle)
            {
                // The CPU's count starts again from 0 after a reset.
                _lastCycle = now;
                return;
            }
            long ticks = (now - _lastCycle) * 2;
            long spinTicks = 0;
            if (_drive == 0 && _woz != null)
            {
                if (_motorOn)
                {
                    spinTicks = ticks;
                }
                else
                {
                    long left = (_motorOffCycle + _cpuClockHz - _lastCycle) * 2;
                    spinTicks = left <= 0 ? 0 : left < ticks ? left : ticks;
                }
            }
            DiskIISequencer sequencer = _sequencer!;
            DiskIIWozDrive? drive = _woz;
            for (long i = 0; i < spinTicks; i++)
            {
                sequencer.Step(drive!.Clock(), _q6, _q7, true, _busByte);
            }
            StepWithoutPulse(ticks - spinTicks);
            _lastCycle = now;
        }

        // Clock the sequencer with the disk still: every input stays the same, so its next state
        // and register depend only on the present ones. There are 16 x 256 of those, so after
        // 4096 clocks it is inside a repeating cycle; measure the cycle and run only the part of
        // it that is left. The result is the same as clocking every one.
        private void StepWithoutPulse(long ticks)
        {
            DiskIISequencer sequencer = _sequencer!;
            const int Settle = 16 * 256;
            if (ticks <= 2 * Settle)
            {
                for (long i = 0; i < ticks; i++)
                {
                    sequencer.Step(false, _q6, _q7, true, _busByte);
                }
                return;
            }
            for (int i = 0; i < Settle; i++)
            {
                sequencer.Step(false, _q6, _q7, true, _busByte);
            }
            int state = sequencer.State;
            byte register = sequencer.Register;
            long length = 0;
            do
            {
                sequencer.Step(false, _q6, _q7, true, _busByte);
                length++;
            }
            while (sequencer.State != state || sequencer.Register != register);
            long left = (ticks - Settle - length) % length;
            for (long i = 0; i < left; i++)
            {
                sequencer.Step(false, _q6, _q7, true, _busByte);
            }
        }

        // Four magnets move the head, each a half track further than the one before, round and round. A
        // magnet pulls the head to its nearest place, two neighbours to half way between theirs. Two
        // opposite magnets cancel out, and one a whole track away pulls as much up as down.
        private void SetPhase(int phase, bool on)
        {
            if (on) _phases |= 1 << phase;
            else _phases &= ~(1 << phase);

            bool even = ((_phases >> 0) & 1) != ((_phases >> 2) & 1);    // one of 0 and 2 pulls
            bool odd = ((_phases >> 1) & 1) != ((_phases >> 3) & 1);     // one of 1 and 3 pulls
            if (!even && !odd) return;

            int place;      // in quarter tracks, 0 to 7
            int evenPlace = (_phases & 1) != 0 ? 0 : 4;
            int oddPlace = (_phases & 2) != 0 ? 2 : 6;
            if (!odd) place = evenPlace;
            else if (!even) place = oddPlace;
            else place = evenPlace == 0 && oddPlace == 6 ? 7 : (evenPlace + oddPlace) / 2;

            int way = (place - _quarterTrack) & 7;
            if (way == 4) return;
            _quarterTrack = Math.Clamp(_quarterTrack + (way > 4 ? way - 8 : way), 0, QuarterTracks - 1);
        }
    }
}
