//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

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
