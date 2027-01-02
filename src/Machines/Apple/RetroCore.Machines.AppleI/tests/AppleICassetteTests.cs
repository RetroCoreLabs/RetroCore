//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Machines.AppleI.Tests
{
    /// <summary>
    /// The Apple-1 Cassette Interface card and the tape slot. The facts are from the schematic; see
    /// <see cref="AppleICassetteInterface"/>. The card's own program is not needed: the tests put bytes in
    /// the PROMs that tell their address, and run small programs of their own.
    /// </summary>
    [TestFixture]
    public sealed class AppleICassetteTests
    {
        private const ushort Program = 0x0300;
        private const ushort Lengths = 0x0400;
        private const ushort Counts = 0x0500;
        private const byte Short = 50;
        private const byte Long = 100;

        private string _path = string.Empty;

        [SetUp]
        public void SetUp() => _path = Path.Combine(Path.GetTempPath(), "apple1-tape-" + Guid.NewGuid().ToString("N") + ".wav");

        [TearDown]
        public void TearDown() => File.Delete(_path);

        [Test]
        public void Program_IsAtBothPages_AndOnlyTheFirstPageTurnsTheOutputOver()
        {
            AppleIMachine machine = Create();

            Assert.That(machine.Bus.ReadMemory(0xC12A), Is.EqualTo(0x2A));
            Assert.That(machine.Cassette.OutputLevel, Is.False);
            Assert.That(machine.Bus.ReadMemory(0xC02A), Is.EqualTo(0x2A));
            Assert.That(machine.Cassette.OutputLevel, Is.True, "a read");
            machine.Bus.WriteMemory(0xC000, 0);
            Assert.That(machine.Cassette.OutputLevel, Is.False, "a write");
            Assert.That(machine.CassetteInterface.PeekByte(0xC02A), Is.EqualTo(0x2A));
            Assert.That(machine.Cassette.OutputLevel, Is.False, "a debugger's read");
        }

        /// <summary>
        /// What one machine sends to a blank tape is in the file one second after the last sound, and
        /// another machine gets the same lengths back from the file.
        /// </summary>
        [Test]
        public void WhatIsRecorded_CanBePlayedBack()
        {
            byte[] lengths = new byte[256];
            for (int i = 0; i < lengths.Length; i++) lengths[i] = ((i * 7) ^ (i >> 2)) % 3 == 0 ? Long : Short;

            AppleIMachine recorder = Create();
            Assert.That(recorder.MountFile("tape", 0, _path, false), Is.True, "a new file is a blank tape");
            for (int i = 0; i < lengths.Length; i++) recorder.Bus.WriteMemory((uint)(Lengths + i), lengths[i]);
            Start(recorder,
                0xA0, 0x00,             // LDY #0
                0xAD, 0x00, 0xC0,       // LDA $C000    turn the output over
                0xBE, 0x00, 0x04,       // LDX $0400,Y
                0xCA,                   // DEX
                0xD0, 0xFD,             // BNE *-1
                0xC8,                   // INY
                0xD0, 0xF4,             // BNE $0302
                0x4C, 0x0E, 0x03);      // JMP *
            recorder.Run(100_000);
            Assert.That(new FileInfo(_path).Length, Is.Zero, "still less than a second ago");
            recorder.Run(500_000);
            Assert.That(new FileInfo(_path).Length, Is.GreaterThan(44));

            AppleIMachine player = Create();
            Start(player,
                0xA0, 0x00,             // LDY #0
                0xA2, 0x00,             // LDX #0
                0xAD, 0x81, 0xC0,       // LDA $C081    $81 or $80, by the input
                0xE8,                   // INX
                0xC5, 0x00,             // CMP $00
                0xF0, 0xF8,             // BEQ $0304
                0x85, 0x00,             // STA $00
                0x8A,                   // TXA
                0x99, 0x00, 0x05,       // STA $0500,Y
                0xC8,                   // INY
                0xD0, 0xED,             // BNE $0302
                0x4C, 0x15, 0x03);      // JMP *
            Assert.That(player.MountFile("tape", 0, _path, true), Is.True);
            player.Run(500_000);

            // Entry 0 is the first look at the input and entry 1 the quiet start of the tape.
            for (int i = 2; i < 256; i++)
            {
                byte count = player.Bus.ReadMemory((uint)(Counts + i));
                Assert.That(count > 32 ? Long : Short, Is.EqualTo(lengths[i - 2]), "half cycle " + (i - 2) + ", counted " + count);
            }
        }

        [Test]
        public void TapeWithSomethingOnIt_IsNotRecordedOver()
        {
            AppleIMachine machine = Create();
            Assert.That(machine.MountFile("tape", 0, _path, false), Is.True);
            machine.Run(500);
            machine.Bus.ReadMemory(0xC000);
            machine.Run(500);
            machine.Bus.ReadMemory(0xC000);
            Assert.That(machine.Unmount("tape", 0), Is.True, "taking it out saves it");
            byte[] file = File.ReadAllBytes(_path);
            Assert.That(file.Length, Is.GreaterThan(44));

            Assert.That(machine.MountFile("tape", 0, _path, false), Is.True);
            machine.Bus.ReadMemory(0xC000);
            machine.Run(500);
            machine.Bus.ReadMemory(0xC000);
            machine.Unmount("tape", 0);
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(file));
        }

        [Test]
        public void FileThatIsNoSound_IsRefused()
        {
            File.WriteAllBytes(_path, new byte[100]);
            Assert.That(Create().MountFile("tape", 0, _path, false), Is.False);
        }

        /// <summary>
        /// The cassette row's deck through the machine: a blank tape records and the stop key writes it; played back,
        /// its time moves with the machine, the stop key holds it and the play key lets it go on.
        /// </summary>
        [Test]
        public void Player_RecordsABlankTape_AndPlaysItInTheMachinesTime()
        {
            AppleIMachine recorder = Create();
            ITapeDeckMachine decks = recorder;
            Assert.That(decks.GetTapeDeck("tape", 0), Is.Null, "this deck has no byte counter");
            ITapeTransport recording = decks.GetTapeTransport("tape", 0)!;
            Assert.That(recording, Is.SameAs(recorder.Cassette));
            Assert.That(decks.GetTapeTransport("tape", 1), Is.Null);
            Assert.That(decks.GetTapeTransport("cassette", 0), Is.Null);
            Assert.That(recording.State, Is.EqualTo(TapeDeckState.NoTape));

            Assert.That(recorder.MountFile("tape", 0, _path, false), Is.True, "a new file is a blank tape");
            Assert.That(recording.State, Is.EqualTo(TapeDeckState.Recording));
            Assert.That(recording.RecordMode, Is.EqualTo(TapeRecordMode.Key));
            Assert.That(recording.MotorControlled, Is.False);

            // The output turned over 401 times, 2 500 instructions apart.
            for (int i = 0; i <= 400; i++)
            {
                recorder.Bus.ReadMemory(0xC000);
                recorder.Run(2_500);
            }
            double recorded = recording.LengthSeconds;
            Assert.That(recorded, Is.GreaterThan(1.0));
            Assert.That(recording.PositionSeconds, Is.EqualTo(recorded), "a recording stands at its end");

            recording.Stop();
            Assert.That(recording.State, Is.EqualTo(TapeDeckState.Stopped));
            Assert.That(new FileInfo(_path).Length, Is.GreaterThan(44), "the stop key writes what was recorded");
            recorder.Bus.ReadMemory(0xC000);
            recorder.Run(2_500);
            recorder.Bus.ReadMemory(0xC000);
            Assert.That(recording.LengthSeconds, Is.EqualTo(recorded), "a held recording takes nothing");
            Assert.That(recorder.Unmount("tape", 0), Is.True);

            AppleIMachine player = Create();
            Start(player, 0x4C, 0x00, 0x03);   // JMP $0300
            Assert.That(player.MountFile("tape", 0, _path, true), Is.True);
            ITapeTransport deck = ((ITapeDeckMachine)player).GetTapeTransport("tape", 0)!;
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            Assert.That(deck.RecordMode, Is.EqualTo(TapeRecordMode.None), "a tape with something on it is only played");
            // The sound file starts with a tenth of a second of quiet before the first turn of the output.
            Assert.That(deck.LengthSeconds, Is.EqualTo(recorded + 0.1).Within(0.01), "what was recorded, and the quiet start of the file");
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));

            player.Run(10_000);
            double first = deck.PositionSeconds;
            Assert.That(first, Is.GreaterThan(0.0), "the tape runs with the machine");
            player.Run(10_000);
            Assert.That(deck.PositionSeconds, Is.EqualTo(2 * first).Within(1e-4), "the same run, the same time");

            deck.Stop();
            double held = deck.PositionSeconds;
            player.Run(50_000);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            Assert.That(deck.PositionSeconds, Is.EqualTo(held));

            deck.Play();
            player.Run(10_000);
            Assert.That(deck.PositionSeconds, Is.EqualTo(held + first).Within(1e-4));

            deck.Rewind();
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
            deck.SeekSeconds(recorded / 2);
            Assert.That(deck.PositionSeconds, Is.EqualTo(recorded / 2).Within(1e-5));
            player.Run(10_000);
            Assert.That(deck.PositionSeconds, Is.EqualTo((recorded / 2) + first).Within(1e-4), "it plays on from the new place");
            deck.WindToEnd();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
        }

        private static AppleIMachine Create()
        {
            AppleIMachine machine = new AppleIMachine();
            byte[] prom = new byte[AppleICassetteInterface.ProgramBytes];
            for (int i = 0; i < prom.Length; i++) prom[i] = (byte)i;
            machine.CassetteInterface.LoadProgram(prom);
            return machine;
        }

        private static void Start(AppleIMachine machine, params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), program[i]);
            machine.MOS6502.Registers.PC = Program;
        }
    }
}
