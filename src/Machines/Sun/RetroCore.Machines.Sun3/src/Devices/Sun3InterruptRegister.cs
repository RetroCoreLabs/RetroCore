//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// Register map of the Sun-3 interrupt register for the Cli chip browser.
    /// </summary>
    public enum Sun3InterruptRegisterMap
    {
        /// <summary>
        /// The 8-bit interrupt enable byte at OBIO <c>0x0A0000</c>.
        /// </summary>
        [System.ComponentModel.Description("Interrupt register -- master enable, soft interrupts 1-3, video and clock enables")]
        [ChipRegisterBits(typeof(Sun3InterruptBits), Access = RegisterAccess.ReadWrite)]
        Interrupt = 0,
    }

    /// <summary>
    /// Bits of the Sun-3 interrupt register, as named by the
    /// <see cref="Sun3InterruptRegister"/> <c>IREG_*</c> constants.
    /// </summary>
    /// <remarks>
    /// Bit 6 is left out: no constant or comment in this code names it.
    /// </remarks>
    [System.Flags]
    public enum Sun3InterruptBits : byte
    {
        /// <summary>
        /// Bit 0 -- master interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("INTS_ENAB: master enable for every hardware and soft interrupt (not the clock NMI at level 7)")]
        InterruptsEnable = 1 << 0,

        /// <summary>
        /// Bit 1 -- soft interrupt 1.
        /// </summary>
        [System.ComponentModel.Description("SOFT_INT_1: soft interrupt at level 1")]
        SoftInt1 = 1 << 1,

        /// <summary>
        /// Bit 2 -- soft interrupt 2.
        /// </summary>
        [System.ComponentModel.Description("SOFT_INT_2: soft interrupt at level 2")]
        SoftInt2 = 1 << 2,

        /// <summary>
        /// Bit 3 -- soft interrupt 3.
        /// </summary>
        [System.ComponentModel.Description("SOFT_INT_3: soft interrupt at level 3")]
        SoftInt3 = 1 << 3,

        /// <summary>
        /// Bit 4 -- video interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("VIDEO_ENAB: frame buffer (bwtwo / cgfour) interrupt at level 4 enabled")]
        VideoEnable = 1 << 4,

        /// <summary>
        /// Bit 5 -- clock interrupt at level 5.
        /// </summary>
        [System.ComponentModel.Description("CLOCK_ENAB_5: 100 Hz clock interrupt at level 5 enabled")]
        ClockEnable5 = 1 << 5,

        /// <summary>
        /// Bit 7 -- clock NMI at level 7.
        /// </summary>
        [System.ComponentModel.Description("CLOCK_ENAB_7: 100 Hz clock NMI at level 7 enabled")]
        ClockEnable7 = 1 << 7,
    }

    /// <summary>
    /// Sun-3 Interrupt register at OBIO <c>0x0A0000</c>. A single 8-bit
    /// register that gates the soft and hard interrupt sources before they
    /// reach the 68020. Promoted from a storage stub into a full interrupt
    /// aggregator matching the legacy
    /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c>
    /// <c>OnDeviceInterrupt</c> / <c>OnClockInterrupt</c> / <c>IplCheck</c>
    /// implementation (lines 1576-1683), which in turn mirrors TME's
    /// <c>sun3-mainbus.c</c> <c>_tme_sun3_ipl_check</c>.
    /// </summary>
    /// <remarks>
    /// <para>Bit layout (per legacy <c>MachineSun3Memory.cs</c> constants
    /// <c>IREG_*</c> lines 413-419, sourced from TME <c>sun3-impl.h</c>):</para>
    /// <list type="bullet">
    ///   <item><description>Bit 7 <c>IREG_CLOCK_ENAB_7</c> -- enable 100 Hz clock NMI (IPL 7) from the Intersil 7170.</description></item>
    ///   <item><description>Bit 5 <c>IREG_CLOCK_ENAB_5</c> -- enable 100 Hz clock interrupt at IPL 5 (level-triggered, MC68020).</description></item>
    ///   <item><description>Bit 4 <c>IREG_VIDEO_ENAB</c> -- enable bwtwo / cgX video interrupts.</description></item>
    ///   <item><description>Bit 3 <c>IREG_SOFT_INT_3</c> -- soft interrupt 3 (IPL 3 when set + INTS_ENAB).</description></item>
    ///   <item><description>Bit 2 <c>IREG_SOFT_INT_2</c> -- soft interrupt 2 (IPL 2 when set + INTS_ENAB).</description></item>
    ///   <item><description>Bit 1 <c>IREG_SOFT_INT_1</c> -- soft interrupt 1 (IPL 1 when set + INTS_ENAB).</description></item>
    ///   <item><description>Bit 0 <c>IREG_INTS_ENAB</c> -- master interrupt enable (gates every hardware + soft source except the unmasked clock NMI at IPL 7).</description></item>
    /// </list>
    ///
    /// <para>The aggregator owns four pieces of state:</para>
    /// <list type="bullet">
    ///   <item><description>The raw 8-bit <c>_reg</c> -- visible via <see cref="ReadByte"/> / <see cref="WriteByte"/> for the PROM and OS.</description></item>
    ///   <item><description>An <c>_intSignals</c> bitmask (bit N = IPL N currently asserted by some hardware source) -- updated by <see cref="SetScsiPending"/>, <see cref="SetSccConsolePending"/>, <see cref="SetSccKeyboardPending"/>, <see cref="SetLancePending"/>, and <see cref="SetVideoPending"/>.</description></item>
    ///   <item><description>A latched <c>_clockSignalSource</c> -- the IPL the clock was routed to on the most recent assert; needed because the deassert callback fires after the IREG bits may have changed and must clear the same line that was raised.</description></item>
    ///   <item><description>A latched <c>_lastIplDriven</c> -- the IPL most recently pushed through <see cref="OnIplChanged"/>; <see cref="RecomputeIpl"/> only fires the event when the resolved IPL actually changes, mirroring the legacy <c>_lastIplDriven</c> comparison.</description></item>
    /// </list>
    ///
    /// <para>Priority (per legacy <see cref="RecomputeIpl"/> -- scan high-to-low):
    /// hardware IPL 7..1 first, then SOFT_INT_3 → IPL 3, SOFT_INT_2 → IPL 2,
    /// SOFT_INT_1 → IPL 1 (soft only raises the level if it is higher than
    /// whatever hardware already asserted). The clock NMI at IPL 7 is the only
    /// source that is NOT gated by INTS_ENAB -- the legacy comment block in
    /// <c>OnClockInterrupt</c> documents this explicitly.</para>
    ///
    /// <para>Legacy preservation: every comment, every bit constant, and the
    /// IPL-resolution loop are lifted directly from
    /// <c>MachineSun3Memory.cs</c>; no semantics invented.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 INTREG",
        Description = "Sun-3 interrupt register (OBIO 0x0A0000) -- gates soft, video and clock interrupts to the 68020",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Interrupt register")]
    [ChipRegisterMap(typeof(Sun3InterruptRegisterMap))]
    public sealed class Sun3InterruptRegister : ChipBase, IMemoryDevice
    {
        /// <summary>OBIO base for the Interrupt register (Sun-3).</summary>
        public const uint OBIO_BASE = 0x000A_0000u;

        /// <summary>Single-byte register window size.</summary>
        public const uint SIZE = 1;

        /// <summary>Bit 0 -- master interrupt enable. Gates every hardware + soft source (the legacy comment in <c>IplCheck</c> documents this gate explicitly).</summary>
        public const byte IREG_INTS_ENAB = 0x01;

        /// <summary>Bit 1 -- soft interrupt 1 (IPL 1).</summary>
        public const byte IREG_SOFT_INT_1 = 0x02;

        /// <summary>Bit 2 -- soft interrupt 2 (IPL 2).</summary>
        public const byte IREG_SOFT_INT_2 = 0x04;

        /// <summary>Bit 3 -- soft interrupt 3 (IPL 3).</summary>
        public const byte IREG_SOFT_INT_3 = 0x08;

        /// <summary>Bit 4 -- enable video subsystem interrupts (bwtwo / cgX) at IPL 4 (SunOS IR_ENA_VID4).</summary>
        public const byte IREG_VIDEO_ENAB = 0x10;

        /// <summary>Bit 5 -- enable 100 Hz clock interrupt at IPL 5 (level-triggered on MC68020).</summary>
        public const byte IREG_CLOCK_ENAB_5 = 0x20;

        /// <summary>Bit 7 -- enable 100 Hz clock NMI at IPL 7.</summary>
        public const byte IREG_CLOCK_ENAB_7 = 0x80;

        /// <summary>Legacy alias for <see cref="IREG_INTS_ENAB"/> retained for callers that adopted the pre-aggregator naming.</summary>
        public const byte IREG_ALL_ENAB = IREG_INTS_ENAB;

        // ── Sun-3 device → IPL mapping (per legacy SiBoard_OnInterrupt / Lance_OnInterrupt / SccConsole_OnIRQ / SccKeyboard_OnIRQ at MachineSun3Memory.cs lines 1669-1682, and the bwtwo IPL via IREG_VIDEO_ENAB) ──
        // Documented as constants so callers don't have to recall the magic
        // numbers; matches the Sun-3 hardware interrupt routing table.

        /// <summary>SCSI (Sun3SIBoard NCR5380) interrupts route to IPL 2 per legacy <c>SiBoard_OnInterrupt</c>.</summary>
        public const int IplScsi = 2;

        /// <summary>LANCE Ethernet interrupts route to IPL 3 per legacy <c>Lance_OnInterrupt</c>.</summary>
        public const int IplLance = 3;

        /// <summary>SCC (console + keyboard) interrupts route to IPL 6 per legacy <c>SccConsole_OnIRQ</c> / <c>SccKeyboard_OnIRQ</c>.</summary>
        public const int IplScc = 6;

        /// <summary>
        /// Video (bwtwo / cgX VSYNC IRQ) routes to IPL 4 when <see cref="IREG_VIDEO_ENAB"/> is set; otherwise the source is masked.
        /// </summary>
        /// <remarks>
        /// SunOS 4.1.3 sun3/interreg.h names the bit <c>IR_ENA_VID4</c>, "enable video level 4
        /// interrupt", sun3/locore.s <c>setintrenable</c> sets it, and conf.common/master configures
        /// the 3/60 bwtwo and cgfour at <c>priority 4</c>. The legacy machine used IPL 3, which the
        /// kernel's level-4 handler never sees.
        /// </remarks>
        public const int IplVideo = 4;

        /// <summary>Memory parity-error interrupt routes to IPL 7 per legacy <c>MachineSun3Memory.cs:2265</c> (assert) / <c>:2668</c> (deassert).</summary>
        public const int IplMemoryError = 7;

        private byte _reg;
        private ushort _memoryType;

        // Per-source latched assertion state. The aggregator OR-folds these
        // into _intSignals every time a source toggles, then runs the priority
        // resolver. Mirrors the per-IPL bitmask the legacy maintains in
        // _intSignals (MachineSun3Memory.cs:406) -- but expressed per source
        // here so the SCC bit (OR of console + keyboard) stays correct when
        // one chip releases its IRQ line before the other.
        private bool _scsiPending;
        private bool _sccConsolePending;
        private bool _sccKeyboardPending;
        private bool _lancePending;
        private bool _videoPending;
        private bool _memoryErrorPending;

        // _intSignals tracks the OR of every gated hardware source per IPL,
        // exactly as the legacy field at MachineSun3Memory.cs:406 does.
        // Bit N (1..7) is set when some currently-enabled hardware source is
        // driving IPL N. Soft interrupts and the clock NMI are NOT folded in
        // here -- they're consulted directly by RecomputeIpl from the IREG
        // bits at evaluation time, matching the legacy IplCheck() shape.
        private byte _intSignals;

        // Clock NMI source latch. The Intersil 7170 raises and then releases
        // its open-drain interrupt line; the IREG bits route that pulse to
        // either IPL 5 (CLOCK_ENAB_5) or IPL 7 (CLOCK_ENAB_7). The deassert
        // callback fires after the IREG bits may have changed, so we latch
        // which IPL was selected on the matching assert and clear THAT line
        // on release. Matches the legacy _lastClockSignal at
        // MachineSun3Memory.cs:408 + the _lastClockSignal/return idiom in
        // OnClockInterrupt at lines 1601-1624.
        private int _clockSignalSource;
        private bool _clockAsserted;

        // Memoised highest IPL most recently pushed through OnIplChanged.
        // RecomputeIpl only fires the event when this value changes,
        // matching the legacy _lastIplDriven comparison at
        // MachineSun3Memory.cs:407 + the diff guard at line 1659.
        private int _lastIplDriven;

        /// <summary>
        /// Highest-IPL change subscription. Subscribers should drive their CPU
        /// pending-interrupt line off this event:
        /// <code>
        /// intReg.OnIplChanged += ipl =>
        /// {
        ///     cpu.PendingInterruptLevel = ipl;
        ///     cpu.PendingInterruptVector = 0;  // auto-vectored on Sun-3
        /// };
        /// </code>
        /// The event fires exactly once per genuine transition; redundant
        /// "same IPL again" updates are filtered inside <see cref="RecomputeIpl"/>.
        /// </summary>
        /// <param name="highestIpl">Highest currently-pending IPL after applying every gate, in <c>[0, 7]</c>. <c>0</c> means no interrupt is currently driving the CPU.</param>
        public delegate void IplChangedHandler(int highestIpl);

        /// <summary>Fires when the highest gated IPL transitions; one event per genuine edge.</summary>
        public event IplChangedHandler? OnIplChanged;

        /// <summary>
        /// Diagnostic trace callback for every CPU-side read/write of the
        /// IREG byte. Off by default (null = single branch-predicted compare).
        /// Used by tests to capture the kernel's gate-bit manipulation pattern
        /// (which is otherwise opaque -- the kernel programs INTS_ENAB +
        /// CLOCK_ENAB bits in every clock-NMI tick and at each state transition).
        /// </summary>
        public delegate void IregAccessHandler(byte value, bool isWrite);

        /// <summary>See <see cref="IregAccessHandler"/>.</summary>
        public event IregAccessHandler? OnRegisterAccess;

        /// <summary>Construct the register in cold-boot state (all bits clear; nothing enabled, no IRQs latched).</summary>
        public Sun3InterruptRegister()
        {
            Name = "Sun-3 INTREG";
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _reg = 0;
            _intSignals = 0;
            _scsiPending = false;
            _sccConsolePending = false;
            _sccKeyboardPending = false;
            _lancePending = false;
            _videoPending = false;
            _memoryErrorPending = false;
            _clockSignalSource = 0;
            _clockAsserted = false;
            _lastIplDriven = 0;
            // No OnIplChanged event on Reset -- subscribers (CPU) are responsible
            // for clearing their own PendingInterruptLevel as part of the
            // machine's Reset(). Firing here would race with the CPU reset
            // path which has its own SR / interrupt-mask handling.
        }

        /// <summary>Raw 8-bit register value as last written by software.</summary>
        public byte Register => _reg;

        /// <summary>True when bit 0 (master enable) is set -- gate for every device + soft interrupt source.</summary>
        public bool MasterEnabled => (_reg & IREG_INTS_ENAB) != 0;

        /// <summary>Highest IPL most recently pushed through <see cref="OnIplChanged"/>. Useful for tests + diagnostics.</summary>
        public int LastIplDriven => _lastIplDriven;

        // ── CPU IACK re-arm hook ───────────────────────────────────────────

        /// <summary>
        /// Notify the aggregator that the CPU has just serviced an interrupt
        /// at <paramref name="acknowledgedLevel"/>. Resets the latched
        /// <c>_lastIplDriven</c> for that level and re-runs the priority
        /// resolver so a still-pending source can re-fire
        /// <see cref="OnIplChanged"/> on the very next call.
        /// </summary>
        /// <remarks>
        /// <para>Implements decision <b>C2d.1</b> from
        /// <c>src/docs/worklogs/2026-05-17_Sun3_Legacy_vs_New_Diff.md</c>
        /// (option (a) chip-side re-fire). Without this hook the legacy
        /// edge-only <c>_lastIplDriven</c> comparison at <c>RecomputeIpl</c>
        /// drops every subsequent IRQ of the same priority until the level
        /// transitions, because <see cref="OnIplChanged"/> is gated on
        /// <c>ipl != _lastIplDriven</c>.</para>
        ///
        /// <para>Semantics: clearing <c>_lastIplDriven</c> to <c>0</c> (rather
        /// than to <c>acknowledgedLevel - 1</c>) matches the legacy
        /// <c>MachineSun3Memory.IplCheck</c> at line 1659 -- the legacy code
        /// kept the CPU's IPL line latched at the asserted level and
        /// re-asserted it through <c>InterruptControllerSetInterrupt(level, true)</c>
        /// on every transition. The new aggregator reaches the same
        /// behaviour by forcing the next <see cref="RecomputeIpl"/> to treat
        /// any still-pending source as a fresh edge.</para>
        /// </remarks>
        /// <param name="acknowledgedLevel">IPL level the CPU just acknowledged (1-7). Currently the level is informational only -- the implementation resets <c>_lastIplDriven</c> unconditionally so the re-evaluation works regardless of which level was acked.</param>
        public void NotifyCpuAcknowledged(int acknowledgedLevel)
        {
            // Reset the edge-detect latch so the next RecomputeIpl unconditionally
            // re-fires OnIplChanged for any still-pending source.
            _lastIplDriven = 0;
            RecomputeIpl();
        }

        // ── Hardware-source pending hooks ─────────────────────────────────

        /// <summary>
        /// SCSI (Sun3SIBoard NCR5380) interrupt-line state. Subscribe the
        /// chip's <c>OnInterrupt</c> event to this method. Routes to IPL 2
        /// per legacy <c>SiBoard_OnInterrupt</c> at
        /// <c>MachineSun3Memory.cs:1674-1677</c>; gated by
        /// <see cref="IREG_INTS_ENAB"/>.
        /// </summary>
        /// <param name="asserted"><c>true</c> when the SCSI IRQ line is high; <c>false</c> on release.</param>
        public void SetScsiPending(bool asserted)
        {
            if (_scsiPending == asserted) return;
            _scsiPending = asserted;
            UpdateIntSignals();
            RecomputeIpl();
        }

        /// <summary>
        /// Console SCC (zs0) interrupt-line state. Subscribe the chip's
        /// <c>OnInterruptChanged</c> event to this method. Routes to IPL 6
        /// per legacy <c>SccConsole_OnIRQ</c>; OR-combined with the keyboard
        /// SCC into a single IPL-6 signal. Gated by <see cref="IREG_INTS_ENAB"/>.
        /// </summary>
        /// <param name="asserted"><c>true</c> when the console SCC IRQ line is high; <c>false</c> on release.</param>
        public void SetSccConsolePending(bool asserted)
        {
            if (_sccConsolePending == asserted) return;
            _sccConsolePending = asserted;
            UpdateIntSignals();
            RecomputeIpl();
        }

        /// <summary>
        /// Keyboard / mouse SCC (zs1) interrupt-line state. Subscribe the
        /// chip's <c>OnInterruptChanged</c> event to this method. Routes to
        /// IPL 6 per legacy <c>SccKeyboard_OnIRQ</c>; OR-combined with the
        /// console SCC into a single IPL-6 signal. Gated by
        /// <see cref="IREG_INTS_ENAB"/>.
        /// </summary>
        /// <param name="asserted"><c>true</c> when the keyboard SCC IRQ line is high; <c>false</c> on release.</param>
        public void SetSccKeyboardPending(bool asserted)
        {
            if (_sccKeyboardPending == asserted) return;
            _sccKeyboardPending = asserted;
            UpdateIntSignals();
            RecomputeIpl();
        }

        /// <summary>
        /// LANCE (AMD Am7990) Ethernet interrupt-line state. Subscribe the
        /// chip's <c>OnInterrupt</c> event to this method. Routes to IPL 3
        /// per legacy <c>Lance_OnInterrupt</c>; gated by
        /// <see cref="IREG_INTS_ENAB"/>.
        /// </summary>
        /// <param name="asserted"><c>true</c> when the LANCE IRQ line is high; <c>false</c> on release.</param>
        public void SetLancePending(bool asserted)
        {
            if (_lancePending == asserted) return;
            _lancePending = asserted;
            UpdateIntSignals();
            RecomputeIpl();
        }

        /// <summary>
        /// Video (bwtwo / cgX VSYNC) interrupt-line state. Subscribe the
        /// chip's <c>OnIRQ</c> event to this method. Routes to IPL 4 when
        /// <see cref="IREG_VIDEO_ENAB"/> is set; otherwise the source is
        /// masked. Also gated by <see cref="IREG_INTS_ENAB"/>.
        /// </summary>
        /// <param name="asserted"><c>true</c> when the video IRQ line is high; <c>false</c> on release.</param>
        public void SetVideoPending(bool asserted)
        {
            if (_videoPending == asserted) return;
            _videoPending = asserted;
            UpdateIntSignals();
            RecomputeIpl();
        }

        /// <summary>
        /// Memory parity-error interrupt-line state. Subscribe the
        /// <c>Sun3MemoryErrorRegister.OnInterruptChanged</c> event to this
        /// method. Routes to IPL 7 per legacy
        /// <c>MachineSun3Memory.cs:2265</c> (assert on parity-test write
        /// detection) and <c>:2668</c> (deassert on Fault-VA write).
        /// Gated by <see cref="IREG_INTS_ENAB"/> like every other hardware
        /// source -- legacy <c>IplCheck</c> does not special-case MemErr
        /// IPL 7 outside the master gate.
        /// </summary>
        /// <param name="asserted"><c>true</c> when the MemErr IRQ line is high; <c>false</c> on release (Fault-VA write or Reset).</param>
        public void SetMemoryErrorPending(bool asserted)
        {
            if (_memoryErrorPending == asserted) return;
            _memoryErrorPending = asserted;
            UpdateIntSignals();
            RecomputeIpl();
        }

        /// <summary>
        /// Intersil 7170 RTC interrupt-line state. Subscribe the chip's
        /// <c>OnInterrupt</c> event to this method. The IREG bits decide
        /// which IPL line the pulse drives (CLOCK_ENAB_5 → IPL 5,
        /// CLOCK_ENAB_7 → IPL 7); if neither bit is set, the clock is
        /// ignored. Like every other source on the Sun-3 mainbus, the
        /// clock is gated by <see cref="IREG_INTS_ENAB"/> -- when the
        /// kernel clears that bit the clock NMI is suppressed even at
        /// IPL 7. Matches legacy <c>IplCheck</c>+<c>EnableInterrupts</c>
        /// semantics where the master enable disables ALL interrupt
        /// delivery (commented-out NMI rider in legacy MC68K confirms
        /// this is intentional).
        /// </summary>
        /// <param name="asserted"><c>true</c> when the Intersil IRQ line is high; <c>false</c> on release. The aggregator latches which IPL was selected on each assert so the deassert lands on the same line even if the IREG bits flipped in between.</param>
        public void SetClockPending(bool asserted)
        {
            // Lifted verbatim from legacy MachineSun3Memory.cs OnClockInterrupt
            // (lines 1601-1624). Comments preserved so the aggregator and the
            // legacy reference stay in lockstep.
            //
            // Clock interrupt routing. The Intersil 7170 generates a pseudo
            // "IPL 8" signal. The mainbus maps it to IPL 5 or 7 based on
            // interrupt register bits. Matches TME _tme_sun3_bus_signal for
            // TME_BUS_SIGNAL_INT_CLOCK.

            if (asserted)
            {
                int signal;
                if ((_reg & IREG_CLOCK_ENAB_5) != 0)
                {
                    signal = 5;
                }
                else if ((_reg & IREG_CLOCK_ENAB_7) != 0)
                {
                    signal = 7;
                }
                else
                {
                    return; // Clock not routed to any IPL -- ignore
                }

                _clockSignalSource = signal;
                _clockAsserted = true;
            }
            else
            {
                if (!_clockAsserted) return;
                _clockAsserted = false;
                // signal stays in _clockSignalSource for the priority resolver
                // to know which line to drop on this transition.
            }

            RecomputeIpl();
        }

        // ── IMemoryDevice ───────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => OBIO_BASE;

        /// <inheritdoc/>
        public uint EndAddress => OBIO_BASE;

        /// <inheritdoc/>
        public uint Size => SIZE;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address == OBIO_BASE;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadByteImpl(peek: false);

        /// <summary>
        /// Debug-safe read for the chip browser: returns the register byte
        /// without firing <see cref="OnRegisterAccess"/>, so a debugger look
        /// does not show up in a trace of the guest's own accesses.
        /// </summary>
        /// <param name="address">
        /// The register address (the window is one byte wide).
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address) => ReadByteImpl(peek: true);

        // One read path for both ReadByte and PeekByte; only the trace hook
        // is skipped on a peek. The read itself changes no chip state.
        private byte ReadByteImpl(bool peek)
        {
            byte v = _reg;
            if (!peek)
            {
                OnRegisterAccess?.Invoke(v, isWrite: false);
            }
            return v;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            OnRegisterAccess?.Invoke(value, isWrite: true);

            // Software toggles INTS_ENAB / CLOCK_ENAB_5 / CLOCK_ENAB_7 etc.
            // every clock-NMI service routine and at boot setup. Each write
            // can change which sources are gated, so re-evaluate the IPL
            // afterwards (matches legacy IplCheck() being called from the
            // INTREG write handler).
            if (_reg == value) return;
            _reg = value;
            UpdateIntSignals();
            RecomputeIpl();
        }

        // ── Internal helpers ────────────────────────────────────────────

        /// <summary>
        /// Rebuild <see cref="_intSignals"/> from the per-source pending
        /// latches + the IREG enable bits. Video is the only hardware source
        /// that requires a per-source enable bit (<see cref="IREG_VIDEO_ENAB"/>);
        /// every other hardware source contributes unconditionally and the
        /// master <see cref="IREG_INTS_ENAB"/> gate is applied later inside
        /// <see cref="RecomputeIpl"/>. The split matches the legacy
        /// <c>OnDeviceInterrupt</c> / <c>IplCheck</c> separation: per-IPL
        /// signals are tracked unconditionally, then the master mask is
        /// applied at delivery time.
        /// </summary>
        private void UpdateIntSignals()
        {
            byte sig = 0;
            if (_scsiPending) sig |= (byte)(1 << IplScsi);
            if (_lancePending) sig |= (byte)(1 << IplLance);
            if (_sccConsolePending || _sccKeyboardPending) sig |= (byte)(1 << IplScc);
            if (_memoryErrorPending) sig |= (byte)(1 << IplMemoryError);
            // Video is per-source-gated (the IREG_VIDEO_ENAB bit must be set
            // for a video IRQ to reach any IPL line at all). The other
            // hardware sources contribute unconditionally; the master enable
            // is applied at the delivery point in RecomputeIpl.
            if (_videoPending && (_reg & IREG_VIDEO_ENAB) != 0)
            {
                sig |= (byte)(1 << IplVideo);
            }
            _intSignals = sig;
        }

        /// <summary>
        /// Re-evaluate the highest pending interrupt priority and drive it to
        /// the CPU via <see cref="OnIplChanged"/>. Lifted verbatim from legacy
        /// <c>MachineSun3Memory.IplCheck</c> at
        /// <c>MachineSun3Memory.cs:1626-1667</c>; the only difference is that
        /// this implementation pushes the result through an event rather than
        /// calling <c>InterruptControllerSetInterrupt</c> directly, so the
        /// machine layer can decide what to do with the new IPL.
        /// </summary>
        private void RecomputeIpl()
        {
            int ipl = 0; // IPL_NONE

            // Verbatim match for legacy IplCheck (MachineSun3Memory.cs:1630-1667):
            // EVERY interrupt source -- INCLUDING the clock NMI at IPL 7 -- is
            // gated by IREG_INTS_ENAB. The legacy CPU sees this via
            // EnableInterrupts((interreg & IREG_INTS_ENAB) != 0); its
            // CheckAndHandleInterrupts returns early when the controller is
            // disabled (Emulated.HW/Motorola/CPU/MC68K/Cpu68K.Interrupts.cs:312:
            // `if ((!_InterruptControllerEnabled)) return;` -- with the
            // `&& (pendingInterruptLevel != 7)` rider DELIBERATELY commented
            // out). Therefore the kernel CAN mask the clock NMI by clearing
            // INTS_ENAB during early init. An earlier port attempt special-
            // cased IPL 7 to bypass INTS_ENAB; that produced an NMI storm
            // (1054 NMIs in 198M instructions during SunOS 4.1.1 boot, vs
            // the ~600 expected at 100 Hz). See the d885eb7f3 trace.

            if ((_reg & IREG_INTS_ENAB) != 0)
            {
                // Hardware-asserted IPL bits 7..1 scanned high-to-low, plus
                // the clock-at-IPL-5 / IPL-7 cases which sit in
                // _clockSignalSource (not in _intSignals because clock
                // routing is per-pulse).
                int hwIpl = 0;
                for (int level = 7; level >= 1; level--)
                {
                    if ((_intSignals & (1 << level)) != 0)
                    {
                        hwIpl = level;
                        break;
                    }
                }
                if (_clockAsserted)
                {
                    if (_clockSignalSource == 7 && 7 > hwIpl) hwIpl = 7;
                    else if (_clockSignalSource == 5 && 5 > hwIpl) hwIpl = 5;
                }
                if (hwIpl > ipl) ipl = hwIpl;

                // Soft interrupts -- legacy scans 3 → 2 → 1 in that order.
                // Each soft int only raises IPL if it is higher than any
                // hardware source already asserted.
                if ((_reg & IREG_SOFT_INT_3) != 0 && 3 > ipl) ipl = 3;
                else if ((_reg & IREG_SOFT_INT_2) != 0 && 2 > ipl) ipl = 2;
                else if ((_reg & IREG_SOFT_INT_1) != 0 && 1 > ipl) ipl = 1;
            }

            if (ipl != _lastIplDriven)
            {
                _lastIplDriven = ipl;
                OnIplChanged?.Invoke(ipl);
            }
        }

        // ── Legacy preservation notes / known limitations ────────────────
        //
        //  * The aggregator does not implement the auto-clear-on-IACK that
        //    real Sun-3 silicon performs at the level the CPU is currently
        //    servicing. Chip-side auto-clear (Intersil reading the INT
        //    register clears its pending bit, SCC RR3 reads, NCR5380
        //    interrupt register reads, etc.) takes care of clearing the
        //    per-source lines once the OS services them; the aggregator's
        //    OnIplChanged event re-fires the moment those source-side reads
        //    drop the IRQ. Behaviour matches legacy
        //    Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs which also has
        //    no IACK auto-clear and relies on the same chip-side mechanism.
        //
        //  * Sun-3x (MC68030) NMI edge handling lives in the machine's
        //    Rtc_OnInterrupt wrapper, not in this aggregator. Sun-3
        //    (MC68020) uses level-triggered IPL 5/7, which is what this
        //    aggregator delivers. The Sun-3x edge logic (defer-then-assert
        //    on every clock tick to satisfy the 68030's edge-triggered NMI
        //    input) is out of scope for the within-family Sun-3 wiring
        //    landing in this commit.
        //
        //  * Soft interrupts are evaluated at write time (the WriteByte
        //    handler re-runs RecomputeIpl after every register update) so
        //    a CPU instruction that ORs a SOFT_INT bit into the register
        //    raises the corresponding IPL on the very next interrupt check.
        //    Matches the legacy IplCheck-from-INTREG-write call site.
    }
}
