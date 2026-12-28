//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Motorola.ACIA.MC6850;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// The two serial chips of the Atari ST send at the speed of their lines. Both get 500 kHz on
    /// their clock inputs (Atari ST Internals 2.1); the program divides it by 64 for the keyboard,
    /// 7812.5 baud, and by 16 for MIDI, 31250 baud.
    /// </summary>
    [TestFixture]
    public class AtariSTSerialSpeedTests
    {
        private const byte MasterReset = 0x03;
        private const byte Divide16EightBitsOneStop = 0x15;
        private const byte Divide64EightBitsOneStop = 0x16;
        private const byte TransmitEmpty = 0x02;

        /// <summary>
        /// A character of 10 bits lasts 160 clocks of 500 kHz at MIDI speed and 640 at keyboard
        /// speed, so 2560 and 10240 clocks of the 8 MHz processor. The start may wait one bit.
        /// </summary>
        /// <param name="midi">
        /// The MIDI chip, or the keyboard's.
        /// </param>
        /// <param name="control">
        /// The control byte the program writes.
        /// </param>
        /// <param name="bitClocks">
        /// Processor clocks in one bit.
        /// </param>
        [TestCase(true, Divide16EightBitsOneStop, 256)]
        [TestCase(false, Divide64EightBitsOneStop, 1024)]
        public void ACharacterLeavesAfterItsTimeOnTheLine(bool midi, byte control, int bitClocks)
        {
            AtariSTMachine machine = new AtariSTMachine();
            MC6850ACIA acia = midi ? machine.MidiAcia : machine.KeyboardAcia;
            List<byte> sent = new List<byte>();
            acia.OnTransmitData += value => sent.Add(value);
            acia.WriteByte(acia.StartAddress, MasterReset);
            acia.WriteByte(acia.StartAddress, control);

            acia.WriteByte(acia.StartAddress + 1, 0x90);
            machine.DeviceScheduler!.ProcessTicks(bitClocks + 16);
            acia.WriteByte(acia.StartAddress + 1, 0x3C);

            Assert.That(acia.ReadByte(acia.StartAddress) & TransmitEmpty, Is.EqualTo(0),
                "the second character waits while the first is on the line");
            machine.DeviceScheduler!.ProcessTicks(9 * bitClocks - 32);
            Assert.That(sent, Is.Empty, "the first character is still on the line");
            machine.DeviceScheduler!.ProcessTicks(bitClocks + 32);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x90 }));
            Assert.That(acia.ReadByte(acia.StartAddress) & TransmitEmpty, Is.EqualTo(TransmitEmpty),
                "the second character has moved to the line");
            machine.DeviceScheduler!.ProcessTicks(10 * bitClocks);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x90, 0x3C }));
        }
    }
}
