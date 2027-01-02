//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Register map of the Sun-4c interrupt register for the Cli chip browser.
    /// </summary>
    public enum Sun4cInterruptRegisterMap
    {
        /// <summary>
        /// The one interrupt enable byte at OBIO <c>0xF5000000</c>.
        /// </summary>
        [System.ComponentModel.Description("Interrupt register -- master enable, soft interrupts 1/4/6, counter 10 and 14 enables")]
        [ChipRegisterBits(typeof(Sun4cInterruptBits), Access = RegisterAccess.ReadWrite)]
        Interrupt = 0,
    }

    /// <summary>
    /// Bits of the Sun-4c interrupt register, as named by the
    /// <see cref="Sun4cInterruptRegister"/> <c>IR_*</c> constants.
    /// </summary>
    /// <remarks>
    /// Bits 6 and 4 are left out: the code calls them unused and no constant names them.
    /// </remarks>
    [System.Flags]
    public enum Sun4cInterruptBits : byte
    {
        /// <summary>
        /// Bit 0 -- master interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("ENA_INT: master enable; clear masks every level, and writing 0 drops a held level 15")]
        EnableInterrupts = 1 << 0,

        /// <summary>
        /// Bit 1 -- software interrupt at level 1.
        /// </summary>
        [System.ComponentModel.Description("SOFT_INT1: software interrupt at level 1")]
        SoftInt1 = 1 << 1,

        /// <summary>
        /// Bit 2 -- software interrupt at level 4.
        /// </summary>
        [System.ComponentModel.Description("SOFT_INT4: software interrupt at level 4")]
        SoftInt4 = 1 << 2,

        /// <summary>
        /// Bit 3 -- software interrupt at level 6.
        /// </summary>
        [System.ComponentModel.Description("SOFT_INT6: software interrupt at level 6")]
        SoftInt6 = 1 << 3,

        /// <summary>
        /// Bit 5 -- counter 0 interrupt at level 10 enabled.
        /// </summary>
        [System.ComponentModel.Description("ENA_CLK10: counter 0 (profiling) interrupt at level 10 enabled")]
        EnableClock10 = 1 << 5,

        /// <summary>
        /// Bit 7 -- counter 1 interrupt at level 14 enabled.
        /// </summary>
        [System.ComponentModel.Description("ENA_CLK14: counter 1 (system clock) interrupt at level 14 enabled")]
        EnableClock14 = 1 << 7,
    }

    /// <summary>
    /// Sun-4c Interrupt Register — single 8-bit register at <c>0xF5000000</c>
    /// that aggregates external IRQ pins from the Counter/Timer, SCC, SCSI and
    /// three software-interrupt bits, and drives the highest pending SPARC
    /// interrupt-priority level (IPL) to the CPU.
    /// </summary>
    /// <remarks>
    /// <para>Bit layout (write semantics for the OS, read returns the raw byte):</para>
    /// <list type="bullet">
    ///   <item><description>Bit 7 — <c>ENA_CLK14</c>: enable Counter14 → IPL 14 (system clock).</description></item>
    ///   <item><description>Bit 5 — <c>ENA_CLK10</c>: enable Counter10 → IPL 10 (profiling).</description></item>
    ///   <item><description>Bit 3 — <c>SOFT_INT6</c>: software-asserted IPL 6 interrupt.</description></item>
    ///   <item><description>Bit 2 — <c>SOFT_INT4</c>: software-asserted IPL 4 interrupt.</description></item>
    ///   <item><description>Bit 1 — <c>SOFT_INT1</c>: software-asserted IPL 1 interrupt.</description></item>
    ///   <item><description>Bit 0 — <c>ENA_INT</c>: master interrupt enable. When clear, every IPL is masked. Writing 0 also clears a held level 15.</description></item>
    /// </list>
    ///
    /// <para>Level 15 (asynchronous memory error) is "captured on a clock edge and
    /// held" until bit 0 is written 0 (S4-MMU, S4 Chip Set 960-1043-03 PDF p235;
    /// Programmer's Model PDF p21, p27).</para>
    ///
    /// <para>Priority order (S4 Chip Set PDF p27; spec section 6):</para>
    /// <list type="number">
    ///   <item><description>IPL 15 — asynchronous memory error (held until bit 0 is cleared)</description></item>
    ///   <item><description>IPL 14 — Counter14 (gated by ENA_CLK14)</description></item>
    ///   <item><description>IPL 13 — audio, AMD 79C30A (Programmer's Model 4.2.1.9)</description></item>
    ///   <item><description>IPL 12 — SCC (serial / keyboard)</description></item>
    ///   <item><description>IPL 11 — floppy (82072 INT; CS p27)</description></item>
    ///   <item><description>IPL 10 — Counter10 (gated by ENA_CLK10)</description></item>
    ///   <item><description>IPL 6 — Software (SOFT_INT6)</description></item>
    ///   <item><description>IPL 4 — Software (SOFT_INT4)</description></item>
    ///   <item><description>IPL 3 — SCSI</description></item>
    ///   <item><description>IPL 1 — Software (SOFT_INT1)</description></item>
    /// </list>
    ///
    /// <para><b>Machine wiring</b>. Concrete machines route external IRQ pins
    /// into this chip and subscribe to <see cref="OnIplChanged"/> to drive the
    /// CPU's <c>PendingInterruptLevel</c>:</para>
    /// <code>
    /// Sun4cInterruptRegister intreg = new Sun4cInterruptRegister(0xF5000000);
    /// counterTimer.OnInterrupt += (ipl) =>
    /// {
    ///     if (ipl == 14) intreg.SetCounter14Pending(true);
    ///     else if (ipl == 10) intreg.SetCounter10Pending(true);
    /// };
    /// scc.OnIrq += level => intreg.SetSccPending(level);
    /// esp.OnIrq += level => intreg.SetScsiPending(level);
    /// intreg.OnIplChanged += ipl => cpu.PendingInterruptLevel = ipl;
    /// </code>
    /// </remarks>
    [Chip(0,
        Name = "Sun-4c Interrupt Register",
        Description = "8-bit interrupt aggregator and IPL prioriser used by sun4c desktops",
        Manufacturer = "Sun Microsystems",
        PartNumber = "INTREG",
        Year = 1989)]
    [ChipRegisterMap(typeof(Sun4cInterruptRegisterMap))]
    public sealed class Sun4cInterruptRegister : ChipBase, IMemoryDevice
    {
        /// <summary>Default sun4c base address (S4 Chip Set PDF p17-23; spec section 5).</summary>
        public const uint DefaultBase = 0xF500_0000;

        /// <summary>Bit 7 — Counter14 (system clock) IPL 14 enable.</summary>
        public const byte IR_ENA_CLK14 = 0x80;
        /// <summary>Bit 5 — Counter10 (profiling) IPL 10 enable.</summary>
        public const byte IR_ENA_CLK10 = 0x20;
        /// <summary>Bit 3 — Software IPL 6 interrupt.</summary>
        public const byte IR_SOFT_INT6 = 0x08;
        /// <summary>Bit 2 — Software IPL 4 interrupt.</summary>
        public const byte IR_SOFT_INT4 = 0x04;
        /// <summary>Bit 1 — Software IPL 1 interrupt.</summary>
        public const byte IR_SOFT_INT1 = 0x02;
        /// <summary>Bit 0 — Master interrupt enable.</summary>
        public const byte IR_ENA_INT = 0x01;

        // Bits 6 and 4 are unused on silicon; OS writes are preserved verbatim so
        // diagnostic code that round-trips through the register sees the same byte.
        private const byte WritableMask = 0xFF;

        private readonly uint _startAddress;

        private byte _reg;

        // External pin state — level-triggered, set by the source chip while the
        // device has a pending interrupt and cleared when the OS acks.
        private bool _irqCounter14;
        private bool _irqCounter10;
        private bool _irqScc;
        private bool _irqAudio;
        private bool _irqFloppy;
        private bool _irqScsi;
        private bool _irqEthernet;
        private bool _irqVideo;
        private bool _irqAsyncError;

        private int _highestIpl;
        private ushort _memoryType;

        /// <summary>
        /// Named delegate raised whenever the computed highest-pending IPL
        /// transitions. Concrete machines subscribe to feed the CPU's
        /// <c>PendingInterruptLevel</c> (or equivalent) without polling.
        /// </summary>
        public delegate void IplChangedHandler(int highestIpl);

        /// <summary>
        /// Fires every time the priority logic produces a new value (zero on clear).
        /// Subscribers should be fast and non-blocking — invoked synchronously
        /// from every external-pin setter and from every register write.
        /// </summary>
        public event IplChangedHandler? OnIplChanged;

        /// <summary>Construct the interrupt register at the given physical base address.</summary>
        /// <param name="baseAddress">Physical address the chip is mapped at — defaults to the sun4c convention <c>0xF5000000</c>.</param>
        public Sun4cInterruptRegister(uint baseAddress = DefaultBase)
        {
            Name = "Sun-4c Interrupt Register";
            _startAddress = baseAddress;
            Reset();
        }

        /// <summary>Power-on / hardware reset: clears every external IRQ pin, the register, and the cached IPL.</summary>
        public override void Reset()
        {
            _reg = 0;
            _irqCounter14 = false;
            _irqCounter10 = false;
            _irqScc = false;
            _irqAudio = false;
            _irqFloppy = false;
            _irqScsi = false;
            _irqEthernet = false;
            _irqVideo = false;
            _irqAsyncError = false;
            _highestIpl = 0;
        }

        /// <summary>Raw register byte — exposed for diagnostics and the bus-attach surface.</summary>
        public byte Register => _reg;

        /// <summary>Current highest pending IPL after gating and priority resolution. Updated synchronously on every state change.</summary>
        public int HighestIpl => _highestIpl;

        // ── External IRQ pin setters (called by source chips) ─────────────

        /// <summary>Set or clear the Counter14 (system-clock) pin. Gated by <see cref="IR_ENA_CLK14"/>.</summary>
        public void SetCounter14Pending(bool asserted)
        {
            if (_irqCounter14 == asserted) return;
            _irqCounter14 = asserted;
            Recompute();
        }

        /// <summary>Set or clear the Counter10 (profiling) pin. Gated by <see cref="IR_ENA_CLK10"/>.</summary>
        public void SetCounter10Pending(bool asserted)
        {
            if (_irqCounter10 == asserted) return;
            _irqCounter10 = asserted;
            Recompute();
        }

        /// <summary>Set or clear the SCC (serial / keyboard) pin. Not gated by the register; drives IPL 12 directly when asserted.</summary>
        public void SetSccPending(bool asserted)
        {
            if (_irqScc == asserted) return;
            _irqScc = asserted;
            Recompute();
        }

        /// <summary>
        /// Set or clear the AMD 79C30A audio chip's INT pin, level 13. Not gated by the register.
        /// </summary>
        /// <remarks>
        /// SPARCstation 1 Programmer's Model, section 4.2.1.9: "The interrupt from the 79C30 is
        /// attached to IRQ 13 of the MMU (which is interrupt level 13)"; section 5 lists level 13
        /// as Audio.
        /// </remarks>
        /// <param name="asserted">
        /// The level of the chip's INT output.
        /// </param>
        public void SetAudioPending(bool asserted)
        {
            if (_irqAudio == asserted) return;
            _irqAudio = asserted;
            Recompute();
        }

        /// <summary>
        /// Set or clear the 82072 floppy controller's INT pin, level 11 (CS p27). Not gated
        /// by the register.
        /// </summary>
        /// <param name="asserted">
        /// The level of the controller's INT output.
        /// </param>
        public void SetFloppyPending(bool asserted)
        {
            if (_irqFloppy == asserted) return;
            _irqFloppy = asserted;
            Recompute();
        }

        /// <summary>
        /// Set or clear the frame buffer's interrupt, level 7. Not gated by the register.
        /// </summary>
        /// <remarks>
        /// SPARCstation 1 Programmer's Model, section 5, page 19: level 7 is "Video, Sbus IRQ5". The
        /// cgthree's own FCode asks for SBus interrupt 5.
        /// </remarks>
        /// <param name="asserted">
        /// The level of the card's interrupt output.
        /// </param>
        public void SetVideoPending(bool asserted)
        {
            if (_irqVideo == asserted) return;
            _irqVideo = asserted;
            Recompute();
        }

        /// <summary>
        /// Set or clear the LANCE's INTR pin, level 5. Not gated by the register.
        /// </summary>
        /// <remarks>
        /// S4 Chip Set CS p27 lists level 5 as Ethernet (shared with SBus IRQ4).
        /// </remarks>
        /// <param name="asserted">
        /// The level of the LANCE's interrupt output.
        /// </param>
        public void SetEthernetPending(bool asserted)
        {
            if (_irqEthernet == asserted) return;
            _irqEthernet = asserted;
            Recompute();
        }

        /// <summary>Set or clear the SCSI pin. Not gated by the register; drives IPL 3 directly when asserted.</summary>
        public void SetScsiPending(bool asserted)
        {
            if (_irqScsi == asserted) return;
            _irqScsi = asserted;
            Recompute();
        }

        /// <summary>
        /// Raise the level-15 asynchronous memory error (an ASER error: a buffered write
        /// timeout, a DVMA error). Held until software writes 0 to <see cref="IR_ENA_INT"/>.
        /// </summary>
        public void RaiseAsyncError()
        {
            if (_irqAsyncError) return;
            _irqAsyncError = true;
            Recompute();
        }

        /// <summary>
        /// <c>true</c> while level 15 is held.
        /// </summary>
        public bool AsyncErrorHeld => _irqAsyncError;

        // ── Direct register access (chip-relative) ─────────────────────────

        /// <summary>Read the raw 8-bit register value.</summary>
        public byte Read() => _reg;

        /// <summary>Write the 8-bit register and recompute the priority resolution. Soft-interrupt bits become asserted by writing them set; OS clears them by writing zero to that bit.</summary>
        public void Write(byte value)
        {
            _reg = (byte)(value & WritableMask);
            if ((value & IR_ENA_INT) == 0) _irqAsyncError = false;
            Recompute();
        }

        // ── Priority resolution ────────────────────────────────────────────

        private void Recompute()
        {
            int oldIpl = _highestIpl;
            int newIpl = ComputeHighestIpl();
            _highestIpl = newIpl;
            if (newIpl != oldIpl)
            {
                OnIplChanged?.Invoke(newIpl);
            }
        }

        private int ComputeHighestIpl()
        {
            // Master enable: clear ⇒ every IPL is masked, regardless of pin state.
            if ((_reg & IR_ENA_INT) == 0) return 0;

            // Priority ladder, S4 Chip Set PDF p27.
            if (_irqAsyncError) return 15;

            int ipl = 0;
            if (_irqCounter14 && (_reg & IR_ENA_CLK14) != 0) ipl = 14;
            if (_irqAudio && ipl < 13) ipl = 13;   // audio, Programmer's Model 4.2.1.9
            if (_irqScc && ipl < 12) ipl = 12;
            if (_irqFloppy && ipl < 11) ipl = 11;   // floppy, CS p27
            if (_irqCounter10 && (_reg & IR_ENA_CLK10) != 0 && ipl < 10) ipl = 10;
            if (_irqVideo && ipl < 7) ipl = 7;   // video, Programmer's Model section 5
            if ((_reg & IR_SOFT_INT6) != 0 && ipl < 6) ipl = 6;
            if (_irqEthernet && ipl < 5) ipl = 5;   // Ethernet, CS p27
            if ((_reg & IR_SOFT_INT4) != 0 && ipl < 4) ipl = 4;
            if (_irqScsi && ipl < 3) ipl = 3;
            if ((_reg & IR_SOFT_INT1) != 0 && ipl < 1) ipl = 1;
            return ipl;
        }

        // ── IMemoryDevice ──────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress;

        /// <inheritdoc/>
        public uint Size => 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address == _startAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _reg;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(value);
    }
}
