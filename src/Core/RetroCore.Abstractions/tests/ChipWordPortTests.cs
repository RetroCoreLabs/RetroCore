//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Registers of a chip whose ports are 16-bit words, and write-only registers behind an address register.
    /// </summary>
    [TestFixture]
    public sealed class ChipWordPortTests
    {
        private enum WordRegister
        {
            [System.ComponentModel.Description("Data")]
            Data = 0,

            [System.ComponentModel.Description("Status")]
            Status = 2,
        }

        private enum LatchRegister
        {
            [System.ComponentModel.Description("Last command")]
            [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
            Command = 0,
        }

        [Chip(0, Name = "Words")]
        [ChipRegisterMap(typeof(WordRegister))]
        [ChipIndirectRegisterMap(typeof(LatchRegister))]
        private sealed class Words : IIODevice16, IIndirectRegisterFile
        {
            public readonly ushort[] Ports = new ushort[] { 0x1111, 0x2222, 0x3344, 0x4444 };
            public int Reads;
            public string Name => "words";
            public string ChipType => "words";
            public bool IsEnabled { get; set; } = true;
            public uint IOBase => 0x100;
            public uint IOLength => 4;
            public ushort InterruptBits => 0;
            public ushort IdentCode => 0;
            public void Reset() { }
            public void Clock() { }
            public ushort Identify(ushort level) => 0;
            public bool IsMappedPort(uint port) => port >= 0x100 && port < 0x104;
            public ushort PeekPort16(uint port) => Ports[port - 0x100];

            public ushort ReadPort16(uint port)
            {
                Reads++;
                return Ports[port - 0x100];
            }

            public void WritePort16(uint port, ushort value) => Ports[port - 0x100] = value;
            public byte PeekIndirectRegister(int channel, int registerIndex) => 0x5A;
        }

        /// <summary>
        /// A register of a word chip is one port of two bytes whatever the map says, its offset counts ports, and a look
        /// goes to the look of the chip.
        /// </summary>
        [Test]
        public void ARegisterOfAWordChip_IsOnePortOfTwoBytes()
        {
            Words chip = new Words();
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);

            Assert.That(registers.Length, Is.EqualTo(3));
            Assert.That(registers[1].Name, Is.EqualTo("Status"));
            Assert.That(registers[1].WidthBytes, Is.EqualTo(2));
            Assert.That(registers[1].Offset, Is.EqualTo(2UL));
            Assert.That(ChipRegisterInspection.ReadRegister(chip, registers[1], 0, false), Is.EqualTo(0x3344UL));
            Assert.That(chip.Reads, Is.Zero);
            Assert.That(ChipRegisterInspection.ReadRegister(chip, registers[1], 0, true), Is.EqualTo(0x3344UL));
            Assert.That(chip.Reads, Is.EqualTo(1));
        }

        /// <summary>
        /// A port without a name is found by its number; a number outside the chip is not.
        /// </summary>
        [Test]
        public void APortNumber_IsARegisterOfAWordChipOnly()
        {
            Words chip = new Words();
            Assert.That(ChipRegisterInspection.TryResolveWordPort(chip, "3", out ChipRegisterDescriptor? port), Is.True);
            Assert.That(ChipRegisterInspection.ReadRegister(chip, port!, 0, false), Is.EqualTo(0x4444UL));
            Assert.That(ChipRegisterInspection.TryResolveWordPort(chip, "4", out _), Is.False);
            Assert.That(ChipRegisterInspection.TryResolveWordPort(chip, "Status", out _), Is.False);
            Assert.That(ChipRegisterInspection.TryResolveWordPort(new object(), "3", out _), Is.False);
        }

        /// <summary>
        /// What was written to a register the program cannot read back is shown when the chip keeps it.
        /// </summary>
        [Test]
        public void AWriteOnlyRegisterBehindTheWindow_IsShown()
        {
            Words chip = new Words();
            ChipRegisterDescriptor command = ChipRegisterInspection.DescribeRegisters(chip)[2];

            Assert.That(command.IsIndirect, Is.True);
            Assert.That(command.IsReadable, Is.True);
            Assert.That(ChipRegisterInspection.ReadRegister(chip, command, 0, false), Is.EqualTo(0x5AUL));
        }
    }
}
