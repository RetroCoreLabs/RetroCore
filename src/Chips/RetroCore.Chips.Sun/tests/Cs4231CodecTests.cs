//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The CS4231A's registers and calibration against its data sheet (Crystal DS139PP2), alone and
    /// behind the APC of a SPARCstation 5.
    /// </summary>
    [TestFixture]
    public sealed class Cs4231CodecTests
    {
        private const uint Base = 0x6C00_0000;
        private const uint Csr = Base + 0x10;
        // Sample periods at 8 kHz, the reset rate (page 33).
        private const long Period = 125_000;

        private long _now;

        [SetUp]
        public void SetUp() => _now = 0;

        // Pages 19 and 20: 0x80 from every register, writes ignored, for the full calibration of 168
        // periods; then R0 is 010x0000 (page 29).
        [Test]
        public void AfterPowerOn_ItAnswers0x80_UntilTheFullCalibrationHasEnded()
        {
            Cs4231Codec codec = new Cs4231Codec("codec", () => _now);
            _now = (168 * Period) - 1;
            for (int register = 0; register < 4; register++)
            {
                Assert.That(codec.Read(register), Is.EqualTo(0x80), $"R{register}");
            }
            codec.Write(0, 0x05);
            _now++;
            Assert.That(codec.Read(0), Is.EqualTo(0x40), "the write was ignored");
        }

        // The reset values of pages 31 to 42, the reserved bits as 0.
        [TestCase(0, 0x00)]
        [TestCase(2, 0x88)]
        [TestCase(5, 0x88)]
        [TestCase(6, 0x80)]
        [TestCase(9, 0x08)]
        [TestCase(12, 0xCA, Description = "10xx1010 with MODE2, which the test sets")]
        [TestCase(18, 0x88)]
        [TestCase(25, 0xA0)]
        [TestCase(26, 0xA0)]
        public void ResetValues(int index, int expected)
        {
            Cs4231Codec codec = Mode2Codec();
            Assert.That(Indirect(codec, index), Is.EqualTo(expected));
        }

        [Test]
        public void InMode1_TheUpperRegistersAreNotThere()
        {
            Cs4231Codec codec = Ready();
            codec.Write(0, 0x40 | 0x16);
            Assert.That(codec.Read(0), Is.EqualTo(0x46), "IA4 is forced to 0 (page 38)");
            codec.Write(1, 0x3F);
            Assert.That(codec.Read(1), Is.EqualTo(0x3F), "I6, not I22");
        }

        // The notes under Table 3 (page 38).
        [Test]
        public void TheFormatAndInterfaceRegisters_NeedModeChange()
        {
            Cs4231Codec codec = Mode2Codec();
            codec.Write(0, 0x08);
            codec.Write(1, 0xFF);
            Assert.That(codec.Read(1), Is.EqualTo(0x00), "I8 without MCE");
            codec.Write(0, 0x09);
            codec.Write(1, 0xFF);
            Assert.That(codec.Read(1), Is.EqualTo(0x0B), "I9 without MCE: PEN and CEN only");

            codec.Write(0, 0x10);
            codec.Write(1, 0x1E);
            Assert.That(codec.Read(1), Is.EqualTo(0x10), "I16 without MCE: not the serial bits");
            codec.Write(0, 0x08);
            codec.Write(1, 0xFF);
            Assert.That(codec.Read(1), Is.EqualTo(0xF0), "I8 with PMCE: the upper four bits");
            codec.Write(0, 0x1C);
            codec.Write(1, 0xFF);
            Assert.That(codec.Read(1), Is.EqualTo(0x00), "I28 with PMCE only");

            codec.Write(0, 0x40 | 0x1C);
            codec.Write(1, 0xFF);
            Assert.That(codec.Read(1), Is.EqualTo(0xF0), "I28 with MCE");
        }

        // Pages 20 and 34: MCE from 1 to 0 starts the calibration I9 names; ACI is set until it ends.
        [TestCase(0, 40, Description = "No Calibration after another mode")]
        [TestCase(1, 136)]
        [TestCase(2, 40)]
        [TestCase(3, 168)]
        public void LeavingModeChange_CalibratesForTheTimeOfTheMode(int mode, int periods)
        {
            Cs4231Codec codec = Ready();
            codec.Write(0, 0x49);
            codec.Write(1, (byte)(mode << 3));
            codec.Write(0, 0x0B);
            long start = _now;
            _now = start + (periods * Period) - 1;
            Assert.That(codec.Read(1), Is.EqualTo(0x20), "ACI");
            _now++;
            Assert.That(codec.Read(1), Is.EqualTo(0x00));
        }

        [Test]
        public void NoCalibration_ASecondTime_TakesNoTime()
        {
            Cs4231Codec codec = Ready();
            codec.Write(0, 0x49);
            codec.Write(1, 0x00);
            codec.Write(0, 0x0B);
            _now += 40 * Period;
            codec.Write(0, 0x4B);
            codec.Write(0, 0x0B);
            Assert.That(codec.Read(1), Is.EqualTo(0x00));
        }

        // What the SunOS driver does at attach on the SPARCstation 5.
        [Test]
        public void TheApc_ResetsTheCodecWithItsControlBit()
        {
            SunApcAudio apc = new SunApcAudio(Base, new Cs4231Codec("codec", () => _now));
            _now = 168 * Period;
            apc.WriteByte(Base, 0x06);
            apc.WriteByte(Base + 4, 0x15);
            Assert.That(apc.ReadByte(Base + 4), Is.EqualTo(0x15), "index at +0, data at +4");

            WriteWord(apc, Csr, 0x20);
            _now += 1_000_000_000;
            Assert.That(apc.ReadByte(Base), Is.EqualTo(0x80), "held in reset");
            WriteWord(apc, Csr, 0);
            Assert.That(apc.ReadByte(Base), Is.EqualTo(0x80), "calibrating");
            _now += 168 * Period;
            Assert.That(apc.ReadByte(Base), Is.EqualTo(0x40));
            apc.WriteByte(Base, 0x06);
            Assert.That(apc.ReadByte(Base + 4), Is.EqualTo(0x80), "I6 has its reset value again");
        }

        [Test]
        public void TheApc_KeepsItsEnablesAndAddresses_UntilItsReset()
        {
            SunApcAudio apc = new SunApcAudio(Base, new Cs4231Codec("codec", () => _now));
            WriteWord(apc, Csr, 0xFFFF_FFDE);
            WriteWord(apc, Base + 0x30, 0xFC00_1230);
            Assert.That(ReadWord(apc, Csr), Is.EqualTo(0x000F_11CCu), "status bits cannot be set");
            Assert.That(ReadWord(apc, Base + 0x30), Is.EqualTo(0xFC00_1230u));

            WriteWord(apc, Csr, 1);
            Assert.That(ReadWord(apc, Csr), Is.EqualTo(1u));
            Assert.That(ReadWord(apc, Base + 0x30), Is.EqualTo(0u));
        }

        private Cs4231Codec Ready()
        {
            Cs4231Codec codec = new Cs4231Codec("codec", () => _now);
            _now += 168 * Period;
            return codec;
        }

        private Cs4231Codec Mode2Codec()
        {
            Cs4231Codec codec = Ready();
            codec.Write(0, 0x4C);
            codec.Write(1, 0x40);
            return codec;
        }

        private static byte Indirect(Cs4231Codec codec, int index)
        {
            codec.Write(0, (byte)(0x40 | index));
            return codec.Read(1);
        }

        private static void WriteWord(SunApcAudio apc, uint address, uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                apc.WriteByte(address + (uint)i, (byte)(value >> (24 - (8 * i))));
            }
        }

        private static uint ReadWord(SunApcAudio apc, uint address)
        {
            uint value = 0;
            for (int i = 0; i < 4; i++)
            {
                value = (value << 8) | apc.ReadByte(address + (uint)i);
            }
            return value;
        }
    }
}
