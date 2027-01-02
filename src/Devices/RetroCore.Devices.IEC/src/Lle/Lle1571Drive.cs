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
    ///   variant) is seated here through <see cref="LleFdcMemoryWindow"/> (the four registers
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
    /// <para>Each VIA's <c>Tick()</c> is owned by a <c>DeviceScheduler</c> (HARD RULE #0
    /// — chips are never hand-ticked); the scheduler is pumped once per drive CPU cycle from
    /// <see cref="LleGcrDriveBoard.Step"/>. The WD1770 and CIA are deliberately not wired in Phase 1.</para>
    ///
    /// <para><b>Phase 3 — IEC bus seat (VIA1 ↔ wired-OR <see cref="IECBus"/>).</b> This board is an
    /// <see cref="IECDevice"/>: attach it to a machine's shared bus with
    /// <see cref="IECBus.AddDevice"/> and the C64/C128 KERNAL's bit-banged serial protocol is
    /// answered by the genuine 1571 ROM running on this board — no HLE handshake FSM. VIA1's
    /// parallel port is the IEC serial port; the bit map is verified clean-room against the reference
    /// drive model (the Port-B read bit layout) and the reference bus model (the ATN→CA1 edge + the
    /// ATN-acknowledge gate):</para>
    /// <para>
    /// VIA1 Port B, as the drive reads it: bit0 = DATA IN, bit1 = DATA OUT, bit2 = CLK IN, bit3 = CLK OUT,
    /// bit4 = ATNA (ATN-acknowledge OUT), bits5-6 = device-number jumpers (00=#8…11=#11),
    /// bit7 = ATN IN. The three input bits (DATA IN, CLK IN, ATN IN) are active-low on
    /// the wire and read inverted, so a bus line pulled low (asserted) reads as a 1 on the
    /// corresponding IN pin. CA1 = ATN IN: an ATN edge on the bus drives CA1 so the ROM's
    /// ATN-service IRQ fires (the drive jumps to its ATN handler at $E85B/$E853 on the genuine
    /// image). The hardware ATN-acknowledge logic pulls DATA low whenever the incoming ATN and
    /// the drive's ATNA latch disagree (<c>DATA OUT = (drive pulls DATA) OR (ATN XOR ATNA)</c>),
    /// so an un-serviced ATN auto-holds DATA until the ROM matches ATNA to ATN. The device number
    /// comes from the jumper bits (default #8).</para>
    /// <para>The board is clocked on the bus through <see cref="LleDriveBoard.Tick"/> (<see cref="LleDriveBoard.NeedsClock"/>
    /// is <c>true</c>): the host calls <see cref="IECBus.Clock()"/> once per host CPU cycle, and the
    /// drive advances its own ~1 MHz 6502 by one cycle of budget per tick — so the two CPUs run in
    /// lockstep and the serial handshake interleaves bit-for-bit, exactly as on real hardware.</para>
    ///
    /// <para>The 1571 ROM is Commodore copyright and is NOT shipped. It is resolved from the
    /// drive media folder <c>&lt;RetroCore root&gt;/Drives/1571/ROMs</c>; see
    /// <see cref="ResolveRomBytes"/>. (There is no per-drive home helper on
    /// <see cref="RetroCorePaths"/> yet — only per-machine homes exist — so this mirrors the
    /// machine-home pattern with a <c>Drives/1571</c> folder under the same root.)</para>
    ///
    /// <para>What every real-ROM drive shares — the bus seat, the device-number range, the cycle
    /// budget behind <see cref="LleDriveBoard.Tick"/>, the wired-OR interrupt line and the ROM file
    /// lookup — is in <see cref="LleDriveBoard"/> and <see cref="LleDriveRoms"/>. What the 1571
    /// shares with the 1541 — the 6502, the two VIAs, the IEC wiring of VIA1 and the GCR disk
    /// mechanism behind VIA2 (read, write, speed zones, write protect) — is in
    /// <see cref="LleGcrDriveBoard"/> and <see cref="GcrDriveMechanism"/>. This class holds what is
    /// 1571 only: the memory map, the 32 KB ROM, the CIA, the WD1770, the 2 MHz clock switch, the
    /// second disk side and the byte-ready latch on VIA1 port A bit 7.</para>
    ///
    /// <para><b>VIA1 port A on the 1571</b> (outputs seen in the 1571 ROM and in the GEOS 1571
    /// driver <c>drv/drv1571.s</c>): bit 1 fast-serial direction, bit 2 disk side (the driver's
    /// <c>DriveLoop</c> sets it for tracks 36 and up and clears it below), bit 5 the 2 MHz clock
    /// (<c>DriveStart</c> sets it); bit 7 is an input, the byte-ready latch, 0 = a byte is
    /// waiting (ROM $978E: <c>BIT $180F / BMI</c>).</para>
    /// </remarks>
    public sealed class Lle1571Drive : LleGcrDriveBoard, ILleFastSerialDrive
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

        /// <summary>WD1770 FDC register base — the MFM side ($2000; four registers mirrored to $2FFF).</summary>
        private const uint FdcBase = 0x2000;

        /// <summary>Last address of the WD1770 window: the four registers repeat over $2000-$2FFF.</summary>
        private const uint FdcWindowEnd = 0x2FFF;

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

        /// <summary>Genuine 1571 ROM filenames, tried in order (NTSC 310654-05, then the 1571CR).</summary>
        private static readonly string[] RomFilenames =
        {
            "1571-rom.310654-05.bin",
            "1571cr-rom.318047-02.bin",
        };
        /// <summary>Default IEC device number when the jumper argument is omitted (drive #8).</summary>
        public const int DefaultDeviceNumber = 8;

        // ── Board ──

        private readonly MOS6526 _cia;
        private readonly WD17XXFDC _fdc;
        private readonly LleFdcMemoryWindow _fdcWindow;

        private readonly byte[] _ram;
        private readonly byte[] _rom;
        private readonly bool _hasRom;

        // The 6526 CIA's source number on the board's shared /IRQ line (the VIAs are 0 and 1).
        private const int CiaIrqSource = 2;

        /// <summary>VIA1 port A bit 1: the fast-serial direction ("SER DIR").</summary>
        private const byte Pa1SerialDirection = 0x02;

        /// <summary>VIA1 port A bit 2: the disk side the head uses (1 = second side).</summary>
        private const byte Pa2Side = 0x04;

        /// <summary>VIA1 port A bit 5: 1 = the drive CPU runs at 2 MHz.</summary>
        private const byte Pa5TwoMegahertz = 0x20;

        // VIA1 Port A input images for the GCR byte-ready latch on bit 7 (active-LOW). Bits 0-6 are the
        // drive's own output pins (SER DIR / side / 1-2 MHz), whose input pins are ignored on read, so
        // they are left high here; only bit 7 carries the byte-ready signal the 2 MHz routines poll.
        private const byte Via1ByteReadyHigh = 0xFF;   // bit7 = 1 → no byte waiting
        private const byte Via1ByteReadyLow = 0x7F;    // bit7 = 0 → a GCR byte is ready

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
            : base(deviceNumber, "1571")
        {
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

            // ── Drive chips (the two VIAs are made by the shared board) ──
            // The 1571's 6526 CIA (fast-serial / burst side). It MUST be present even for the slow
            // serial LOAD: the ROM's IRQ dispatcher polls the CIA's ICR ($400D) first to decide the
            // interrupt source — an unmapped (floating $FF) ICR reads bit-3 set on every IRQ and
            // hijacks the dispatcher away from the VIA serial service (deadlock). A reset/idle 6526
            // returns ICR = $00, so the dispatcher correctly falls through to the VIA path.
            _cia = new MOS6526("1571-CIA-BURST");
            _cia.SetAddressRange(CiaBase, CiaEnd);

            // The 1571's WD1770 FDC (the MFM side), seated on the drive bus at $2000-$2FFF through
            // LleFdcMemoryWindow (the four registers mirror every 4 bytes across the page, matching the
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
            _fdcWindow = new LleFdcMemoryWindow(_fdc, FdcBase, FdcWindowEnd, "1571-WD1770-window");

            // ── Drive internal bus (composed via MachineBuilder, per the GOLDEN RULE) ──
            // RAM as two fast-path regions over one shared byte[] (primary + mirror); the two
            // VIAs + the 6526 CIA as memory-mapped chips. ROM is installed as a read-only overlay
            // over the top 32 KB (there is no RAM underneath it on the 1571, but an overlay is the
            // simplest read-only window the builder offers and matches how machines map ROM).
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    .Ram(RamBase, RamEnd, _ram, "1571-RAM")
                    .Ram(RamMirrorBase, RamMirrorEnd, _ram, "1571-RAM-mirror")
                    .Chip(Via1, "1571-VIA1")
                    .Chip(Via2, "1571-VIA2")
                    .Chip(_cia, "1571-CIA")
                    .Chip(_fdcWindow, "1571-WD1770")
                .Build();

            // ROM read-only overlay at $8000-$FFFF (enabled = always present).
            bus.InstallOverlay(RomBase, RomEnd, _rom, readOnly: true, "1571-ROM", enabled: true);

            // The CIA and the WD1770 tick once per drive CPU cycle like the VIAs. The WD1770 is
            // scheduled directly (NOT the memory window): its Accurate-timing BUSY completion
            // advances from the emulated nanoseconds carried by Clock(in SchedulerTick), so BUSY
            // clears at the modelled command-completion time as the drive CPU runs.
            Scheduler.RegisterDeviceByInterval(_cia, 1, "1571-CIA");
            Scheduler.RegisterDeviceByInterval(_fdc, 1, "1571-WD1770");

            // The drive CPU and the disk mechanism behind VIA2 (shared with the 1541). After the chips above: the
            // disk turns when all chips had their clock.
            CompleteBoard(bus);

            // The 2 MHz routines poll byte-ready on VIA1 port A bit 7 (0 = a byte is waiting).
            Mechanism.OnByteReadyLatchChanged += OnByteReadyLatchChanged;

            // The 6526 CIA's /IRQ is tied to the same wired-OR /IRQ pin as the VIAs.
            _cia.OnInterruptChanged += OnCiaIrq;

            // ── Fast-serial (burst) pins: CIA SP ↔ IEC DATA, CIA CNT ↔ IEC SRQ (Phase 4) ──
            // The drive's 6526 drives the fast clock (CNT→SRQ) and the data bit (SP→DATA) when it
            // talks burst, and senses them when it listens. The output pins fold into the drive's
            // wired-OR contribution alongside the VIA1 slow lines; the bus levels are presented onto
            // the CIA input pins in PresentCiaFastInputs.
            _cia.OnSpOutput += OnCiaSpOutput;
            _cia.OnCntOutput += OnCiaCntOutput;

            // VIA1 Port A bit 1 = "SER DIR", the fast-serial direction line (clean-room reference =
            // VIA Port-A bit 1). It gates whether the drive's CIA talks (drives SRQ/DATA, inputs
            // forced high) or listens (inputs follow the bus). The 1571 ROM toggles it around a burst.
            Via1.OnPortAOutput += OnVia1PortAOutput;

            Reset();
        }

        /// <summary>Whether a genuine 32 KB 1571 ROM is loaded (false = running on an inert placeholder).</summary>
        public bool HasRom => _hasRom;

        /// <summary>The 6526 CIA — the fast-serial / burst-side chip at $4000 (diagnostic / test access).</summary>
        public MOS6526 Cia => _cia;

        /// <summary>The WD1770 FDC — the MFM side at $2000-$2FFF (diagnostic / test access, e.g. its command trace).</summary>
        public WD17XXFDC Fdc => _fdc;

        /// <summary>
        /// The drive's current fast-serial (burst) contribution to the wired-OR IEC bus — the DATA/SRQ
        /// lines the 6526 CIA's SP/CNT pins are pulling low through the SER-DIR gate (only asserted
        /// while the drive is the TALKER, <see cref="SerDir"/> = true). Mirrors the gating in
        /// <see cref="ApplyBusOutput"/>. Diagnostic only: lets a burst trace see whether the drive's own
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

        // ── What the shared board asks of the 1571 ──

        /// <summary>Resets the CIA and the WD1770 (the chips only the 1571 has).</summary>
        protected override void ResetModelChips()
        {
            _cia.Reset();
            _fdc.Reset();
        }

        /// <summary>Clears the fast-serial state: nothing pulled, direction = listen (VIA1 port A resets to 0).</summary>
        protected override void ResetModelState()
        {
            _ciaSpPullsData = false;
            _ciaCntPullsSrq = false;
            _serDir = false;
        }

        /// <summary>The bus levels were put on VIA1: put the fast-serial lines on the CIA's pins too.</summary>
        /// <param name="srqAsserted">True when SRQ is pulled low on the bus.</param>
        /// <param name="dataAsserted">True when DATA is pulled low on the bus.</param>
        protected override void OnBusPresented(bool srqAsserted, bool dataAsserted)
        {
            PresentCiaFastInputs(srqAsserted, dataAsserted);
        }

        /// <summary>
        /// The byte-ready latch of the disk mechanism, on VIA1 port A bit 7 (active low). It is
        /// dropped again when the drive program reads or writes the head data port or reads the
        /// disk control port (<see cref="GcrDriveMechanism"/>).
        /// </summary>
        /// <param name="ready">True = a byte is waiting.</param>
        private void OnByteReadyLatchChanged(bool ready)
        {
            Via1.SetPortAInput(ready ? Via1ByteReadyLow : Via1ByteReadyHigh);
        }

        /// <summary>6526 CIA IRQ-output handler — updates the wired-OR /IRQ line into the drive CPU.</summary>
        /// <param name="asserted">True = the CIA is pulling /IRQ low.</param>
        private void OnCiaIrq(bool asserted)
        {
            SetIrqSource(CiaIrqSource, asserted);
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
            RefreshBusOutput();
        }

        /// <summary>
        /// CIA CNT-output handler — the burst fast clock on the IEC SRQ line. Open-collector direct:
        /// a LOW on the CNT pin pulls SRQ low (asserted); HIGH (the idle level) releases it.
        /// </summary>
        /// <param name="level">New CNT output pin level (true = high).</param>
        private void OnCiaCntOutput(bool level)
        {
            _ciaCntPullsSrq = !level;
            RefreshBusOutput();
        }

        /// <summary>
        /// VIA1 Port A output handler — bit 1 is the fast-serial direction "SER DIR" line. When it
        /// changes, re-present the CIA fast-serial input pins (their gating depends on the direction)
        /// and re-derive the drive's bus contribution (the fast SRQ/DATA drive is also direction-gated).
        /// Bit 2 chooses the disk side and bit 5 the CPU clock.
        /// </summary>
        /// <param name="data">The Port A ORA value written.</param>
        /// <param name="ddr">The DDRA mask (set bits = output pins).</param>
        private void OnVia1PortAOutput(byte data, byte ddr)
        {
            _serDir = (data & Pa1SerialDirection) != 0;   // PA1 = SER DIR (clean-room reference: VIA Port-A bit 1)
            // PA2 = the disk side. A 1571 disk has tracks 36-70 on its second side, at head
            // positions 1-35 (GEOS drv1571.s DriveLoop: track 36 and up sets this bit).
            Mechanism.SelectSide((data & Pa2Side) != 0 ? 1 : 0);
            // PA5 = the clock of the CPU, 0 = 1 MHz, 1 = 2 MHz. The board's gate array makes both from the
            // drive's own 16 MHz crystal module Y1 (1571 service manual 314002-04, October 1986: gate
            // array pins OSC, ACCL and CK, and the parts list). The VIAs and the CIA run on it too; the
            // disk turns no faster. The C128's burst handshake needs the 2 MHz.
            ClockMultiplier = (data & Pa5TwoMegahertz) != 0 ? 2 : 1;
            PresentCiaFastInputs(Reads(IECLine.Srq), Reads(IECLine.Data));
            RefreshBusOutput();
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
        /// <param name="via1Lines">What VIA1 pulls low (DATA/CLK, with the ATN-acknowledge gate).</param>
        protected override void ApplyBusOutput(IECLine via1Lines)
        {
            IECLine lines = via1Lines;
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
            // (the proven $48 TALK → $90 left-shift). The slow VIA1 lines (via1Lines) still drive, so the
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
        public static string RomFolder => LleDriveRoms.RomFolder(DriveFolder);

        /// <summary>
        /// Says in plain words that the drive's ROM is not installed: the drive, the file names
        /// wanted, the size and the folder searched. For the error a caller gives when it will
        /// not build a drive without its ROM (<c>IecDeviceFactory</c>).
        /// </summary>
        /// <returns>The text.</returns>
        public static string DescribeMissingRom()
        {
            return LleDriveRoms.DescribeMissingRom(DriveDisplayName, DriveFolder, RomFilenames, RomSize);
        }

        /// <summary>
        /// Resolve the genuine 1571 ROM bytes from <c>&lt;RetroCore root&gt;/Drives/1571/ROMs</c>,
        /// trying each known filename in order (the lookup itself is <see cref="LleDriveRoms.Find"/>,
        /// shared by every drive model). Returns <c>null</c> when no image of the correct
        /// 32 KB size is present (the caller then runs on an inert placeholder).
        /// </summary>
        /// <returns>The 32 KB ROM image, or <c>null</c>.</returns>
        private static byte[]? ResolveRomBytes()
        {
            return LleDriveRoms.Find(DriveFolder, RomFilenames, RomSize);
        }
    }
}
