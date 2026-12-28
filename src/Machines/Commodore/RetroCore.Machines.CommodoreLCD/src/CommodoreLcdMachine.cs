//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Chips.MOS.Acia.MOS6551;
using RetroCore.Chips.MOS.Rtc.MSM58321;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base;
using RetroCore.Machines.CommodoreLCD.Roms;
using RetroCore.SystemBus;

namespace RetroCore.Machines.CommodoreLCD
{
    /// <summary>
    /// The Commodore LCD prototype (Winter CES 1985): a CMOS 65C02 (GTE G65SC102)
    /// driving a custom MMU gate array that banks an 18-bit (256 KB) address space
    /// into the CPU's 64 KB window, a 480x128 LCD gate array, two R65C22 VIAs, a
    /// MOS6551 ACIA and an MSM58321 RTC.
    /// </summary>
    /// <remarks>
    /// <para><b>Port status.</b> This is the Phase 0 scaffold: the package, machine
    /// decoration, ROM slots and run loop are in place, but the bus is still a
    /// temporary flat 64 KB RAM. The real <c>LcdMmu</c> gate array (Phase 1) replaces
    /// <see cref="BuildComponents"/>'s memory wiring; the <c>LcdGateArray</c> display
    /// (Phase 2), VIAs (Phase 3), keyboard (Phase 4) and ACIA/RTC (Phase 5) attach
    /// afterwards. The machine therefore constructs and runs but does not yet boot.</para>
    ///
    /// <para><b>Clean-room.</b> Behaviour is implemented from the original schematics and
    /// hardware/MMU/LCD spec scans (see <c>Docs/</c>); MAME's <c>clcd.cpp</c> and lgb's
    /// <c>xemu</c> were consulted as specifications only — no third-party code was copied.</para>
    /// </remarks>
    [Machine(
        CpuClockHz = 1_000_000,
        FolderName = "CommodoreLCD",
        WindowTitle = "Commodore LCD",
        Id = "commodorelcd",
        DisplayName = "Commodore LCD",
        Description = "Commodore LCD prototype (1985) — GTE G65SC102 (CMOS 65C02), custom MMU + LCD gate arrays, 480x128 mono LCD, two R65C22 VIAs, MOS6551 ACIA, MSM58321 RTC. Boots the embedded 13apr prototype ROM set (BASIC 3.6 + built-in office suite).",
        Family = "6502",
        Vendor = "Commodore",
        Tags = new[] { "commodore", "lcd", "clcd", "65c02", "6502", "laptop", "prototype", "1985" },
        ScreenWidth = 480, ScreenHeight = 128,
        XFactor = 2, YFactor = 2)]
    // Firmware home: <Documents>\RetroCore\Machines\CommodoreLCD\ROMs (FolderName + this subfolder).
    // The machine holds no ROM bytes of its own: the five dumps of the 13apr prototype set are files
    // in this folder. RomManager.Resolve (in BuildComponents) looks each slot up; with a file missing
    // that ROM is empty and the slot is reported missing in the ROM report.
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Commodore LCD ROM images (the 13apr prototype set): U102 KERNAL (kizapr-u102.bin), U103 applications (sizapr-u103.bin), U104 word-processor (sept-M-13apr-u104.bin), U105 spreadsheet (SS-CALC-13apr-u105.bin), U16 character generator (lcd-char-rom-u16.bin).")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Program files (.prg, .p00)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "IEC disk images (.d64, .d81)")]
    // All five slots are REQUIRED: there are no ROM bytes in the code. With no good file a ROM is
    // empty (all zero bytes), the slot is reported missing, and the host tells the user which file
    // to put where. That goes for the character generator U16 too: the LCD reads its characters
    // from the loaded file's bytes.
    [MachineRom("kernal", Required = true,
        Description = "U102 KERNAL ROM (32 KB) — holds the reset/IRQ vectors.",
        Files = new[] { "kizapr-u102.bin", "k12apr.u102" },
        Sizes = new[] { CommodoreLcdRoms.ApplicationRomSize })]
    [MachineRom("applications", Required = true,
        Description = "U103 applications ROM (32 KB).",
        Files = new[] { "sizapr-u103.bin", "s12apr.u103" },
        Sizes = new[] { CommodoreLcdRoms.ApplicationRomSize })]
    [MachineRom("wordprocessor", Required = true,
        Description = "U104 word-processor / terminal / memo ROM (32 KB).",
        Files = new[] { "sept-M-13apr-u104.bin", "wp-t-m-13apr.u104" },
        Sizes = new[] { CommodoreLcdRoms.ApplicationRomSize })]
    [MachineRom("spreadsheet", Required = true,
        Description = "U105 spreadsheet / calculator ROM (32 KB).",
        Files = new[] { "SS-CALC-13apr-u105.bin", "ss-calc-13apr.u105" },
        Sizes = new[] { CommodoreLcdRoms.ApplicationRomSize })]
    [MachineRom("character", Required = true,
        Description = "U16 LCD character generator ROM (4 KB).",
        Files = new[] { "lcd-char-rom-u16.bin" },
        Sizes = new[] { CommodoreLcdRoms.CharacterRomSize })]
    // User-configurable runtime option, surfaced by the generic config window and
    // machine.info. Mirrors the --app= switch parsed in ConfigureFromArgs: the
    // KERNAL's own menu-launch routines boot the chosen built-in app at start.
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "absolute-mouse", Kind = MachineOptionKind.Bool, Default = "true", RequiresReset = false,
        Description = "Point at the LCD directly: a click acts on whatever is drawn under the host pointer. On by default — the LCD has no mouse hardware of its own, so this IS its pointing device.")]
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "host-cursor", Kind = MachineOptionKind.Bool, Default = "true", RequiresReset = false,
        Description = "Keep the host mouse cursor visible over the display. On by default — the LCD draws no pointer of its own, so hiding the host one would leave you pointing at nothing.")]
    [MachineOption(Name = "app", Default = "monitor",
        Values = "basic|menu|wordproc|terminal|monitor",
        Description = "Built-in application to launch at boot: basic = BASIC 3.6, menu = the app picker, wordproc = word processor, terminal = the terminal, monitor = the recovery machine-language monitor (default cold-boot landing).")]
    public sealed partial class CommodoreLcdMachine : MachineBase, IGraphicsMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IConfigurableMachine, IPointerInputMachine, IAbsolutePointerMachine, IPersistentSessionMachine, IIecBusMachine, IIecTransportMachine, IPrinterMachine, IPrinterPortMachine
    {
        // ── Constants ──────────────────────────────────────────────────────
        /// <summary>Peripheral bus clock: 4 MHz crystal divided by 4 (the R65C22/MOS6551 rate).</summary>
        public const double BusClockHz = 1_000_000.0;

        /// <summary>Fitted RAM, in bytes. Stock was 32 KB; we default to the fully-expanded 128 KB.</summary>
        public const int DefaultRamSize = 0x20000;

        /// <summary>The KERNAL scans the keyboard from its 60 Hz VIA0 Timer-1 interrupt; the paste queue advances at this rate.</summary>
        public const double KeyboardScanHz = 60.0;

        // A relaunch requested by a CLICK, spread across ticks instead of run in one go.
        // BootToApp costs 28 million instructions - about 24 seconds - and its own documentation
        // says to call it at setup, not per frame. A click called it inside the emulation tick
        // while the host held the engine lock, so the host's 2000 ms watchdog stopped the machine
        // and reported "it stopped responding". Measured 11 September 2026: a soft-key tap blocks
        // 1149 ms, an app-name tap 23 864 ms.
        private CommodoreLcdApp _pendingLaunchApp;
        private LaunchPhase _pendingLaunchPhase;
        private int _pendingLaunchRemaining;
        private int _pendingLaunchTail;

        // Key taps waiting to be played out, as a small ring. Deep enough for the longest menu
        // walk (fifteen cursor taps) with room to spare.
        private const int PendingTapCapacity = 32;
        private readonly HostKey[] _tapKeys = new HostKey[PendingTapCapacity];
        private readonly int[] _tapHoldScans = new int[PendingTapCapacity];
        private readonly int[] _tapGapScans = new int[PendingTapCapacity];
        private int _tapHead;
        private int _tapCount;
        private bool _tapPressed;

        // The scan the current phase of the head tap started on, so its length is measured in the
        // KERNAL's own 60 Hz scans rather than in instructions.
        private long _tapPhaseStartScan;

        // Hold and gap for a synthesised tap, in logical 60 Hz keyboard scans. These match what the
        // paste queue already uses (ScansPerQueuedKey = 4, IdleScansBetweenPresses = 3) because it
        // is the same question - how long must a key be down for the KERNAL to see exactly one
        // fresh press, and how long must it be up before the next is unambiguous.
        private const int TapHoldScans = 4;
        private const int TapGapScans = 3;

        // A repeated press of the SAME key needs a longer release gap, or the KERNAL's debounce
        // reads the two as one - which is what walking a menu highlight does, one arrow at a time.
        private const int RepeatTapGapScans = 6;

        // How far to run between checks of the scan counter while a tap is playing. One 60 Hz scan
        // is about 16 700 cycles, so this lands a few times per scan - fine enough not to overshoot
        // a hold, coarse enough not to check constantly.
        private const int TapSliceInstructions = 2_000;

        // Reset-vector addresses — silicon-defined on the 6502 family.
        private const ushort ResetVectorLow = 0xFFFC;
        private const ushort ResetVectorHigh = 0xFFFD;

        // KERNAL application-launch routines (kizapr-u102 ROM) BootToApp drives directly to fresh-start
        // an app the way the built-in menu does: L840F finds the app by its enumeration index and sets
        // up its ROM mapping; L8420 (= L8420_JSR_L8277_JMP_LFA67) maps it and calls its entry with the
        // event code in X — $04 = init (the app prints its banner and enters its input loop), $08 =
        // run/poll. (ROM-version specific.)
        private const byte KernalFindAppLo = 0x0F, KernalFindAppHi = 0x84;  // L840F — find app[X], set up ROM mapping
        private const byte KernalCallAppLo = 0x20, KernalCallAppHi = 0x84;  // L8420 — map + call app entry with event X
        private const byte KernalRestorLo = 0x96, KernalRestorHi = 0xC6;    // KL_RESTOR — restore KERNAL default I/O vectors
        private const byte AppEventInit = 0x04;       // init event (banner + set up)
        private const byte AppEventRun = 0x08;        // run/poll event

        // The launch stub is assembled into the (idle) monitor/menu line-input buffer; once the app's
        // init event takes over, the buffer is the app's to reuse.
        private const ushort LaunchStubBase = 0x0470;

        // Instruction budget for the BootToApp bootstrap. The establish (force-format) reaches the
        // "128 KBYTE SYSTEM ESTABLISHED" main loop well inside this; the launched app reaches its
        // input loop (BASIC's READY prompt) inside the second run.
        private const int EstablishBudget = 16_000_000;
        private const int LaunchSettleBudget = 12_000_000;

        // Once the KERNAL's current-application slot names the application we asked for, it is up
        // but has not necessarily finished drawing its banner and reaching its prompt. This is how
        // much longer to run for that. Measured 11 September 2026: the slot is set after only
        // 100 000 instructions, so without a tail the screen would be caught mid-draw.
        private const int LaunchBannerTail = 2_000_000;

        // How much to run between checks of the application slot. Small enough that little is
        // wasted past the moment the KERNAL signals, large enough not to check constantly.
        private const int LaunchPollStep = 100_000;


        // KERNAL suspend / resume anchors (from the kizapr-u102 ROM disassembly):
        //  - L84FA  is the genuine clean-shutdown routine. Entered with carry set (its first opcode is
        //           "sec"), it routes through L8685 — a full reset-to-known-clean-state that re-initialises
        //           the screen editor, keyboard, I/O and V1541 to the form the warm boot expects, then
        //           closes channels, saves the stack pointer to $0207, and computes the L83A2 RAM checksum
        //           into zero-page $DD/$DE/$DF — the exact "previous state" validity marker the reset
        //           routine (KL_RESET) re-checks on the next power-on — finally spinning at $8532. (L8685
        //           zeroes the current-app slot, so the saver re-asserts it before the checksum.)
        //  - $8532  is that terminal spin; reaching it means the suspend image is fully stamped.
        // We run the real ROM rather than re-implement the (self-referential) L83A2 checksum in C#.
        private const ushort ShutdownEntry = 0x84FA;
        private const ushort ShutdownSpin = 0x8532;

        // PC of the instruction immediately before the shutdown's "jsr L83A2" checksum call. The
        // current-app index ($0200) is re-asserted here so the L83A2 RAM checksum is taken over it.
        private const ushort ShutdownChecksumPc = 0x8527;

        // Zero-page-adjacent KERNAL slot holding the index of the application currently running. KL_RESET
        // re-launches this app on a warm boot; a value of 0 means "no app" and aborts the restore.
        private const ushort CurrentAppSlot = 0x0200;

        // Base address of the 6502 hardware stack (page 1). The stack pointer is the low byte.
        private const int StackPage = 0x0100;

        // The reset routine (KL_RESET) diverts here when a restored image fails its validity checks.
        private const ushort CouldNotRestorePc = 0x8582;

        // Instruction budget for the warm-boot probe in TryResumeSavedState: long enough for KL_RESET to
        // either reach our relaunch stub (success) or divert to the recovery screen (stale image).
        private const int ResumeProbeBudget = 6_000_000;

        // Periodic-autosave debounce, in instructions (≈ CPU cycles at 1 MHz, so ~12 s of emulated time).
        // Only consulted while PersistStateAcrossSessions is on; a save still only happens when the battery
        // RAM is dirty, so a quiet machine writes nothing.
        private const long AutoSuspendTickInterval = 12_000_000;

        // Upper bound on instructions the clean-shutdown takes to stamp the marker and reach $8532.
        // Measured well under 2 M from a live app; the cap only guards against a stuck twin.
        private const int ShutdownStampBudget = 8_000_000;

        // ── Fields ─────────────────────────────────────────────────────────
        private readonly CpuMOS6502 _cpu;
        private readonly SystemBus.SystemBus _bus;
        private readonly CommodoreLcdMmu _mmu;
        private readonly CommodoreLcdDisplay _lcd;
        private readonly MOS6522VIA _via0;
        private readonly MOS6522VIA _via1;
        private readonly CommodoreLcdKeyboard _keyboard;

        // Phase 5 peripherals: the MSM58321 real-time clock (driven over VIA1 port A) feeds the
        // picker's live clock; the MOS6551 ACIA is a boot-faithful serial stub at $F980.
        private readonly MSM58321 _rtc;
        private readonly MOS6551 _acia;

        // Wired-OR of the two VIA IRQ outputs and the ACIA → the 65C02 IRQ line.
        private bool _via0Irq;
        private bool _via1Irq;
        private bool _aciaIrq;

        // Periodic-autosave bookkeeping. Suspended while BootToApp drives its own internal Run()s (a
        // mid-establish snapshot would be useless), and only active when PersistStateAcrossSessions is on.
        private bool _autoSaveSuspended;
        private long _autoSuspendTicks;

        // Reused throwaway machine that stamps the KERNAL validity marker for CaptureSuspendImage, so a
        // periodic autosave never rebuilds the chip graph or reloads ROMs. Never Run() by the host.
        private CommodoreLcdMachine? _suspendTwin;

        // ── Properties ─────────────────────────────────────────────────────
        /// <summary>
        /// When set, the running session is persisted like the real laptop's battery RAM: a periodic
        /// autosave (and <see cref="MachineBase.Stop"/>) writes a restorable suspend image, and
        /// <see cref="TryResumeSavedState"/> brings the saved app back on the next launch.
        /// </summary>
        /// <remarks>
        /// Off by default so unit tests never write to the machine home. A host turns it on (and calls
        /// <see cref="TryResumeSavedState"/> once at start-up) to get transparent save/restore.
        /// </remarks>
        public bool PersistStateAcrossSessions { get; set; }

        /// <summary>Strongly-typed accessor for the 65C02 CPU.</summary>
        public CpuMOS6502 Cpu65C02 => _cpu;

        /// <summary>Direct bus accessor (test/diagnostic use).</summary>
        public new SystemBus.SystemBus Bus => _bus;

        /// <summary>The MMU gate array (test/diagnostic use; later phases attach the VIAs/LCD to it).</summary>
        public CommodoreLcdMmu Mmu => _mmu;

        /// <summary>The LCD gate array (test/diagnostic use).</summary>
        public CommodoreLcdDisplay Lcd => _lcd;

        /// <summary>VIA0 at <c>$F800</c> — keyboard scan, IEC, power (test/diagnostic use).</summary>
        public MOS6522VIA Via0 => _via0;

        /// <summary>VIA1 at <c>$F880</c> — RTC bus, Centronics (test/diagnostic use).</summary>
        public MOS6522VIA Via1 => _via1;

        /// <summary>The keyboard (test/diagnostic use).</summary>
        public CommodoreLcdKeyboard Keyboard => _keyboard;

        /// <summary>The MSM58321 real-time clock — driven over VIA1 port A (test/diagnostic use).</summary>
        public MSM58321 Rtc => _rtc;

        /// <summary>The MOS6551 ACIA at <c>$F980</c> (test/diagnostic use).</summary>
        public MOS6551 Acia => _acia;

        /// <summary>The primary display surface the host blits — the 480x128 LCD gate array.</summary>
        IDisplayChip IGraphicsMachine.Display => _lcd;

        // ── IInputMachine ──────────────────────────────────────────────────
        /// <summary>Press a physical key (matrix key or modifier).</summary>
        /// <param name="key">The host key pressed.</param>
        void IInputMachine.KeyDown(HostKey key) => _keyboard.KeyDown(key);

        /// <summary>Release a physical key.</summary>
        /// <param name="key">The host key released.</param>
        void IInputMachine.KeyUp(HostKey key) => _keyboard.KeyUp(key);

        /// <summary>Type a character via the paste queue (used by text-input pass-through and pasting).</summary>
        /// <param name="c">The character to type.</param>
        void IInputMachine.TextInput(char c) => _keyboard.QueueChar(c);

        // ── IMatrixKeyboardMachine ─────────────────────────────────────────
        /// <summary>Queue a character into the keyboard's drip-fed paste buffer.</summary>
        /// <param name="c">The character to type.</param>
        void IMatrixKeyboardMachine.QueueChar(char c) => _keyboard.QueueChar(c);

        // ── IVirtualKeyboardMachine ────────────────────────────────────────
        /// <summary>Project the keyboard into an on-screen layout the host renders as clickable keys.</summary>
        /// <returns>The Commodore LCD keyboard layout (function rail + main matrix).</returns>
        KeyboardLayout IVirtualKeyboardMachine.GetKeyboardLayout()
            => _keyboard.BuildKeyboardLayout("Commodore LCD");

        /// <summary>Resolve a host key to its electrical matrix cell so the host can highlight the on-screen key.</summary>
        /// <param name="key">The host key whose physical twin was pressed.</param>
        /// <param name="matrixColumn">The resolved matrix column, or -1.</param>
        /// <param name="matrixRow">The resolved matrix row, or -1.</param>
        /// <returns>True when the key maps to a matrix cell.</returns>
        bool IVirtualKeyboardMachine.TryGetKeyCell(HostKey key, out int matrixColumn, out int matrixRow)
        {
            Chips.Base.MatrixKey? cell = _keyboard.GetKey(key);
            if (cell != null)
            {
                matrixColumn = cell.Column;
                matrixRow = cell.Row;
                return true;
            }
            matrixColumn = -1;
            matrixRow = -1;
            return false;
        }

        // ── Constructors ───────────────────────────────────────────────────
        /// <summary>
        /// Parameterless constructor required by the catalogue's reflective
        /// <c>Activator.CreateInstance</c> path (this is what <c>machine.start commodorelcd</c>
        /// uses).
        /// </summary>
        public CommodoreLcdMachine()
            : this(BuildComponents())
        {
        }

        private CommodoreLcdMachine((SystemBus.SystemBus bus, CpuMOS6502 cpu, CommodoreLcdMmu mmu, byte[] charRom, RomSlotResult[] romReport) components)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;
            _mmu = components.mmu;

            // The ROM lookup ran while the bus was built. Record its result so the host can tell
            // the user about a missing or wrong ROM file.
            SetRomReport(components.romReport);

            // The scheduler owns every chip's Tick() — registered here at the 1 MHz
            // peripheral bus rate. The LCD gate array ticks at its own 80 Hz field rate;
            // Phase 3 adds the two VIAs at the bus rate.
            EnableDeviceScheduler(BusClockHz);

            // The LCD gate array scans the MMU's RAM via DMA and renders through the 4 KB
            // character ROM. Its control registers ($FF80-$FF83) are decoded by the MMU and
            // delivered through OnLcdRegisterWrite.
            _lcd = new CommodoreLcdDisplay(components.charRom, _mmu.Ram);
            _mmu.OnLcdRegisterWrite += _lcd.WriteRegister;
            RegisterDeviceByFrequency(_lcd, CommodoreLcdDisplay.RefreshHz, "LCD");

            // The two R65C22 VIAs live at $F800 (mirror $70) and $F880 (mirror $70). The MMU forwards
            // the $F800-$F9FF I/O window to them; register selection uses (addr - base) & 0x0F.
            _via0 = new MOS6522VIA("VIA0");
            _via0.SetAddressRange(0xF800, 0xF87F);
            _via1 = new MOS6522VIA("VIA1");
            _via1.SetAddressRange(0xF880, 0xF8FF);

            // The MOS6551 ACIA lives at $F980 (mirror $7C → $F9FF); the MMU forwards the I/O window
            // to it. It is a boot-faithful stub: transmit always ready, no receive data (no modem).
            _acia = new MOS6551(0xF980, 0x80, "ACIA");
            _mmu.AttachIo(_via0, _via1, acia: _acia);

            // The MSM58321 RTC has no address bus — it is driven entirely over VIA1 port A (PA0-3 =
            // data, PA4-6 = READ / WRITE / ADDRESS-WRITE strobes, PA7 = BUSY input) with CS1 tied high
            // and CS2 on VIA0 PA1. It starts at the host's time and counts its own crystal from
            // there, so the picker shows the real time.
            _rtc = new MSM58321();
            RegisterDeviceByFrequency(_rtc, MSM58321.CrystalHz, "MSM58321 (clock, 32.768 kHz crystal)");
            // The RTC's D0-3 are an OPEN-DRAIN bus on VIA1 Port A: the KERNAL reads the clock while
            // PA0-3 are still configured as OUTPUTS (it never flips DDRA), so the RTC must be able to
            // pull those driven-high lines low. Model that with the VIA's wired-AND Port A read.
            _via1.PortAOpenDrainInput = true;
            // Drive only PA0-3 from the RTC; keep PA4-7 released (high) so the open-drain wired-AND
            // does not disturb the CPU's strobe outputs (PA4-6) or the unused BUSY input (PA7).
            _rtc.OnDataOut = nibble => _via1.SetPortAInput((byte)(0xF0 | (nibble & 0x0F)));
            // Every CPU write to VIA1 port A re-evaluates the RTC's data nibble + READ/WRITE/ADDRESS
            // strobes (level-sensitive). OnPortAOutput only fires on a real change, which is exactly
            // when a strobe transitions — so the RTC sees every meaningful bus state.
            _via1.OnPortAOutput += (data, mask) => _rtc.OnViaPortAWrite(data);
            // CS2 = VIA0 port B bit 1 — the only line that gates the always-high CS1. (Port B, not A:
            // VIA0 PB also carries SL on bit 0, power-on on bit 2 and the IEC ATN/CLK/DATA on bits 3-5.)
            _via0.OnPortBOutput += (data, mask) => _rtc.SetChipSelect2((data & 0x02) != 0);

            // Both VIA IRQ outputs are wired-OR onto the single 65C02 IRQ line (level-sensitive).
            _via0.OnInterruptChanged += asserted => { _via0Irq = asserted; UpdateIrqLine(); };
            _via1.OnInterruptChanged += asserted => { _via1Irq = asserted; UpdateIrqLine(); };

            // So is the ACIA's. Missing this hung TERMINAL: it enables both serial interrupts
            // (command register $05), queues a byte and waits for the ACIA service routine to send
            // it. That routine is reached ONLY through the interrupt vector — nothing in the 128 KB
            // ROM calls or jumps to it — so with the pin unconnected the byte was never sent, the
            // pending flag never cleared, and TERMINAL spun in a five-instruction wait loop reading
            // no keys at all.
            _acia.OnInterruptChanged += asserted => { _aciaIrq = asserted; UpdateIrqLine(); };

            // The VIAs tick at the 1 MHz peripheral bus rate (one scheduler tick per instruction).
            RegisterDeviceByFrequency(_via0, BusClockHz, "VIA0");
            RegisterDeviceByFrequency(_via1, BusClockHz, "VIA1");

            // The keyboard hangs off VIA0's scan lines (row select on PA, SL on PB0, serial out on the
            // shift register). The matrix scan itself is event-driven, but the paste queue is advanced
            // once per logical scan from the keyboard's scheduled Clock() at the KERNAL's 60 Hz scan
            // rate (the serial scan emits a variable, row-dependent number of SL pulses per scan, so it
            // cannot anchor the queue itself without garbling multi-character paste).
            _keyboard = new CommodoreLcdKeyboard(_via0);
            RegisterDeviceByFrequency(_keyboard, KeyboardScanHz, "Keyboard");
            // LAST on purpose: the scheduler fires due devices in registration order, and the

            // The LCD's entire RAM is battery-backed; register it so the byte-level snapshot API and
            // the framework autosave work.
            RegisterNonVolatileMemory(_mmu);

            // DO NOT auto-restore into a warm start. The CLCD KERNAL only "restores previous state" from
            // a proper SUSPEND image that carries its own validity marker (the real laptop writes it when
            // you switch OFF). A generic mid-run autosave snapshot is NOT that, so a warm start lands the
            // KERNAL in its "Could not restore previous state" recovery screen — and once the autosave
            // captures THAT screen's RAM, every later boot repeats it (a vicious loop). Until a real
            // suspend/resume handshake is implemented, always COLD-start to the app picker. The byte-level
            // SaveNvram / RestoreNvram / LoadNonVolatileMemory API still works (tests + a future warm path).
            _keyboard.ColdStart = true;

            // ── IEC serial bus ──
            // Create the wired-OR bus + controller + HLE drives, bridge VIA0 Port B
            // (PB3/4/5 = ATN/CLK/DATA out, PB6/7 = CLK/DATA in) to it, and seed the
            // default four 1541s. See CommodoreLcdMachine.Iec.cs for the full wiring.
            InitializeIec();

            // The IEC bus IS a schedulable device — it implements ISchedulableDevice and its
            // Clock(in SchedulerTick) is one machine cycle. Registered here rather than at the
            // chip block above because the bus does not exist until InitializeIec() has run.
            //
            // It used to be driven by a private "burst" adapter that replayed the retiring
            // instruction's whole cycle count on every turn of the wheel, because the wheel then
            // turned once per INSTRUCTION and the bus needs once per CYCLE. The wheel now turns
            // once per cycle, so the adapter is gone and the bus is simply a registered device
            // like every other. Clock() is cheap with only HLE peripherals attached: it skips
            // every device that does not ask for machine-clock ticks.
            RegisterDeviceByFrequency(_iecBus, BusClockHz, "IEC bus");

            // Reset must be the last thing the constructor does so the machine comes up
            // runnable (MachineSession.Attach does NOT call Reset after construction).
            Reset();
        }

        // ── MachineBase overrides ──────────────────────────────────────────
        /// <inheritdoc/>
        public override void Reset()
        {
            // The MMU comes up in KERN mode (KERNAL ROM visible at the top of the CPU window)
            // before the CPU reads its reset vector.
            _mmu.Reset();

            // Reset the peripherals (null-guarded because Reset() is also invoked from the base
            // constructor before these fields are assigned).
            _via0?.Reset();
            _via1?.Reset();
            _acia?.Reset();
            _rtc?.Reset();
            _lcd?.Reset();
            _keyboard?.Reset();
            _via0Irq = false;
            _via1Irq = false;
            _aciaIrq = false;

            // Release all IEC bus lines + reset the drive FSMs, then re-seed VIA0 PB6/7
            // from the (now idle) bus. Null-guarded: Reset() also runs from the base
            // constructor before InitializeIec() has created the bus.
            if (_iecBus != null)
            {
                _iecBus.Reset();
                UpdateIecInputPins();
            }

            // The 65C02 services the RESET vector lazily on the first executed
            // instruction. Raise + reset so the CPU latches PC from $FFFC/$FFFD.
            _cpu.RaiseInterrupt(IrqType.RESET);
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);
            byte lo = _bus.ReadMemory(ResetVectorLow);
            byte hi = _bus.ReadMemory(ResetVectorHigh);
            _cpu.Registers.PC = (ushort)(lo | (hi << 8));
            _cpu.ClearInterrupt(IrqType.RESET);

            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            // A launch asked for by a click is carried out HERE, a slice per tick, so no single
            // tick blocks. Doing the whole 28-million-instruction relaunch inside the click was
            // what tripped the host's watchdog.
            //
            // The slice below drives RunInstructions DIRECTLY rather than calling back into this
            // method - routing it through Run re-entered this very branch and recursed until the
            // stack gave out.
            // Spend the budget in order - launch, then queued taps, then ordinary execution - and
            // CARRY ON with whatever is left over.
            //
            // Returning as soon as the queued work finished was wrong: a click enqueues a tap
            // costing about 26 000 instructions, so a caller asking for six million got 26 000 and
            // the machine had almost no time left to act on the key it had just been given. It
            // showed up as a soft-key menu opening but never drawing its contents - the tap had
            // worked and the machine was then starved.
            long spent = 0;

            if (_pendingLaunchPhase != LaunchPhase.Idle)
            {
                spent += AdvancePendingLaunch(maxInstructions);
            }

            if (_tapCount > 0 && spent < maxInstructions)
            {
                spent += AdvancePendingTaps((int)(maxInstructions - spent));
            }

            if (spent < maxInstructions)
            {
                spent += RunInstructions((int)(maxInstructions - spent));
            }

            return spent;
        }

        /// <summary>
        /// Runs the processor for a budget of instructions, with no launch handling.
        /// </summary>
        /// <param name="maxInstructions">
        /// The instruction budget.
        /// </param>
        /// <returns>
        /// The number of instructions actually executed.
        /// </returns>
        private long RunInstructions(int maxInstructions)
        {
            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        int cycles = _cpu.ExecuteOne();

                        // Advance the wheel by the CYCLES the instruction actually took, not
                        // by one. Every device is registered by FREQUENCY, and a frequency is
                        // turned into an interval in CPU CYCLES — so a wheel that turned once
                        // per INSTRUCTION ran every timed device slow by the average cycles
                        // per instruction. Measured 10 September 2026: the panel refreshed 24
                        // times per emulated second against its rated 80, and the keyboard
                        // scanned 18 times against 60 — both short by the same 3.97x, which is
                        // this ROM's average instruction length.
                        DeviceScheduler?.ProcessTicks(cycles);

                        executed++;

                        if (_cpu.StopMode != StopMode.NONE)
                        {
                            EnterStoppedByCpu(_cpu.StopMode);
                            return executed;
                        }
                    }

                    // Drive the periodic battery-RAM autosave once per batch. Off unless the host opted in,
                    // suspended while BootToApp runs its own bootstrap, and a no-op unless the debounce has
                    // elapsed AND the RAM is dirty (ServiceAutoSuspend handles all three).
                    ServiceAutoSuspend(batch);
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
            }
            return executed;
        }

        // Periodic autosave heartbeat. Mirrors MachineBase.ServiceNonVolatileMemory's debounce but adds the
        // CLCD-specific gating (host opt-in + BootToApp suspension) and reuses our stamping SaveNonVolatile-
        // Memory override so what lands on disk is always a restorable suspend image.
        private void ServiceAutoSuspend(long ticksElapsed)
        {
            if (!PersistStateAcrossSessions || _autoSaveSuspended) return;
            if (!_mmu.NvramDirty) { _autoSuspendTicks = 0; return; }

            // Don't autosave until an application (or the picker) is actually up: a zero current-app slot
            // means we're still mid-establish on a cold boot, where a snapshot would be useless.
            if (_mmu.Ram[CurrentAppSlot] == 0) { _autoSuspendTicks = 0; return; }

            _autoSuspendTicks += ticksElapsed;
            if (_autoSuspendTicks < AutoSuspendTickInterval) return;
            _autoSuspendTicks = 0;
            SaveNonVolatileMemory();          // dirty → stamps + writes a restorable image, clears dirty
        }

        // ── NVRAM persistence ──────────────────────────────────────────────
        // The Commodore LCD's entire RAM is battery-backed: it holds the running app, the RAM disk,
        // and the saved machine state. Persisting it lets a later boot "restore previous state"
        // instead of cold-formatting (the no-NVRAM path that lands in the monitor).
        /// <summary>
        /// Snapshot the battery-backed RAM (the NVRAM image) so a host or test can persist it. The
        /// framework's <see cref="MachineBase.SaveNonVolatileMemory"/> performs the on-disk save.
        /// </summary>
        /// <returns>A copy of the full RAM image.</returns>
        public byte[] SaveNvram() => _mmu.GetNvramSnapshot();

        /// <summary>
        /// Produce a <b>restorable</b> suspend image of the current battery RAM without disturbing this
        /// running machine. A periodic autosave can call this at any instruction boundary and the live
        /// session keeps running untouched.
        /// </summary>
        /// <returns>
        /// A 128 KB RAM image carrying the KERNAL's own "previous state" validity marker, so a later boot
        /// restores it instead of landing in the "COULD NOT RESTORE PREVIOUS STATE" recovery screen.
        /// </returns>
        /// <remarks>
        /// A raw <see cref="SaveNvram"/> snapshot is <b>not</b> restorable: the reset routine
        /// (<c>KL_RESET</c>) refuses any image whose <c>$0207</c> saved-SP and <c>$DD/$DE/$DF</c> RAM
        /// checksum (computed by <c>L83A2</c> over <c>$0000-$0FFF</c>) do not agree. The real laptop
        /// writes that marker from its clean-shutdown routine (<c>L84FA</c>) when you switch OFF. Rather
        /// than re-implement the self-referential checksum in C#, this seeds a throwaway twin machine with
        /// our live RAM and runs the genuine <c>L84FA</c> on the twin — the ROM stamps its own marker —
        /// then snapshots the twin. This machine's RAM, CPU and chips are never touched (we only read our
        /// RAM into the twin), so the running session is unaffected.
        /// </remarks>
        public byte[] CaptureSuspendImage()
        {
            // The twin starts cold (its constructor Resets into KERN map, so $84FA ROM and low RAM are
            // both visible); seed it with our live battery RAM, including the current-app index at $0200.
            // Snapshot our LIVE CPU state. Copying it into the twin (whose page-1 stack arrives with the
            // RAM copy below) means the twin shares this session's exact call stack — essential for a
            // resumable image: the warm boot finishes with "plp; rts", so the stack at the saved SP must
            // return somewhere sensible. We make it return into a relaunch stub planted below.
            // Reuse one throwaway twin across saves so we don't rebuild the chip graph / reload ROMs every
            // autosave. Reset() restores its KERN map and fresh chip state; the RAM is then overwritten with
            // our live battery RAM. (The twin keeps PersistStateAcrossSessions off, so it never recurses.)
            CommodoreLcdMachine twin = _suspendTwin ??= new CommodoreLcdMachine();
            twin.Reset();
            twin._mmu.LoadNvramSnapshot(_mmu.Ram);   // copies all 128 KB battery RAM, incl. the V1541 disk

            // The app the user is in right now. The clean-shutdown (its L8685 reinit) zeroes the current-app
            // slot ($0200) as part of resetting to a known-clean state, so we re-assert it just before the
            // checksum — otherwise the warm boot finds "no current app" and bails to the recovery screen.
            // A zero (e.g. captured at the bare monitor) falls back to the app picker.
            byte currentApp = _mmu.Ram[CurrentAppSlot];
            if (currentApp == 0) currentApp = (byte)CommodoreLcdApp.Menu;

            // Fake a "jsr ShutdownEntry" whose return address is our relaunch stub (planted at $8527 below).
            // The shutdown saves this stack pointer to $0207; on the next power-on KL_RESET restores it,
            // re-establishes the I/O, then "plp; rts" drops into the stub — which re-launches the saved app
            // through the KERNAL's own menu launch routines exactly like BootToApp does, so the app comes
            // up clean (banner, READY, fresh screen editor) over the preserved battery RAM (V1541 intact).
            CpuState6502 st = twin._cpu.Registers.State;     // fresh post-Reset CPU state
            ushort resumeReturn = (ushort)(LaunchStubBase - 1);   // rts adds one → LaunchStubBase
            byte sp = st.SP;
            twin._mmu.Ram[StackPage + sp] = (byte)(resumeReturn >> 8);   // push return high
            sp--;
            twin._mmu.Ram[StackPage + sp] = (byte)(resumeReturn & 0xFF); // push return low
            sp--;
            st.SP = sp;
            st.PC = ShutdownEntry;
            st.stopMode = StopMode.NONE;
            twin._cpu.Registers.State = st;

            bool stamped = false;
            for (int i = 0; i < ShutdownStampBudget; i++)
            {
                ushort pc = twin._cpu.Registers.State.PC;
                if (pc == ShutdownSpin) break;                 // marker fully stamped

                // Just before L83A2 runs: re-assert the current-app slot and plant the relaunch stub. Both
                // live in the checksummed region ($0000-$0FFF), so doing it here keeps the marker valid; and
                // the shutdown is past all its own RAM writes by now, so neither gets clobbered afterwards.
                if (pc == ShutdownChecksumPc && !stamped)
                {
                    twin._mmu.Ram[CurrentAppSlot] = currentApp;
                    WriteLaunchStub(twin._mmu.Ram, currentApp);
                    stamped = true;
                }

                twin._cpu.ExecuteOne();
                twin.DeviceScheduler?.ProcessTick();
            }
            return twin._mmu.GetNvramSnapshot();
        }

        /// <summary>
        /// Restore a previously-saved NVRAM image into RAM and reboot the KERNAL so it restores the
        /// saved state instead of cold-formatting. Call before running.
        /// </summary>
        /// <param name="nvram">A RAM image previously produced by <see cref="SaveNvram"/>.</param>
        public void RestoreNvram(byte[] nvram)
        {
            if (nvram == null) throw new ArgumentNullException(nameof(nvram));
            _mmu.LoadNvramSnapshot(nvram);

            // A valid NVRAM means a warm start — the KERNAL restores rather than reformats.
            _keyboard.ColdStart = false;
            Reset();
        }

        /// <summary>
        /// Persist the battery RAM as a <b>restorable</b> suspend image. Overrides the framework save so the
        /// on-disk file always carries the KERNAL's validity marker (via <see cref="CaptureSuspendImage"/>),
        /// not a raw RAM dump the warm boot would reject. A no-op unless persistence is enabled and (for a
        /// non-forced save) the RAM has actually changed.
        /// </summary>
        /// <param name="force">When true, write even if the battery RAM is not marked dirty.</param>
        /// <returns>The number of regions written (0 or 1).</returns>
        public override int SaveNonVolatileMemory(bool force = false)
        {
            if (!PersistStateAcrossSessions) return 0;          // tests / non-persistent hosts: never write
            if (!force && !_mmu.NvramDirty) return 0;           // nothing changed since the last save

            // Stamp a restorable image and route it through the framework's standard save (which resolves
            // the path, writes the file and clears the dirty flag).
            _mmu.SetSnapshotOverride(CaptureSuspendImage());
            return base.SaveNonVolatileMemory(force: true);
        }

        /// <summary>
        /// Bring back the previously-saved session, if any: load the suspend image and warm-boot the KERNAL
        /// so it restores the saved app over the preserved battery RAM (V1541 disk and all). Call once at
        /// start-up, before the host's main <see cref="Run"/> loop, in place of a cold boot.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when a saved session was restored and the machine is left running it;
        /// <see langword="false"/> when there was no saved image (or it was stale) and the machine was
        /// cold-booted to the app picker instead.
        /// </returns>
        public bool TryResumeSavedState()
        {
            if (GetNonVolatileMemories().Count == 0) return false;
            if (LoadNonVolatileMemory() == 0) return false;     // no saved image on disk → cold boot

            // Warm-boot: the KERNAL validates the marker and either restores or diverts to the recovery
            // screen. ColdStart=false suppresses the force-format combo so the restore path is taken.
            _keyboard.ColdStart = false;
            Reset();

            for (int i = 0; i < ResumeProbeBudget; i++)
            {
                ushort pc = _cpu.Registers.State.PC;
                if (pc == LaunchStubBase) return true;          // reached our relaunch stub → resumed
                if (pc == CouldNotRestorePc)
                {
                    // Stale / foreign image: discard it and start clean so we never re-try it every boot.
                    DeleteNonVolatileMemory();
                    ColdBootToPicker();
                    return false;
                }
                _cpu.ExecuteOne();
                DeviceScheduler?.ProcessTick();
            }
            return true;   // never diverted within the budget — treat as a successful resume
        }

        // Clear the battery RAM and cold-boot to the app picker (the no-saved-state path), arming the
        // KERNAL's force-format combo via the keyboard so the fresh boot establishes a clean system.
        private void ColdBootToPicker()
        {
            Array.Clear(_mmu.Ram, 0, _mmu.Ram.Length);
            _keyboard.ColdStart = true;
            Reset();
        }

        // ── IConfigurableMachine ───────────────────────────────────────────
        /// <summary>
        /// Apply command-line switches. Supports <c>--app=basic|tshell|command|monitor</c> to boot
        /// straight into a built-in application instead of the fresh-boot recovery monitor.
        /// </summary>
        /// <param name="args">The switches the runner forwarded (e.g. <c>machine.start commodorelcd --args "--app=basic"</c>).</param>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;

            // The two standard pointer options, spelled and parsed the same way on every machine
            // that offers them (AbsolutePointerOptions). The DEFAULTS are this machine's own.
            AbsolutePointerEnabled = AbsolutePointerOptions.ParseAbsoluteMouse(args, true);
            ShowHostCursor = AbsolutePointerOptions.ParseHostCursor(args, true);

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == null) continue;
                if (a.StartsWith("--app=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = a.Substring("--app=".Length).Trim().ToLowerInvariant();
                    switch (value)
                    {
                        case "monitor": break;                       // the natural fresh-boot default — nothing to do
                        case "menu":
                        case "command": BootToApp(CommodoreLcdApp.Menu); break;
                        case "basic": BootToApp(CommodoreLcdApp.Basic); break;
                        case "wordproc": BootToApp(CommodoreLcdApp.WordProcessor); break;
                        case "terminal": BootToApp(CommodoreLcdApp.Terminal); break;
                        default:
                            throw new ArgumentException(
                                $"CommodoreLCD: unsupported --app value '{value}'. Use basic|menu|wordproc|terminal|monitor.");
                    }
                }
            }
        }

        // ── Boot-to-application ────────────────────────────────────────────
        /// <summary>
        /// Plants the KERNAL launch stub and jumps to it, without running the machine.
        /// </summary>
        /// <param name="appIndex">
        /// The application index to launch.
        /// </param>
        /// <remarks>
        /// Exposed so a diagnostic can drive the two halves of a launch separately and measure what
        /// each really costs. Ordinary callers want <see cref="RequestAppLaunch"/>.
        /// </remarks>
        public void PlantLaunchStubForTests(byte appIndex)
        {
            WriteLaunchStub(_mmu.Ram, appIndex);
            _cpu.Registers.PC = LaunchStubBase;
        }

        /// <summary>
        /// Asks for an application to be launched, without running the machine here.
        /// </summary>
        /// <param name="app">
        /// The built-in application to launch.
        /// </param>
        /// <remarks>
        /// <para><b>Why this exists rather than calling <see cref="BootToApp"/></b></para>
        /// <see cref="BootToApp"/> runs 28 million instructions in one call — about 24 seconds —
        /// and its own documentation says to call it at setup, not per frame. A click on an
        /// application name did call it, from inside the emulation tick and while the host held
        /// the engine lock. The host's watchdog stops a machine that stays in one tick phase for
        /// 2000 ms, so clicking an application name reported "Machine stopped: it stopped
        /// responding". Measured 11 September 2026: 23 864 ms for one click.
        ///
        /// <para>The instant part is done immediately — clearing battery RAM and resetting, both
        /// cheap — and the expensive part is handed to <see cref="Run"/>, which spends one bounded
        /// slice per tick. The launch still takes the same total time, but the host stays
        /// responsive throughout and the watchdog has nothing to complain about.</para>
        /// </remarks>
        public void RequestAppLaunch(CommodoreLcdApp app)
        {
            // The cheap half, straight away: a clean cold start, exactly as BootToApp does it.
            Array.Clear(_mmu.Ram, 0, _mmu.Ram.Length);
            _keyboard.ColdStart = true;
            Reset();

            _pendingLaunchApp = app;
            _pendingLaunchPhase = LaunchPhase.Establishing;
            _pendingLaunchRemaining = EstablishBudget;

            // A mid-launch snapshot is not a useful save point.
            _autoSaveSuspended = true;
        }

        /// <summary>
        /// Whether a click-requested application launch is still in progress.
        /// </summary>
        /// <value>
        /// <see langword="true"/> while the machine is still working through a requested launch.
        /// </value>
        public bool AppLaunchPending
        {
            get { return _pendingLaunchPhase != LaunchPhase.Idle; }
        }

        /// <summary>
        /// Whether queued key taps are still being played out.
        /// </summary>
        /// <value>
        /// <see langword="true"/> while a tapped soft key or menu walk is still in progress.
        /// </value>
        public bool KeyTapsPending
        {
            get { return _tapCount > 0; }
        }

        /// <summary>
        /// Spends one tick's budget on a launch that was requested by a click.
        /// </summary>
        /// <param name="maxInstructions">
        /// The tick's instruction budget.
        /// </param>
        /// <returns>
        /// The number of instructions actually run.
        /// </returns>
        /// <remarks>
        /// The slice is capped so a single tick can never approach the host's 2000 ms watchdog
        /// limit, however generous a budget the host hands over.
        /// </remarks>
        private long AdvancePendingLaunch(int maxInstructions)
        {
            // Spend up to the CALLER's budget, no more. The host hands over one frame's worth
            // (about 16 000 instructions at 60 fps), which is what keeps a tick short - so there
            // is no need for a separate cap here, and imposing one would break Run's contract by
            // returning early from a caller that asked for millions.
            //
            // Each phase STOPS AS SOON AS THE KERNAL SAYS IT IS DONE, and the budget is only a
            // safety net. Measured 11 September 2026: the establish settles after 2 600 000
            // instructions against a 16 000 000 budget, and the application slot is set after
            // 100 000 against 12 000 000 - so nine tenths of a 28-million-instruction launch was
            // spent running a machine that had already finished.
            long spent = 0;
            while (spent < maxInstructions && _pendingLaunchPhase != LaunchPhase.Idle)
            {
                int slice = (int)(maxInstructions - spent);
                if (slice > LaunchPollStep) slice = LaunchPollStep;
                if (slice > _pendingLaunchRemaining) slice = _pendingLaunchRemaining;
                if (slice < 1) slice = 1;

                RunInstructions(slice);
                _pendingLaunchRemaining -= slice;
                spent += slice;

                if (_pendingLaunchPhase == LaunchPhase.Establishing)
                {
                    // A non-zero application slot is the KERNAL saying the cold establish is over.
                    // Falling out of the budget is the backstop for a machine that never gets there.
                    bool established = _mmu.Ram[CurrentAppSlot] != 0;
                    if (!established && _pendingLaunchRemaining > 0)
                    {
                        continue;
                    }

                    WriteLaunchStub(_mmu.Ram, (byte)_pendingLaunchApp);
                    _cpu.Registers.PC = LaunchStubBase;
                    _pendingLaunchPhase = LaunchPhase.Settling;
                    _pendingLaunchRemaining = LaunchSettleBudget;
                    _pendingLaunchTail = 0;
                    continue;
                }

                // Settling. The slot naming the application we asked for means it is up; give it
                // the banner tail to finish drawing, then stop.
                if (_pendingLaunchTail == 0 && _mmu.Ram[CurrentAppSlot] == (byte)_pendingLaunchApp)
                {
                    _pendingLaunchTail = LaunchBannerTail;
                }

                if (_pendingLaunchTail > 0)
                {
                    _pendingLaunchTail -= slice;
                    if (_pendingLaunchTail > 0 && _pendingLaunchRemaining > 0)
                    {
                        continue;
                    }
                }
                else if (_pendingLaunchRemaining > 0)
                {
                    continue;
                }

                _pendingLaunchPhase = LaunchPhase.Idle;
                _pendingLaunchTail = 0;
                _autoSaveSuspended = false;
                _autoSuspendTicks = 0;
            }

            return spent;
        }

        /// <summary>
        /// Cold-establish the system and leave it in a saved state that boots straight into the given
        /// built-in application (BASIC, the shell, …) on the next <see cref="Run"/>, instead of the
        /// fresh-boot recovery monitor.
        /// </summary>
        /// <param name="app">The built-in application to boot into.</param>
        /// <remarks>
        /// A fresh Commodore LCD with no battery-backed state cold-formats and lands in the recovery
        /// monitor; on the real machine an application is reached by selecting it from the built-in
        /// menu, which calls the KERNAL's launch routines. This reproduces that without the menu: it
        /// zero-fills RAM, runs the genuine KERNAL establish (force-format), then drives the same
        /// KERNAL launch routines (<c>L840F</c> find + <c>L8420</c> call-entry) from a tiny RAM stub to
        /// fresh-start the chosen application — the init event prints its banner and enters its input
        /// loop (e.g. BASIC's <c>READY.</c>). It runs tens of millions of instructions, so call it once
        /// at setup, not per frame.
        /// </remarks>
        public void BootToApp(CommodoreLcdApp app)
        {
            // ONE implementation of a launch, shared with the click path. This used to be a
            // separate copy that always spent its whole 28-million-instruction budget; it now
            // drives the same state machine, which stops as soon as the KERNAL says the
            // application is up. Same result, about a tenth of the work.
            //
            // The difference from RequestAppLaunch is only WHO turns the handle: this drives it to
            // completion before returning, because setup code and tests want a machine that is
            // ready when the call comes back, while a click hands it to Run and lets the host turn
            // the handle a frame at a time.
            RequestAppLaunch(app);

            while (_pendingLaunchPhase != LaunchPhase.Idle)
            {
                AdvancePendingLaunch(LaunchPollStep);
            }
        }

        /// <summary>
        /// Assemble the KERNAL launch stub for application <paramref name="idx"/> into RAM at
        /// <see cref="LaunchStubBase"/>. Running it fresh-launches the app via the KERNAL's own menu launch
        /// routines (init event then a run-event poll loop), exactly as the built-in menu would.
        /// </summary>
        /// <param name="ram">The 64 KB-mapped battery RAM to assemble into.</param>
        /// <param name="idx">The application index (see <see cref="CommodoreLcdApp"/>).</param>
        /// <remarks>
        /// Shared by <see cref="BootToApp"/> (which jumps straight to it) and <see cref="CaptureSuspendImage"/>
        /// (which plants it as the warm-boot resume target so a restored session relaunches its app clean).
        /// </remarks>
        private static void WriteLaunchStub(byte[] ram, byte idx)
        {
            // The loop entry sits after the one-time init preamble (find + set $0200/$0201 + sei +
            // KL_RESTOR + init = 20 bytes).
            byte loLoop = (byte)((LaunchStubBase + 20) & 0xFF);
            byte hiLoop = (byte)((LaunchStubBase >> 8) & 0xFF);
            byte[] stub =
            {
                // Replicate the KERNAL dispatcher's own launch (L8482): find the app (A=vis, X=idx),
                // set $0200/$0201, sei, then KL_RESTOR to swap the OUTGOING app's IRQ vectors back to
                // the KERNAL default — without this the boot picker's 60 Hz IRQ keeps redrawing its
                // clock/header over the launched app. Then send the init event.
                0xA2, idx, 0x20, KernalFindAppLo, KernalFindAppHi,           // ldx #idx ; jsr L840F
                0x8D, 0x01, 0x02,                                            // sta $0201
                0x8E, 0x00, 0x02,                                            // stx $0200
                0x78,                                                        // sei
                0x20, KernalRestorLo, KernalRestorHi,                        // jsr KL_RESTOR
                0xA2, AppEventInit, 0x20, KernalCallAppLo, KernalCallAppHi,  // ldx #$04 ; jsr L8420 (init)
                0xA2, idx, 0x20, KernalFindAppLo, KernalFindAppHi,           // loop: ldx #idx ; jsr L840F
                0xA2, AppEventRun, 0x20, KernalCallAppLo, KernalCallAppHi,   // ldx #$08 ; jsr L8420 (run)
                0x4C, loLoop, hiLoop,                                        // jmp loop
            };
            for (int i = 0; i < stub.Length; i++) ram[LaunchStubBase + i] = stub[i];
        }

        // ── Screen hit-testing (host pointer → app launch) ─────────────────
        /// <summary>
        /// Resolve the built-in application whose name is rendered at the given LCD text cell — e.g.
        /// the app picker's <c>BASIC</c> cell — or <c>null</c> when no known app name covers that cell.
        /// </summary>
        /// <param name="textRow">
        /// The visible text row (0-15).
        /// </param>
        /// <param name="textColumn">
        /// The visible text column (0-79).
        /// </param>
        /// <returns>
        /// The application whose on-screen name covers the cell, or <c>null</c>.
        /// </returns>
        /// <remarks>
        /// The real Commodore LCD prototype has NO touchscreen (the planned "Jane" GUI was never built
        /// into these ROMs). This is a host-side launcher tied to the text the ROM actually rendered on
        /// the LCD — clicking the word "BASIC" on the built-in menu resolves to <see cref="CommodoreLcdApp.Basic"/>.
        /// </remarks>
        public CommodoreLcdApp? ResolveAppAtTextCell(int textRow, int textColumn)
        {
            // The menu prints app names in uppercase (screen codes $01-$1A). Read the whole word under
            // the cell and match it against the known built-in application names.
            string word = ReadScreenWord(textRow, textColumn);
            switch (word)
            {
                case "BASIC": return CommodoreLcdApp.Basic;
                case "WORDPROC": return CommodoreLcdApp.WordProcessor;
                case "TERMINAL": return CommodoreLcdApp.Terminal;
                case "COMMAND": return CommodoreLcdApp.Menu;     // the COMMAND shell IS the app picker
                case "MONITOR": return CommodoreLcdApp.Monitor;
                case "TSHELL": return CommodoreLcdApp.TShell;
                case "MEMOPAD": return CommodoreLcdApp.MemoPad;
                case "CALC": return CommodoreLcdApp.Calc;
                case "CALCSHEET": return CommodoreLcdApp.CalcSheet;
                default: return null;
            }
        }

        /// <summary>
        /// Treat a pointer click at an LCD pixel as a tap on whatever app name is drawn there: if it
        /// resolves to a known built-in application, fresh-launch it (the same path
        /// <see cref="BootToApp"/> uses) and return <c>true</c>.
        /// </summary>
        /// <param name="pixelX">
        /// The horizontal LCD pixel (0..<see cref="CommodoreLcdDisplay.ScreenWidth"/>-1).
        /// </param>
        /// <param name="pixelY">
        /// The vertical LCD pixel (0..<see cref="CommodoreLcdDisplay.ScreenHeight"/>-1).
        /// </param>
        /// <returns>
        /// <c>true</c> when a known app name covered the pixel and was launched; otherwise <c>false</c>.
        /// </returns>
        /// <remarks>
        /// This is the host-side hit-test the front end calls on a click — the prototype has no real
        /// touchscreen, so the click acts on the on-screen menu text rather than on emulated touch
        /// hardware. The screen is read BEFORE the launch (which cold-establishes), so the resolution
        /// uses the menu that was visible when the user clicked.
        /// </remarks>
        public bool TryLaunchAppAtPixel(int pixelX, int pixelY)
        {
            // 80x16 text over the 480x128 panel → 6x8 px per cell.
            int charW = CommodoreLcdDisplay.ScreenWidth / 80;
            int charH = CommodoreLcdDisplay.ScreenHeight / 16;
            if (charW <= 0 || charH <= 0) return false;

            int col = pixelX / charW;
            int row = pixelY / charH;
            CommodoreLcdApp? app = ResolveAppAtTextCell(row, col);
            if (app == null) return false;

            RequestAppLaunch(app.Value);
            return true;
        }

        /// <summary>
        /// Last primary-button level seen, so a press EDGE can be told from a hold.
        /// </summary>
        private bool _absolutePointerButton1;

        /// <summary>
        /// Last position the host gave us, or -1 when it has given none yet.
        /// </summary>
        private int _lastPointerX = -1;

        /// <summary>
        /// Vertical half of the last position the host gave us.
        /// </summary>
        private int _lastPointerY = -1;

        // ── IPointerInputMachine ───────────────────────────────────────────

        /// <summary>
        /// Takes relative pointer movement and the button state from the host.
        /// </summary>
        /// <param name="deltaX">
        /// Horizontal movement; this machine has no use for it.
        /// </param>
        /// <param name="deltaY">
        /// Vertical movement; likewise.
        /// </param>
        /// <param name="button1">
        /// True while the primary button is held.
        /// </param>
        /// <param name="button2">
        /// Ignored — one button is all this machine reads.
        /// </param>
        /// <remarks>
        /// <para><b>Why a machine with no mouse implements this</b></para>
        /// It has no pointing hardware, so a RELATIVE delta means nothing to it — there is
        /// nowhere for the movement to go. The BUTTON still means something: a press taps
        /// whatever is drawn where the host last said the pointer was.
        ///
        /// <para>This contract used to be missing, because the machine reached the host through a
        /// bespoke click interface that has since been retired in favour of the shared pointer
        /// path. Without it the host's own checks read the machine as taking no pointer input at
        /// all and said exactly that — "does not accept pointer input". Declaring it puts the
        /// machine back on the ordinary route every other machine uses.</para>
        /// </remarks>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            bool pressEdge = button1 && !_absolutePointerButton1;
            _absolutePointerButton1 = button1;

            // A tap needs somewhere to land. Until the host has given a position there is nothing
            // under the pointer to act on, so the press is simply noted.
            if (pressEdge && _lastPointerX >= 0 && _lastPointerY >= 0)
            {
                TryTapAtPixel(_lastPointerX, _lastPointerY);
            }
        }

        // ── IAbsolutePointerMachine ────────────────────────────────────────

        /// <inheritdoc/>
        public bool AbsolutePointerSupported => true;

        /// <inheritdoc/>
        /// <remarks>
        /// On by default. The LCD has no mouse hardware at all, so there is no relative path for
        /// this to compete with — pointing at the screen IS the machine's pointing device.
        /// </remarks>
        public bool AbsolutePointerEnabled { get; set; } = true;

        /// <inheritdoc/>
        /// <remarks>
        /// True: the LCD draws no pointer of its own, so the host must keep showing its cursor or
        /// the user is pointing at nothing.
        /// </remarks>
        public bool ShowHostCursor { get; private set; } = true;

        /// <inheritdoc/>
        public int PointerScreenWidth => CommodoreLcdDisplay.ScreenWidth;

        /// <inheritdoc/>
        public int PointerScreenHeight => CommodoreLcdDisplay.ScreenHeight;

        /// <inheritdoc/>
        /// <remarks>
        /// Acts on the PRESS EDGE only. Motion alone does nothing and the button being held down
        /// does nothing further: the LCD's hit test launches apps and presses soft keys, so
        /// repeating it for every motion event while a button was held would relaunch an app
        /// dozens of times during one drag.
        /// </remarks>
        public bool MovePointerAbsolute(int x, int y, bool button1, bool button2)
        {
            bool pressEdge = button1 && !_absolutePointerButton1;
            _absolutePointerButton1 = button1;
            _lastPointerX = x;
            _lastPointerY = y;

            if (!AbsolutePointerEnabled) return false;
            if (pressEdge) TryTapAtPixel(x, y);

            // The position was accepted whether or not anything was drawn under it — "nothing
            // there to tap" is not a failure to deliver, and reporting it as one would make a
            // host fall back to a relative path this machine does not have.
            return true;
        }

        /// <summary>
        /// Taps whatever the LCD draws at the given guest pixel — an app name, a soft key, or an
        /// item in a pop-up list.
        /// </summary>
        /// <param name="pixelX">
        /// The horizontal LCD framebuffer pixel.
        /// </param>
        /// <param name="pixelY">
        /// The vertical LCD framebuffer pixel.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when something at that pixel acted on the tap.
        /// </returns>
        private bool TryTapAtPixel(int pixelX, int pixelY)
        {
            // IGNORE a click while earlier click work is still playing out.
            //
            // A click is hit-tested against the screen as it is RIGHT NOW, but the key it resolves
            // to is played out over the following frames. So a second click landing before the
            // first has been delivered reads a screen that has not caught up yet, resolves against
            // the old soft-key bar, and presses something the user did not aim at. Reported
            // 11 September 2026 as F1-F8 "not matching, it seems to live its own life".
            //
            // Dropping the click is right rather than merely convenient: on the real machine you
            // cannot press a second soft key before the first has been released either.
            if (_tapCount > 0 || _pendingLaunchPhase != LaunchPhase.Idle)
            {
                return false;
            }

            // 80x16 text over the 480x128 panel → 6x8 px per cell.
            int charW = CommodoreLcdDisplay.ScreenWidth / 80;
            int charH = CommodoreLcdDisplay.ScreenHeight / 16;
            if (charW <= 0 || charH <= 0) return false;

            int col = pixelX / charW;
            int row = pixelY / charH;
            if (col < 0 || col >= 80 || row < 0 || row >= 16) return false;

            // 1) An app name drawn at this cell (the built-in app picker rows) → fresh-launch it.
            CommodoreLcdApp? app = ResolveAppAtTextCell(row, col);
            if (app != null)
            {
                RequestAppLaunch(app.Value);
                return true;
            }

            // 2) The BOTTOM row is the F1-F8 soft-key bar — RENAME/COPY/DIRECTORY/SCRATCH/CLOCK/RS-232/
            //    SYSTEM in the shell, GRAPHIC/DLOAD"/DIRECTORY/SCNCLR/DSAVE"/RUN/POPUPS/EXIT in BASIC.
            //    The eight labels sit in eight even 10-column fields, so a tap there presses the matching
            //    function key (a real keystroke — NOT a cold relaunch like an app tap). SYSTEM (F7 here)
            //    opens the system pop-up menu; navigating that pop-up by click is a follow-up.
            if (row == SoftKeyBarRow)
            {
                int fIndex = col / 10;
                if (fIndex > 7) fIndex = 7;
                TapKey(SoftKeyHostKeys[fIndex]);
                return true;
            }

            // 3) A click inside a vertical menu/pop-up list (e.g. the SYSTEM menu's AUTO-OFF options):
            //    move the list's highlight onto the clicked item with the cursor keys.
            if (TryMoveMenuHighlight(row, col)) return true;

            return false;
        }

        // Click-to-select inside a vertical menu list (the SYSTEM pop-up's option column, a directory
        // chooser, …). The list marks its current item with a reverse-video highlight; tapping another
        // item moves that highlight onto the clicked row with the cursor keys. The screen can show
        // several highlights at once (the picker behind, the pop-up's value, the soft-key bar), so we
        // pick the reverse-video row NEAREST the click whose columns overlap it — that is the list the
        // click landed in. No RETURN: on these settings menus the highlighted value IS the selection,
        // confirmed by the EXIT soft-key (itself clickable).
        private bool TryMoveMenuHighlight(int clickRow, int clickCol)
        {
            byte[] ram = _mmu.Ram;
            int scanBase = (_lcd.ScrollY * 128) + (_lcd.ScrollX & 0x7F);
            int mask = ram.Length - 1;

            // The clicked row must carry an option NEAR the click (real menu text, not empty space well
            // off to the side) — clicking the gap inside "5 MIN." still counts because text is adjacent.
            bool hasContent = false;
            for (int c = clickCol - 3; c <= clickCol + 3 && !hasContent; c++)
            {
                if (c < 0 || c >= 80) continue;
                if ((ram[(scanBase + clickRow * 128 + c) & mask] & 0x7F) > 0x20) hasContent = true;
            }
            if (!hasContent) return false;

            // The list's current item is a reverse-video highlight. Pick the NEAREST reverse-video row
            // (excluding the soft-key bar, which is not a vertical list) whose reverse-video column span
            // contains the clicked column — that is the list the click landed in.
            int bestRow = -1;
            int bestDist = int.MaxValue;
            for (int r = 0; r < 16; r++)
            {
                if (r == clickRow || r == SoftKeyBarRow) continue;

                int minC = -1, maxC = -1;
                for (int c = 0; c < 80; c++)
                {
                    if ((ram[(scanBase + r * 128 + c) & mask] & 0x80) != 0)
                    {
                        if (minC < 0) minC = c;
                        maxC = c;
                    }
                }
                if (minC < 0 || clickCol < minC || clickCol > maxC) continue;

                int dist = r > clickRow ? r - clickRow : clickRow - r;
                if (dist < bestDist) { bestDist = dist; bestRow = r; }
            }
            if (bestRow < 0) return false;

            // Walk the highlight from bestRow onto the clicked row with the cursor keys. Each step uses
            // a short hold + a long release gap so the KERNAL debounces them as DISTINCT presses (a held
            // or too-rapid key reads as one).
            int delta = clickRow - bestRow;
            HostKey arrow = delta > 0 ? HostKey.Down : HostKey.Up;
            int steps = delta > 0 ? delta : -delta;
            for (int i = 0; i < steps; i++) TapKey(arrow, TapHoldScans, RepeatTapGapScans);
            return true;
        }

        // The on-screen F1-F8 soft-key bar lives on the bottom visible text row.
        private const int SoftKeyBarRow = 15;

        // F1..F8 in left-to-right soft-key order.
        private static readonly HostKey[] SoftKeyHostKeys =
        {
            HostKey.F1, HostKey.F2, HostKey.F3, HostKey.F4, HostKey.F5, HostKey.F6, HostKey.F7, HostKey.F8,
        };

        // Tap a key as a real keystroke (function key, cursor key, …): hold it long enough for the
        // KERNAL's 60 Hz scan to register exactly one press, then release. Runs synchronously (like
        // BootToApp); the host calls this on the emulation thread and the action it triggers (directory
        // listing, save prompt, the SYSTEM pop-up, a highlight move) then plays out in the run loop.
        private void TapKey(HostKey key) => TapKey(key, TapHoldScans, TapGapScans);

        // As above, with explicit hold/release durations (cursor-key navigation needs a longer release
        // gap so repeated same-key taps debounce as distinct presses).
        private void TapKey(HostKey key, int holdScans, int gapScans)
        {
            // ENQUEUED, not run here. This used to press the key and run the machine on the spot -
            // 1.4 million instructions for a soft key, and up to 34 million for a menu-highlight
            // walk of fifteen cursor taps. On the emulation thread, inside one tick, holding the
            // engine lock: exactly what the host's 2000 ms watchdog exists to stop. The taps are
            // played out by AdvancePendingTaps, a bounded slice per tick.
            if (_tapCount >= PendingTapCapacity)
            {
                // Full queue: drop the tap rather than block. Fifteen is the deepest a menu walk
                // goes, so this only happens if something is spamming clicks, and dropping one is
                // far better than freezing the machine.
                return;
            }

            int slot = (_tapHead + _tapCount) % PendingTapCapacity;
            _tapKeys[slot] = key;
            _tapHoldScans[slot] = holdScans;
            _tapGapScans[slot] = gapScans;
            _tapCount++;
        }

        /// <summary>
        /// Plays out queued key taps, a bounded slice per call.
        /// </summary>
        /// <param name="maxInstructions">
        /// The tick's instruction budget.
        /// </param>
        /// <returns>
        /// The number of instructions actually run.
        /// </returns>
        /// <remarks>
        /// A tap is a press held for a while, then a release followed by a gap - the gap is what
        /// makes the KERNAL's scan debounce repeated presses of the same key as distinct. Both
        /// halves are spent in slices so no single tick can approach the host's watchdog limit.
        /// </remarks>
        private long AdvancePendingTaps(int maxInstructions)
        {
            // As with a launch: spend up to the CALLER's budget, so the host's per-frame budget
            // is what keeps any one tick short.
            //
            // The phases are measured in the keyboard's own 60 Hz SCANS. They used to be measured
            // in instructions - 700 000 to hold a key, which is about 2.8 seconds of emulated time
            // and forty times longer than the paste queue holds one. Worse, the number silently
            // changed meaning when the scheduler moved to a per-cycle wheel, making every tap four
            // times longer again. A scan is what the KERNAL samples the matrix on, so it means the
            // same thing however the machine is clocked.
            long spent = 0;
            while (spent < maxInstructions && _tapCount > 0)
            {
                int slot = _tapHead;

                if (!_tapPressed)
                {
                    _keyboard.KeyDown(_tapKeys[slot]);
                    _tapPressed = true;
                    _tapPhaseStartScan = _keyboard.ScanCount;
                }

                int slice = (int)(maxInstructions - spent);
                if (slice > TapSliceInstructions) slice = TapSliceInstructions;
                if (slice < 1) slice = 1;

                RunInstructions(slice);
                spent += slice;

                long scansDone = _keyboard.ScanCount - _tapPhaseStartScan;

                if (_tapHoldScans[slot] > 0)
                {
                    if (scansDone < _tapHoldScans[slot])
                    {
                        continue;
                    }

                    // Hold satisfied: release, and start the gap from this scan.
                    _keyboard.KeyUp(_tapKeys[slot]);
                    _tapHoldScans[slot] = 0;
                    _tapPhaseStartScan = _keyboard.ScanCount;
                    continue;
                }

                if (scansDone < _tapGapScans[slot])
                {
                    continue;
                }

                _tapHead = (_tapHead + 1) % PendingTapCapacity;
                _tapCount--;
                _tapPressed = false;
            }

            return spent;
        }

        // Read the contiguous run of letters (screen codes $01-$1A = A-Z) covering the given cell, so a
        // click anywhere on "BASIC" yields the whole word. Returns "" when the cell is not a letter.
        private string ReadScreenWord(int textRow, int textColumn)
        {
            if (textRow < 0 || textRow >= 16 || textColumn < 0 || textColumn >= 80) return string.Empty;

            byte[] ram = _mmu.Ram;
            int rowBase = (_lcd.ScrollY * 128) + (_lcd.ScrollX & 0x7F) + textRow * 128;

            // Walk left to the start of the word, then read right while the cells are letters.
            int start = textColumn;
            while (start > 0 && IsScreenLetter(ram[(rowBase + start - 1) & (ram.Length - 1)])) start--;

            System.Text.StringBuilder word = new System.Text.StringBuilder();
            for (int c = start; c < 80; c++)
            {
                byte code = (byte)(ram[(rowBase + c) & (ram.Length - 1)] & 0x7F);
                if (code < 0x01 || code > 0x1A) break;
                word.Append((char)('A' + code - 1));
            }
            return word.ToString();
        }

        // True when the screen-RAM byte (reverse-video bit masked off) is an uppercase letter cell.
        private static bool IsScreenLetter(byte raw)
        {
            byte code = (byte)(raw & 0x7F);
            return code >= 0x01 && code <= 0x1A;
        }

        // ── Private methods ────────────────────────────────────────────────
        // Wired-OR the two VIA IRQ outputs and the ACIA onto the single 65C02 IRQ line. The line
        // is level-sensitive, so we assert while any of them is asserting and release otherwise.
        private void UpdateIrqLine()
        {
            if (_via0Irq || _via1Irq || _aciaIrq)
                _cpu.RaiseInterrupt(IrqType.IRQ);
            else
                _cpu.ClearInterrupt(IrqType.IRQ);
        }

        // ── Bus construction ───────────────────────────────────────────────
        private static (SystemBus.SystemBus bus, CpuMOS6502 cpu, CommodoreLcdMmu mmu, byte[] charRom, RomSlotResult[] romReport) BuildComponents()
        {
            // Resolve the five ROM slots once. Each ROM is the file in the per-machine ROMs folder
            // — <Documents>\RetroCore\Machines\CommodoreLCD\ROMs (the [MediaDirectory] firmware home) —
            // or a RomManager override. There are no ROM bytes in the code: with no good file the ROM is
            // empty (all zero bytes) and the slot is reported missing in the ROM report.
            RomSlotResult[] roms = ResolveRoms();

            // Assemble the 128 KB ROM from the resolved sockets (low-to-high so the KERNAL/U102 lands at
            // the top of the physical space, where the reset vectors live).
            byte[] rom = CommodoreLcdMmu.AssembleRom(
                RomOrEmpty(roms, "spreadsheet", CommodoreLcdRoms.ApplicationRomSize),
                RomOrEmpty(roms, "wordprocessor", CommodoreLcdRoms.ApplicationRomSize),
                RomOrEmpty(roms, "applications", CommodoreLcdRoms.ApplicationRomSize),
                RomOrEmpty(roms, "kernal", CommodoreLcdRoms.ApplicationRomSize));

            // The 4 KB LCD character generator (resolved the same way) feeds the display in the ctor.
            byte[] charRom = RomOrEmpty(roms, "character", CommodoreLcdRoms.CharacterRomSize);

            // The MMU gate array IS the memory system — it owns the whole $0000-$FFFF CPU window,
            // banks the 256 KB physical space, and decodes the on-chip I/O and control registers.
            CommodoreLcdMmu mmu = new CommodoreLcdMmu(rom, DefaultRamSize);

            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    .Chip(mmu, "MMU")
                .Build();

            // GTE G65SC102 is a CMOS 65C02-class part → CMOS_65C02 variant.
            CpuMOS6502 cpu = new CpuMOS6502(bus, CpuLevel6502.CMOS_65C02);
            return (bus, cpu, mmu, charRom, roms);
        }

        /// <summary>
        /// Runs the ROM lookup for the machine and gives the report the constructor records.
        /// </summary>
        /// <remarks>
        /// One thing is done on top of the plain lookup: a ROM picked by an override that is not
        /// the slot's size is reported as a size mismatch, because the lookup takes an override as
        /// it is and the socket cannot be fitted with it. A file found by name was already checked
        /// against the slot's size.
        /// </remarks>
        /// <returns>
        /// One result per declared slot, in the order the slots are declared.
        /// </returns>
        private static RomSlotResult[] ResolveRoms()
        {
            System.Collections.Generic.IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(typeof(CommodoreLcdMachine));
            RomSlotResult[] report = new RomSlotResult[resolved.Count];
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult result = resolved[i];
                MachineRomAttribute? declared = MachineRomAttribute.Find(typeof(CommodoreLcdMachine), result.Slot);
                if (result.IsSatisfied && declared != null && declared.Sizes.Length > 0
                    && Array.IndexOf(declared.Sizes, result.Data.Length) < 0)
                {
                    result = new RomSlotResult(result.Slot, RomSlotState.SizeMismatch, result.Required, result.Description,
                        result.ResolvedPath, Array.Empty<byte>(), result.Md5,
                        System.IO.Path.GetFileName(result.ResolvedPath) + " is " + result.Data.Length
                            + " bytes; the ROM is " + declared.Sizes[0] + " bytes");
                }
                report[i] = result;
            }
            return report;
        }

        /// <summary>
        /// Gives one ROM's image from the ROM report: the slot's bytes when the slot has a good file
        /// of the ROM's size, else a ROM-sized array of zeros. There is deliberately NO built-in dump
        /// to fall back to: an empty ROM and a slot reported missing are what the user gets, and the
        /// host says which file to put where.
        /// </summary>
        /// <param name="report">
        /// The report from <see cref="ResolveRoms"/>.
        /// </param>
        /// <param name="slot">
        /// The slot id (<c>kernal</c> / <c>applications</c> / <c>wordprocessor</c> / <c>spreadsheet</c> / <c>character</c>).
        /// </param>
        /// <param name="size">
        /// The ROM's size in bytes.
        /// </param>
        /// <returns>
        /// The bytes to fit.
        /// </returns>
        private static byte[] RomOrEmpty(RomSlotResult[] report, string slot, int size)
        {
            for (int i = 0; i < report.Length; i++)
            {
                RomSlotResult r = report[i];
                if (string.Equals(r.Slot, slot, StringComparison.OrdinalIgnoreCase)
                    && r.IsSatisfied && r.Data.Length == size)
                {
                    return r.Data;
                }
            }
            return new byte[size];
        }

        // ── Nested types ───────────────────────────────────

        /// <summary>
        /// Which stage a click-requested application launch has reached.
        /// </summary>
        private enum LaunchPhase
        {
            /// <summary>No launch is in progress.</summary>
            Idle = 0,

            /// <summary>Running the KERNAL establish that follows a cold start.</summary>
            Establishing = 1,

            /// <summary>Running the application's own start-up after the launch stub was planted.</summary>
            Settling = 2,
        }

    }
}
