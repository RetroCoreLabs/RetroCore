//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Paths;
using RetroCore.Buses.IEC;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.SystemBus;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>Diagnostic delegate: the drive 6502 PC before an executed instruction.</summary>
    /// <param name="pc">The program counter about to execute.</param>
    public delegate void DriveStepObserved(ushort pc);

    /// <summary>
    /// Low-level-emulated (LLE) Commodore 1571 disk-drive board — Phases 1-3.
    /// </summary>
    /// <remarks>
    /// This is the genuine drive computer running the real 32 KB 1571 ROM: an
    /// MOS 6502 + two MOS 6522 VIAs on the drive's OWN <see cref="SystemBus.SystemBus"/>,
    /// composed through <see cref="MachineBuilder"/>. Phase 1 brings the board up far
    /// enough to run its power-on self-test to the idle / IEC-wait loop; it is NOT yet a
    /// full drive (no GCR/MFM read, no IEC bus seat, no WD1770, no CP/M). Those land in
    /// later phases of the LLE workstream (see
    /// <c>src/docs/architecture/lle-1571-drive-plan.md</c>).
    ///
    /// <para><b>Verified 1571 memory map</b> (clean-room — behaviour only, never copied):</para>
    /// <para>
    /// - $0000          : zero page — RAM indexed by <c>address &amp; 0xFF</c>.
    /// - $0001-$07FF    : 2 KB drive RAM — masked <c>address &amp; 0x7FF</c>.
    /// - $0800-$0FFF    : a MIRROR of the same 2 KB RAM (<c>0x08..0x10</c> maps back to
    ///   the base RAM with the same <c>&amp; 0x7FF</c> mask).
    /// - $1800-$1BFF    : VIA1 (6522) — the IEC serial-port side (ATN / CLK / DATA).
    /// - $1C00-$1FFF    : VIA2 (6522) — the disk-controller side (head step / motor / byte-ready).
    /// - $2000-$2FFF    : WD1770 FDC (the MFM side). A genuine <see cref="WD17XXFDC"/> (WD1770
    ///   variant) is seated here through <see cref="Wd1770MemoryWindow"/> (the four registers
    ///   STATUS/COMMAND, TRACK, SECTOR, DATA mirror every 4 bytes across the page, exactly as the
    ///   real drive's address decode). It runs in <see cref="FdcTimingMode.Accurate"/> so the BUSY
    ///   status bit (bit 0) genuinely PULSES — set the instant a command is written, then cleared a
    ///   modelled time later. The 1571 ROM depends on that pulse: after issuing a WD1770 command it
    ///   spins waiting for BUSY to SET (the command-latched loop at $8859), then later spins waiting
    ///   for BUSY to CLEAR (the command-complete loop at $8866). With the region left unmapped the
    ///   status floated to $FF (bit 0 permanently set) and the $8866 loop never exited, hanging the
    ///   drive during the C128 CP/M hand-back so the CCP `A>` prompt was never reached. (Verified vs
    ///   the reference 1571 drive memory map, which maps the WD1770 read/store handler over pages
    ///   $20-$2F with a 2-bit register mask, and whose status register returns BUSY = bit 0 — cited
    ///   behaviourally, never copied.) The bulk CP/M image itself still loads over the GCR read head
    ///   / burst path; this WD1770 serves the ROM's control/positioning + BUSY handshake.
    /// - $4000-$7FFF    : the 1571's 6526 CIA (fast-serial burst side; the 6526 decodes the low
    ///   4 bits, so it mirrors every 16 bytes across the whole 16 KB window). It is mapped as a
    ///   quiescent chip — even the SLOW (standard) serial LOAD needs it present, because the 1571
    ///   ROM's IRQ dispatcher reads the CIA's ICR at $400D FIRST (<c>LDA $400D / AND #$08</c>) to
    ///   decide whether the CIA is the interrupt source. Left unmapped, $400D floated to $FF, bit 3
    ///   read as set on every IRQ, and the dispatcher was permanently hijacked into phantom-CIA
    ///   handling — it never cleared the VIA1 ATN/serial IRQ, so the byte handshake deadlocked.
    ///   A real (reset, idle) 6526 returns ICR = $00, so the dispatcher correctly falls through to
    ///   the VIA serial service. (Correction to the provisional plan map: the $4000 device on the
    ///   real 1571 is a CIA, NOT a third VIA.) The full fast-serial burst use of this CIA is Phase 4.
    /// - $8000-$FFFF    : the 32 KB 1571 ROM. The drive's reset vector lives at $FFFC/$FFFD in
    ///   this ROM (the genuine 310654-05 image vectors to $EAA0).
    /// </para>
    ///
    /// <para>Each VIA's <c>Tick()</c> is owned by a <see cref="DeviceScheduler"/> (HARD RULE #0
    /// — chips are never hand-ticked); the scheduler is pumped once per drive CPU cycle from
    /// <see cref="Step"/>. The WD1770 and CIA are deliberately not wired in Phase 1.</para>
    ///
    /// <para><b>Phase 3 — IEC bus seat (VIA1 ↔ wired-OR <see cref="IECBus"/>).</b> This board is an
    /// <see cref="IECDevice"/>: attach it to a machine's shared bus with
    /// <see cref="IECBus.AddDevice"/> and the C64/C128 KERNAL's bit-banged serial protocol is
    /// answered by the genuine 1571 ROM running on this board — no HLE handshake FSM. VIA1's
    /// parallel port is the IEC serial port; the bit map is verified clean-room against the reference
    /// drive model (the Port-B read bit layout) and the reference bus model (the ATN→CA1 edge + the
    /// ATN-acknowledge gate):</para>
    /// <para>
    /// VIA1 Port B (read_prb): bit0 = DATA IN, bit1 = DATA OUT, bit2 = CLK IN, bit3 = CLK OUT,
    /// bit4 = ATNA (ATN-acknowledge OUT), bits5-6 = device-number jumpers (00=#8…11=#11),
    /// bit7 = ATN IN. The input bits are active-low on the wire: the drive reads
    /// <c>(drv_port ^ 0x85)</c> so a bus line pulled low (asserted) reads as a 1 on the
    /// corresponding IN pin. CA1 = ATN IN: an ATN edge on the bus drives CA1 so the ROM's
    /// ATN-service IRQ fires (the drive jumps to its ATN handler at $E85B/$E853 on the genuine
    /// image). The hardware ATN-acknowledge logic pulls DATA low whenever the incoming ATN and
    /// the drive's ATNA latch disagree (<c>DATA OUT = (drive pulls DATA) OR (ATN XOR ATNA)</c>),
    /// so an un-serviced ATN auto-holds DATA until the ROM matches ATNA to ATN. The device number
    /// comes from the jumper bits (default #8).</para>
    /// <para>The board is clocked on the bus through <see cref="Tick"/> (<see cref="NeedsClock"/>
    /// is <c>true</c>): the host calls <see cref="IECBus.Clock()"/> once per host CPU cycle, and the
    /// drive advances its own ~1 MHz 6502 by one cycle of budget per tick — so the two CPUs run in
    /// lockstep and the serial handshake interleaves bit-for-bit, exactly as on real hardware.</para>
    ///
    /// <para>The 1571 ROM is Commodore copyright and is NOT shipped. It is resolved from the
    /// drive media folder <c>&lt;RetroCore root&gt;/Drives/1571/ROMs</c>; see
    /// <see cref="ResolveRomBytes"/>. (There is no per-drive home helper on
    /// <see cref="RetroCorePaths"/> yet — only per-machine homes exist — so this mirrors the
    /// machine-home pattern with a <c>Drives/1571</c> folder under the same root.)</para>
    /// </remarks>
    public sealed class Lle1571Drive : IECDevice
    {
        // ── Memory-map constants (verified above against the clean-room reference model) ──

        /// <summary>Size of the drive's static RAM (2 KB), mirrored once at $0800.</summary>
        private const int DriveRamSize = 0x0800;

        /// <summary>First address of the 2 KB RAM (zero page + stack live here).</summary>
        private const uint RamBase = 0x0000;

        /// <summary>Last address of the primary 2 KB RAM region.</summary>
        private const uint RamEnd = 0x07FF;

        /// <summary>First address of the 2 KB RAM mirror ($0800-$0FFF).</summary>
        private const uint RamMirrorBase = 0x0800;

        /// <summary>Last address of the 2 KB RAM mirror.</summary>
        private const uint RamMirrorEnd = 0x0FFF;

        /// <summary>VIA1 register window base — the IEC serial-port side.</summary>
        private const uint Via1Base = 0x1800;

        /// <summary>VIA1 register window end ($1800-$1BFF; the 6522 decodes the low 4 bits).</summary>
        private const uint Via1End = 0x1BFF;

        /// <summary>VIA2 register window base — the disk-controller side.</summary>
        private const uint Via2Base = 0x1C00;

        /// <summary>VIA2 register window end ($1C00-$1FFF; the 6522 decodes the low 4 bits).</summary>
        private const uint Via2End = 0x1FFF;

        /// <summary>WD1770 FDC register base — the MFM side ($2000; four registers mirrored to $2FFF).</summary>
        private const uint FdcBase = 0x2000;

        /// <summary>
        /// Minimum time (ns) the WD1770 holds BUSY for a Type I command, so the 1571 ROM's post-command
        /// BUSY poll observes it (see the FDC construction). ~4 ms models the WD177x command-startup /
        /// head-load settle window and comfortably exceeds the ~6 µs gap between the ROM's command write
        /// and its BUSY poll, while still clearing quickly enough not to stall the boot.
        /// </summary>
        private const long Wd1770Type1BusyHoldNs = 4_000_000;

        /// <summary>6526 CIA register window base — the fast-serial (burst) side.</summary>
        private const uint CiaBase = 0x4000;

        /// <summary>6526 CIA register window end ($4000-$7FFF; the 6526 decodes the low 4 bits, mirrored).</summary>
        private const uint CiaEnd = 0x7FFF;

        /// <summary>First address of the 32 KB 1571 ROM.</summary>
        private const uint RomBase = 0x8000;

        /// <summary>Last address of the 32 KB 1571 ROM.</summary>
        private const uint RomEnd = 0xFFFF;

        /// <summary>Size of the 1571 ROM image (32 KB).</summary>
        private const int RomSize = 0x8000;

        // ── ROM resolution constants ──

        /// <summary>Drive-family folder under <c>&lt;root&gt;/Drives</c> for the 1571 media + ROMs.</summary>
        private const string DriveFolder = "1571";

        /// <summary>Subfolder under the drive home that holds the firmware images.</summary>
        private const string RomsSubfolder = "ROMs";

        /// <summary>Genuine 1571 ROM filenames, tried in order (NTSC 310654-05, then the 1571CR).</summary>
        private static readonly string[] RomFilenames =
        {
            "1571-rom.310654-05.bin",
            "1571cr-rom.318047-02.bin",
        };

        // ── VIA1 ($1800) IEC serial-port bit map (verified clean-room against the reference drive
        //    model's Port-B read bit layout and the reference bus model's port update — behaviour
        //    only, never copied) ──
        //
        //   Bit 7 | ATN IN
        //   Bit 6 | device-number jumper (bit 1)
        //   Bit 5 | device-number jumper (bit 0)   (00 = #8, 01 = #9, 10 = #10, 11 = #11)
        //   Bit 4 | ATNA   (ATN-acknowledge OUT)
        //   Bit 3 | CLOCK OUT
        //   Bit 2 | CLOCK IN
        //   Bit 1 | DATA OUT
        //   Bit 0 | DATA IN
        //
        // The drive ROM treats the IN pins as active-LOW on the wire: the reference reads (drv_port ^ 0x85)
        // so a bus line that is ASSERTED (pulled low) reads back as a 1 on its IN pin. We therefore
        // present the PB input byte as "input bit = 1 ⇔ that line is asserted on the wired-OR bus".
        // The OUT pins (DATA OUT / CLK OUT / ATNA) are active-HIGH in the ROM's register view: the
        // 7406/7407 open-collector inverter on the real board turns a written 1 into a line pulled
        // low. So the drive's bus contribution is computed from the ORB output bits directly.

        /// <summary>VIA1 PB0 — DATA IN (input; 1 = DATA asserted on the bus).</summary>
        private const byte Pb0DataIn = 0x01;

        /// <summary>VIA1 PB1 — DATA OUT (output; 1 = drive pulls DATA low).</summary>
        private const byte Pb1DataOut = 0x02;

        /// <summary>VIA1 PB2 — CLK IN (input; 1 = CLK asserted on the bus).</summary>
        private const byte Pb2ClkIn = 0x04;

        /// <summary>VIA1 PB3 — CLK OUT (output; 1 = drive pulls CLK low).</summary>
        private const byte Pb3ClkOut = 0x08;

        /// <summary>VIA1 PB4 — ATNA, ATN-acknowledge (output; XOR'd with ATN IN gates the DATA auto-pull).</summary>
        private const byte Pb4Atna = 0x10;

        /// <summary>VIA1 PB5-6 — device-number jumpers (00 = #8 … 11 = #11).</summary>
        private const byte Pb56DeviceJumpers = 0x60;

        /// <summary>VIA1 PB7 — ATN IN (input; 1 = ATN asserted on the bus).</summary>
        private const byte Pb7AtnIn = 0x80;

        /// <summary>Default IEC device number when the jumper argument is omitted (drive #8).</summary>
        public const int DefaultDeviceNumber = 8;

        /// <summary>Lowest valid 1571 device number (jumpers 00).</summary>
        private const int MinDeviceNumber = 8;

        /// <summary>Highest valid 1571 device number (jumpers 11).</summary>
        private const int MaxDeviceNumber = 11;

        // ── Board ──

        private readonly SystemBus.SystemBus _bus;
        private readonly CpuMOS6502 _cpu;
        private readonly MOS6522VIA _via1;
        private readonly MOS6522VIA _via2;
        private readonly MOS6526 _cia;
        private readonly WD17XXFDC _fdc;
        private readonly Wd1770MemoryWindow _fdcWindow;
        private readonly DeviceScheduler _scheduler;

        private readonly byte[] _ram;
        private readonly byte[] _rom;
        private readonly bool _hasRom;

        // ── Read head / media (Phase 2) ──

        /// <summary>
        /// The mounted GCR disk, or <c>null</c> when the drive is empty. The read head rotates
        /// over <see cref="GcrDisk.CurrentTrackData"/>; the stepper (VIA2 PB0-1) moves the head
        /// between tracks. Phase 2 is read-only.
        /// </summary>
        private GcrDisk? _disk;

        /// <summary>
        /// Number of GCR bits the read head advances per drive CPU cycle, scaled by 1024 for
        /// fixed-point accumulation. The 1541/1571 outer-zone cell rate is ~250 kbit/s and the
        /// drive CPU runs at ~1 MHz, so ≈ 0.25 bit/cycle → the head produces one GCR byte roughly
        /// every 32 cycles, which is the cadence the ROM's <c>BVC *</c> read loop expects. (Inner
        /// speed zones run faster; this single-rate model is the deterministic "simple rotation"
        /// approximation — enough for a stock-ROM sector read, not for copy-protection timing.)
        /// </summary>
        private const int BitsPerCycleQ10 = 256;   // 0.25 bit/cycle × 1024

        /// <summary>Fixed-point (Q10) accumulator of fractional bits owed to the head.</summary>
        private int _bitAccumulatorQ10;

        /// <summary>Drive motor state (VIA2 PB2). The head only rotates while the motor is on.</summary>
        private bool _motorOn;

        /// <summary>
        /// Last stepper phase written to VIA2 PB0-1. A change of ±1 (mod 4) steps the head one
        /// half-track in the corresponding direction — the 1541/1571 two-bit Gray-ish stepper.
        /// </summary>
        private int _stepperPhase;

        /// <summary>
        /// Read/write mode from VIA2 PCR CB2 (bit 5 of PCR via CB2 manual-output): true = reading.
        /// Phase 2 is read-only, so this is informational; the head always reads.
        /// </summary>
        private bool _readMode = true;

        /// <summary>Latched IRQ-line state of VIA1 (the IEC side) — wired-OR with VIA2 onto /IRQ.</summary>
        private bool _via1Irq;

        /// <summary>Latched IRQ-line state of VIA2 (the disk side) — wired-OR with VIA1 onto /IRQ.</summary>
        private bool _via2Irq;

        /// <summary>Latched IRQ-line state of the 6526 CIA (burst side) — wired-OR with the VIAs onto /IRQ.</summary>
        private bool _ciaIrq;

        // ── Fast-serial (burst) contribution (Phase 4): the 6526 CIA's serial port pins ──
        // The C128 fast serial puts the data bit on the IEC DATA line (CIA SP pin) and the fast
        // clock on the IEC SRQ line (CIA CNT pin). These fast-serial pins are open-collector DIRECT
        // (NO inverter, UNLIKE the VIA1 slow lines): a LOW on the chip pin pulls the bus line low
        // (asserted), the idle HIGH releases it. (Empirically confirmed: the VIA1 "high = assert"
        // convention left SRQ/DATA stuck asserted at idle and froze the bus.)

        /// <summary>Last DATA contribution from the CIA SP output pin (true = pulling DATA low).</summary>
        private bool _ciaSpPullsData;

        /// <summary>Last SRQ contribution from the CIA CNT output pin (true = pulling SRQ low).</summary>
        private bool _ciaCntPullsSrq;

        /// <summary>Last VIA1 wired-OR contribution (DATA/CLK + ATN-ack), OR'd with the CIA's for the bus.</summary>
        private IECLine _via1Lines;

        /// <summary>
        /// Fast-serial DIRECTION (the 1571 "SER DIR" line on VIA1 Port A bit 1; clean-room reference =
        /// VIA Port-A bit 1). 1 = the drive TALKS burst (its CIA SP/CNT pins DRIVE the bus
        /// SRQ/DATA, and its CIA SP/CNT INPUT pins are forced high so the bus does not clock the shift
        /// register); 0 = the drive LISTENS (CIA inputs follow the bus, outputs do not drive). The
        /// 1571 ROM owns this line — honouring it is what stops the C128's idle fast-serial chatter
        /// from spuriously clocking the drive CIA during boot.
        /// </summary>
        private bool _serDir;

        /// <summary>
        /// Opt-in for the Phase-4 fast-serial (burst) wiring: when true the 6526 CIA's SP/CNT pins
        /// drive the bus DATA/SRQ and the bus levels are presented onto the CIA's SP/CNT/FLAG inputs.
        /// Default OFF — the burst path is still being brought up and (found empirically) perturbs a
        /// C128's boot when the drive is seated, so it must not affect the working slow-serial path
        /// until burst is complete. The burst test/harness sets this true.
        /// </summary>
        public bool BurstWiringEnabled { get; set; }

        /// <summary>
        /// Opt-in: when true the burst RECEIVE side is whole-byte (CIA-to-CIA) — the 6526's SP/CNT input
        /// pins are NOT clocked from the wired-OR bus (that bit-level receive is the proven collision with
        /// the slow ATN command handshake on the shared DATA line); the received byte arrives instead via
        /// <see cref="MOS6526.DeliverFastSerialByte"/> on the peer CIA's SDR write. The bit-level SEND
        /// (driving bus DATA/SRQ) stays on so the C128's slow-DATA capability detection still works.
        /// Requires <see cref="BurstWiringEnabled"/>. Default OFF.
        /// </summary>
        public bool BurstReceiveWholeByte { get; set; }

        /// <summary>
        /// Drive-CPU clock multiplier relative to the host φ2 (1 MHz) tick. 1 = ~1 MHz (default, 1541-like
        /// 1:1 lockstep); 2 = ~2 MHz — the speed the real 1571 runs at during C128 burst fast-serial (and
        /// 1571 native MFM). The C128 burst handshake is a relative-timing dance, so the drive must run at
        /// the same 2 MHz the real 1571 uses or its responses fall outside the C128's handshake windows.
        /// </summary>
        public int ClockMultiplier { get; set; } = 1;

        // ── IEC bus seat (Phase 3) ──

        /// <summary>The two device-number jumper bits (0..3) presented on VIA1 PB5-6, derived from the device number.</summary>
        private readonly byte _deviceJumperBits;

        /// <summary>
        /// Last ATN-IN state the drive saw on the bus, so <see cref="OnBusChanged"/> can detect the
        /// ATN edge that the reference bus model turns into a VIA1 CA1 signal.
        /// </summary>
        private bool _atnInPrev;

        /// <summary>
        /// Cycle budget for the host-clocked <see cref="Tick"/>: +1 per host cycle, debited by the
        /// drive instruction's cycle count, so the drive averages one drive cycle per host cycle
        /// (the 1:1 φ2 lockstep between the two ~1 MHz CPUs).
        /// </summary>
        private int _cycleBudget;

        /// <summary>
        /// Construct a 1571 drive board, auto-resolving the genuine ROM from the drive media
        /// folder. When no real ROM is found an inert all-$00 placeholder is used so the board
        /// still constructs (wiring tests pass); <see cref="HasRom"/> is then <c>false</c>.
        /// The drive answers to the default IEC device number (#8).
        /// </summary>
        public Lle1571Drive()
            : this(ResolveRomBytes(), DefaultDeviceNumber)
        {
        }

        /// <summary>
        /// Construct a 1571 drive board with the supplied ROM image (or a placeholder), answering
        /// to the default IEC device number (#8).
        /// </summary>
        /// <param name="romImage">
        /// The 32 KB 1571 ROM, or <c>null</c> for an inert all-$00 placeholder. An image of the
        /// wrong size is rejected in favour of the placeholder (a wrong-size drop must not brick
        /// construction). When a real image is supplied <see cref="HasRom"/> is <c>true</c>.
        /// </param>
        public Lle1571Drive(byte[]? romImage)
            : this(romImage, DefaultDeviceNumber)
        {
        }

        /// <summary>
        /// Construct a 1571 drive board with the supplied ROM image (or a placeholder) at a given
        /// IEC device number. The number is presented to the drive ROM through the VIA1 PB5-6
        /// jumper bits, exactly as the real board's address-select switches do.
        /// </summary>
        /// <param name="romImage">
        /// The 32 KB 1571 ROM, or <c>null</c> for an inert all-$00 placeholder. An image of the
        /// wrong size is rejected in favour of the placeholder (a wrong-size drop must not brick
        /// construction). When a real image is supplied <see cref="HasRom"/> is <c>true</c>.
        /// </param>
        /// <param name="deviceNumber">
        /// IEC device number (8..11). The 1571's address jumpers only span #8-#11; a value outside
        /// that range is clamped into it (the hardware jumpers physically cannot encode anything else).
        /// </param>
        public Lle1571Drive(byte[]? romImage, int deviceNumber)
            : base(ClampDeviceNumber(deviceNumber))
        {
            // Encode the device number into the two jumper bits the ROM reads on VIA1 PB5-6.
            // Device 8 → jumpers 00, 9 → 01, 10 → 10, 11 → 11 (PB5 = bit0, PB6 = bit1).
            int clamped = ClampDeviceNumber(deviceNumber);
            _deviceJumperBits = (byte)(((clamped - MinDeviceNumber) << 5) & Pb56DeviceJumpers);

            // The drive RAM (2 KB) is backed by one array shared between the $0000 region and
            // its $0800 mirror, so a write through either alias is visible at the other —
            // exactly the reference "&0x7FF" mask behaviour.
            _ram = new byte[DriveRamSize];

            _hasRom = romImage != null && romImage.Length == RomSize;
            _rom = new byte[RomSize];
            if (_hasRom)
            {
                Array.Copy(romImage!, _rom, RomSize);
            }

            // ── Drive chips ──
            _via1 = new MOS6522VIA("1571-VIA1-IEC");
            _via1.SetAddressRange(Via1Base, Via1End);
            _via2 = new MOS6522VIA("1571-VIA2-DISK");
            _via2.SetAddressRange(Via2Base, Via2End);
            // The 1571's 6526 CIA (fast-serial / burst side). It MUST be present even for the slow
            // serial LOAD: the ROM's IRQ dispatcher polls the CIA's ICR ($400D) first to decide the
            // interrupt source — an unmapped (floating $FF) ICR reads bit-3 set on every IRQ and
            // hijacks the dispatcher away from the VIA serial service (deadlock). A reset/idle 6526
            // returns ICR = $00, so the dispatcher correctly falls through to the VIA path.
            _cia = new MOS6526("1571-CIA-BURST");
            _cia.SetAddressRange(CiaBase, CiaEnd);

            // The 1571's WD1770 FDC (the MFM side), seated on the drive bus at $2000-$2FFF through
            // Wd1770MemoryWindow (the four registers mirror every 4 bytes across the page, matching the
            // real drive's decode). Constructed based at $2000 with its four registers, as the WD1770
            // variant. It MUST run in Accurate timing so the BUSY status bit genuinely pulses (set on a
            // command write, cleared a modelled time later): the 1571 ROM issues a WD1770 command and then
            // spins for BUSY-SET (loop at $8859) and later BUSY-CLEAR (loop at $8866); an Instant-timing
            // controller that completes before the poll would hang the wait-for-SET loop, and an unmapped
            // region (floating $FF, BUSY permanently set) hangs the wait-for-CLEAR loop — which is exactly
            // what blocked the C128 CP/M hand-back to the CCP `A>` prompt.
            _fdc = new WD17XXFDC((ushort)FdcBase, 4, "1571-WD1770", ChipType.WD1770);
            _fdc.TimingMode = FdcTimingMode.Accurate;
            // The 1571 ROM POLLS the WD1770 BUSY bit right after issuing a command: it does an in-place
            // SEEK (command $18, head-load bit set, head already parked so 0 step pulses) and then spins
            // waiting for BUSY to SET (drive ROM loop at $8859). A pure step*rate model returns 0 ns for a
            // 0-step, no-verify seek, so BUSY would clear on the very next scheduler tick — before the ROM
            // reaches its poll — and the wait-for-BUSY-set loop hangs. Floor the Type I completion at the
            // WD177x command-startup / head-load-settle minimum so BUSY stays observable, then clears a
            // realistic moment later (letting the ROM's subsequent wait-for-BUSY-clear loop at $8866 also
            // exit). ~4 ms mirrors the reference drive's post-command settling window. This floor is opt-in
            // (default 0) so no other WD17XX machine is affected.
            _fdc.MinType1BusyHoldNs = Wd1770Type1BusyHoldNs;
            // The drive slot may carry a GCR .d64 (no MFM data). Let the empty/GCR drive still complete
            // Type-I (RESTORE/SEEK/STEP) commands so BUSY pulses and clears cleanly — matching real
            // hardware, where those positioning commands finish regardless of the disk's encoding.
            _fdc.SetAllowEmptyDrivePresent(true);
            _fdcWindow = new Wd1770MemoryWindow(_fdc, "1571-WD1770-window");

            // ── Drive internal bus (composed via MachineBuilder, per the GOLDEN RULE) ──
            // RAM as two fast-path regions over one shared byte[] (primary + mirror); the two
            // VIAs + the 6526 CIA as memory-mapped chips. ROM is installed as a read-only overlay
            // over the top 32 KB (there is no RAM underneath it on the 1571, but an overlay is the
            // simplest read-only window the builder offers and matches how machines map ROM).
            _bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    .Ram(RamBase, RamEnd, _ram, "1571-RAM")
                    .Ram(RamMirrorBase, RamMirrorEnd, _ram, "1571-RAM-mirror")
                    .Chip(_via1, "1571-VIA1")
                    .Chip(_via2, "1571-VIA2")
                    .Chip(_cia, "1571-CIA")
                    .Chip(_fdcWindow, "1571-WD1770")
                .Build();

            // ROM read-only overlay at $8000-$FFFF (enabled = always present).
            _bus.InstallOverlay(RomBase, RomEnd, _rom, readOnly: true, "1571-ROM", enabled: true);

            // ── Drive CPU ──
            _cpu = new CpuMOS6502(_bus);

            // ── VIA scheduling ──
            // The two 6522s are phase-2-clocked at the drive CPU rate (~1 MHz), so each ticks
            // once per drive CPU cycle. The scheduler OWNS Tick() (HARD RULE #0); Step() pumps
            // it. Clock speed is the 1571's ~1 MHz drive CPU (only the ratio matters here).
            _scheduler = new DeviceScheduler(1_000_000.0);
            _scheduler.RegisterDeviceByInterval(_via1, 1, "1571-VIA1");
            _scheduler.RegisterDeviceByInterval(_via2, 1, "1571-VIA2");
            _scheduler.RegisterDeviceByInterval(_cia, 1, "1571-CIA");
            // The WD1770 is scheduled directly (NOT the memory window): its Accurate-timing BUSY
            // completion advances from the emulated nanoseconds carried by Clock(in SchedulerTick),
            // so BUSY clears at the modelled command-completion time as the drive CPU runs.
            _scheduler.RegisterDeviceByInterval(_fdc, 1, "1571-WD1770");

            // ── VIA2 disk-controller port wiring (Phase 2 read head) ──
            // Port B carries motor (PB2), stepper (PB0-1) and density/zone (PB5-6) on writes; the
            // guest reads SYNC (PB7, active-low) and write-protect (PB4) back as inputs. CB2 (via
            // PCR) selects read vs write. Port A is the parallel GCR data byte from the head.
            // Verified clean-room against the reference disk-controller VIA model (Port-B store/read,
            // Port-A read, CB2 set) — behaviour only, never copied.
            _via2.OnPortBOutput += OnVia2PortBOutput;
            _via2.OnCb2Output += OnVia2Cb2Output;
            // 2 MHz GCR read: a read of the disk-controller VIA's Port A (the head data port) FORCES
            // byte-ready while the drive CPU is in 2 MHz "acceleration" mode (clean-room reference model).
            _via2.OnPortARead += OnVia2PortARead;

            // ── VIA1 IEC serial-port wiring (Phase 3) ──
            // The drive ROM bit-bangs ATN-ack / CLK / DATA on VIA1 Port B; every ORB write must
            // recompute what the drive pulls low on the shared wired-OR bus. OnPortBOutput fires on
            // every ORB write (and the ROM rewrites ORB for every bit edge), so it is the right hook
            // to re-derive the bus contribution. The (ATN & ATNA) hardware DATA auto-pull is folded
            // into RecomputeIecOutput so an un-serviced ATN holds DATA exactly as on real hardware.
            _via1.OnPortBOutput += OnVia1PortBOutput;

            // ── VIA IRQ → drive CPU IRQ (open-collector wired-OR) ──
            // Both 6522 IRQ outputs are tied together to the 6502 /IRQ pin on the real board. The
            // 1541/1571 disk-controller read loop is IRQ-driven: VIA2 Timer 1 fires the controller
            // routine that services the job queue and clocks the head. We OR the two VIA IRQ lines
            // and drive the level-sensitive 6502 IRQ accordingly. Without this the ROM's controller
            // IRQ never runs and no job-queue read can happen.
            _via1.OnInterruptChanged += OnVia1Irq;
            _via2.OnInterruptChanged += OnVia2Irq;
            // The 6526 CIA's /IRQ is tied to the same wired-OR /IRQ pin. A quiescent CIA never
            // asserts it, but wiring it keeps the open-collector model complete for Phase 4 (burst).
            _cia.OnInterruptChanged += OnCiaIrq;

            // ── Fast-serial (burst) pins: CIA SP ↔ IEC DATA, CIA CNT ↔ IEC SRQ (Phase 4) ──
            // The drive's 6526 drives the fast clock (CNT→SRQ) and the data bit (SP→DATA) when it
            // talks burst, and senses them when it listens. The output pins fold into the drive's
            // wired-OR contribution alongside the VIA1 slow lines; the bus levels are presented onto
            // the CIA input pins in PresentBusToChips.
            _cia.OnSpOutput += OnCiaSpOutput;
            _cia.OnCntOutput += OnCiaCntOutput;

            // VIA1 Port A bit 1 = "SER DIR", the fast-serial direction line (clean-room reference =
            // VIA Port-A bit 1). It gates whether the drive's CIA talks (drives SRQ/DATA, inputs
            // forced high) or listens (inputs follow the bus). The 1571 ROM toggles it around a burst.
            _via1.OnPortAOutput += OnVia1PortAOutput;

            Reset();
        }

        /// <summary>Whether a genuine 32 KB 1571 ROM is loaded (false = running on an inert placeholder).</summary>
        public bool HasRom => _hasRom;

        /// <summary>The drive CPU's current program counter (diagnostic).</summary>
        public ushort ProgramCounter => _cpu.Registers.State.PC;

        /// <summary>The drive CPU core (diagnostic / test access).</summary>
        public CpuMOS6502 Cpu => _cpu;

        /// <summary>Diagnostic: raised with the drive 6502 PC immediately before each executed instruction.</summary>
        public event DriveStepObserved? OnDriveStep;

        /// <summary>
        /// Diagnostic: raised with the recovered GCR byte VALUE each time the drive ROM reads the head
        /// data port ($1C01) — i.e. every byte the read job actually consumes off the disk surface. Lets
        /// a test capture the raw GCR byte stream the ROM sees (sync $FF marks, headers, data) to tell
        /// "read job ran but find-sector failed" from "read job never ran". Read <see cref="CurrentTrack"/>
        /// at fire time to bucket by track. Null/zero-cost when unused.
        /// </summary>
        public event DriveStepObserved? OnHeadByteRead;

        /// <summary>
        /// The drive's internal system bus (diagnostic / test access). Named <c>DriveBus</c> to
        /// avoid colliding with <see cref="IECDevice.Bus"/> (the shared IEC bus the drive is seated on).
        /// </summary>
        public SystemBus.SystemBus DriveBus => _bus;

        /// <summary>VIA1 — the IEC serial-port-side 6522 (diagnostic / test access).</summary>
        public MOS6522VIA Via1 => _via1;

        /// <summary>VIA2 — the disk-controller-side 6522 (diagnostic / test access).</summary>
        public MOS6522VIA Via2 => _via2;

        /// <summary>The 6526 CIA — the fast-serial / burst-side chip at $4000 (diagnostic / test access).</summary>
        public MOS6526 Cia => _cia;

        /// <summary>The WD1770 FDC — the MFM side at $2000-$2FFF (diagnostic / test access, e.g. its command trace).</summary>
        public WD17XXFDC Fdc => _fdc;

        /// <summary>
        /// The drive's current fast-serial (burst) contribution to the wired-OR IEC bus — the DATA/SRQ
        /// lines the 6526 CIA's SP/CNT pins are pulling low through the SER-DIR gate (only asserted
        /// while the drive is the TALKER, <see cref="SerDir"/> = true). Mirrors the gating in
        /// <c>CombineAndSetOutput</c>. Diagnostic only: lets a burst trace see whether the drive's own
        /// fast path is pulling DATA/SRQ during a phase it should be passively RECEIVING (e.g.
        /// corrupting its own slow command reception). <see cref="IECLine.None"/> when not talking.
        /// </summary>
        public IECLine FastSerialContribution
        {
            get
            {
                IECLine lines = IECLine.None;
                bool talking = BurstWiringEnabled && _serDir;
                if (talking && _ciaSpPullsData) { lines |= IECLine.Data; }
                if (talking && _ciaCntPullsSrq) { lines |= IECLine.Srq; }
                return lines;
            }
        }

        /// <summary>
        /// The drive's fast-serial direction line (SER DIR = VIA1 $1800 Port A bit 1): true = TALK
        /// (the CIA drives the fast DATA/SRQ lines), false = LISTEN (the CIA
        /// inputs follow the bus). Diagnostic / test access.
        /// </summary>
        public bool SerDir => _serDir;

        /// <summary>
        /// True when the drive CPU has halted (executed a JAM / illegal-stop), which on the
        /// real ROM never happens during normal operation — a useful "the board derailed"
        /// signal for tests.
        /// </summary>
        public bool IsHalted =>
            (_cpu.Registers.State.stopMode & (StopMode.STOP | StopMode.HALT | StopMode.CRASHED)) != 0;

        /// <summary>Read a byte from the drive's view of memory (honours RAM mirror + ROM overlay).</summary>
        /// <param name="address">Address in the drive's 16-bit space.</param>
        /// <returns>The byte the drive CPU would see.</returns>
        public byte Peek(uint address) => _bus.ReadMemory(address & 0xFFFF);

        /// <summary>Write a byte into the drive's view of memory (ROM overlay is read-only).</summary>
        /// <param name="address">Address in the drive's 16-bit space.</param>
        /// <param name="value">Value to write.</param>
        public void Poke(uint address, byte value) => _bus.WriteMemory(address & 0xFFFF, value);

        /// <summary>
        /// Hard-reset the drive board: reset both VIAs, reset the drive CPU, then raise RESET so
        /// the next <see cref="Step"/> services it and fetches the reset vector from $FFFC/$FFFD
        /// in the 1571 ROM. Mirrors the C64 machine's reset ordering (reset CPU first to clear
        /// latches, then raise RESET so it survives to the first executed step).
        /// </summary>
        /// <remarks>
        /// This overrides <see cref="IECDevice.Reset"/> (which releases the device's bus lines), so
        /// the base behaviour is preserved by going through <see cref="ReleaseAllBusLines"/> after
        /// the board reset — a reset drive must not keep holding CLK/DATA on the shared bus.
        /// </remarks>
        public override void Reset()
        {
            _via1.Reset();
            _via2.Reset();
            _cia.Reset();
            _fdc.Reset();
            _scheduler.ResetScheduling();
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);
            _bitAccumulatorQ10 = 0;
            _cycleBudget = 0;
            // Motor / stepper / mode are driven by the ROM via VIA2; the reset of the VIA clears
            // its port latches, so re-derive our shadow copies as "off / read".
            _motorOn = false;
            _readMode = true;
            // VIA Reset() de-asserts both IRQ lines; clear our shadow copies + the CPU /IRQ so a
            // stale assertion from before the reset cannot survive.
            _via1Irq = false;
            _via2Irq = false;
            _ciaIrq = false;
            _ciaSpPullsData = false;
            _ciaCntPullsSrq = false;
            _via1Lines = IECLine.None;
            _serDir = false;   // VIA1 PA resets to 0 → fast-serial direction = listen
            _cpu.ClearInterrupt(IrqType.IRQ);
            // IEC bus seat: release every line we were pulling and re-read ATN from the bus so the
            // next ATN edge is detected cleanly (the base IECDevice.Reset releases the lines too).
            _atnInPrev = false;
            ReleaseAllBusLines();
            // Seed VIA1's Port B input image with the static device-number jumpers + idle bus levels,
            // so the ROM reads the correct address jumpers even before the first bus edge arrives
            // (a freshly-added device that pulls nothing does not trigger an OnBusChanged callback).
            PresentBusToVia1();
        }

        /// <summary>The mounted GCR disk, or <c>null</c> when the drive is empty (diagnostic / test access).</summary>
        public GcrDisk? Disk => _disk;

        /// <summary>Whether the drive motor is currently spinning (driven by the ROM via VIA2 PB2).</summary>
        public bool MotorOn => _motorOn;

        /// <summary>Whether the head is in read mode (VIA2 CB2); Phase 2 is read-only so this is diagnostic.</summary>
        public bool ReadMode => _readMode;

        /// <summary>The head's current 1-based track, or 0 when no disk is mounted (diagnostic).</summary>
        public int CurrentTrack => _disk?.CurrentTrack ?? 0;

        /// <summary>The CBM directory track (18) — where the 1571 ROM parks the head and where it
        /// assumes the head sits at power-on (its current-track variable ZP $22 = $12 = 18).</summary>
        private const int DirectoryTrack = 18;

        /// <summary>
        /// Mount a GCR disk into the drive. The head is parked on the directory track (18), which is
        /// where the genuine 1571 ROM assumes the head sits at power-on (its cached current-track
        /// variable, ZP $22, is initialised to track 18) — the ROM trusts that cache and does NOT
        /// bump/recalibrate before a read, so the physical head MUST start there or the very first
        /// directory read targets the wrong physical track and never finds its sector header.
        /// Mounting <c>null</c> ejects. Phase 2 is read-only.
        /// </summary>
        /// <param name="disk">The GCR disk to mount, or <c>null</c> to eject.</param>
        public void MountDisk(GcrDisk? disk)
        {
            _disk = disk;
            // Park on the directory track to match the ROM's power-on current-track assumption.
            // Guard against a tiny image with fewer tracks (the .d64 the 1571 uses always has ≥35).
            if (disk != null)
            {
                int parkTrack = disk.TrackCount >= DirectoryTrack ? DirectoryTrack : disk.TrackCount;
                disk.SeekTrack(parkTrack);
            }
            _bitAccumulatorQ10 = 0;
        }

        /// <summary>
        /// Mount a CBM <c>.d64</c> image, converting it to GCR tracks. Convenience wrapper over
        /// <see cref="GcrDisk.FromCbmImage"/> + <see cref="MountDisk(GcrDisk)"/>.
        /// </summary>
        /// <param name="image">The parsed CBM disk image.</param>
        public void MountD64(CbmDiskImage image)
        {
            MountDisk(GcrDisk.FromCbmImage(image));
        }

        /// <summary>
        /// Run exactly one drive CPU instruction and advance the scheduled VIAs by the cycles it
        /// consumed (one scheduler tick per drive CPU cycle), then rotate the read head by the
        /// matching number of GCR bits — pulsing the CPU SO pin and updating VIA2 Port A / PB7 on
        /// each completed byte (the BYTE READY handshake the read loop waits on).
        /// </summary>
        /// <returns>The number of drive CPU cycles the instruction (or serviced interrupt) consumed.</returns>
        public int Step()
        {
            // The 6502 /IRQ pin is LEVEL-sensitive: it must be re-sampled before every instruction.
            // The CPU core clears its IRQ latch when it services an interrupt (edge-style), so after
            // an RTI the line would stay low on real hardware whenever a VIA is still asserting — we
            // must therefore re-apply the wired-OR of both VIA IRQ outputs on each step. Without this
            // a level interrupt that is asserted-and-held (the VIA1 CA1 ATN flag, which the ROM clears
            // only inside its handler) is serviced exactly once and then lost, so the ROM's ATN
            // service never re-enters and the drive stalls in its idle loop. Re-driving the level here
            // keeps /IRQ asserted until the ROM actually clears the VIA flag.
            ReapplyCpuIrqLevel();

            OnDriveStep?.Invoke(_cpu.Registers.State.PC);   // diagnostic; null/zero-cost when unused
            int cycles = _cpu.ExecuteOne();
            for (int c = 0; c < cycles; c++)
            {
                _scheduler.ProcessTick();
            }
            AdvanceReadHead(cycles);
            return cycles;
        }

        // ── Read-head rotation + VIA2 handshake (Phase 2) ──

        /// <summary>
        /// Rotate the read head forward by the number of GCR bits corresponding to
        /// <paramref name="cpuCycles"/> drive-CPU cycles (only while the motor is on and a disk is
        /// mounted). Each completed GCR byte latches into VIA2 Port A, updates the SYNC line on
        /// PB7, and pulses the 6502 SO pin via <see cref="CpuMOS6502.SetOverflow"/> + the VIA's
        /// CA1 byte-ready handshake — exactly the wiring the clean-room reference disk VIA models.
        /// </summary>
        /// <param name="cpuCycles">Drive-CPU cycles consumed by the instruction just retired.</param>
        private void AdvanceReadHead(int cpuCycles)
        {
            DiagAdvanceCalls++;   // diagnostic
            if (_disk == null || !_motorOn)
            {
                DiagAdvanceCallsMotorOff++;   // diagnostic: head not rotating (motor off / no disk)
                return;
            }

            GcrTrack track = _disk.CurrentTrackData;

            // Accumulate fractional bits (Q10 fixed point) owed for these cycles. The disk spins at a
            // constant real RPM, so the GCR bit rate is per-real-time, NOT per-CPU-cycle: when the CPU is
            // at 2 MHz (ClockMultiplier=2) twice as many drive cycles elapse per real microsecond, so the
            // head must advance at HALF the bits-per-drive-cycle to keep its real-time rate constant (the
            // clean-room reference rescales the rotation when the drive flips 1↔2 MHz).
            //
            // PRECISION: divide by ClockMultiplier at the OUTPUT (denominator = 1024·mult), carrying the
            // FULL remainder, instead of integer-dividing the per-instruction product (which truncated
            // ~0.5 bit each call and, over a 256-byte sector's thousands of calls, drifted the GCR bit
            // alignment until the sector decode failed — the burst boot-sector/file read returning garbage).
            _bitAccumulatorQ10 += cpuCycles * BitsPerCycleQ10;
            int denom = 1024 * ClockMultiplier;
            int bits = _bitAccumulatorQ10 / denom;
            _bitAccumulatorQ10 -= bits * denom;
            DiagBitsAdvanced += bits;                                  // diagnostic
            if (bits > DiagMaxBitsPerCall) { DiagMaxBitsPerCall = bits; }   // diagnostic: batch-skip detector

            // BYTE READY is clock-INDEPENDENT (clean-room reference): it fires on the 8-bit boundary and
            // is cleared by a data-port read, at BOTH 1 MHz and 2 MHz. The disk keeps spinning in real
            // time (the rate divide above scales the head per real microsecond); the CPU polls byte-ready
            // (SO/CA1 + the VIA1 PA7 flip-flop) and reads each byte once. (Earlier we suppressed the
            // automatic SO at 2 MHz; the reference does not.)
            const bool deliverByteReady = true;
            for (int i = 0; i < bits; i++)
            {
                track.AdvanceBits(1);
                if (track.ByteReady)
                {
                    track.TakeByteReadyEdge();

                    // Present the recovered GCR byte on VIA2 Port A input pins (at ANY clock, so the data
                    // port always shows the latest byte the head has rotated under). The guest reads
                    // (DDRA AND ORA) OR (NOT DDRA AND PortAInput); the 1541/1571 DOS sets DDRA=0 when reading.
                    _via2.SetPortAInput(track.LastByte);

                    // Assert the byte-ready flip-flop: VIA1 Port A bit 7 LOW (the 2 MHz burst read loop
                    // polls $180F bit7). It is cleared (PA7 high) when the CPU reads $1C01 — see
                    // OnVia2PortARead. This drives byte-ready at ANY clock.
                    _via1.SetPortAInput(Via1ByteReadyLow);

                    // The SO pin (V flag) + VIA2 CA1 latch are the byte-ready path the 1 MHz read loop uses
                    // (BVC/BVS); driven at all clocks (the 2 MHz burst loop ignores it and polls VIA1 PA7).
                    if (deliverByteReady)
                    {
                        _cpu.SetOverflow();
                        _via2.SetCa1(true);
                        _via2.SetCa1(false);
                    }
                }
            }

            // SYNC line: VIA2 PB7 is 0 when a sync mark is under the head, 1 otherwise. Write-
            // protect senses on PB4 (1 = not protected; Phase 2 media is always writable in
            // principle, but read-only in practice). Preserve the other input bits as 1 (the
            // reference "| 0x6f" pull-ups for unused input bits).
            byte pb = 0x6F;                       // bits 0-3,5,6 pulled high (unused as inputs)
            pb |= 0x10;                           // PB4 write-protect sense = 1 (not protected)
            pb |= (byte)(track.SyncFound ? 0x00 : 0x80); // PB7 = 0 when sync found, else 1
            if (track.SyncFound) { DiagSyncPresentedCalls++; }   // diagnostic: PB7=0 presented to the ROM
            _via2.SetPortBInput(pb);
        }

        // ── Diagnostic counters (read by burst/CP/M traces; null-cost otherwise) ──
        /// <summary>Diagnostic: total <see cref="AdvanceReadHead"/> calls.</summary>
        public long DiagAdvanceCalls;
        /// <summary>Diagnostic: <see cref="AdvanceReadHead"/> calls that early-returned (motor off / no disk).</summary>
        public long DiagAdvanceCallsMotorOff;
        /// <summary>Diagnostic: total GCR bits the head advanced.</summary>
        public long DiagBitsAdvanced;
        /// <summary>Diagnostic: most bits advanced in a single call (batch-skip detector).</summary>
        public int DiagMaxBitsPerCall;
        /// <summary>Diagnostic: calls that presented PB7=0 (a sync mark) to the ROM.</summary>
        public long DiagSyncPresentedCalls;

        /// <summary>
        /// VIA2 Port A read handler — reading the head data port ($1C01) clears the GCR byte-ready
        /// flip-flop. The 2 MHz burst read loop polls the byte-ready on VIA1 Port A bit 7 ($180F bit7,
        /// active-LOW: 0 = a byte is waiting) rather than the SO pin; once it reads the byte from $1C01
        /// the flip-flop is cleared, so PA7 goes HIGH (no byte) until the head rotates the next one under
        /// (<see cref="AdvanceReadHead"/> drops it LOW again). This mirrors the hardware byte-ready FF and
        /// works at any clock; the SO/CA1 signal is the parallel path the 1 MHz loop uses.
        /// </summary>
        /// <param name="value">The byte the read returned (unused — the value is already on the port).</param>
        private void OnVia2PortARead(byte value)
        {
            _via1.SetPortAInput(Via1ByteReadyHigh);   // byte consumed → PA7 high (not ready)
            OnHeadByteRead?.Invoke(value);   // diagnostic: the GCR byte value the ROM just consumed
        }

        // VIA1 Port A input images for the GCR byte-ready FF on bit 7 (active-LOW). Bits 0-6 are the
        // drive's own output pins (SER DIR / 1-2 MHz / ATN OUT), whose input pins are ignored on read, so
        // they are left high here; only bit 7 carries the byte-ready signal the 2 MHz read loop polls.
        private const byte Via1ByteReadyHigh = 0xFF;   // bit7 = 1 → no byte waiting
        private const byte Via1ByteReadyLow = 0x7F;    // bit7 = 0 → a GCR byte is ready to read

        /// <summary>
        /// VIA2 Port B output handler — decodes motor (PB2), stepper (PB0-1) and density/zone
        /// (PB5-6) the drive ROM writes. A change of the 2-bit stepper phase by ±1 (mod 4) moves
        /// the head one half-track in that direction (the 1541/1571 stepper-coil model).
        /// </summary>
        /// <param name="data">The ORB value written.</param>
        /// <param name="ddr">The DDRB mask (set bits = output pins) — informational.</param>
        private void OnVia2PortBOutput(byte data, byte ddr)
        {
            _motorOn = (data & 0x04) != 0;        // PB2 = motor on

            int newPhase = data & 0x03;           // PB0-1 = stepper coil selection
            if (_disk != null && _motorOn)
            {
                int delta = (newPhase - _stepperPhase) & 0x03;
                if (delta == 1)
                {
                    _disk.StepHalfTracks(+1);     // step toward higher track numbers
                }
                else if (delta == 3)
                {
                    _disk.StepHalfTracks(-1);     // step toward the rim (−1 mod 4)
                }
                // delta 0 = no move; delta 2 = ambiguous double-step → ignore (the reference does too).
            }
            _stepperPhase = newPhase;
        }

        /// <summary>
        /// VIA2 CB2 output handler — selects read vs write mode (CB2 high = reading on the 1541;
        /// clean-room reference stores <c>read_write_mode = state &lt;&lt; 5</c>). Phase 2 is
        /// read-only, so this only records the mode for diagnostics.
        /// </summary>
        /// <param name="state">New CB2 output level (true = reading).</param>
        private void OnVia2Cb2Output(bool state)
        {
            _readMode = state;
        }

        /// <summary>VIA1 IRQ-output handler — updates the wired-OR /IRQ line into the drive CPU.</summary>
        /// <param name="asserted">True = VIA1 is pulling /IRQ low.</param>
        private void OnVia1Irq(bool asserted)
        {
            _via1Irq = asserted;
            UpdateCpuIrq();
        }

        /// <summary>VIA2 IRQ-output handler — updates the wired-OR /IRQ line into the drive CPU.</summary>
        /// <param name="asserted">True = VIA2 is pulling /IRQ low.</param>
        private void OnVia2Irq(bool asserted)
        {
            _via2Irq = asserted;
            UpdateCpuIrq();
        }

        /// <summary>6526 CIA IRQ-output handler — updates the wired-OR /IRQ line into the drive CPU.</summary>
        /// <param name="asserted">True = the CIA is pulling /IRQ low.</param>
        private void OnCiaIrq(bool asserted)
        {
            _ciaIrq = asserted;
            UpdateCpuIrq();
        }

        /// <summary>
        /// Re-drive the level-sensitive 6502 /IRQ from the wired-OR of the two VIA IRQ outputs and
        /// the 6526 CIA: the CPU sees IRQ asserted while ANY of the three is asserting, and released
        /// only when ALL are. Called on every VIA / CIA IRQ-output edge.
        /// </summary>
        private void UpdateCpuIrq()
        {
            if (_via1Irq || _via2Irq || _ciaIrq)
            {
                _cpu.RaiseInterrupt(IrqType.IRQ);
            }
            else
            {
                _cpu.ClearInterrupt(IrqType.IRQ);
            }
        }

        /// <summary>
        /// Re-sample the wired-OR VIA IRQ level onto the CPU /IRQ pin before each instruction. The
        /// 6502 /IRQ input is level-sensitive, but the CPU core clears its own IRQ latch when it
        /// services the interrupt (edge-style). So a VIA output that is asserted-AND-HELD — most
        /// importantly the VIA1 CA1 ATN flag, which the genuine ROM clears only inside its ATN-service
        /// handler — would be serviced exactly once and then lost, leaving the ROM stuck in its idle
        /// loop. Re-driving the level here keeps /IRQ asserted until the ROM actually clears the VIA
        /// flag, then releases it.
        /// </summary>
        /// <remarks>
        /// <para>The level is re-applied only for VIA1 (the IEC serial side) — the chip whose CA1 ATN
        /// flag is the asserted-and-held case that the edge-only delivery loses. VIA2 (the disk side)
        /// is deliberately left on the edge-driven path (<see cref="OnVia2Irq"/> → <see cref="UpdateCpuIrq"/>):
        /// its read loop uses the byte-ready SO pin, and its timer interrupt is acknowledged inside the
        /// ROM's own handler, so re-applying VIA2's level every instruction would spuriously re-enter
        /// the timer handler before the ROM clears the flag and widen the idle loop. Reading VIA1's
        /// LIVE output via <see cref="MOS6522VIA.InterruptAck"/> (a pure, non-mutating query) tracks the
        /// real /IRQ level: it re-raises while VIA1 holds CA1 and releases once the ROM clears it.</para>
        /// </remarks>
        private void ReapplyCpuIrqLevel()
        {
            // InterruptAck does not clear any flag — it just reports the chip's current /IRQ output.
            // Only re-apply VIA1's held level; if it is asserting, keep /IRQ low. We never CLEAR here:
            // VIA2's edge path (UpdateCpuIrq) owns the release, so this cannot drop a VIA2 timer IRQ.
            if (_via1.InterruptAck(0))
            {
                _cpu.RaiseInterrupt(IrqType.IRQ);
            }
        }

        // ── IEC bus seat (Phase 3): VIA1 ↔ wired-OR IECBus ──

        /// <summary>
        /// The LLE drive carries its own 6502 + ROM, so it must be advanced by the host machine
        /// clock — <see cref="IECBus.Clock()"/> calls <see cref="Tick"/> once per host CPU cycle.
        /// </summary>
        public override bool NeedsClock => true;

        /// <summary>
        /// Advance the drive by one host-CPU-clock tick. The C64 calls <see cref="IECBus.Clock()"/>
        /// once per host CPU cycle, so this is invoked at the host's ~1 MHz φ2 rate. The 1541/1571
        /// drive CPU also runs at ~1 MHz, so the drive must consume ONE drive cycle per host cycle —
        /// not one whole instruction (which would run the drive 2-7× too fast and skew the bit-banged
        /// CLK/DATA handshake timing). <see cref="Step"/> retires a whole instruction at a time, so a
        /// per-tick cycle budget defers the next instruction until enough host cycles have accrued,
        /// keeping the two CPUs in true lockstep (the handshake then interleaves bit-for-bit).
        /// </summary>
        public override void Tick()
        {
            // Budget per host φ2 tick = ClockMultiplier drive cycles. At 1 (default) the drive averages
            // one cycle per host cycle (1 MHz, 1:1 lockstep). The real 1571 switches its CPU to 2 MHz
            // during C128 burst/fast-serial (and 1571 native MFM) — set ClockMultiplier=2 to model that,
            // so the drive's handshake response keeps pace with the C128's burst timing.
            _cycleBudget += ClockMultiplier;
            while (_cycleBudget > 0 && !IsHalted)
            {
                int cycles = Step();
                _cycleBudget -= cycles;
            }
        }

        /// <summary>
        /// React to a settled wired-OR bus edge: present the new line levels on VIA1's input pins
        /// and turn an ATN edge into the VIA1 CA1 signal the drive ROM's ATN-service IRQ waits on,
        /// then re-evaluate the drive's own bus contribution (the ATN-acknowledge auto-pull of DATA
        /// depends on the live ATN level, so it must be recomputed on every edge).
        /// </summary>
        /// <param name="busState">The new wired-OR bus state.</param>
        protected override void OnBusChanged(IECLine busState)
        {
            // A bus RESET drops the whole board back to power-on state (matches IecSerialDevice).
            if ((busState & IECLine.Reset) != 0)
            {
                Reset();
                return;
            }

            PresentBusToVia1();
        }

        /// <summary>
        /// Feed the current wired-OR bus levels onto VIA1's Port B input pins (DATA IN / CLK IN /
        /// ATN IN + the static device-number jumpers) and edge-signal CA1 on an ATN transition.
        /// </summary>
        /// <remarks>
        /// <para>Input convention (verified clean-room against the reference drive's Port-B read):
        /// the ROM reads the IN pins through <c>(drv_port ^ 0x85)</c>, i.e. a line that is ASSERTED
        /// (pulled low) on the wire reads back as a 1 on its IN pin. So PB0/PB2/PB7 = 1 exactly when
        /// DATA/CLK/ATN are asserted on the bus. The OUT pins (PB1/PB3/PB4) are left high in the
        /// input image so that an all-input read (DDRB=0) returns only the bus levels + jumpers;
        /// any pin the ROM has set to OUTPUT is overlaid from ORB by the 6522 itself.</para>
        /// <para>CA1 = ATN IN: the reference turns the ATN edge into a VIA CA1 signal.
        /// The 1571 ROM enables a CA1 interrupt so the falling/rising ATN edge vectors
        /// into its ATN-service handler. We drive <see cref="MOS6522VIA.SetCa1"/> with the live ATN
        /// level; the 6522 fires IFR.CA1 on the edge selected by its PCR, which the ROM has set up.</para>
        /// </remarks>
        private void PresentBusToVia1()
        {
            bool atnAsserted = Reads(IECLine.Atn);
            bool clkAsserted = Reads(IECLine.Clk);
            bool dataAsserted = Reads(IECLine.Data);
            bool srqAsserted = Reads(IECLine.Srq);

            // Build the PB input image: IN bits = 1 when the line is asserted; OUT bits high; jumpers fixed.
            byte pb = _deviceJumperBits;       // PB5-6 device-number jumpers
            pb |= (byte)(Pb1DataOut | Pb3ClkOut | Pb4Atna); // OUT pins read back high when sampled as inputs
            if (dataAsserted)
            {
                pb |= Pb0DataIn;
            }
            if (clkAsserted)
            {
                pb |= Pb2ClkIn;
            }
            if (atnAsserted)
            {
                pb |= Pb7AtnIn;
            }
            _via1.SetPortBInput(pb);

            // CA1 follows the ATN-IN line level. The ROM selects the active edge via PCR bit 0; we
            // just present the level and let the 6522 detect the edge it cares about. Drive it only
            // on an actual change so we do not spam identical levels.
            if (atnAsserted != _atnInPrev)
            {
                _via1.SetCa1(atnAsserted);
                _atnInPrev = atnAsserted;
            }

            // The drive's own DATA contribution includes the (ATN & ATNA) auto-pull, which depends
            // on the live ATN level just read — so recompute it now from the latched ORB.
            RecomputeIecOutput(_via1.PortBOutputRegister, _via1.PortBDirection);

            // Fast-serial (burst) input pins on the 6526 CIA — see PresentCiaFastInputs.
            PresentCiaFastInputs(srqAsserted, dataAsserted);
        }

        /// <summary>
        /// VIA1 Port B output handler — the drive ROM has written ORB (or changed DDRB); recompute
        /// what the drive pulls low on the shared IEC bus.
        /// </summary>
        /// <param name="data">The ORB value written.</param>
        /// <param name="ddr">The DDRB mask (set bits = output pins).</param>
        private void OnVia1PortBOutput(byte data, byte ddr)
        {
            RecomputeIecOutput(data, ddr);
        }

        /// <summary>
        /// Translate VIA1's latched Port B output into the set of wired-OR lines the drive pulls low.
        /// </summary>
        /// <remarks>
        /// <para>OUT convention (verified clean-room against the reference drive's Port-B store + the
        /// reference bus drive-write): the ROM writes active-HIGH output bits — PB1 = DATA OUT,
        /// PB3 = CLK OUT, PB4 = ATNA — and the board's 7406/7407 open-collector inverter pulls the
        /// matching bus line low when the bit is 1. An output pin only drives the wire when DDRB has
        /// it configured as an output; an input-configured pin floats (the 6522 input pull-up), so it
        /// does not pull the bus. We gate each contribution on <c>ddr</c> accordingly.</para>
        /// <para><b>ATN-acknowledge auto-pull.</b> The 1571 hardware ANDs the incoming ATN with the
        /// drive's ATNA latch through a gate that pulls DATA low whenever they DISAGREE — i.e.
        /// <c>DATA pulled = (drive's DATA OUT) OR (ATN IN ≠ ATNA)</c>. This is what holds DATA low
        /// for an un-serviced ATN until the ROM's ATN handler matches ATNA to ATN. The reference encodes
        /// the same relation as a <c>(~drive_data ^ cpu_bus)</c> bit-7 gate; we model the
        /// behaviour directly: if ATN is asserted on the bus and the ROM's ATNA output does not
        /// acknowledge it, the drive auto-pulls DATA.</para>
        /// </remarks>
        /// <param name="orb">The latched Port B output register (ORB).</param>
        /// <param name="ddr">The DDRB mask (set bits = output pins).</param>
        private void RecomputeIecOutput(byte orb, byte ddr)
        {
            // Effective output = ORB bits that DDRB has configured as outputs.
            byte effective = (byte)(orb & ddr);

            bool driveDataOut = (effective & Pb1DataOut) != 0;   // PB1 = DATA OUT
            bool driveClkOut = (effective & Pb3ClkOut) != 0;     // PB3 = CLK OUT
            bool atna = (effective & Pb4Atna) != 0;              // PB4 = ATNA (ATN-acknowledge)

            // ATN-acknowledge auto-pull: when ATN is asserted on the bus and the drive's ATNA does
            // not match it, the hardware gate pulls DATA low. (atnAsserted XOR atna) → DATA pulled.
            bool atnAsserted = Reads(IECLine.Atn);
            bool atnAck = atnAsserted ^ atna;

            IECLine lines = IECLine.None;
            if (driveDataOut || atnAck)
            {
                lines |= IECLine.Data;
            }
            if (driveClkOut)
            {
                lines |= IECLine.Clk;
            }

            // Store the VIA1 (slow-serial) contribution and re-derive the full wired-OR output,
            // which also includes the 6526's fast-serial (burst) DATA/SRQ contribution.
            _via1Lines = lines;
            CombineAndSetOutput();
        }

        /// <summary>
        /// CIA SP-output handler — the burst data bit on the IEC DATA line. The fast-serial SP pin
        /// is an open-collector driver (NO inverter, unlike the VIA1 slow lines): a LOW on the pin
        /// pulls DATA low (asserted); a HIGH releases it. So the idle pin level (high) leaves DATA
        /// released, which is why this must NOT use the VIA1 "high = assert" convention.
        /// </summary>
        /// <param name="level">New SP output pin level (true = high).</param>
        private void OnCiaSpOutput(bool level)
        {
            _ciaSpPullsData = !level;
            CombineAndSetOutput();
        }

        /// <summary>
        /// CIA CNT-output handler — the burst fast clock on the IEC SRQ line. Open-collector direct:
        /// a LOW on the CNT pin pulls SRQ low (asserted); HIGH (the idle level) releases it.
        /// </summary>
        /// <param name="level">New CNT output pin level (true = high).</param>
        private void OnCiaCntOutput(bool level)
        {
            _ciaCntPullsSrq = !level;
            CombineAndSetOutput();
        }

        /// <summary>
        /// VIA1 Port A output handler — bit 1 is the fast-serial direction "SER DIR" line. When it
        /// changes, re-present the CIA fast-serial input pins (their gating depends on the direction)
        /// and re-derive the drive's bus contribution (the fast SRQ/DATA drive is also direction-gated).
        /// </summary>
        /// <param name="data">The Port A ORA value written.</param>
        /// <param name="ddr">The DDRA mask (set bits = output pins).</param>
        private void OnVia1PortAOutput(byte data, byte ddr)
        {
            _serDir = (data & 0x02) != 0;   // PA1 = SER DIR (clean-room reference: VIA Port-A bit 1)
            // PA5 = _1/2 MHZ (clean-room reference: bit5 selects 16 MHz/8 = 2 MHz vs /16 = 1 MHz, and the
            // drive's sync/rotation is rescaled on the flip). The real 1571 runs its CPU (and VIAs+CIA) at 2 MHz
            // during C128 burst fast-serial + native MFM so its handshake keeps pace with the C128's
            // burst timing; at 1 MHz the drive's responses fall outside the C128's handshake windows.
            ClockMultiplier = (data & 0x20) != 0 ? 2 : 1;
            PresentCiaFastInputs(Reads(IECLine.Srq), Reads(IECLine.Data));
            CombineAndSetOutput();
        }

        /// <summary>
        /// Present the wired-OR bus levels onto the 6526 CIA's fast-serial input pins, gated by the
        /// SER DIR line exactly as the clean-room reference's bus update does:
        /// <c>cnt = ser_dir || srq</c>, <c>sp = ser_dir || data</c> (lines active-LOW, so "released"
        /// reads as 1). When the drive is TALKING (ser_dir=1) the input pins are forced HIGH so the
        /// bus cannot clock the shift register — this is what keeps the C128's idle fast-serial
        /// chatter from spuriously clocking the drive CIA. When LISTENING (ser_dir=0) the pins follow
        /// the live bus, so a genuine burst byte clocks in on the CNT (SRQ) edges.
        /// </summary>
        /// <param name="srqAsserted">True when SRQ is pulled low on the bus.</param>
        /// <param name="dataAsserted">True when DATA is pulled low on the bus.</param>
        private void PresentCiaFastInputs(bool srqAsserted, bool dataAsserted)
        {
            if (!BurstWiringEnabled)
            {
                return;
            }
            if (BurstReceiveWholeByte)
            {
                // Whole-byte RECEIVE: never clock the CIA shift register from the bus — hold the SP/CNT
                // input pins released (high). The byte arrives via DeliverFastSerialByte instead. This is
                // what removes the bit-level receive collision with the slow ATN command on shared DATA.
                _cia.SetSpInput(true);
                _cia.SetCntInput(true);
                return;
            }
            // ORDER MATTERS: our 6526 shifts SYNCHRONOUSLY on the CNT rising edge, sampling the
            // current SP level — so SP (the data bit) MUST be presented BEFORE CNT (the clock), or a
            // CNT rising edge in this same update samples the STALE SP and the received fast byte is
            // corrupted (which derails the 1571 dispatcher so it never turns the bus around). The
            // host CIA1 presents SP-before-CNT too; keep the two sides consistent.
            _cia.SetSpInput(_serDir || !dataAsserted);
            _cia.SetCntInput(_serDir || !srqAsserted);
        }

        /// <summary>
        /// Re-derive the drive's full wired-OR contribution: the VIA1 slow-serial lines OR the
        /// 6526 fast-serial (burst) DATA (CIA SP) and SRQ (CIA CNT), preserving any RESET.
        /// </summary>
        private void CombineAndSetOutput()
        {
            IECLine lines = _via1Lines;
            // The CIA SP/CNT pins only DRIVE the bus when the serial port is in OUTPUT mode
            // (CRA bit 6 = 1); in input mode the pins are high-impedance and must NOT pull the
            // wire. Gating on the live mode is essential: otherwise the last output level lingers
            // and the drive spuriously holds DATA at idle, which (found empirically) stalls the
            // C128's boot when the drive is seated on its bus.
            // The CIA only DRIVES the fast-serial lines when the drive is TALKING (SER DIR = 1),
            // exactly as the clean-room reference: SRQ pulled when (ser_dir && CNT pin low), DATA pulled when
            // (ser_dir && SP pin low). In LISTEN mode (ser_dir = 0) the CIA pins are high-Z.
            // In whole-byte mode the drive's fast bytes travel CIA-to-CIA (OnSdrWrite → host CIA1), so the
            // drive must NEVER drive the fast SP/CNT onto the shared DATA/SRQ wires — otherwise the drive's
            // own fast SEND overlaps and corrupts its concurrent slow ATN-command receive on shared DATA
            // (the proven $48 TALK → $90 left-shift). The slow VIA1 lines (_via1Lines) still drive, so the
            // ATN handshake + the C128's slow-DATA capability detection are unaffected.
            bool talking = BurstWiringEnabled && _serDir && !BurstReceiveWholeByte;
            if (talking && _ciaSpPullsData)
            {
                lines |= IECLine.Data;
            }
            if (talking && _ciaCntPullsSrq)
            {
                lines |= IECLine.Srq;
            }
            // Preserve any RESET we might independently be asserting (we never do, but keep parity
            // with IecController.SetLines so the device contract is uniform).
            lines |= OutputLines & IECLine.Reset;
            SetOutput(lines);
        }

        /// <summary>Release every IEC line this drive is pulling low (used on reset / detach).</summary>
        private void ReleaseAllBusLines()
        {
            SetOutput(IECLine.None);
        }

        /// <summary>Clamp a requested device number into the 1571's physical jumper range (#8-#11).</summary>
        /// <param name="deviceNumber">Requested device number.</param>
        /// <returns>The clamped device number (8..11).</returns>
        private static int ClampDeviceNumber(int deviceNumber)
        {
            if (deviceNumber < MinDeviceNumber)
            {
                return MinDeviceNumber;
            }
            if (deviceNumber > MaxDeviceNumber)
            {
                return MaxDeviceNumber;
            }
            return deviceNumber;
        }

        /// <summary>
        /// Run the drive for up to <paramref name="instructionCount"/> instructions, stopping
        /// early if the CPU halts.
        /// </summary>
        /// <param name="instructionCount">Maximum number of instructions to retire.</param>
        /// <returns>The number of instructions actually retired.</returns>
        public long Run(long instructionCount)
        {
            long executed = 0;
            while (executed < instructionCount && !IsHalted)
            {
                Step();
                executed++;
            }
            return executed;
        }

        // ── ROM resolution ──

        /// <summary>
        /// Publicly resolve the genuine 1571 ROM bytes from the drive media folder,
        /// or <c>null</c> when none is present. Used by <c>IecDeviceFactory</c> to
        /// build an <c>lle1571</c> at any device number (the parameterless
        /// constructor only auto-resolves for device #8).
        /// </summary>
        /// <returns>The 32 KB ROM image, or <c>null</c> when not found.</returns>
        public static byte[]? ResolveDefaultRom()
        {
            return ResolveRomBytes();
        }

        /// <summary>The drive's name for a message to the user.</summary>
        public const string DriveDisplayName = "Commodore 1571 disk drive";

        /// <summary>The drive's folder name under <c>&lt;RetroCore root&gt;/Drives</c>.</summary>
        public const string DriveFolderName = DriveFolder;

        /// <summary>The size of a good 1571 ROM file, in bytes (32 KB).</summary>
        public const int RomImageSize = RomSize;

        /// <summary>The ROM file names the drive accepts, in the order it tries them.</summary>
        public static IReadOnlyList<string> RomFileNames => RomFilenames;

        /// <summary>
        /// The folder the drive's ROM is looked for in:
        /// <c>&lt;RetroCore root&gt;/Drives/1571/ROMs</c> under the data folder in use.
        /// </summary>
        public static string RomFolder => Path.Combine(RetroCorePaths.GetRoot(), "Drives", DriveFolder, RomsSubfolder);

        /// <summary>
        /// Says in plain words that the drive's ROM is not installed: the drive, the file names
        /// wanted, the size and the folder searched. For the error a caller gives when it will
        /// not build a drive without its ROM (<c>IecDeviceFactory</c>).
        /// </summary>
        /// <returns>The text.</returns>
        public static string DescribeMissingRom()
        {
            return "The " + DriveDisplayName + " needs its ROM and none is installed. Wanted: "
                + string.Join(" or ", RomFilenames)
                + " (" + RomSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes) in: "
                + RomFolder + ".";
        }

        /// <summary>
        /// Resolve the genuine 1571 ROM bytes from <c>&lt;RetroCore root&gt;/Drives/1571/ROMs</c>,
        /// trying each known filename in order. Returns <c>null</c> when no image of the correct
        /// 32 KB size is present (the caller then runs on an inert placeholder).
        /// </summary>
        /// <returns>The 32 KB ROM image, or <c>null</c>.</returns>
        private static byte[]? ResolveRomBytes()
        {
            // There is no per-DRIVE home helper on RetroCorePaths (only per-MACHINE homes), so
            // resolve under the same root as machines: <root>/Drives/<model>/ROMs. Mirror the
            // machine-home pattern with a "1571" folder.
            string romsDir = RomFolder;
            for (int i = 0; i < RomFilenames.Length; i++)
            {
                string path = Path.Combine(romsDir, RomFilenames[i]);
                if (!File.Exists(path))
                {
                    continue;
                }
                try
                {
                    byte[] data = File.ReadAllBytes(path);
                    if (data.Length == RomSize)
                    {
                        return data;
                    }
                }
                catch (IOException)
                {
                    // Unreadable file — try the next candidate.
                }
                catch (UnauthorizedAccessException)
                {
                    // No access — try the next candidate.
                }
            }
            return null;
        }
    }
}
