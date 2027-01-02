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
using FdcChipType = RetroCore.Chips.WesternDigital.Floppy.FD179X.ChipType;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// Raised when the NMI line of the Acorn 1770 circuit changes. The line follows
    /// the WD1770's INTRQ and DRQ outputs: either of them pulls it. The machine
    /// routes this straight to the 6502 NMI pin.
    /// </summary>
    /// <param name="asserted"><c>true</c> when the NMI line is active (a byte is ready or a command finished).</param>
    public delegate void BbcFloppyNmiHandler(bool asserted);

    /// <summary>
    /// The Acorn 1770 disc interface of the BBC Micro: the WD1770 floppy controller
    /// behind a write-only drive-control register, with the two interrupt outputs of
    /// the controller wired to the CPU's NMI.
    /// </summary>
    /// <remarks>
    /// <para><b>Why NMI, not DMA.</b> The BBC has no floppy DMA controller: the
    /// WD1770 raises DRQ once per data byte and the CPU's NMI handler copies that
    /// byte to/from memory. Both DRQ (data request) and INTRQ (command complete)
    /// are inverted and joined on the one NMI line (Service Manual, Model B+,
    /// section 5.5.2, page 21).</para>
    ///
    /// <para><b>Memory map</b> (the SHEILA dispatcher routes <c>$FE80-$FE9F</c> here;
    /// only the low 3 address bits are decoded, so the block repeats every 8 bytes):
    ///  - <c>$FE80-$FE83</c> — drive-control register. <b>Write-only.</b> A read gives
    ///    <c>0xFE</c>, NOT the written value; see <see cref="ReadByte"/>.
    ///  - <c>$FE84-$FE87</c> — WD1770 status/command, track, sector, data registers.</para>
    ///
    /// <para><b>Control register bits.</b> The register is a 74LS174, IC17 on the
    /// circuit drawing of the Model B+. The New Advanced User Guide, page 272, gives
    /// the same table:
    ///  - bit 0 — drive select 0.
    ///  - bit 1 — drive select 1.
    ///  - bit 2 — side select (set = side 1).
    ///  - bit 3 — density, the /DDEN pin of the WD1770 (clear = double density).
    ///  - bit 4 — goes to link S5, which is left open on the board, so it does nothing.
    ///  - bit 5 — the /MR pin of the WD1770 (clear = the controller is held in reset).
    ///    Not emulated: the controllers here keep running whatever this bit is.</para>
    ///
    /// <para><b>Master 128 note.</b> The Master's built-in 1770 lives at
    /// <c>$FE24/$FE28-$FE2B</c> with different control bits; a Master DFS build poking
    /// those addresses hits the Video ULA on a Model B and will not work here. Use a
    /// Model B Acorn DFS ROM (one that references <c>$FE84</c>).</para>
    ///
    /// <para><b>Side select.</b> The WD1770 (28-pin) has no side-select output of its
    /// own, so the board drives the head side from <c>$FE80</c> bit 2; this interface
    /// forwards it to the FDC via <see cref="WD17XXFDC.SetSide"/>, so double-sided
    /// images (<c>.dsd</c>, <c>.adl</c>) read AND write both sides.</para>
    /// </remarks>
    [Chip(8_000_000,
        Name = "BBC floppy controller",
        Description = "Floppy board of the BBC Micro: a WD1770 for each drive and one control register",
        Manufacturer = "Acorn",
        PartNumber = "WD1770")]
    [ChipRegisterMap(typeof(Bbc1770Register))]
    [ChipIndirectRegisterMap(typeof(Bbc1770WrittenRegister), RegionName = "Control")]
    public sealed class BbcAcorn1770Interface : ChipBase, IMemoryDevice, IWakeableDevice, IIndirectRegisterFile
    {
        /// <summary>Number of physical drives selectable via the control latch (drive 0 / drive 1).</summary>
        public const byte MaxDrives = 2;

        /// <summary>Base of the floppy window in SHEILA.</summary>
        public const uint WindowStart = 0xFE80;

        /// <summary>Top of the floppy window in SHEILA (inclusive).</summary>
        public const uint WindowEnd = 0xFE9F;

        // One WD1770 per physical drive; _currentDrive follows the control latch's
        // drive-select bit. Only the selected drive is clocked / addressed.
        private readonly WD17XXFDC[] _drives;
        private WD17XXFDC _currentDrive;

        private byte _controlLatch;     // last value written to $FE80 (write-only; reads return 0xFE)
        private bool _sideSelect;       // control-latch bit 2

        // Cached states of the two NMI sources and the resulting OR'd NMI line, so
        // OnNmi only fires on an actual transition (the 6502 NMI is edge-triggered).
        private bool _intrqLine;        // WD1770 INTRQ — command complete
        private bool _drqLine;          // WD1770 DRQ — one byte ready to move
        private bool _nmiLine;          // _intrqLine | _drqLine, last published value

        private ushort _memoryType;

        // Brings the selected controller up to the present clock; it sleeps between commands.
        private DeviceWake? _wake;

        /// <summary>
        /// Fires whenever the NMI line (<c>INTRQ</c> or <c>DRQ</c>) changes level.
        /// The machine wires this to the 6502 NMI so the handler can move each disc byte.
        /// </summary>
        public event BbcFloppyNmiHandler? OnNmi;

        /// <summary>Construct the Acorn 1770 interface with two WD1770 drives.</summary>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public BbcAcorn1770Interface(string name = "Acorn 1770 FDC")
        {
            Name = name;
            _drives = new WD17XXFDC[MaxDrives];
            for (byte i = 0; i < MaxDrives; i++)
            {
                _drives[i] = new WD17XXFDC(startPort: 0, length: 4, name: "WD1770-" + i.ToString(), chip: FdcChipType.WD1770);
                _drives[i].Reset();
                _drives[i].OnIrqtRequest += Drive_OnIrqtRequest;
                // The WD1770 has no READY input — the drive is always treated as ready.
                _drives[i].SetReady(true);
                // Accurate timing: the WD1770 paces /DRQ and /INTRQ in emulated time so
                // the BBC NMI handler (no DMA) reads one byte per /DRQ. The machine
                // advances the FDC by feeding emulated nanoseconds through Clock().
                _drives[i].TimingMode = FdcTimingMode.Accurate;
            }
            _currentDrive = _drives[0];
            Reset();
        }

        /// <summary>The currently-selected drive (from the control latch's drive-select bits).</summary>
        public int SelectedDrive { get; private set; }

        /// <summary>The currently-selected side: bit 2 of the control register, bit 4 on the Master.</summary>
        public bool SideSelected => _sideSelect;

        /// <summary>Get a drive's underlying WD1770 (for the machine's mount handlers).</summary>
        /// <param name="drive">Drive number 0..<see cref="MaxDrives"/>-1.</param>
        /// <returns>The WD1770, or <c>null</c> when out of range.</returns>
        public WD17XXFDC? GetDrive(byte drive)
        {
            // The caller may change the drive (a disc put in or taken out).
            _wake?.Invoke();
            return drive < MaxDrives ? _drives[drive] : null;
        }

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            // Power-on: reset both controllers, clear the latch + interrupt lines, and
            // select drive 0. The control latch is 0 at power-on, but reads of it still
            // return the floating-bus 0xFE (see ReadByte) — never this 0.
            for (byte i = 0; i < MaxDrives; i++)
            {
                _drives[i].Reset();
                _drives[i].SetDoubleDensity(true); // the bit is clear
            }
            _controlLatch = 0;
            _sideSelect = false;
            _intrqLine = false;
            _drqLine = false;
            _nmiLine = false;
            SelectedDrive = 0;
            _currentDrive = _drives[0];
        }

        // Tick / Clock advance only the SELECTED drive — the unselected one is idle
        // (motor off). Clock carries emulated nanoseconds; the machine feeds it once per
        // chip tick so the WD1770's Accurate-mode /DRQ + /INTRQ fire on real-time cadence.

        /// <inheritdoc/>
        public override void Tick() => _currentDrive.Tick();

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick) => _currentDrive.Clock(tick);

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// Between commands the selected controller only turns the disk, which is elapsed time.
        /// </summary>
        /// <returns>
        /// <see cref="IWakeableDevice.NoWorkUntilWoken"/> between commands, otherwise 0.
        /// </returns>
        public long ClocksUntilWork() => _currentDrive.IsIdle ? IWakeableDevice.NoWorkUntilWoken : 0;

        // ── IMemoryDevice ($FE80-$FE9F via SHEILA) ───────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => WindowStart;

        /// <inheritdoc/>
        public uint EndAddress => WindowEnd;

        /// <inheritdoc/>
        public uint Size => WindowEnd - WindowStart + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= WindowStart && address <= WindowEnd;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            // Low 3 bits decode the register: 0-3 = the write-only control latch,
            // 4-7 = the WD1770's command/status, track, sector, data registers.
            _wake?.Invoke();
            int reg = (int)(address & 0x07);
            // The control register ($FE80-$FE83) is WRITE-ONLY on the Acorn board (Service
            // Manual, Model B+, page 21). No document gives the value of a read; 0xFE is the
            // last byte the CPU took from the bus, the high byte of the address. The Acorn DFS
            // and ADFS ROMs read $FE80 to look for the board and take bits 0 and 1 both clear
            // for "no board": DFS then does not come up (no "Acorn DFS" banner, *DISC = Bad
            // command).
            return reg >= 4 ? _currentDrive.ReadPort((uint)(reg - 4)) : (byte)0xFE;
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            // Debug-safe mirror of ReadByte: same 0xFE for the write-only control latch,
            // and PeekPort (no side effects: does NOT clear the WD1770's /DRQ or status).
            int reg = (int)(address & 0x07);
            return reg >= 4 ? _currentDrive.PeekPort((uint)(reg - 4)) : (byte)0xFE;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            // reg 0-3 → drive-control latch; reg 4-7 → the addressed WD1770 register.
            int reg = (int)(address & 0x07);
            if (reg >= 4)
                _currentDrive.WritePort((uint)(reg - 4), value);
            else
                WriteControlLatch(value);
        }

        // ── Master 128 layout ($FE24 control + $FE28-$FE2B WD1770) ───────────────
        // The Master's built-in 1770 is wired differently from the Model B Acorn board:
        // a control register at $FE24 (different bits) and the WD1770 registers
        // at $FE28-$FE2B. The SHEILA dispatcher decodes those addresses and calls these
        // helpers; the underlying WD1770 chip + NMI wiring are shared with the Model B path.

        /// <summary>
        /// Write the Master's FDC control register (<c>$FE24</c>).
        /// </summary>
        /// <remarks>
        /// The register is a 74LS174, IC4 on sheet 2 of Acorn's drawing 0143,000. The New
        /// Advanced User Guide, page 273, gives the same table:
        ///  - bit 0 — drive select 0; bit 1 — drive select 1.
        ///  - bit 2 — the reset pin of the WD1770 (clear = held in reset). Not emulated.
        ///  - bit 3 — a third drive select, for which the parts are not fitted.
        ///  - bit 4 — side select (set = side 1).
        ///  - bit 5 — density, the /DDEN pin of the WD1770 (clear = double density).
        /// </remarks>
        /// <param name="value">The byte written to <c>$FE24</c>.</param>
        public void WriteMasterControl(byte value)
        {
            _wake?.Invoke();
            _controlLatch = value;
            BbcMaster1770ControlBits bits = (BbcMaster1770ControlBits)value;

            // With neither drive bit set no drive is selected. The one WD1770 of the real
            // machine keeps its registers then, so the last drive's controller stays current.
            int drive = SelectedDrive;
            if ((bits & BbcMaster1770ControlBits.Drive0) != 0) drive = 0;
            else if ((bits & BbcMaster1770ControlBits.Drive1) != 0) drive = 1;

            ApplyDriveLines(
                drive,
                side1: (bits & BbcMaster1770ControlBits.Side1) != 0,
                singleDensity: (bits & BbcMaster1770ControlBits.SingleDensity) != 0);
        }

        /// <summary>Read the Master's FDC control register (<c>$FE24</c>): gives the last written value.</summary>
        /// <remarks>
        /// The New Advanced User Guide, page 273, gives the register no read function, and on
        /// Acorn's drawing 0143,000 its outputs do not go back to the data bus. No document found
        /// for the value a read gives.
        /// </remarks>
        /// <returns>The control-register byte.</returns>
        public byte ReadMasterControl() => _controlLatch;

        /// <summary>Write a WD1770 register on the Master (<c>$FE28-$FE2B</c>).</summary>
        /// <param name="register">Register index 0-3 (command/status, track, sector, data).</param>
        /// <param name="value">The byte to write.</param>
        public void WriteMasterRegister(int register, byte value)
        {
            _wake?.Invoke();
            _currentDrive.WritePort((uint)(register & 0x03), value);
        }

        /// <summary>Read a WD1770 register on the Master (<c>$FE28-$FE2B</c>) — may clear /DRQ or status.</summary>
        /// <param name="register">Register index 0-3.</param>
        /// <returns>The register value.</returns>
        public byte ReadMasterRegister(int register)
        {
            _wake?.Invoke();
            return _currentDrive.ReadPort((uint)(register & 0x03));
        }

        /// <summary>Debug-safe read of a WD1770 register on the Master (no side effects).</summary>
        /// <param name="register">Register index 0-3.</param>
        /// <returns>The register value.</returns>
        public byte PeekMasterRegister(int register) => _currentDrive.PeekPort((uint)(register & 0x03));

        /// <summary>
        /// True when the controller is built into a BBC Master, whose control register has its bits in other places.
        /// </summary>
        public bool IsMasterLayout { get; set; }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            switch ((Bbc1770WrittenRegister)registerIndex)
            {
                case Bbc1770WrittenRegister.Control:
                    if (IsMasterLayout) throw new NotSupportedException("the Master has its own control register");
                    return _controlLatch;
                case Bbc1770WrittenRegister.MasterControl:
                    if (!IsMasterLayout) throw new NotSupportedException("only on the Master");
                    return _controlLatch;
                default: return 0;
            }
        }

        // ── Internals ────────────────────────────────────────────────────────────

        /// <summary>Decode a write to the control register at $FE80; the bits are listed at the top of this class.</summary>
        private void WriteControlLatch(byte value)
        {
            _controlLatch = value;
            Bbc1770ControlBits bits = (Bbc1770ControlBits)value;

            // Bit 0 selects drive 0 and bit 1 drive 1. A value with neither bit set selects no
            // drive on the board; here it leaves the controller of drive 0 to answer.
            ApplyDriveLines(
                (bits & Bbc1770ControlBits.Drive1) != 0 ? 1 : 0,
                side1: (bits & Bbc1770ControlBits.Side1) != 0,
                singleDensity: (bits & Bbc1770ControlBits.SingleDensity) != 0);
        }

        /// <summary>
        /// Put the outputs of the control register on the drive and the controller. The register
        /// has them on both machines; only the bit places differ.
        /// </summary>
        /// <param name="drive">The drive whose controller becomes the current one.</param>
        /// <param name="side1">True for the second side of the disc.</param>
        /// <param name="singleDensity">Level of the /DDEN pin: true = single density.</param>
        private void ApplyDriveLines(int drive, bool side1, bool singleDensity)
        {
            SelectedDrive = drive;
            _currentDrive = _drives[drive];

            // The 28-pin WD1770 has no side-select pin: the register drives the head side.
            // Passed on so that double-sided images (.dsd / .adl) read and write the right side.
            _sideSelect = side1;
            _currentDrive.SetSide(side1 ? 1 : 0);
            _currentDrive.SetDoubleDensity(!singleDensity);
        }

        /// <summary>Sink for the WD1770's INTRQ and DRQ edges; refreshes the merged NMI line.</summary>
        private void Drive_OnIrqtRequest(InterruptType it, bool value)
        {
            switch (it)
            {
                case InterruptType.Interrupt: _intrqLine = value; break;    // command complete
                case InterruptType.DataRequest: _drqLine = value; break;    // one byte ready
            }
            UpdateNmi();
        }

        /// <summary>Work out the NMI line from INTRQ and DRQ and raise <see cref="OnNmi"/> when it changes.</summary>
        private void UpdateNmi()
        {
            // INTRQ and DRQ are active high. Each goes through a gate with an open-collector
            // output, and the two outputs are joined on /NMI, so either one pulls the line
            // (Service Manual, Model B+, page 21; Advanced Reference Manual, page 119). Each DRQ
            // makes the NMI handler move one byte; INTRQ tells it the command finished. Only
            // level changes are passed on: the 6502 NMI is edge-triggered.
            bool pulled = _intrqLine || _drqLine;
            if (pulled != _nmiLine)
            {
                _nmiLine = pulled;
                OnNmi?.Invoke(pulled);
            }
        }
    }
}
