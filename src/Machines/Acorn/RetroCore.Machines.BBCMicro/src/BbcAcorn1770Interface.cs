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
    /// Raised when the Acorn 1770 board's NMI line transitions. The line is the
    /// wired-OR of the WD1770's /INTRQ and /DRQ outputs (ungated). The machine
    /// routes this straight to the 6502 NMI pin.
    /// </summary>
    /// <param name="asserted"><c>true</c> when the NMI line is active (a byte is ready or a command finished).</param>
    public delegate void BbcFloppyNmiHandler(bool asserted);

    /// <summary>
    /// The Acorn 1770 disc interface for the BBC Micro Model B — a single WD1770
    /// floppy controller behind a write-only drive-control latch, with the FDC's
    /// data/command interrupt lines wired straight to the CPU's NMI.
    /// </summary>
    /// <remarks>
    /// <para><b>Why NMI, not DMA.</b> The BBC has no floppy DMA controller: the
    /// WD1770 raises /DRQ once per data byte and the CPU's NMI handler copies that
    /// byte to/from memory. So BOTH /DRQ (data request) and /INTRQ (command
    /// complete) are OR'd onto the single NMI line, UNGATED — there is no
    /// interrupt-enable bit on the Acorn board.</para>
    ///
    /// <para><b>Memory map</b> (the SHEILA dispatcher routes <c>$FE80-$FE9F</c> here;
    /// only the low 3 address bits are decoded, so the block repeats every 8 bytes):
    ///  - <c>$FE80-$FE83</c> — drive-control latch. <b>Write-only.</b> Reads return
    ///    the floating SHEILA bus (<c>0xFE</c>), NOT the latched value — DFS reads
    ///    <c>$FE80</c> to probe for the interface and rejects a non-<c>0xFE</c> result.
    ///  - <c>$FE84-$FE87</c> — WD1770 status/command, track, sector, data registers.</para>
    ///
    /// <para><b>Control-latch bits</b> (clean port of b-em <c>wd1770.c</c>, the
    /// <c>$FE80</c> case — the canonical Model B layout DFS 2.x drives):
    ///  - bit 1 — drive select (set = drive 1, clear = drive 0). Bit 0 is unused.
    ///  - bit 2 — side select.
    ///  - bit 3 — density (DDEN); double density when clear.
    /// There is deliberately NO bit-4 "interrupt enable" and NO bit-5 "master reset":
    /// an earlier version invented those and they silently killed the NMI / reset the
    /// FDC mid-command, hanging DFS.</para>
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
        private bool _intrqLine;        // WD1770 /INTRQ — command complete
        private bool _drqLine;          // WD1770 /DRQ — one byte ready to move
        private bool _nmiLine;          // _intrqLine | _drqLine, last published value

        private ushort _memoryType;

        // Brings the selected controller up to the present clock; it sleeps between commands.
        private DeviceWake? _wake;

        /// <summary>
        /// Fires whenever the NMI line (<c>/INTRQ | /DRQ</c>, ungated) changes level.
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

        /// <summary>The currently-selected side (control latch bit 2). Captured but not yet driven into the FDC (v1 single-sided only).</summary>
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
            // The control latch ($FE80-$FE83) is WRITE-ONLY on the Acorn board; reading
            // it returns the floating SHEILA bus = 0xFE (b-em wd1770_read default). DFS
            // reads $FE80 to detect the disc interface — returning the latched value (0x00)
            // instead made DFS conclude "no board" and silently refuse to initialise (no
            // "Acorn DFS" banner, *DISC = Bad command). 0xFE is what lets DFS come up.
            return reg >= 4 ? _currentDrive.ReadPort((uint)(reg - 4)) : (byte)0xFE;
        }

        /// <inheritdoc/>
        public byte PeekByte(uint address)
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
        // a READABLE control register at $FE24 (different bits) and the WD1770 registers
        // at $FE28-$FE2B. The SHEILA dispatcher decodes those addresses and calls these
        // helpers; the underlying WD1770 chip + NMI wiring are shared with the Model B path.

        /// <summary>
        /// Write the Master's FDC control register (<c>$FE24</c>): bit 0 = select drive 0,
        /// bit 1 = select drive 1, bit 4 = side select, bit 5 = density (set = single).
        /// (BeebEm <c>Disc1770.cpp</c> <c>WriteFDCControlReg</c>; the Master bit layout
        /// differs from the Model B <c>$FE80</c> latch.)
        /// </summary>
        /// <param name="value">The byte written to <c>$FE24</c>.</param>
        public void WriteMasterControl(byte value)
        {
            _wake?.Invoke();
            _controlLatch = value;

            // Drive select: bit 0 → drive 0, bit 1 → drive 1 (the MOS sets exactly one).
            if ((value & 0x01) != 0) SelectedDrive = 0;
            else if ((value & 0x02) != 0) SelectedDrive = 1;
            _currentDrive = _drives[SelectedDrive];

            _sideSelect = (value & 0x10) != 0;          // bit 4 = side select on the Master
            _currentDrive.SetSide(_sideSelect ? 1 : 0);
            _currentDrive.SetDoubleDensity((value & 0x20) == 0);

            // Switching the selected drive can change which /INTRQ + /DRQ feed the NMI.
            UpdateNmi();
        }

        /// <summary>Read the Master's FDC control register (<c>$FE24</c>) — unlike the Model B latch, it reads back the last written value.</summary>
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

        /// <summary>Decode a write to the Acorn drive-control latch at $FE80 (drive / side / density).</summary>
        private void WriteControlLatch(byte value)
        {
            _controlLatch = value;

            // Acorn 1770 disc-interface control register at $FE80 — the canonical Model B
            // layout DFS 2.x drives (clean port of b-em wd1770.c, the $FE80 case):
            //   bit 1 = drive select (set = drive 1, clear = drive 0); bit 0 is unused
            //   bit 2 = side select (set = side 1, clear = side 0)
            //   bit 3 = density (DDEN): double density when CLEAR
            // The board has NO interrupt-enable bit and NO software-reset bit. An earlier
            // version invented bit 4 "interrupt enable" and bit 5 "master reset", which
            // silently killed the NMI / reset the FDC mid-command and HUNG DFS — the
            // WD1770 /INTRQ and /DRQ are wired STRAIGHT to the NMI, ungated (see UpdateNmi).
            SelectedDrive = (value & 0x02) != 0 ? 1 : 0;
            _currentDrive = _drives[SelectedDrive];
            _sideSelect = (value & 0x04) != 0;

            // The 28-pin WD1770 has no side-select pin of its own: the Acorn board drives
            // the head side from $FE80 bit 2 (b-em wd1770.c: curside = (ctrl & 4) ? 1 : 0).
            // Forward it so double-sided images (.dsd / .adl) read + write the right side.
            _currentDrive.SetSide(_sideSelect ? 1 : 0);
            _currentDrive.SetDoubleDensity((value & 0x08) == 0);

            // Switching the selected drive can change which /INTRQ + /DRQ feed the NMI.
            UpdateNmi();
        }

        /// <summary>Sink for the selected WD1770's /INTRQ and /DRQ edges; refreshes the merged NMI line.</summary>
        private void Drive_OnIrqtRequest(InterruptType it, bool value)
        {
            if (it == InterruptType.Interrupt) _intrqLine = value;        // command complete
            else if (it == InterruptType.DataRequest) _drqLine = value;   // one byte ready
            UpdateNmi();
        }

        /// <summary>Recompute the NMI line from /INTRQ | /DRQ and raise <see cref="OnNmi"/> on a transition.</summary>
        private void UpdateNmi()
        {
            // The BBC has no floppy DMA: BOTH /INTRQ (command complete) and /DRQ (data
            // request) are wired straight to the CPU NMI — UNGATED (b-em: nmi = INTRQ bit
            // | DRQ bit). Each /DRQ edge makes the NMI handler move one byte; the /INTRQ
            // edge tells it the transfer finished. Only publish actual level changes — the
            // 6502 NMI is edge-triggered, so re-asserting an already-high line is a no-op.
            bool nmi = _intrqLine || _drqLine;
            if (nmi == _nmiLine) return;
            _nmiLine = nmi;
            OnNmi?.Invoke(nmi);
        }
    }
}
