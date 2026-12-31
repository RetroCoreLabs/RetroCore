//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Machines.Dragon.Cassette;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Tests for <see cref="CasTape"/> — tape-image load, motor
    /// on/off, bit-stream generation, and the Dragon 32 <c>tape</c> storage
    /// slot round-trip.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Cassette")]
    public class Dragon32CassetteTests
    {
        // The Dragon CPU clock, as the machines declare it.
        private const long CpuHz = 894_886;

        // The tape gives no signal for the first half second after the motor starts.
        private const long MotorStart = CpuHz / 2;

        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }

        [Test]
        public void LoadFromBytes_MarksMounted_AndKeepsData()
        {
            CasTape tape = new CasTape(CpuHz);
            byte[] data = { 0x55, 0x3C, 0x00, 0x01, 0x02, 0x55 }; // leader + sync + nameblock header
            tape.LoadFromBytes(data);

            Assert.That(tape.IsMounted, Is.True);
            Assert.That(tape.Length, Is.EqualTo(data.Length));
            Assert.That(tape.DataOffset, Is.EqualTo(0));
        }

        [Test]
        public void Motor_StartStop_TogglesMotorFlag()
        {
            CasTape tape = new CasTape(CpuHz);
            tape.LoadFromBytes(new byte[] { 0x55 });

            Assert.That(tape.MotorRunning, Is.False);
            tape.StartCasetteMotor(0);
            Assert.That(tape.MotorRunning, Is.True);
            tape.StopCasetteMotor(100);
            Assert.That(tape.MotorRunning, Is.False);
        }

        [Test]
        public void ReadBit_WithoutMount_ReturnsFalse()
        {
            CasTape tape = new CasTape(CpuHz);
            Assert.That(tape.ReadBit(1000), Is.False);
        }

        /// <summary>
        /// The chip tools ask for the level without a time, so that the tape stays where it is.
        /// </summary>
        [Test]
        public void InputLevel_IsWhatTheLastReadGave_AndDoesNotMoveTheTape()
        {
            CasTape tape = new CasTape(CpuHz);
            tape.LoadFromBytes(new byte[] { 0x55, 0x55, 0x55, 0x55 });
            tape.StartCasetteMotor(0);
            bool high = false;
            bool low = false;
            for (long cycle = MotorStart; cycle < MotorStart + 2000; cycle += 28)
            {
                bool read = tape.ReadBit(cycle);
                int offset = tape.DataOffset;
                for (int i = 0; i < 100; i++) Assert.That(tape.InputLevel, Is.EqualTo(read));
                Assert.That(tape.DataOffset, Is.EqualTo(offset));
                high |= read;
                low |= !read;
            }
            Assert.That(high && low, Is.True, "the signal went both ways");
        }

        /// <summary>
        /// Each bit lasts one cycle of its tone in CPU time, 1200 Hz for a 0 and 2400 Hz for a 1, low first, however often or
        /// seldom the program looks.
        /// </summary>
        /// <param name="value">
        /// The byte on the tape, eight equal bits.
        /// </param>
        /// <param name="hertz">
        /// The tone it plays.
        /// </param>
        [TestCase((byte)0x00, 1200)]
        [TestCase((byte)0xFF, 2400)]
        public void ReadBit_GivesTheTone_InCpuTime(byte value, int hertz)
        {
            byte[] data = new byte[200];
            Array.Fill(data, value);
            CasTape everyCycle = new CasTape(CpuHz);
            everyCycle.LoadFromBytes(data);
            everyCycle.StartCasetteMotor(0);
            Assert.That(everyCycle.ReadBit(MotorStart - 1), Is.False);
            Assert.That(everyCycle.Position, Is.EqualTo(0), "no byte may pass while the motor starts");

            CasTape seldom = new CasTape(CpuHz);
            seldom.LoadFromBytes(data);
            seldom.StartCasetteMotor(0);

            const int Bits = 800;
            int rises = 0;
            long lastRise = 0;
            bool before = false;
            for (long cycle = MotorStart; cycle < MotorStart + (Bits * CpuHz / hertz); cycle++)
            {
                bool now = everyCycle.ReadBit(cycle);
                if (now && !before)
                {
                    rises++;
                    lastRise = cycle;
                }

                before = now;
                if ((cycle % 5000) == 0)
                {
                    Assert.That(seldom.ReadBit(cycle), Is.EqualTo(now), "read once in 5000 cycles, at cycle " + cycle.ToString());
                }
            }

            Assert.That(rises, Is.EqualTo(Bits));
            Assert.That(lastRise - MotorStart, Is.EqualTo((Bits - 0.5) * CpuHz / hertz).Within(1.0), "the last rise, half way through its bit");
            Assert.That(everyCycle.Position, Is.EqualTo(Bits / 8));
        }

        /// <summary>
        /// The bits come least significant first, and with the motor off the tape stands still.
        /// </summary>
        [Test]
        public void MotorOff_TapeStandsStill()
        {
            CasTape tape = new CasTape(CpuHz);
            tape.LoadFromBytes(new byte[] { 0x55, 0xAA, 0x00, 0xFF });
            Assert.That(tape.ReadBit(CpuHz), Is.False);
            Assert.That(tape.Position, Is.EqualTo(0));

            // $55 is four 1 bits and four 0 bits, 12 half cycles of 1200 Hz: 4475 cycles. Stop in the second byte.
            tape.StartCasetteMotor(CpuHz);
            tape.StopCasetteMotor(CpuHz + MotorStart + 5000);
            Assert.That(tape.Position, Is.EqualTo(2), "the second byte has begun");

            tape.MoveTo(10 * CpuHz);
            Assert.That(tape.Position, Is.EqualTo(2));
            Assert.That(tape.Level, Is.EqualTo(0.5f), "no signal");
        }

        /// <summary>
        /// Recorded bytes land where the recording began, although the motor was moving the tape until it was known to be a
        /// recording, and what follows them on the tape stays.
        /// </summary>
        [Test]
        public void Recording_StartsWhereItsFirstBitBegan_AndTheTapeThenStopsPlaying()
        {
            byte[] data = new byte[100];
            CasTape tape = new CasTape(CpuHz);
            tape.LoadFromBytes(data);
            CasTapeRecorder recorder = new CasTapeRecorder(tape, CpuHz);
            tape.Position = 10;
            tape.StartCasetteMotor(0);
            recorder.MotorChanged(true);

            // $55 $55 $3C, bits least significant first, as the DAC makes them: up, half a cycle later down.
            byte[] sent = { 0x55, 0x55, 0x3C };
            long cycle = MotorStart / 2;
            for (int i = 0; i < sent.Length * 8; i++)
            {
                bool one = ((sent[i >> 3] >> (i & 7)) & 1) != 0;
                int half = (int)(CpuHz / (one ? 4800 : 2400));
                tape.MoveTo(cycle);
                recorder.DacWrite(0xF0, cycle);
                cycle += half;
                tape.MoveTo(cycle);
                recorder.DacWrite(0x10, cycle);
                cycle += half;
            }

            tape.MoveTo(cycle + (10 * CpuHz));
            Assert.That(tape.Position, Is.EqualTo(13), "only the recorded bytes move the tape");
            recorder.MotorChanged(false);
            tape.StopCasetteMotor(cycle + (10 * CpuHz));

            Assert.That(tape.Length, Is.EqualTo(100));
            Assert.That(data[9], Is.EqualTo(0));
            Assert.That(data[10], Is.EqualTo(0x55));
            Assert.That(data[11], Is.EqualTo(0x55));
            Assert.That(data[12], Is.EqualTo(0x3C));
            Assert.That(data[13], Is.EqualTo(0));
        }

        [Test]
        public void Rewind_ResetsOffset()
        {
            CasTape tape = new CasTape(CpuHz);
            tape.LoadFromBytes(new byte[] { 0x55, 0xAA, 0x00, 0xFF });
            tape.StartCasetteMotor(0);
            tape.MoveTo(CpuHz);
            Assert.That(tape.DataOffset, Is.GreaterThan(0));

            Assert.That(tape.RewindCasette(), Is.True);
            Assert.That(tape.DataOffset, Is.EqualTo(0));
        }

        [Test]
        public void Unload_ClearsTape()
        {
            CasTape tape = new CasTape(CpuHz);
            tape.LoadFromBytes(new byte[] { 0x55 });
            Assert.That(tape.IsMounted, Is.True);

            tape.UnloadCasette();

            Assert.That(tape.IsMounted, Is.False);
            Assert.That(tape.ReadBit(1000), Is.False);
        }

        [Test]
        public void Reset_StopsMotorAndEjectsTape()
        {
            CasTape tape = new CasTape(CpuHz);
            tape.LoadFromBytes(new byte[] { 0x55 });
            tape.StartCasetteMotor(0);

            tape.Reset();

            Assert.That(tape.MotorRunning, Is.False);
            Assert.That(tape.IsMounted, Is.False);
        }

        [Test]
        public void MachineTapeSlot_MountsBytes_MachineCassetteReflectsIt()
        {
            Dragon32Machine machine = new Dragon32Machine();
            byte[] casBytes = { 0x55, 0x3C, 0x00, 0x09, 0x54, 0x45, 0x53, 0x54, 0x20, 0x20, 0x20, 0x20, 0x00 };
            MemoryStream ms = new MemoryStream(casBytes);

            bool mounted = machine.Storage.Mount("tape", unit: 0, image: ms, name: "Test.cas", readOnly: true);

            Assert.That(mounted, Is.True);
            Assert.That(machine.Cassette.IsMounted, Is.True);
            Assert.That(machine.Cassette.Length, Is.EqualTo(casBytes.Length));
            Assert.That(machine.Storage.IsMounted("tape", 0), Is.True);
        }

        [Test]
        public void MachineTapeSlot_Unmount_EjectsTape()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Storage.Mount("tape", 0, new MemoryStream(new byte[] { 0x55, 0xAA }), "T.cas", true);
            Assert.That(machine.Cassette.IsMounted, Is.True);

            bool unmounted = machine.Storage.Unmount("tape", 0);

            Assert.That(unmounted, Is.True);
            Assert.That(machine.Cassette.IsMounted, Is.False);
        }

        [Test]
        public void MachineReset_ClearsMountedTape()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Storage.Mount("tape", 0, new MemoryStream(new byte[] { 0x55, 0xAA }), "T.cas", true);
            Assert.That(machine.Cassette.IsMounted, Is.True);

            machine.Reset();

            Assert.That(machine.Cassette.IsMounted, Is.False,
                "Soft-reset must eject the tape — mirrors legacy behaviour so the next tape operation starts clean.");
        }
    }
}
