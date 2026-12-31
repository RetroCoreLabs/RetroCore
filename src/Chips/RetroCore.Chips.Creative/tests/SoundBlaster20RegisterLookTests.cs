//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Creative.Tests
{
    /// <summary>
    /// The ports of the Sound Blaster 2.0 as the chip tools show them: a look changes nothing.
    /// </summary>
    [TestFixture]
    public class SoundBlaster20RegisterLookTests
    {
        // MOV P1,#90h / loop: MOV A,P2 / MOVX @R0,A / SJMP $: the program sends one byte to the PC.
        private static readonly byte[] SendOneByte = { 0x75, 0x90, 0x90, 0xE5, 0xA0, 0xF2, 0x80, 0xFE };

        /// <summary>
        /// Looks at all sixteen ports leave the byte from the DSP waiting; reading the data port takes it.
        /// </summary>
        [Test]
        public void LooksAtAllPorts_LeaveTheByteWaiting()
        {
            (SoundBlaster20 card, _) = SoundBlaster20BoardTests.Fit(SendOneByte);
            SoundBlaster20BoardTests.Run(card, 100);
            SoundBlaster20Ports ports = new SoundBlaster20Ports(card, 0x220, "ports");

            Assert.That(ports.PeekPort(0x22E) & 0x80, Is.EqualTo(0x80), "a byte waits");
            for (int i = 0; i < 5; i++)
            {
                for (uint port = 0x220; port < 0x230; port++) ports.PeekPort(port);
            }
            Assert.That(ports.PeekPort(0x22E) & 0x80, Is.EqualTo(0x80), "it still waits");

            byte waiting = ports.PeekPort(0x22A);
            Assert.That(ports.ReadPort(0x22A), Is.EqualTo(waiting));
            Assert.That(ports.PeekPort(0x22E) & 0x80, Is.Zero, "the real read took it");
        }

        /// <summary>
        /// Every register of the list lies in the window of the card.
        /// </summary>
        [Test]
        public void EveryListedRegister_IsAPortOfTheCard()
        {
            (SoundBlaster20 card, _) = SoundBlaster20BoardTests.Fit(SendOneByte);
            SoundBlaster20Ports ports = new SoundBlaster20Ports(card, 0x220, "ports");
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(ports);
            Assert.That(registers.Length, Is.GreaterThan(10));
            for (int i = 0; i < registers.Length; i++)
            {
                Assert.That(registers[i].Offset, Is.LessThan(16), registers[i].Name);
            }
        }
    }
}
