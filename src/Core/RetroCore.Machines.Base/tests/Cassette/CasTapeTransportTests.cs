//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base.Cassette;

namespace RetroCore.Machines.Base.Tests.Cassette
{
    /// <summary>
    /// The keys, the state and the time of the Dragon and Color Computer recorder, through the shared cassette
    /// contract.
    /// </summary>
    /// <remarks>
    /// The CPU clock is 1 MHz here, so a second is 1 000 000 cycles, a 0 bit 833 and a 1 bit 416 of them.
    /// </remarks>
    [TestFixture]
    public class CasTapeTransportTests
    {
        private const long Clock = 1_000_000;

        // The half second without signal after each motor start.
        private const long MotorStart = Clock / 2;

        [Test]
        public void NoTape_SaysSo_AndTheKeysDoNothing()
        {
            CasTape tape = new CasTape(Clock);
            ITapeTransport deck = tape;

            Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));
            Assert.That(deck.LengthSeconds, Is.EqualTo(0.0));
            Assert.That(deck.RecordMode, Is.EqualTo(TapeRecordMode.None));
            deck.Play();
            deck.Record();
            deck.SeekSeconds(3);
            deck.WindToEnd();
            deck.Rewind();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));
            Assert.That(deck.Note, Is.Empty);
        }

        [Test]
        public void ATapeThatIsPutIn_WaitsForTheMotor_AndPlaysWhileItRuns()
        {
            CasTape tape = new CasTape(Clock);
            ITapeTransport deck = tape;
            tape.LoadFromBytes(Zeros(200));

            Assert.That(deck.MotorControlled, Is.True);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Waiting), "the play key is down and the motor is off");

            tape.StartCasetteMotor(0);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));

            // One second of tape after the half second of motor start: 150 bytes of 0 bits are a second.
            tape.MoveTo(MotorStart + Clock);
            Assert.That(deck.PositionSeconds, Is.InRange(1.0, 1.0 + (8.0 / 1200.0)), "the place counts the byte that is being played");

            tape.StopCasetteMotor(MotorStart + Clock);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Waiting));
            double stoodAt = deck.PositionSeconds;
            tape.MoveTo(MotorStart + (5 * Clock));
            Assert.That(deck.PositionSeconds, Is.EqualTo(stoodAt), "no motor, no movement");
        }

        /// <summary>
        /// A recorder made with a silence of its own gives its first change of level that many cycles after the
        /// motor start, and the recorder made without one after half a second.
        /// </summary>
        /// <param name="silence">
        /// The silence in CPU cycles, or -1 for the recorder made without one.
        /// </param>
        /// <param name="expected">
        /// The cycles from the motor start to the signal.
        /// </param>
        [TestCase(-1, 500_000)]
        [TestCase(524_288, 524_288)]
        [TestCase(0, 0)]
        public void SilenceAfterMotorStart_IsTheTimeTheMachineGives(long silence, long expected)
        {
            CasTape tape = silence < 0 ? new CasTape(Clock) : new CasTape(Clock, silence);
            tape.LoadFromBytes(Zeros(200));
            tape.StartCasetteMotor(1000);

            // A 0 bit is low for its first half, 416 cycles, and high for its second half.
            if (expected > 0)
            {
                tape.MoveTo(1000 + expected - 1);
                Assert.That(tape.Level, Is.EqualTo(0.5f), "no signal in the last cycle of the silence");
            }

            tape.MoveTo(1000 + expected + 100);
            Assert.That(tape.Level, Is.EqualTo(0.0f), "the low half of the first bit");
            tape.MoveTo(1000 + expected + 500);
            Assert.That(tape.Level, Is.EqualTo(1.0f), "the high half of the first bit");
        }

        /// <summary>
        /// A silence below zero is refused.
        /// </summary>
        [Test]
        public void SilenceBelowZero_IsRefused()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CasTape(Clock, -1));
        }

        [Test]
        public void Stop_HoldsTheTapeWhateverTheMotorDoes_AndPlayLetsItGo()
        {
            CasTape tape = new CasTape(Clock);
            ITapeTransport deck = tape;
            tape.LoadFromBytes(Zeros(600));

            deck.Stop();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            tape.StartCasetteMotor(0);
            tape.MoveTo(3 * Clock);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped), "the motor runs and no key is down");
            Assert.That(tape.Position, Is.EqualTo(0));
            Assert.That(tape.ReadBit(3 * Clock), Is.False);

            deck.Play();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            tape.MoveTo((3 * Clock) + MotorStart + Clock);
            Assert.That(deck.PositionSeconds, Is.InRange(1.0, 1.0 + (8.0 / 1200.0)));

            deck.Stop();
            long held = tape.Position;
            tape.MoveTo(20 * Clock);
            Assert.That(tape.Position, Is.EqualTo(held));
            Assert.That(tape.Level, Is.EqualTo(0.5f), "a tape that stands still gives no signal");
        }

        [Test]
        public void Time_IsCountedFromTheBits()
        {
            CasTape tape = new CasTape(Clock);
            ITapeTransport deck = tape;

            // $00 is eight 0 bits of 1/1200 second, $FF eight 1 bits of 1/2400 second.
            tape.LoadFromBytes(new byte[] { 0x00, 0xFF, 0x0F });
            Assert.That(deck.LengthSeconds, Is.EqualTo((8 / 1200.0) + (8 / 2400.0) + (4 / 1200.0) + (4 / 2400.0)).Within(1e-12));
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));

            deck.SeekSeconds(0.007);
            Assert.That(tape.Position, Is.EqualTo(1), "0.007 second is inside the second byte");
            Assert.That(deck.PositionSeconds, Is.EqualTo(8 / 1200.0).Within(1e-12));

            deck.SeekSeconds(-4);
            Assert.That(tape.Position, Is.EqualTo(0));
            deck.SeekSeconds(100);
            Assert.That(tape.Position, Is.EqualTo(3));
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));

            deck.Rewind();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Waiting));
            deck.WindToEnd();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
            Assert.That(deck.PositionSeconds, Is.EqualTo(deck.LengthSeconds));
        }

        [Test]
        public void PlayingToTheEnd_EndsAtTheEnd()
        {
            CasTape tape = new CasTape(Clock);
            ITapeTransport deck = tape;
            tape.LoadFromBytes(Zeros(15));   // a tenth of a second

            tape.StartCasetteMotor(0);
            tape.MoveTo(MotorStart + (Clock / 20));
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            tape.MoveTo(MotorStart + Clock);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
            Assert.That(deck.PositionSeconds, Is.EqualTo(deck.LengthSeconds));
        }

        [Test]
        public void RecordKey_RecordsWhileTheMotorRuns_AndTheTapeGivesNoSignal()
        {
            CasTape tape = new CasTape(Clock);
            ITapeTransport deck = tape;
            tape.LoadFromBytes(Zeros(4));
            Assert.That(deck.RecordMode, Is.EqualTo(TapeRecordMode.Key));
            Assert.That(deck.Note, Does.Contain("stays in memory"));

            deck.Record();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Waiting), "record key down, motor off");
            tape.StartCasetteMotor(0);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Recording));
            tape.MoveTo(2 * Clock);
            Assert.That(tape.Position, Is.EqualTo(0), "a tape that is recorded on is moved by the recorded bytes only");
            Assert.That(tape.ReadBit(2 * Clock), Is.False);

            tape.RecordByte(0x11);
            tape.RecordByte(0x22);
            Assert.That(tape.Position, Is.EqualTo(2));
            tape.StopCasetteMotor(3 * Clock);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Waiting), "the record key stays down");

            tape.StartCasetteMotor(4 * Clock);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Recording));

            deck.Stop();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            tape.RecordByte(0x33);
            Assert.That(tape.Position, Is.EqualTo(2), "with both keys up nothing is recorded");

            deck.Play();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
        }

        [Test]
        public void AReadOnlyTape_HasNoRecordKey()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cas-transport-" + Guid.NewGuid().ToString("N") + ".cas");
            System.IO.File.WriteAllBytes(path, Zeros(8));
            try
            {
                CasTape tape = new CasTape(Clock);
                ITapeTransport deck = tape;
                Assert.That(tape.AttachFile(path, readOnly: true), Is.True);

                Assert.That(deck.RecordMode, Is.EqualTo(TapeRecordMode.None));
                Assert.That(deck.Note, Does.Contain("read-only"));
                deck.Record();
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Waiting), "the play key is still the one that is down");
                tape.StartCasetteMotor(0);
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Test]
        public void NameBlocks_AreTheNamedPlaces()
        {
            List<byte> bytes = new List<byte>();
            AddProgram(bytes, "FIRST", goodChecksum: true);
            int secondLeader = bytes.Count;
            AddProgram(bytes, "BROKEN", goodChecksum: false);
            int thirdLeader = bytes.Count;
            AddProgram(bytes, "SECOND", goodChecksum: true);

            CasTape tape = new CasTape(Clock);
            ITapeTransport deck = tape;
            tape.LoadFromBytes(bytes.ToArray());

            Assert.That(deck.BlockCount, Is.EqualTo(2), "a name block with a wrong checksum is no name block");
            Assert.That(deck.GetBlock(0).Name, Is.EqualTo("FIRST"));
            Assert.That(deck.GetBlock(0).StartSeconds, Is.EqualTo(0.0));
            Assert.That(deck.GetBlock(1).Name, Is.EqualTo("SECOND"));
            Assert.That(deck.CurrentBlockName, Is.EqualTo("FIRST"));

            deck.SeekBlock(1);
            Assert.That(tape.Position, Is.EqualTo(thirdLeader), "the first byte of the leader before the name block");
            Assert.That(deck.CurrentBlockName, Is.EqualTo("SECOND"));
            Assert.That(deck.PositionSeconds, Is.EqualTo(deck.GetBlock(1).StartSeconds));
            Assert.That(thirdLeader, Is.GreaterThan(secondLeader));

            Assert.Throws<ArgumentOutOfRangeException>(() => deck.GetBlock(2));
            Assert.Throws<ArgumentOutOfRangeException>(() => deck.SeekBlock(-1));

            tape.UnloadCasette();
            Assert.That(deck.BlockCount, Is.EqualTo(0));
            Assert.That(deck.CurrentBlockName, Is.Empty);
        }

        [Test]
        public void ARecordedNameBlock_IsListedWhenTheMotorStops()
        {
            List<byte> program = new List<byte>();
            AddProgram(program, "NEW", goodChecksum: true);

            CasTape tape = new CasTape(Clock);
            ITapeTransport deck = tape;
            tape.LoadFromBytes(Array.Empty<byte>());
            deck.Record();
            tape.StartCasetteMotor(0);
            for (int i = 0; i < program.Count; i++) tape.RecordByte(program[i]);
            Assert.That(deck.BlockCount, Is.EqualTo(0), "the list is made when the recording ends");
            tape.StopCasetteMotor(Clock);

            Assert.That(deck.BlockCount, Is.EqualTo(1));
            Assert.That(deck.GetBlock(0).Name, Is.EqualTo("NEW"));
        }

        private static byte[] Zeros(int count) => new byte[count];

        // A leader, a name block and a stand-in for the rest of a program, laid out as the class remarks of CasTape say.
        private static void AddProgram(List<byte> bytes, string name, bool goodChecksum)
        {
            for (int i = 0; i < 16; i++) bytes.Add(0x55);
            bytes.Add(0x3C);
            bytes.Add(0x00);
            bytes.Add(15);
            int sum = 15;
            for (int i = 0; i < 15; i++)
            {
                byte value = i < 8 ? (byte)(i < name.Length ? name[i] : ' ') : (byte)(i * 3);
                bytes.Add(value);
                sum += value;
            }

            bytes.Add((byte)(goodChecksum ? sum : sum + 1));
            bytes.Add(0x55);
            for (int i = 0; i < 40; i++) bytes.Add((byte)(0x80 + i));
        }
    }
}
