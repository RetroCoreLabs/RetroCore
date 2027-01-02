//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Machines.Dragon.Floppy
{
    /// <summary>
    /// The /NMI line of the cartridge connector changed.
    /// </summary>
    /// <param name="asserted">
    /// True when the cartridge pulls the line.
    /// </param>
    public delegate void DragonDosNmiHandler(bool asserted);

    /// <summary>
    /// The CART line of the cartridge connector changed; the computer's PIA turns it into FIRQ.
    /// </summary>
    /// <param name="asserted">
    /// True when the floppy chip asks for a byte.
    /// </param>
    public delegate void DragonDosFirqHandler(bool asserted);

    /// <summary>
    /// The electronics of the DragonDOS cartridge: a WD2797 floppy chip at $FF40 to $FF43 and a latch at $FF48 for
    /// drive, motor, density, write precompensation and NMI.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// "Circuit diagram for Dragon disc controller", redrawn for the National Dragon User Group from the original of
    /// 20 June 1983. IC numbers below are those of that drawing.
    /// <para><b>Addresses</b></para>
    /// Half of IC2 (74LS139) decodes P2 ($FF40 to $FF5F), A3 and R/W:
    ///  - A3 low: read and write strobes of the WD2797 (IC7). A2 is its chip select, active low, so the chip answers at
    ///    offsets 0 to 3 and nothing answers at 4 to 7.
    ///  - A3 high and a write: the clock of the latch IC1 (74LS174).
    ///  - A3 high and a read: an output of IC2 that goes nowhere.
    /// <para><b>Latch</b></para>
    /// D0 to D5; the reset line clears all six:
    ///  - D0 and D1: drive number, to the other half of IC2, whose four outputs are the drive select lines.
    ///  - D2: inverted it is the motor line of the drive cable and also the enable of that decoder, so with the motor
    ///    off no drive is selected at all.
    ///  - D3: /DDEN of the WD2797; 1 is single density.
    ///  - D4: ENP of the WD2797, write precompensation. A disk image holds no pulse positions, so it changes nothing.
    ///  - D5: together with INTRQ in a NAND gate (IC3) it drives /NMI.
    /// <para><b>Other lines</b></para>
    /// DRQ goes straight to CART, past the latch. READY is tied to +5 V, so the chip never sees a drive that is not
    /// ready. SSO, which the U bit of a command sets, is the side select line. The chip runs on 4 MHz divided by four.
    /// <para><b>Four chip objects for one chip</b></para>
    /// A <see cref="WD17XXFDC"/> is a chip together with one drive, and the cartridge has one chip and four drives.
    /// When the drive number changes the track, sector and data registers are therefore carried over to the chip object
    /// of the new drive.
    /// </remarks>
    [Chip(1_000_000,
        Name = "DragonDOS controller",
        Manufacturer = "Dragon Data",
        PartNumber = "DragonDOS",
        Description = "DragonDOS cartridge: WD2797 floppy chip and a control register for drive, motor and density")]
    [ChipRegisterMap(typeof(DragonDosRegister))]
    public sealed class DragonDosFloppyController : ChipBase, IMemoryDevice
    {
        private readonly uint _startAddress;
        private readonly uint _length;
        private readonly WD17XXFDC[] _drives = new WD17XXFDC[MaxDrives];

        // The outputs of the 74LS174.
        private byte _latch;
        private int _selectedDrive;

        // INTRQ of the floppy chip, and the two lines as last reported.
        private bool _intrq;
        private bool _nmi;
        private bool _drq;

        // Emulated time of the newest clock, for a drive object that was not clocked while it was idle or another was
        // selected.
        private long _nowNs;

        // The time the chip object of the selected drive was last brought to.
        private long _chipNs;

        // The chip object of the selected drive.
        private WD17XXFDC _chip;

        // Whether a drive object that is not selected may still have a command running.
        private bool _otherDriveRuns;

        /// <summary>
        /// Drives the decoder IC2 can select.
        /// </summary>
        public const byte MaxDrives = 4;

        // Offsets from $FF40. A3 chooses latch or chip, A2 is the chip select.
        private const uint LatchAddressBit = 0x08;
        private const uint ChipDeselectBit = 0x04;
        private const uint ChipRegisterMask = 0x03;

        // What a read gives where nothing drives the bus. CHOICE: the diagram shows no pull-up resistors; 0xFF is what
        // the rest of the machine uses for an open bus.
        private const byte OpenBus = 0xFF;

        /// <summary>
        /// Raised when the /NMI line changes: INTRQ of the floppy chip, let through by bit 5 of the latch.
        /// </summary>
        public event DragonDosNmiHandler? OnNmi;

        /// <summary>
        /// Raised when the CART line changes: DRQ of the floppy chip.
        /// </summary>
        public event DragonDosFirqHandler? OnFirq;

        /// <summary>
        /// Creates the controller with four empty drives, in the state after a reset.
        /// </summary>
        /// <param name="startAddress">
        /// Address of the first register.
        /// </param>
        /// <param name="length">
        /// Number of addresses the controller answers at.
        /// </param>
        /// <param name="name">
        /// Name shown in logs and in the user interface.
        /// </param>
        public DragonDosFloppyController(uint startAddress = 0xFF40, uint length = 9, string name = "DragonDOS-FDC")
        {
            _startAddress = startAddress;
            _length = length;
            Name = name;
            for (int i = 0; i < MaxDrives; i++)
            {
                WD17XXFDC chip = new WD17XXFDC(0, 4, "WD2797-" + (char)('0' + i), Chips.WesternDigital.Floppy.FD179X.ChipType.WD2797)
                {
                    TimingMode = FdcTimingMode.Accurate,
                    // A byte the processor does not take in time is lost and the command goes on, to end with LOST DATA
                    // (data sheet, READ SECTOR).
                    LosesBytesNotTaken = true,
                };
                chip.SetReady(true);
                chip.OnIrqtRequest += ChipLineChanged;
                _drives[i] = chip;
            }
            _chip = _drives[0];
            Reset();
        }

        /// <summary>
        /// Whether the floppy chip's INTRQ reaches the processor's NMI (bit 5 of the latch).
        /// </summary>
        public bool NmiEnabled => (_latch & (byte)DragonDosControlBits.NmiEnable) != 0;

        /// <summary>
        /// Whether the motor line is on (bit 2 of the latch). Off, no drive is selected.
        /// </summary>
        public bool MotorEnabled => (_latch & (byte)DragonDosControlBits.Motor) != 0;

        /// <summary>
        /// Drive number in the latch, 0 to 3.
        /// </summary>
        public int SelectedDrive => _selectedDrive;

        /// <summary>
        /// Whether commands take the time of a real drive (the default) or are done at once.
        /// </summary>
        public FdcTimingMode TimingMode
        {
            get => _drives[0].TimingMode;
            set
            {
                for (int i = 0; i < _drives.Length; i++) _drives[i].TimingMode = value;
            }
        }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _length - 1;

        /// <inheritdoc/>
        public uint Size => _length;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// The floppy chip object of one drive, for putting disks in and out.
        /// </summary>
        /// <param name="drive">
        /// Drive number, 0 to 3.
        /// </param>
        /// <returns>
        /// The chip object, or null when there is no such drive.
        /// </returns>
        public WD17XXFDC? GetDrive(byte drive) => drive < MaxDrives ? _drives[drive] : null;

        #region IMemoryDevice

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _startAddress < _length;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _startAddress;
            // CHOICE: the latch has no way back to the data bus. What a real read gives is not in any document;
            // the byte last written is given, which is also what a debugger wants to see.
            if ((offset & LatchAddressBit) != 0) return _latch;
            if ((offset & ChipDeselectBit) != 0) return OpenBus;

            return Chip().Read(offset & ChipRegisterMask);
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _startAddress;
            if ((offset & LatchAddressBit) != 0) return _latch;
            if ((offset & ChipDeselectBit) != 0) return OpenBus;
            return Chip().PeekPort(offset & ChipRegisterMask);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _startAddress;
            if ((offset & LatchAddressBit) != 0)
            {
                _latch = value;
                ApplyLatch();
                return;
            }
            if ((offset & ChipDeselectBit) != 0) return;
            Chip().Write(offset & ChipRegisterMask, value);
        }

        #endregion

        /// <summary>
        /// The reset line of the cartridge connector: it clears the latch and resets the floppy chip.
        /// </summary>
        public override void Reset()
        {
            _latch = 0;
            for (int i = 0; i < _drives.Length; i++) _drives[i].Reset();
            _intrq = false;
            ApplyLatch();
            SetDrq(false);
        }

        /// <summary>
        /// One clock without a time: passed on to the floppy chip.
        /// </summary>
        public override void Tick()
        {
            for (int i = 0; i < _drives.Length; i++) _drives[i].Tick();
        }

        /// <summary>
        /// Moves the floppy chip on to the time in <paramref name="tick"/>.
        /// </summary>
        /// <param name="tick">
        /// The clock, with the emulated time.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            _nowNs = tick.EmulatedNanoseconds;
            // An idle chip has nothing to do but turn the disk, and that is made up for at the next access: see Chip().
            if (!_chip.IsIdle)
            {
                _chipNs = _nowNs;
                _chip.Clock(in tick);
            }
            if (_otherDriveRuns) ClockOtherDrives(in tick);
        }

        // The chip object of the selected drive, brought up to the newest clock.
        private WD17XXFDC Chip()
        {
            if (_chipNs != _nowNs) CatchUp();
            return _chip;
        }

        private void CatchUp()
        {
            _chipNs = _nowNs;
            _chip.Clock(new SchedulerTick(_nowNs, 0));
        }

        // A drive that is not selected only has work left when the number was changed while its command was running.
        private void ClockOtherDrives(in SchedulerTick tick)
        {
            _otherDriveRuns = false;
            for (int i = 0; i < _drives.Length; i++)
            {
                if (i == _selectedDrive || _drives[i].IsIdle) continue;
                _drives[i].Clock(in tick);
                _otherDriveRuns = true;
            }
        }

        // Puts the outputs of the latch on the lines they go to.
        private void ApplyLatch()
        {
            int drive = _latch & (byte)DragonDosControlBits.Drive;
            if (drive != _selectedDrive) CarryRegistersTo(drive);

            bool doubleDensity = (_latch & (byte)DragonDosControlBits.SingleDensity) == 0;
            for (int i = 0; i < _drives.Length; i++)
            {
                _drives[i].SetDoubleDensity(doubleDensity);
                _drives[i].SetDrivePresent(MotorEnabled && i == _selectedDrive);
            }
            UpdateNmi();
        }

        // The registers belong to the one chip, not to the drive: see the remarks of the class.
        private void CarryRegistersTo(int drive)
        {
            WD17XXFDC from = _drives[_selectedDrive];
            WD17XXFDC to = _drives[drive];
            _selectedDrive = drive;
            if (!from.IsIdle) _otherDriveRuns = true;
            bool idle = to.IsIdle;
            _chip = to;
            CatchUp();
            if (!idle) return;
            for (uint register = (uint)DragonDosRegister.Track; register <= (uint)DragonDosRegister.Data; register++)
                to.Write(register, from.PeekPort(register));
        }

        // The lines are those of one chip, so what the drive object last used says is what they are: a status read or a
        // command lowers INTRQ also when it rose before the drive number was changed.
        private void ChipLineChanged(InterruptType line, bool level)
        {
            if (line == InterruptType.DataRequest)
            {
                SetDrq(level);
                return;
            }
            if (line != InterruptType.Interrupt) return;
            _intrq = level;
            UpdateNmi();
        }

        private void SetDrq(bool level)
        {
            if (level == _drq) return;
            _drq = level;
            OnFirq?.Invoke(level);
        }

        // IC3 pins 1 to 3: INTRQ NAND latch bit 5, through an open collector buffer to /NMI.
        private void UpdateNmi()
        {
            bool nmi = _intrq && NmiEnabled;
            if (nmi == _nmi) return;
            _nmi = nmi;
            OnNmi?.Invoke(nmi);
        }
    }
}
