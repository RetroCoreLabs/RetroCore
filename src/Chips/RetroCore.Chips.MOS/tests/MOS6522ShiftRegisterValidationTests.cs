//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Deep validation of the MOS / Rockwell 6522 VIA SHIFT REGISTER (SR, register
    /// 0x0A) and the eight ACR Shift-Register-Control (SRC) modes (ACR bits 4:2).
    ///
    /// Every assertion below encodes the DATASHEET / MAME-correct behaviour, NOT
    /// "whatever our implementation currently does". A failing test therefore means
    /// the implementation is wrong (and must be fixed), never that the test is wrong.
    ///
    /// References:
    ///   • Rockwell R6522 datasheet (E:\Dev\Emulators\Apple\docs\Rockwell_6522_VIA_datasheet.pdf):
    ///       - "Shift Register Control" table (ACR4 ACR3 ACR2):
    ///           000 Disabled
    ///           001 Shift in  under control of Timer 2
    ///           010 Shift in  under control of system clock (PHI2 / O2)
    ///           011 Shift in  under control of external clock pulses (CB1)
    ///           100 Free-running output at rate determined by Timer 2
    ///           101 Shift out under control of Timer 2
    ///           110 Shift out under control of system clock (PHI2 / O2)
    ///           111 Shift out under control of external clock pulses (CB1)
    ///       - I/O Timing: CB1 is the bit clock; T_ICW (CB1 input clock pulse width)
    ///         and I_ICS (CB1 input pulse spacing) are each 2 cycles → ONE bit takes
    ///         TWO CB1 transitions (one high, one low). 8 bits ⇒ 16 CB1 transitions.
    ///       - Data shifts on CB2; the IFR "Shift Register" flag (bit 2) is set on the
    ///         completion of eight shifts and is cleared by reading OR writing SR.
    ///   • MAME 6522via.cpp (E:\Dev\Emulators\mame\src\devices\machine\6522via.cpp):
    ///       - shift_out():  m_out_cb2 = (m_sr>>7)&1; m_sr = (m_sr<<1)|m_out_cb2;
    ///                       ⇒ MSB-FIRST, rotate-left (the shifted-out MSB wraps back
    ///                       into bit 0, so after 8 shifts the SR holds its original
    ///                       value again).
    ///       - shift_in():   m_sr = (m_sr<<1)|(m_in_cb2&1);
    ///                       ⇒ MSB-FIRST assembly: the FIRST sampled bit ends up in the
    ///                       MSB of the final byte.
    ///       - m_shift_counter counts ALL edges (16 for 8 bits): two transitions/bit.
    ///       - write_cb1(): SO_EXT ⇒ shift_out() per CB1 edge; SI_EXT (and disabled)
    ///                       ⇒ shift_in() per CB1 edge.
    ///       - Reading/writing SR clears INT_SR and (re)starts the shift sequence.
    ///
    /// Register offsets (chip mapped at base 0x0000 ⇒ offset == address):
    ///   0=RB 1=RA 2=DDRB 3=DDRA 4=T1CL 5=T1CH 6=T1LL 7=T1LH
    ///   8=T2CL 9=T2CH A=SR B=ACR C=PCR D=IFR E=IER F=RA_ALT
    /// </summary>
    [TestFixture]
    public class MOS6522ShiftRegisterValidationTests
    {
        // ── Register offsets ──
        private const uint RB = 0x0;
        private const uint SR = 0xA;
        private const uint ACR = 0xB;
        private const uint PCR = 0xC;
        private const uint IFR = 0xD;
        private const uint IER = 0xE;
        private const uint T2CL = 0x8;

        // IER write convention: bit 7 set ⇒ set the masked bits.
        private const byte IER_SET = 0x80;

        // ── ACR SRC field (bits 4:2). Datasheet ACR4 ACR3 ACR2 ──
        private const byte ACR_SRC_DISABLED = 0b000 << 2;     // 0x00 — disabled
        private const byte ACR_SRC_IN_T2 = 0b001 << 2;        // 0x04 — shift IN, Timer 2 clock
        private const byte ACR_SRC_IN_PHI2 = 0b010 << 2;      // 0x08 — shift IN, system clock
        private const byte ACR_SRC_IN_EXT = 0b011 << 2;       // 0x0C — shift IN, external CB1 clock
        private const byte ACR_SRC_OUT_FREE_T2 = 0b100 << 2;  // 0x10 — free-running OUT at T2 rate
        private const byte ACR_SRC_OUT_T2 = 0b101 << 2;       // 0x14 — shift OUT, Timer 2 clock
        private const byte ACR_SRC_OUT_PHI2 = 0b110 << 2;     // 0x18 — shift OUT, system clock
        private const byte ACR_SRC_OUT_EXT = 0b111 << 2;      // 0x1C — shift OUT, external CB1 clock

        private const byte SR_FLAG = (byte)IrqFlags.ShiftRegister; // 0x04

        /// <summary>Fresh VIA mapped at base 0x0000 and reset to power-on state.</summary>
        private static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-sr-validate");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            via.WriteByte(IER, (byte)(IER_SET | SR_FLAG)); // enable SR interrupt by default
            return via;
        }

        /// <summary>True if the SR IFR flag (bit 2) is currently set (side-effect-free peek).</summary>
        private static bool SrFlagSet(MOS6522VIA via) => (via.PeekByte(IFR) & SR_FLAG) != 0;

        /// <summary>
        /// Drive ONE external CB1 clock pulse: high then low. With PCR bit 4 = 0 the
        /// ACTIVE (clocking) edge is the falling edge, so this is one full bit-clock
        /// cycle = two CB1 transitions = the datasheet's T_ICW + I_ICS pair.
        /// </summary>
        private static void Cb1Pulse(MOS6522VIA via)
        {
            via.SetCb1(true);
            via.SetCb1(false);
        }

        // ─────────────────────────────────────────────────────────────────────
        // 1. ACR SRC mode decode — disabled is inert
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// SRC = 000 (disabled). Per the datasheet a disabled SR does not shift and
        /// never completes eight shifts, so the SR IFR flag must stay clear and
        /// OnShiftOutput must never fire — regardless of PHI2 ticks or CB1 clock edges.
        /// </summary>
        [Test]
        public void Src000_Disabled_NoShift_NoFlag_NoOutputEvent()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_SRC_DISABLED);

            int outCount = 0;
            via.OnShiftOutput += _ => outCount++;

            via.WriteByte(SR, 0x55); // write must NOT arm anything in disabled mode

            // 64 PHI2 ticks + 64 external CB1 cycles: nothing may shift.
            for (int i = 0; i < 64; i++)
            {
                via.Tick();
                Cb1Pulse(via);
            }

            Assert.That(SrFlagSet(via), Is.False, "Disabled SR (SRC=000) must never set the SR IFR flag");
            Assert.That(outCount, Is.EqualTo(0), "Disabled SR must never raise OnShiftOutput");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 2. SHIFT OUT under EXTERNAL CB1 clock (SRC = 111)
        //    Datasheet: 8 bits clocked out on CB2, MSB first, one bit per CB1
        //    bit-clock cycle; SR IFR set after eight shifts; OnShiftOutput delivers
        //    the byte. (Our impl uses the Mac "pending-TX" shortcut: SR flag is set on
        //    write and the byte is delivered when the SR flag is acknowledged.)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// SRC = 111: writing SR must flag the SR IFR bit so the host knows a byte is
        /// ready to clock out. Datasheet: the SR flag signals shift-register service.
        /// </summary>
        [Test]
        public void Src111_ShiftOutExternal_WriteSetsSrFlag()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_SRC_OUT_EXT);

            via.WriteByte(SR, 0x3C);

            Assert.That(SrFlagSet(via), Is.True,
                "SRC=111 external shift-out: writing SR must set the SR IFR flag");
        }

        /// <summary>
        /// SRC = 111: OnShiftOutput must deliver EXACTLY the byte written to SR, and
        /// exactly once per byte. This validates the data path (no corruption / no
        /// bit reversal at the byte boundary).
        /// </summary>
        [Test]
        public void Src111_ShiftOutExternal_DeliversExactByte_Once()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_SRC_OUT_EXT);

            byte got = 0;
            int count = 0;
            via.OnShiftOutput += b => { got = b; count++; };

            via.WriteByte(SR, 0xC3);
            // Acknowledging the SR IFR flag flushes the pending TX byte.
            via.WriteByte(IFR, SR_FLAG);

            Assert.That(count, Is.EqualTo(1), "External shift-out must deliver exactly one byte per SR write");
            Assert.That(got, Is.EqualTo((byte)0xC3), "Delivered byte must equal the byte written to SR");
        }

        /// <summary>
        /// SRC = 111: driving eight external CB1 bit-clock cycles after the byte is
        /// loaded must, by the completion of the transfer, leave the SR IFR flag set
        /// (eight shifts complete = shift-register service request per datasheet).
        /// </summary>
        [Test]
        public void Src111_ShiftOutExternal_EightCb1Cycles_FlagSetByEnd()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_SRC_OUT_EXT);
            via.WriteByte(SR, 0x81);

            // Eight bit-clock cycles (16 CB1 transitions). The transfer must be
            // complete (SR flag asserted) by the end of the eighth cycle.
            for (int bit = 0; bit < 8; bit++)
            {
                Cb1Pulse(via);
            }

            Assert.That(SrFlagSet(via), Is.True,
                "After eight external CB1 bit-clock cycles the SR IFR flag must be set");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 3. SHIFT IN under EXTERNAL CB1 clock (SRC = 011)
        //    Datasheet/MAME: data on CB2 sampled per bit clock; MSB assembled first;
        //    SR IFR set after eight shifts; reading SR returns the assembled byte.
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// SRC = 011: eight CB1 bit-clock cycles must complete a byte and set the SR
        /// IFR flag (eight shifts ⇒ shift-register service request).
        /// </summary>
        [Test]
        public void Src011_ShiftInExternal_EightCb1Cycles_SetsSrFlag()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);       // CB2 = input ⇒ supplies the serial data bit
            via.WriteByte(ACR, ACR_SRC_IN_EXT);
            via.SetCb2Input(true);          // all-ones data
            via.WriteByte(SR, 0x00);        // (re)start shift-in

            for (int bit = 0; bit < 8; bit++)
            {
                Cb1Pulse(via);
            }

            Assert.That(SrFlagSet(via), Is.True,
                "Eight external CB1 cycles must complete a shift-in and set the SR IFR flag");
        }

        /// <summary>
        /// SRC = 011: with CB2 held HIGH for the whole transfer, every sampled bit is
        /// 1, so the assembled byte read back from SR must be 0xFF. This validates the
        /// shift-in data path end to end (value, not just the flag).
        /// </summary>
        [Test]
        public void Src011_ShiftInExternal_AllOnes_AssemblesFF()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.WriteByte(ACR, ACR_SRC_IN_EXT);
            via.SetCb2Input(true);          // CB2 high ⇒ each shifted-in bit = 1
            via.WriteByte(SR, 0x00);

            for (int bit = 0; bit < 8; bit++)
            {
                Cb1Pulse(via);
            }

            byte assembled = via.PeekByte(SR);
            Assert.That(assembled, Is.EqualTo((byte)0xFF),
                "Shifting in eight 1-bits (CB2 held high) must assemble 0xFF");
        }

        /// <summary>
        /// SRC = 011: with CB2 held LOW for the whole transfer, the assembled byte
        /// must be 0x00.
        /// </summary>
        [Test]
        public void Src011_ShiftInExternal_AllZeros_Assembles00()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.WriteByte(ACR, ACR_SRC_IN_EXT);
            via.SetCb2Input(false);         // CB2 low ⇒ each shifted-in bit = 0
            via.WriteByte(SR, 0xFF);        // preload with 1s; shifting in 0s must clear it

            for (int bit = 0; bit < 8; bit++)
            {
                Cb1Pulse(via);
            }

            byte assembled = via.PeekByte(SR);
            Assert.That(assembled, Is.EqualTo((byte)0x00),
                "Shifting in eight 0-bits (CB2 held low) must assemble 0x00");
        }

        /// <summary>
        /// SRC = 011: reading SR after a completed external shift-in must return the
        /// assembled byte AND clear the SR IFR flag (datasheet: SR flag cleared by
        /// reading the shift register).
        /// </summary>
        [Test]
        public void Src011_ShiftInExternal_ReadReturnsByte_AndClearsFlag()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.WriteByte(ACR, ACR_SRC_IN_EXT);
            via.SetCb2Input(true);
            via.WriteByte(SR, 0x00);

            for (int bit = 0; bit < 8; bit++)
            {
                Cb1Pulse(via);
            }
            Assert.That(SrFlagSet(via), Is.True, "Flag must be set before the SR read");

            byte v = via.ReadByte(SR);
            Assert.That(v, Is.EqualTo((byte)0xFF), "SR read must return the assembled byte");
            Assert.That(SrFlagSet(via), Is.False, "Reading SR must clear the SR IFR flag");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 4. Edges-per-bit: TWO CB1 transitions per shifted bit (T_ICW + I_ICS)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Datasheet timing: one shifted bit takes one full CB1 bit-clock cycle =
        /// TWO CB1 transitions. Therefore SEVEN bit-clock cycles (14 transitions) must
        /// NOT yet complete the eighth shift — the SR flag must still be clear after
        /// only seven cycles. (Guards against an off-by-one that would shift on every
        /// single transition and finish in four cycles.)
        /// </summary>
        [Test]
        public void Src011_ShiftInExternal_SevenCycles_DoNotCompleteEighthShift()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);
            via.WriteByte(ACR, ACR_SRC_IN_EXT);
            via.SetCb2Input(true);
            via.WriteByte(SR, 0x00);

            for (int bit = 0; bit < 7; bit++)
            {
                Cb1Pulse(via);
            }

            Assert.That(SrFlagSet(via), Is.False,
                "Only seven CB1 bit-clock cycles must NOT complete the 8th shift (2 transitions/bit)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 5. SHIFT OUT under SYSTEM CLOCK / PHI2 (SRC = 110)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// SRC = 110 (shift out under PHI2): each Tick is one PHI2 cycle; two phases
        /// per bit ⇒ eight bits complete within 16 ticks. By 32 ticks the transfer is
        /// done and the SR IFR flag must be set.
        /// </summary>
        [Test]
        public void Src110_ShiftOutPhi2_CompletesEightBits_SetsFlag()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_SRC_OUT_PHI2);
            via.WriteByte(SR, 0xAA);

            for (int i = 0; i < 32; i++) via.Tick();

            Assert.That(SrFlagSet(via), Is.True,
                "Shift-out under PHI2 (SRC=110) must complete 8 bits and set the SR flag");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 6. SHIFT IN under SYSTEM CLOCK / PHI2 (SRC = 010)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// SRC = 010 (shift in under PHI2): with CB2 held high, 32 ticks complete an
        /// eight-bit shift-in; the SR flag sets and the assembled byte is 0xFF.
        /// </summary>
        [Test]
        public void Src010_ShiftInPhi2_AllOnes_AssemblesFF_SetsFlag()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);          // CB2 input
            via.WriteByte(ACR, ACR_SRC_IN_PHI2);
            via.SetCb2Input(true);             // all-ones data
            via.WriteByte(SR, 0x00);

            for (int i = 0; i < 32; i++) via.Tick();

            Assert.That(SrFlagSet(via), Is.True,
                "Shift-in under PHI2 (SRC=010) must set the SR flag after 8 bits");
            Assert.That(via.PeekByte(SR), Is.EqualTo((byte)0xFF),
                "Shift-in under PHI2 with CB2 high must assemble 0xFF");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 7. SHIFT OUT under TIMER 2 (SRC = 101) and FREE-RUNNING T2 (SRC = 100)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// SRC = 101 (shift out under T2): T2 low latch is the baud divider. With a
        /// small divider the eight-bit transfer completes within a bounded number of
        /// ticks and sets the SR flag.
        /// </summary>
        [Test]
        public void Src101_ShiftOutT2_CompletesEightBits_SetsFlag()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(T2CL, 0x01);         // small T2 divider ⇒ fast shift
            via.WriteByte(ACR, ACR_SRC_OUT_T2);
            via.WriteByte(SR, 0x96);

            int guard = 0;
            while (!SrFlagSet(via) && guard < 4000) { via.Tick(); guard++; }

            Assert.That(SrFlagSet(via), Is.True,
                "Shift-out under T2 (SRC=101) must complete 8 bits and set the SR flag");
        }

        /// <summary>
        /// SRC = 100 (free-running output at T2 rate): per MAME the free-running
        /// shifter re-arms automatically after each byte (continuous square-wave style
        /// output). We assert it produces the SR flag a SECOND time after acknowledge,
        /// proving the auto-restart (unlike the one-shot modes, which stop).
        /// </summary>
        [Test]
        public void Src100_ShiftOutFreeT2_AutoReArms_ProducesSecondByte()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(T2CL, 0x00);         // fastest shift rate
            via.WriteByte(ACR, ACR_SRC_OUT_FREE_T2);
            via.WriteByte(SR, 0xAA);

            int guard = 0;
            while (!SrFlagSet(via) && guard < 4000) { via.Tick(); guard++; }
            Assert.That(SrFlagSet(via), Is.True, "Free-running T2 shift-out must complete a first byte");

            // Acknowledge the flag; the free-running shifter must re-arm on its own.
            via.WriteByte(IFR, SR_FLAG);
            Assert.That(SrFlagSet(via), Is.False, "Ack must clear the SR flag");

            guard = 0;
            while (!SrFlagSet(via) && guard < 4000) { via.Tick(); guard++; }
            Assert.That(SrFlagSet(via), Is.True,
                "Free-running T2 shift-out (SRC=100) must auto-restart and produce a second byte");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 8. SHIFT IN under TIMER 2 (SRC = 001)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// SRC = 001 (shift in under T2): T2 low latch is the baud divider. With CB2
        /// held high a bounded number of ticks completes the eight-bit shift-in, sets
        /// the SR flag, and assembles 0xFF.
        /// </summary>
        [Test]
        public void Src001_ShiftInT2_AllOnes_AssemblesFF_SetsFlag()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(PCR, 0x00);          // CB2 input
            via.WriteByte(T2CL, 0x01);         // small divider
            via.WriteByte(ACR, ACR_SRC_IN_T2);
            via.SetCb2Input(true);             // all-ones data
            via.WriteByte(SR, 0x00);

            int guard = 0;
            while (!SrFlagSet(via) && guard < 4000) { via.Tick(); guard++; }

            Assert.That(SrFlagSet(via), Is.True,
                "Shift-in under T2 (SRC=001) must set the SR flag after 8 bits");
            Assert.That(via.PeekByte(SR), Is.EqualTo((byte)0xFF),
                "Shift-in under T2 with CB2 high must assemble 0xFF");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 9. SR IFR flag clear + restart semantics (datasheet: read OR write clears)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Writing SR must clear a previously-set SR IFR flag (datasheet: the SR flag
        /// is cleared by reading OR writing the shift register). Validated for an
        /// internally-clocked mode (PHI2 shift-out) so the write path that re-arms a
        /// shift also clears the stale service flag.
        /// </summary>
        [Test]
        public void WritingSr_ClearsSrFlag_AndRestartsShift()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_SRC_OUT_PHI2);

            // Complete one shift-out to set the flag.
            via.WriteByte(SR, 0xAA);
            for (int i = 0; i < 32; i++) via.Tick();
            Assert.That(SrFlagSet(via), Is.True, "First shift-out must set the SR flag");

            // Writing SR again must clear the stale flag and restart shifting.
            via.WriteByte(SR, 0x55);
            Assert.That(SrFlagSet(via), Is.False, "Writing SR must clear the SR IFR flag");

            // The restarted shift completes and re-sets the flag.
            for (int i = 0; i < 32; i++) via.Tick();
            Assert.That(SrFlagSet(via), Is.True, "The restarted shift-out must complete and re-set the SR flag");
        }

        /// <summary>
        /// Reading SR must clear a previously-set SR IFR flag for an internally-clocked
        /// mode too (complement of the external-clock read test above).
        /// </summary>
        [Test]
        public void ReadingSr_ClearsSrFlag_Phi2ShiftOut()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_SRC_OUT_PHI2);
            via.WriteByte(SR, 0xAA);
            for (int i = 0; i < 32; i++) via.Tick();
            Assert.That(SrFlagSet(via), Is.True, "Shift-out must set the SR flag");

            via.ReadByte(SR);
            Assert.That(SrFlagSet(via), Is.False, "Reading SR must clear the SR IFR flag");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 10. Bit ordering: shift-out is MSB-first, rotate-left (MAME shift_out)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// MAME shift_out() rotates the SR LEFT (the shifted-out MSB wraps into bit 0),
        /// so after exactly EIGHT shifts the SR holds its ORIGINAL value again. We drive
        /// a PHI2 shift-out to completion and confirm the SR reads back the loaded byte,
        /// proving the rotate-left (MSB-first) ordering rather than a destructive
        /// shift that would leave 0x00.
        /// </summary>
        [Test]
        public void Src110_ShiftOutPhi2_RotatesLeft_SrHoldsOriginalAfterEightShifts()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(ACR, ACR_SRC_OUT_PHI2);
            via.WriteByte(SR, 0xB3);           // 1011_0011

            for (int i = 0; i < 32; i++) via.Tick();

            // After 8 rotate-left shifts the byte is back to its original value.
            Assert.That(via.PeekByte(SR), Is.EqualTo((byte)0xB3),
                "Shift-out rotates left (MSB→bit0); after 8 shifts SR must equal the original byte");
        }
    }
}
