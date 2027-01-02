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
    /// What the two ports of the 6522 tell the board around it: which notice comes for which
    /// access, with which byte and mask, and what the port holds when CA2 strobes. Also that a
    /// debugger's look (PeekByte) changes nothing at all.
    /// </summary>
    [TestFixture]
    public class MOS6522PortNoticeTests
    {
        private const uint RegB = 0x0;
        private const uint RegA = 0x1;
        private const uint RegDdrB = 0x2;
        private const uint RegDdrA = 0x3;
        private const uint RegPcr = 0xC;
        private const uint RegIfr = 0xD;
        private const uint RegIer = 0xE;
        private const uint RegANoHandshake = 0xF;

        private MOS6522VIA _via = null!;
        private readonly List<string> _notices = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _via = NewChip();
        }

        private MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-port-notice-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            via.OnPortAWrite += (byte data, byte mask) => Note("A written", data, mask);
            via.OnPortAOutput += (byte data, byte mask) => Note("A output", data, mask);
            via.OnPortBOutput += (byte data, byte mask) => Note("B output", data, mask);
            via.OnPortARead += (byte value) => _notices.Add("A read " + value.ToString("X2"));
            via.OnPortBRead += (byte value) => _notices.Add("B read " + value.ToString("X2"));
            via.OnCa2Output += (bool level) => _notices.Add("CA2 " + (level ? "high" : "low"));
            via.OnCb2Output += (bool level) => _notices.Add("CB2 " + (level ? "high" : "low"));
            via.OnInterruptChanged += (bool level) => _notices.Add("IRQ " + (level ? "on" : "off"));
            _notices.Clear();
            return via;
        }

        private void Note(string what, byte data, byte mask)
        {
            _notices.Add(what + " " + data.ToString("X2") + "/" + mask.ToString("X2"));
        }

        private int CountOf(string notice)
        {
            int count = 0;
            for (int i = 0; i < _notices.Count; i++)
            {
                if (_notices[i] == notice)
                {
                    count++;
                }
            }

            return count;
        }

        // ---- The byte is on the port before CA2 strobes ------------------------------------

        /// <summary>
        /// When CA2 goes low after a write of register 1, the port already holds the byte of that
        /// very write. CA2 is the "data ready" signal (BBC Microcomputer Advanced User Guide, section
        /// 22.2.2), so whatever it strobes must find the new byte.
        /// </summary>
        /// <remarks>
        /// Every byte value, in handshake and in pulse mode.
        /// </remarks>
        /// <param name="ca2Mode">
        /// The mode of CA2: 4 = handshake, 5 = pulse.
        /// </param>
        [Test]
        public void PortAWrite_TheNewByteIsOnThePort_WhenCa2GoesLow([Values(4, 5)] int ca2Mode)
        {
            byte registerAtStrobe = 0;
            byte readAtStrobe = 0;
            int strobes = 0;
            _via.WriteByte(RegDdrA, 0xFF);
            _via.WriteByte(RegPcr, (byte)(ca2Mode << 1));
            _via.OnCa2Output += (bool level) =>
            {
                if (!level)
                {
                    strobes++;
                    registerAtStrobe = _via.PortAOutputRegister;
                    readAtStrobe = _via.PeekByte(RegANoHandshake);
                }
            };

            for (int i = 0; i < 256; i++)
            {
                byte value = (byte)(i * 167); // every value once, neighbours far apart
                _via.WriteByte(RegA, value);
                Assert.That(strobes, Is.EqualTo(i + 1), "one strobe for each write");
                Assert.That(registerAtStrobe, Is.EqualTo(value), "the output register at the strobe");
                Assert.That(readAtStrobe, Is.EqualTo(value), "the port as a read shows it at the strobe");
                _via.SetCa1(true);
                _via.SetCa1(false);
                _via.Tick(); // a pulse is over
            }
        }

        // ---- Which notice for which access -------------------------------------------------

        /// <summary>
        /// Port A: every write of register 1 is told, with the byte and the direction register. A
        /// new byte is told as new output, once.
        /// </summary>
        /// <remarks>
        /// The same byte again is told as a write but not as new output. These notices are
        /// RetroCore's own; no document describes them.
        /// </remarks>
        /// <param name="direction">
        /// The direction register of the port: 1 = output.
        /// </param>
        [Test]
        public void PortAWrite_IsToldOnce_AndNewOutputOnlyWhenTheByteChanges(
            [Values((byte)0x00, (byte)0x3C, (byte)0xFF)] byte direction)
        {
            _via.WriteByte(RegDdrA, direction);
            string mask = "/" + direction.ToString("X2");
            _via.WriteByte(RegA, 0x00);
            _notices.Clear();

            _via.WriteByte(RegA, 0x55);
            Assert.That(CountOf("A output 55" + mask), Is.EqualTo(1), "new output");
            Assert.That(CountOf("A written 55" + mask), Is.EqualTo(1), "written");
            Assert.That(_notices.Count, Is.EqualTo(2), "nothing else");

            _notices.Clear();
            _via.WriteByte(RegA, 0x55);
            Assert.That(_notices, Is.EqualTo(new string[] { "A written 55" + mask }), "the same byte again");
        }

        /// <summary>
        /// Register 15 sets the same output register without handshake: a new byte is told as new
        /// output, and it is not told as a write of register 1.
        /// </summary>
        /// <remarks>
        /// The data sheet gives the register ("same as register 1 except no handshake"); which notice
        /// comes is RetroCore's own.
        /// </remarks>
        /// <param name="ca2Mode">
        /// The mode of CA2, the three mode bits of the Peripheral Control Register.
        /// </param>
        [Test]
        public void PortAWriteWithoutHandshake_SetsTheOutput_AndIsNotToldAsAWrite([Range(0, 7)] int ca2Mode)
        {
            _via.WriteByte(RegDdrA, 0xF0);
            _via.WriteByte(RegPcr, (byte)(ca2Mode << 1));
            _notices.Clear();

            _via.WriteByte(RegANoHandshake, 0xA7);
            Assert.That(_notices, Is.EqualTo(new string[] { "A output A7/F0" }), "a new byte");
            Assert.That(_via.PortAOutputRegister, Is.EqualTo((byte)0xA7), "the output register");

            _notices.Clear();
            _via.WriteByte(RegANoHandshake, 0xA7);
            Assert.That(_notices, Is.Empty, "the same byte again");
        }

        /// <summary>
        /// Port B: every write is told as output with byte and direction register, also when the byte
        /// is the same: a board that sees a clock on a pin of port B needs each write.
        /// </summary>
        /// <remarks>
        /// These notices are RetroCore's own; no document describes them.
        /// </remarks>
        /// <param name="direction">
        /// The direction register of the port: 1 = output.
        /// </param>
        [Test]
        public void PortBWrite_IsToldEveryTime([Values((byte)0x00, (byte)0x3C, (byte)0xFF)] byte direction)
        {
            _via.WriteByte(RegDdrB, direction);
            _notices.Clear();
            string notice = "B output 55/" + direction.ToString("X2");

            _via.WriteByte(RegB, 0x55);
            _via.WriteByte(RegB, 0x55);

            Assert.That(_notices, Is.EqualTo(new string[] { notice, notice }));
            Assert.That(_via.PortBOutputRegister, Is.EqualTo((byte)0x55), "the output register");
        }

        /// <summary>
        /// A read is told with the byte the processor got. The board pulls no output low, so output
        /// bits show the output register on both ports.
        /// </summary>
        /// <param name="register">
        /// The register that is read: 0, 1 or 15.
        /// </param>
        [Test]
        public void PortReads_AreToldWithTheByteRead([Values(0u, 1u, 15u)] uint register)
        {
            _via.WriteByte(RegDdrA, 0x0F);
            _via.WriteByte(RegDdrB, 0x0F);
            _via.WriteByte(RegA, 0x05);
            _via.WriteByte(RegB, 0x05);
            _via.SetPortAInput(0xAF);
            _via.SetPortBInput(0xAF);
            _notices.Clear();

            byte value = _via.ReadByte(register);

            Assert.That(value, Is.EqualTo((byte)0xA5), "the byte");
            Assert.That(_notices, Is.EqualTo(new string[] { (register == RegB ? "B" : "A") + " read A5" }));
        }

        /// <summary>
        /// The other twelve registers never tell anything about the ports or the CA2 and CB2 lines.
        /// </summary>
        [Test]
        public void OtherRegisters_GiveNoPortNotice()
        {
            for (uint register = 2; register < 15; register++)
            {
                if (register == RegPcr)
                {
                    continue; // the PCR moves CA2 and CB2, tested with the control lines
                }

                _via = NewChip();
                _via.ReadByte(register);
                _via.WriteByte(register, 0x00);
                Assert.That(_notices, Is.Empty, "register " + register);
            }
        }

        /// <summary>
        /// A write sets output bits of pins that are inputs too; they show on the port when the
        /// direction changes (data sheet table 2-2 and 2-3: "no effect on pin level, until DDR
        /// changed").
        /// </summary>
        /// <param name="isPortB">
        /// True for port B, false for port A.
        /// </param>
        [Test]
        public void ByteWrittenWhileThePinsAreInputs_ShowsWhenTheyBecomeOutputs([Values] bool isPortB)
        {
            uint port = isPortB ? RegB : RegA;
            uint direction = isPortB ? RegDdrB : RegDdrA;
            _via.SetPortAInput(0xFF);
            _via.SetPortBInput(0xFF);
            _via.WriteByte(direction, 0x00);
            _via.WriteByte(port, 0x12);
            Assert.That(_via.ReadByte(port), Is.EqualTo((byte)0xFF), "all inputs");

            _via.WriteByte(direction, 0xF0);
            Assert.That(_via.ReadByte(port), Is.EqualTo((byte)0x1F), "the high half as output");

            _via.WriteByte(direction, 0xFF);
            Assert.That(_via.ReadByte(port), Is.EqualTo((byte)0x12), "all outputs");
        }

        // ---- The debugger's look -----------------------------------------------------------

        /// <summary>
        /// Puts the chip in a state where a read has something to do: all flags set and enabled, both
        /// counters running, latching on, and CA2 in the given mode.
        /// </summary>
        /// <param name="ca2Mode">
        /// The mode of CA2, the three mode bits of the Peripheral Control Register.
        /// </param>
        private void MakeBusy(int ca2Mode)
        {
            _via.WriteByte(RegDdrA, 0x0F);
            _via.WriteByte(RegDdrB, 0x0F);
            _via.WriteByte(RegA, 0x06);
            _via.WriteByte(RegB, 0x09);
            _via.SetPortAInput(0xC3);
            _via.SetPortBInput(0x3C);
            _via.WriteByte(0xB, 0x43); // latch both ports, counter 1 repeats
            _via.WriteByte(RegIer, 0xFF);
            _via.WriteByte(0x4, 0x03);
            _via.WriteByte(0x5, 0x00);
            _via.WriteByte(0x8, 0x05);
            _via.WriteByte(0x9, 0x00);
            for (int i = 0; i < 20; i++)
            {
                _via.Tick();
            }

            _via.SetCa1(true);
            _via.SetCa1(false);
            _via.SetCa2Input(true);
            _via.SetCa2Input(false);
            _via.SetCb1(true);
            _via.SetCb1(false);
            _via.SetCb2Input(true);
            _via.SetCb2Input(false);
            _via.WriteByte(RegPcr, (byte)(ca2Mode << 1));
            _via.SetPortAInput(0x5A);
            _via.SetPortBInput(0xA5);
        }

        private byte[] PeekAll()
        {
            byte[] values = new byte[16];
            for (uint register = 0; register < 16; register++)
            {
                values[register] = _via.PeekByte(register);
            }

            return values;
        }

        /// <summary>
        /// Looking at any of the 16 registers, a hundred times, changes no register, clears no flag,
        /// moves no line, gives no notice and is not counted as an access. A real read then gives the
        /// byte the look showed.
        /// </summary>
        /// <param name="register">
        /// The register that is looked at, 0 to 15.
        /// </param>
        /// <param name="ca2Mode">
        /// The mode of CA2, the three mode bits of the Peripheral Control Register.
        /// </param>
        [Test]
        public void Peek_ChangesNothing_AndShowsWhatAReadGives([Range(0, 15)] int register, [Values(0, 1, 4, 5)] int ca2Mode)
        {
            MakeBusy(ca2Mode);
            byte[] before = PeekAll();
            Assert.That(before[RegIfr] & 0xFB, Is.EqualTo(0xFB), "every flag but the shift register's is set, and bit 7");
            uint accesses = (uint)_via.AccessCount;
            _notices.Clear();

            byte peeked = 0;
            for (int i = 0; i < 100; i++)
            {
                peeked = _via.PeekByte((uint)register);
            }

            Assert.That(PeekAll(), Is.EqualTo(before), "all registers");
            Assert.That(_notices, Is.Empty, "notices");
            Assert.That((uint)_via.AccessCount, Is.EqualTo(accesses), "accesses counted");
            Assert.That(_via.ReadByte((uint)register), Is.EqualTo(peeked), "a real read gives the same byte");
            Assert.That((uint)_via.AccessCount, Is.EqualTo(accesses + 1), "and is counted");
        }
    }
}
