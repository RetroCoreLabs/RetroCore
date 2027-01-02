//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The four control lines of the 6522 (CA1, CA2, CB1, CB2) in every mode of the Peripheral
    /// Control Register: which edge sets a flag, which access clears it, and what the output modes
    /// do to CA2 and CB2.
    /// </summary>
    /// <remarks>
    /// Sources: the W65C22 data sheet (WDC), sections 2.2 to 2.4, table 2-5 (CA1, CA2, CB1, CB2
    /// Control) and table 2-11 (Interrupt Flag Register); the BBC Microcomputer Advanced User
    /// Guide, section 22.2.2 and figures 22.6 and 22.19, for the 6522 itself. A mode number here is
    /// the value of PCR bits 3-1 (CA2) or 7-5 (CB2):
    /// 0 input, falling edge; 1 the same, independent; 2 input, rising edge; 3 the same,
    /// independent; 4 handshake output; 5 pulse output; 6 low output; 7 high output.
    /// </remarks>
    [TestFixture]
    public class MOS6522PeripheralControlTests
    {
        private const uint RegB = 0x0;
        private const uint RegA = 0x1;
        private const uint RegAcr = 0xB;
        private const uint RegPcr = 0xC;
        private const uint RegIfr = 0xD;
        private const uint RegIer = 0xE;
        private const uint RegANoHandshake = 0xF;

        private const byte FlagCa2 = 0x01;
        private const byte FlagCa1 = 0x02;
        private const byte FlagCb2 = 0x08;
        private const byte FlagCb1 = 0x10;
        private const byte AllFourFlags = FlagCa1 | FlagCa2 | FlagCb1 | FlagCb2;

        private const int ModeInputFalling = 0;
        private const int ModeInputRising = 2;
        private const int ModeHandshake = 4;
        private const int ModePulse = 5;
        private const int ModeLow = 6;
        private const int ModeHigh = 7;

        /// <summary>
        /// One of the control lines, driven from outside.
        /// </summary>
        private enum Line
        {
            Ca1,
            Ca2,
            Cb1,
            Cb2,
        }

        private MOS6522VIA _via = null!;
        private readonly List<bool> _ca2 = new List<bool>();
        private readonly List<bool> _cb2 = new List<bool>();
        private readonly List<bool> _irq = new List<bool>();

        [SetUp]
        public void SetUp()
        {
            _via = NewChip();
        }

        private MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-control-lines-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            _ca2.Clear();
            _cb2.Clear();
            _irq.Clear();
            via.OnCa2Output += _ca2.Add;
            via.OnCb2Output += _cb2.Add;
            via.OnInterruptChanged += _irq.Add;
            return via;
        }

        private static bool IsIndependent(int mode)
        {
            return mode == 1 || mode == 3;
        }

        private static byte Pcr(int ca2Mode, bool ca1Rising, int cb2Mode, bool cb1Rising)
        {
            return (byte)((ca2Mode << 1) | (ca1Rising ? 0x01 : 0) | (cb2Mode << 5) | (cb1Rising ? 0x10 : 0));
        }

        private void Drive(Line line, bool level)
        {
            switch (line)
            {
                case Line.Ca1:
                    _via.SetCa1(level);
                    break;
                case Line.Ca2:
                    _via.SetCa2Input(level);
                    break;
                case Line.Cb1:
                    _via.SetCb1(level);
                    break;
                default:
                    _via.SetCb2Input(level);
                    break;
            }
        }

        private static byte FlagOf(Line line)
        {
            switch (line)
            {
                case Line.Ca1:
                    return FlagCa1;
                case Line.Ca2:
                    return FlagCa2;
                case Line.Cb1:
                    return FlagCb1;
                default:
                    return FlagCb2;
            }
        }

        private byte Flags()
        {
            return (byte)(_via.PeekByte(RegIfr) & 0x7F);
        }

        /// <summary>
        /// Sets the flags of all four lines, with the lines as falling edge inputs.
        /// </summary>
        private void SetAllFourFlags()
        {
            _via.WriteByte(RegPcr, Pcr(ModeInputFalling, false, ModeInputFalling, false));
            for (int line = 0; line < 4; line++)
            {
                Drive((Line)line, true);
                Drive((Line)line, false);
            }

            Assert.That(Flags(), Is.EqualTo(AllFourFlags), "all four flags set before the access");
        }

        private static string Levels(List<bool> levels)
        {
            string text = string.Empty;
            for (int i = 0; i < levels.Count; i++)
            {
                text += levels[i] ? "H" : "L";
            }

            return text;
        }

        // ---- Which edge sets which flag ----------------------------------------------------

        /// <summary>
        /// CA1 and CB1 set their flag on the edge PCR bit 0 (CA1) or bit 4 (CB1) selects, never on
        /// the other edge, whatever the other seven bits of the PCR say. All 256 values.
        /// </summary>
        /// <param name="isPortB">
        /// False for CA1, true for CB1.
        /// </param>
        [Test]
        public void Ca1AndCb1_SetTheirFlagOnTheSelectedEdgeOnly_ForAllPcrValues([Values] bool isPortB)
        {
            Line line = isPortB ? Line.Cb1 : Line.Ca1;
            int polarityBit = isPortB ? 0x10 : 0x01;

            for (int pcr = 0; pcr < 256; pcr++)
            {
                bool rising = (pcr & polarityBit) != 0;
                _via.WriteByte(RegPcr, (byte)pcr);

                Drive(line, false);
                _via.WriteByte(RegIfr, 0x7F);
                Drive(line, true);
                Assert.That(Flags(), Is.EqualTo(rising ? FlagOf(line) : (byte)0), "rising edge with PCR=$" + pcr.ToString("X2"));

                _via.WriteByte(RegIfr, 0x7F);
                Drive(line, true);
                Assert.That(Flags(), Is.EqualTo((byte)0), "no edge (the line stays high) with PCR=$" + pcr.ToString("X2"));

                Drive(line, false);
                Assert.That(Flags(), Is.EqualTo(rising ? (byte)0 : FlagOf(line)), "falling edge with PCR=$" + pcr.ToString("X2"));

                _via.WriteByte(RegIfr, 0x7F);
                Drive(line, false);
                Assert.That(Flags(), Is.EqualTo((byte)0), "no edge (the line stays low) with PCR=$" + pcr.ToString("X2"));
            }
        }

        /// <summary>
        /// CA2 and CB2 set their flag on the edge the input mode selects. In the four output modes
        /// the pin is an output, and a level given from outside sets no flag.
        /// </summary>
        /// <remarks>
        /// Table 2-5 of the data sheet names the edge of modes 0 to 3. For the output modes it names
        /// no edge; that nothing happens there is what RetroCore does, no document was found that
        /// says so in words.
        /// </remarks>
        /// <param name="isPortB">
        /// False for CA2, true for CB2.
        /// </param>
        /// <param name="mode">
        /// The mode of the line under test.
        /// </param>
        /// <param name="otherMode">
        /// The mode of the other port's line, which must not matter.
        /// </param>
        [Test]
        public void Ca2AndCb2_SetTheirFlagOnTheEdgeOfTheirMode(
            [Values] bool isPortB, [Range(0, 7)] int mode, [Range(0, 7)] int otherMode)
        {
            Line line = isPortB ? Line.Cb2 : Line.Ca2;
            byte pcr = isPortB ? Pcr(otherMode, false, mode, false) : Pcr(mode, false, otherMode, false);
            _via.WriteByte(RegPcr, pcr);
            bool isInput = mode < ModeHandshake;
            bool rising = mode >= ModeInputRising;

            Drive(line, false);
            _via.WriteByte(RegIfr, 0x7F);
            Drive(line, true);
            Assert.That(Flags(), Is.EqualTo(isInput && rising ? FlagOf(line) : (byte)0), "rising edge");

            _via.WriteByte(RegIfr, 0x7F);
            Drive(line, true);
            Assert.That(Flags(), Is.EqualTo((byte)0), "the line stays high");

            Drive(line, false);
            Assert.That(Flags(), Is.EqualTo(isInput && !rising ? FlagOf(line) : (byte)0), "falling edge");

            _via.WriteByte(RegIfr, 0x7F);
            Drive(line, false);
            Assert.That(Flags(), Is.EqualTo((byte)0), "the line stays low");
        }

        // ---- Which access clears which flag ------------------------------------------------

        /// <summary>
        /// Table 2-11: a read or write of register 1 clears CA1, and CA2 unless CA2 is an
        /// independent input; a read or write of register 0 does the same for CB1 and CB2.
        /// </summary>
        /// <remarks>
        /// Register 15 clears nothing, and nor does any other register. All 64 pairs of modes with
        /// every register, both ways.
        /// </remarks>
        /// <param name="isWrite">
        /// True for a write, false for a read.
        /// </param>
        [Test]
        public void Access_ClearsExactlyTheFlagsOfItsPort_InEveryMode([Values] bool isWrite)
        {
            int cases = 0;
            for (int ca2Mode = 0; ca2Mode < 8; ca2Mode++)
            {
                for (int cb2Mode = 0; cb2Mode < 8; cb2Mode++)
                {
                    byte pcr = Pcr(ca2Mode, false, cb2Mode, false);
                    for (uint register = 0; register < 16; register++)
                    {
                        if (register == RegIfr && isWrite)
                        {
                            continue; // a write there clears flags by itself, tested below
                        }

                        _via = NewChip();
                        SetAllFourFlags();
                        _via.WriteByte(RegPcr, pcr);
                        Assert.That(Flags() & AllFourFlags, Is.EqualTo((int)AllFourFlags), "a new mode clears no flag");

                        if (isWrite)
                        {
                            _via.WriteByte(register, register == RegPcr ? pcr : (byte)0);
                        }
                        else
                        {
                            _via.ReadByte(register);
                        }

                        int left = AllFourFlags;
                        if (register == RegA)
                        {
                            left &= ~FlagCa1;
                            left &= IsIndependent(ca2Mode) ? 0xFF : ~FlagCa2;
                        }
                        else if (register == RegB)
                        {
                            left &= ~FlagCb1;
                            left &= IsIndependent(cb2Mode) ? 0xFF : ~FlagCb2;
                        }

                        Assert.That(Flags() & AllFourFlags, Is.EqualTo(left),
                            (isWrite ? "write of" : "read of") + " register " + register + ", CA2 mode " + ca2Mode + ", CB2 mode " + cb2Mode);
                        cases++;
                    }
                }
            }

            Assert.That(cases, Is.EqualTo(64 * (isWrite ? 15 : 16)), "number of cases run");
        }

        /// <summary>
        /// A flag of an independent input is cleared by writing a one to its bit in the Interrupt
        /// Flag Register, and only by that (table 2-11, footnote).
        /// </summary>
        /// <param name="isPortB">
        /// True for port B, CB1 and CB2; false for port A, CA1 and CA2.
        /// </param>
        /// <param name="mode">
        /// The mode of CA2 or CB2: 1 = independent input on the falling edge, 3 = on the rising edge.
        /// </param>
        [Test]
        public void IndependentInput_FlagStaysThroughPortAccess_UntilAOneIsWrittenToTheFlagRegister(
            [Values] bool isPortB, [Values(1, 3)] int mode)
        {
            Line line = isPortB ? Line.Cb2 : Line.Ca2;
            uint port = isPortB ? RegB : RegA;
            _via.WriteByte(RegPcr, isPortB ? Pcr(0, false, mode, false) : Pcr(mode, false, 0, false));
            Drive(line, mode != 3);
            Drive(line, mode == 3);
            Assert.That(Flags(), Is.EqualTo(FlagOf(line)), "the active edge");

            _via.ReadByte(port);
            _via.WriteByte(port, 0x5A);
            _via.ReadByte(port);
            _via.WriteByte(RegIfr, (byte)(0xFF & ~FlagOf(line)));
            Assert.That(Flags(), Is.EqualTo(FlagOf(line)), "still set after reads, a write, and ones for the other flags");

            _via.WriteByte(RegIfr, FlagOf(line));
            Assert.That(Flags(), Is.EqualTo((byte)0), "cleared by a one in its own bit");
        }

        /// <summary>
        /// The interrupt line goes active when the flag of an enabled line is set, is not made active
        /// by one that is not enabled, and is released by the port access that clears the flag.
        /// Bit 7 of the flag register shows the same.
        /// </summary>
        /// <param name="lineNumber">
        /// Which of the four control lines gets the edge.
        /// </param>
        /// <param name="isEnabled">
        /// True when the interrupt of that line is enabled; false when all the others are.
        /// </param>
        /// <param name="isReleasedByWrite">
        /// True when a write of the port clears the flag, false when a read does.
        /// </param>
        [Test]
        public void InterruptLine_FollowsTheFlagOfAnEnabledLine(
            [Values(0, 1, 2, 3)] int lineNumber, [Values] bool isEnabled, [Values] bool isReleasedByWrite)
        {
            Line line = (Line)lineNumber;
            uint port = line == Line.Ca1 || line == Line.Ca2 ? RegA : RegB;
            _via.WriteByte(RegIer, 0x7F);
            _via.WriteByte(RegIer, (byte)(0x80 | (isEnabled ? FlagOf(line) : 0x7F & ~FlagOf(line))));
            _via.WriteByte(RegPcr, 0x00);
            Drive(line, true);
            Assert.That(_irq, Is.Empty, "nothing yet");

            Drive(line, false);
            byte flags = _via.PeekByte(RegIfr);
            Assert.That(flags, Is.EqualTo((byte)(FlagOf(line) | (isEnabled ? 0x80 : 0))), "flag register");
            Assert.That(Levels(_irq), Is.EqualTo(isEnabled ? "H" : string.Empty), "interrupt line after the edge");

            if (isReleasedByWrite)
            {
                _via.WriteByte(port, 0x00);
            }
            else
            {
                _via.ReadByte(port);
            }

            Assert.That(_via.PeekByte(RegIfr), Is.EqualTo((byte)0), "flag register after the access");
            Assert.That(Levels(_irq), Is.EqualTo(isEnabled ? "HL" : string.Empty), "interrupt line after the access");
        }

        // ---- CA2 and CB2 as outputs --------------------------------------------------------

        /// <summary>
        /// What one access does to CA2 in each of the eight modes. Handshake mode: CA2 goes low on a
        /// read or write of register 1 and stays low.
        /// </summary>
        /// <remarks>
        /// Pulse mode: it goes low and comes back by itself. The other six modes, and register 15
        /// in every mode ("no effect on handshake"), leave the line alone. Port B's register never
        /// moves CA2.
        /// </remarks>
        /// <param name="mode">
        /// The mode of the line, the three mode bits of the Peripheral Control Register.
        /// </param>
        /// <param name="isWrite">
        /// True for a write, false for a read.
        /// </param>
        /// <param name="register">
        /// The register the access goes to: 0, 1 or 15.
        /// </param>
        [Test]
        public void Ca2_EachMode_EachAccess([Range(0, 7)] int mode, [Values] bool isWrite, [Values(0u, 1u, 15u)] uint register)
        {
            _via.WriteByte(RegPcr, Pcr(mode, false, 0, false));
            _ca2.Clear();

            Access(register, isWrite, 0xA5);
            _via.Tick();

            string expected = string.Empty;
            if (register == RegA && mode == ModeHandshake)
            {
                expected = "L";
            }
            else if (register == RegA && mode == ModePulse)
            {
                expected = "LH";
            }

            Assert.That(Levels(_ca2), Is.EqualTo(expected), "levels put on CA2");
            Assert.That(_cb2, Is.Empty, "CB2 is not moved");
        }

        /// <summary>
        /// The same for CB2. Port B has the handshake for writes only (data sheet section 2.2), so a
        /// read of register 0 does not move the line.
        /// </summary>
        /// <param name="mode">
        /// The mode of the line, the three mode bits of the Peripheral Control Register.
        /// </param>
        /// <param name="isWrite">
        /// True for a write, false for a read.
        /// </param>
        /// <param name="register">
        /// The register the access goes to: 0, 1 or 15.
        /// </param>
        [Test]
        public void Cb2_EachMode_EachAccess([Range(0, 7)] int mode, [Values] bool isWrite, [Values(0u, 1u, 15u)] uint register)
        {
            _via.WriteByte(RegPcr, Pcr(0, false, mode, false));
            _cb2.Clear();

            Access(register, isWrite, 0xA5);
            _via.Tick();

            string expected = string.Empty;
            if (register == RegB && isWrite && mode == ModeHandshake)
            {
                expected = "L";
            }
            else if (register == RegB && isWrite && mode == ModePulse)
            {
                expected = "LH";
            }

            Assert.That(Levels(_cb2), Is.EqualTo(expected), "levels put on CB2");
            Assert.That(_ca2, Is.Empty, "CA2 is not moved");
        }

        private void Access(uint register, bool isWrite, byte value)
        {
            if (isWrite)
            {
                _via.WriteByte(register, value);
            }
            else
            {
                _via.ReadByte(register);
            }
        }

        /// <summary>
        /// In handshake mode the "data ready" signal ends with the active edge of CA1 (CB1 for port
        /// B), the edge the PCR selects. The other edge, and the control lines of the other port, do
        /// not end it, nor does a second access.
        /// </summary>
        /// <param name="isPortB">
        /// True for port B, CB1 and CB2; false for port A, CA1 and CA2.
        /// </param>
        /// <param name="isRising">
        /// True when the rising edge is the active one.
        /// </param>
        [Test]
        public void HandshakeOutput_ReturnsHighOnTheActiveEdgeOfTheOwnLine([Values] bool isPortB, [Values] bool isRising)
        {
            List<bool> output = isPortB ? _cb2 : _ca2;
            Line own = isPortB ? Line.Cb1 : Line.Ca1;
            Line other = isPortB ? Line.Ca1 : Line.Cb1;
            uint port = isPortB ? RegB : RegA;
            _via.WriteByte(RegPcr, Pcr(ModeHandshake, isRising, ModeHandshake, isRising));
            Drive(own, !isRising);
            Drive(other, !isRising);
            output.Clear();

            _via.WriteByte(port, 0x11);
            Assert.That(Levels(output), Is.EqualTo("L"), "low after the write");

            Drive(other, isRising);
            Assert.That(Levels(output), Is.EqualTo("L"), "the active edge of the other port's line");

            _via.WriteByte(port, 0x22);
            Assert.That(Levels(output), Does.Not.Contain("H"), "a second write while the line is low");

            Drive(own, isRising);
            Assert.That(output[output.Count - 1], Is.True, "high after the active edge");
            int count = output.Count;

            Drive(own, !isRising);
            Assert.That(output.Count, Is.EqualTo(count), "the edge back changes nothing");

            _via.WriteByte(port, 0x33);
            Assert.That(output[output.Count - 1], Is.False, "low again after the next write");
            count = output.Count;
            Drive(own, !isRising);
            Assert.That(output.Count, Is.EqualTo(count), "a level that does not change is no edge");
            Drive(own, isRising);
            Assert.That(output[output.Count - 1], Is.True, "and high again");
        }

        /// <summary>
        /// Port A has the handshake for reads as well: "data taken" (section 2.3).
        /// </summary>
        /// <param name="isRising">
        /// True when the rising edge is the active one.
        /// </param>
        [Test]
        public void HandshakeOutput_PortARead_IsLowUntilTheNextActiveEdge([Values] bool isRising)
        {
            _via.WriteByte(RegPcr, Pcr(ModeHandshake, isRising, 0, false));
            Drive(Line.Ca1, !isRising);
            Drive(Line.Ca1, isRising);
            _ca2.Clear();

            _via.ReadByte(RegA);
            Assert.That(Levels(_ca2), Is.EqualTo("L"), "low after the read");
            Drive(Line.Ca1, !isRising);
            Assert.That(Levels(_ca2), Is.EqualTo("L"), "the other edge");
            Drive(Line.Ca1, isRising);
            Assert.That(Levels(_ca2), Is.EqualTo("LH"), "the next data ready");
        }

        /// <summary>
        /// In every mode but handshake the edges of CA1 and CB1 do not move CA2 and CB2.
        /// </summary>
        /// <param name="isPortB">
        /// True for port B, CB1 and CB2; false for port A, CA1 and CA2.
        /// </param>
        /// <param name="mode">
        /// The mode of the line, the three mode bits of the Peripheral Control Register.
        /// </param>
        /// <param name="isRising">
        /// True when the rising edge is the active one.
        /// </param>
        [Test]
        public void EdgesOfTheFirstLine_DoNotMoveTheSecond_OutsideHandshakeMode(
            [Values] bool isPortB, [Values(0, 1, 2, 3, 5, 6, 7)] int mode, [Values] bool isRising)
        {
            Line own = isPortB ? Line.Cb1 : Line.Ca1;
            _via.WriteByte(RegPcr, isPortB ? Pcr(0, false, mode, isRising) : Pcr(mode, isRising, 0, false));
            _via.WriteByte(isPortB ? RegB : RegA, 0x42);
            _via.Tick(); // a pulse is over
            _ca2.Clear();
            _cb2.Clear();

            Drive(own, true);
            Drive(own, false);
            Drive(own, true);

            Assert.That(_ca2, Is.Empty, "CA2");
            Assert.That(_cb2, Is.Empty, "CB2");
        }

        /// <summary>
        /// Low output and high output hold the line at that level from the write of the PCR on.
        /// Every mode before it, then low, high, low.
        /// </summary>
        /// <param name="isPortB">
        /// True for port B, CB1 and CB2; false for port A, CA1 and CA2.
        /// </param>
        /// <param name="modeBefore">
        /// The mode of the line before it is made an output.
        /// </param>
        [Test]
        public void LowAndHighOutput_SetTheLevelWithThePcrWrite([Values] bool isPortB, [Range(0, 7)] int modeBefore)
        {
            List<bool> output = isPortB ? _cb2 : _ca2;
            WriteMode(isPortB, modeBefore);
            WriteMode(isPortB, ModeLow);
            Assert.That(output, Is.Not.Empty, "a level was given");
            Assert.That(output[output.Count - 1], Is.False, "low output");

            _via.WriteByte(isPortB ? RegB : RegA, 0x01);
            _via.ReadByte(isPortB ? RegB : RegA);
            Assert.That(output[output.Count - 1], Is.False, "still low after a write and a read of the port");

            WriteMode(isPortB, ModeHigh);
            Assert.That(output[output.Count - 1], Is.True, "high output");

            _via.WriteByte(isPortB ? RegB : RegA, 0x02);
            Assert.That(output[output.Count - 1], Is.True, "still high after a write of the port");

            WriteMode(isPortB, ModeLow);
            Assert.That(output[output.Count - 1], Is.False, "low output again");
            Assert.That(isPortB ? _ca2 : _cb2, Is.Empty, "the line of the other port");
        }

        private void WriteMode(bool isPortB, int mode)
        {
            _via.WriteByte(RegPcr, isPortB ? Pcr(0, false, mode, false) : Pcr(mode, false, 0, false));
        }

        /// <summary>
        /// The PCR reads back all eight bits as written.
        /// </summary>
        [Test]
        public void Pcr_ReadsBackEveryValue()
        {
            for (int value = 0; value < 256; value++)
            {
                _via.WriteByte(RegPcr, (byte)value);
                Assert.That(_via.ReadByte(RegPcr), Is.EqualTo((byte)value));
            }
        }

        // ---- Input latching ----------------------------------------------------------------

        /// <summary>
        /// Port A with latching on (ACR bit 0): the pins, outputs too, read as they were at the active
        /// edge of CA1 that set the flag, whatever they do afterwards.
        /// </summary>
        /// <remarks>
        /// Another edge takes nothing while the flag is set (MOS MCS6522 data sheet, p.4); after it
        /// was cleared the next active edge does. W65C22 data sheet section 2.1 and table 2-3.
        /// Register 15 clears no flag.
        /// </remarks>
        /// <param name="direction">
        /// The direction register of the port: 1 = output.
        /// </param>
        /// <param name="isRising">
        /// True when the rising edge is the active one.
        /// </param>
        [Test]
        public void PortALatch_HoldsThePinsOfTheLastActiveEdge(
            [Values((byte)0x00, (byte)0x0F, (byte)0xF0, (byte)0x5A)] byte direction, [Values] bool isRising)
        {
            const byte Output = 0x33;
            _via.WriteByte(0x3, direction);
            _via.WriteByte(RegANoHandshake, Output);
            _via.WriteByte(RegPcr, Pcr(0, isRising, 0, false));
            _via.WriteByte(RegAcr, 0x01);
            _via.SetCa1(!isRising);

            _via.SetPortAInput(0xC6);
            _via.SetCa1(isRising);
            _via.SetPortAInput(0x39);
            Assert.That(_via.ReadByte(RegANoHandshake), Is.EqualTo(PinsA(direction, Output, 0xC6)), "after the active edge");

            _via.SetCa1(!isRising);
            Assert.That(_via.ReadByte(RegANoHandshake), Is.EqualTo(PinsA(direction, Output, 0xC6)), "the other edge takes nothing");

            _via.SetCa1(isRising);
            Assert.That(_via.ReadByte(RegANoHandshake), Is.EqualTo(PinsA(direction, Output, 0xC6)), "a second active edge, the flag is still set");
            _via.SetCa1(!isRising);
            _via.WriteByte(RegIfr, FlagCa1);

            _via.SetCa1(isRising);
            _via.SetPortAInput(0xFF);
            Assert.That(_via.ReadByte(RegANoHandshake), Is.EqualTo(PinsA(direction, Output, 0x39)), "the next active edge");
            Assert.That(_via.ReadByte(RegA), Is.EqualTo(PinsA(direction, Output, 0x39)), "register 1 gives the same byte");

            _via.WriteByte(RegAcr, 0x00);
            Assert.That(_via.ReadByte(RegA), Is.EqualTo(PinsA(direction, Output, 0xFF)), "latching off: the pins of now");
        }

        /// <summary>
        /// Port B with latching on (ACR bit 1): input pins as they were at the last active edge of
        /// CB1, output bits from the output register. Once read, the port shows the pins of now
        /// until the next active edge (data sheet section 2.1, and table 2-2).
        /// </summary>
        /// <param name="direction">
        /// The direction register of the port: 1 = output.
        /// </param>
        /// <param name="isRising">
        /// True when the rising edge is the active one.
        /// </param>
        [Test]
        public void PortBLatch_HoldsThePinsOfTheLastActiveEdge_UntilItIsRead(
            [Values((byte)0x00, (byte)0x0F, (byte)0xF0, (byte)0x5A, (byte)0xFF)] byte direction, [Values] bool isRising)
        {
            const byte Output = 0x33;
            _via.WriteByte(0x2, direction);
            _via.WriteByte(RegB, Output);
            _via.WriteByte(RegPcr, Pcr(0, false, 0, isRising));
            _via.WriteByte(RegAcr, 0x02);
            _via.SetCb1(!isRising);

            _via.SetPortBInput(0xC6);
            _via.SetCb1(isRising);
            _via.SetPortBInput(0x39);
            _via.SetCb1(!isRising);
            Assert.That(_via.ReadByte(RegB), Is.EqualTo(Mix(direction, Output, 0xC6)), "after the active edge");

            _via.SetPortBInput(0x81);
            Assert.That(_via.ReadByte(RegB), Is.EqualTo(Mix(direction, Output, 0x81)), "read once: the pins of now");

            _via.SetCb1(isRising);
            _via.SetPortBInput(0x7E);
            Assert.That(_via.ReadByte(RegB), Is.EqualTo(Mix(direction, Output, 0x81)), "the next active edge");
        }

        /// <summary>
        /// A pin of port B that was an output at the edge and is an input at the read gives the level
        /// the pin had at the edge, the one the chip itself drove (table 2-2).
        /// </summary>
        [Test]
        public void PortBLatch_PinsThatWereOutputsAtTheEdge_ReadAsTheyWereDriven()
        {
            _via.SetPortBInput(0x00);
            _via.WriteByte(0x2, 0xFF);
            _via.WriteByte(RegB, 0x9C);
            _via.WriteByte(RegAcr, 0x02);
            _via.SetCb1(true);
            _via.SetCb1(false);
            _via.WriteByte(0x2, 0x00);

            Assert.That(_via.ReadByte(RegB), Is.EqualTo((byte)0x9C));
        }

        // On port A a reader sees the pin, and a pin is low when the chip or the board pulls it low.
        private static byte PinsA(byte direction, byte output, byte board)
        {
            return (byte)((output | ~direction) & board);
        }

        private static byte Mix(byte direction, byte output, byte pins)
        {
            return (byte)((direction & output) | (~direction & pins));
        }
    }
}
