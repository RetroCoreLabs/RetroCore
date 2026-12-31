//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Apple.ADB;
using RetroCore.Chips.Apple.FDD.SWIM;
using RetroCore.Chips.Apple.RTC;
using RetroCore.Chips.Apple.Sound;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// The registers of the Apple chips as the chip tools show them: a look changes nothing.
    /// </summary>
    [TestFixture]
    public class AppleRegisterLookTests
    {
        /// <summary>
        /// A look at the keyboard shows the two keys the next Talk would give and takes none of them; a look at the
        /// mouse shows the movement and leaves it.
        /// </summary>
        [Test]
        public void AdbLooks_TakeNoKeyAndNoMovement()
        {
            ADBBus bus = new ADBBus();
            bus.EnqueueKey(0x05);
            bus.EnqueueKey(0x86);
            bus.EnqueueKey(0x07);
            bus.SetMouseDelta(100, -5, button1: true, button2: false);

            for (int i = 0; i < 3; i++)
            {
                Assert.That(Look(bus, "KeyboardKeys"), Is.EqualTo(0x8605), "look " + i);
                // Button down is 0 in bit 15; -5 up and down; 63 of the 100 across, the most one report carries.
                Assert.That(Look(bus, "MouseMovement"), Is.EqualTo(0x7BBF), "look " + i);
            }
            bus.AccumMouse(out byte x, out byte y);
            Assert.That(x, Is.EqualTo(63), "the machine still gets the first part of the movement");
            Assert.That(y, Is.EqualTo(0xFB));
            Assert.That(Look(bus, "MouseMovement"), Is.EqualTo(0x00A5), "37 are left");
        }

        /// <summary>
        /// Register 3 has the address of the device, register 2 all keys up.
        /// </summary>
        [Test]
        public void AdbLooks_ShowAddressAndModifiers()
        {
            ADBBus bus = new ADBBus();
            Assert.That(Look(bus, "KeyboardIdentity"), Is.EqualTo(0x2201));
            Assert.That(Look(bus, "MouseIdentity"), Is.EqualTo(0x2301));
            Assert.That(Look(bus, "KeyboardModifiers"), Is.EqualTo(0xFFFF));
            Assert.That(Look(bus, "KeyboardKeys"), Is.EqualTo(0xFFFF), "no key waits");
        }

        /// <summary>
        /// The clock chip shows a byte of its parameter memory that came in over the serial line, and looks between two
        /// bits of a command do not disturb the command and are not told as a read of the guest.
        /// </summary>
        [Test]
        public void ClockChipLooks_BetweenTheBitsOfACommand_DoNotDisturbIt()
        {
            MacRTC clock = new MacRTC("clock");
            clock.UseHostClock = false;
            int told = 0;
            clock.OnRegisterRead += (int register, byte value) => told++;

            clock.SetEnable(true);
            Send(clock, 0x4C); // write register 19: parameter memory byte 03
            Send(clock, 0xA7);
            clock.SetEnable(false);

            Assert.That(told, Is.Zero);
            Assert.That(clock.GetPramSnapshot()[19], Is.EqualTo(0xA7), "the byte arrived");
            Assert.That(Look(clock, "ParameterRam03"), Is.EqualTo(0xA7));
            Assert.That(clock.PeekIndirectRegister(0, 0), Is.EqualTo(0x00), "seconds, lowest byte");
            Assert.That(clock.PeekIndirectRegister(0, 7), Is.EqualTo(0xB4), "seconds, highest byte, second address");
        }

        /// <summary>
        /// Looks at the disk chip while the drive register of the upper head is addressed do not choose that head, take
        /// no byte of the buffer, clear no error and leave the parameter counter.
        /// </summary>
        [Test]
        public void SwimLooks_ChangeNothing()
        {
            const uint Base = 0x50016000;
            SWIM1Controller swim = new SWIM1Controller(Base, 0x2000);
            swim.ReadByte(Base + 0x1400); // internal drive
            swim.SetHeadSelect(true);
            swim.ReadByte(Base + 0x0000); // CA0 low
            swim.ReadByte(Base + 0x0400); // CA1 low
            swim.ReadByte(Base + 0x0A00); // CA2 high: the read data line of the upper head
            swim.ReadByte(Base + 0x1200); // enabled, after the lines: the drive has not chosen a head yet
            int head = swim.DiagHead;
            LookAtAll(swim);
            Assert.That(swim.DiagHead, Is.EqualTo(head), "a look chooses no head");

            swim.ReadByte(Base + 0x1A00); // L6
            swim.ReadByte(Base + 0x1C00); // L7 low: the status register
            Assert.That(swim.DiagHead, Is.EqualTo(1), "the real read does");
        }

        /// <summary>
        /// The buffer, the error register and the parameter counter of the second register set stay through looks.
        /// </summary>
        [Test]
        public void SwimLooks_InTheSecondRegisterSet_ChangeNothing()
        {
            const uint Base = 0x50016000;
            SWIM1Controller swim = new SWIM1Controller(Base, 0x2000);
            Knock(swim, Base);
            Assert.That(swim.DiagInIsmMode, Is.True);
            swim.WriteByte(Base + 0x0600, 0x21); // parameter 0
            swim.WriteByte(Base + 0x0600, 0x22); // parameter 1
            swim.WriteByte(Base + 0x0000, 0x81); // buffer
            swim.WriteByte(Base + 0x0000, 0x82);
            swim.WriteByte(Base + 0x0000, 0x83); // one too many: overrun

            for (int i = 0; i < 10; i++) LookAtAll(swim);

            Assert.That(Look(swim, "IsmParameterCounter"), Is.EqualTo(2));
            Assert.That(swim.ReadByte(Base + 0x1400) & 0x04, Is.EqualTo(0x04), "the error waits for the program");
            Assert.That(Look(swim, "IsmError"), Is.Zero, "which takes it");
            Assert.That(swim.ReadByte(Base + 0x1000), Is.EqualTo(0x81), "the first byte");
            Assert.That(swim.ReadByte(Base + 0x1000), Is.EqualTo(0x82), "the second byte");
        }

        /// <summary>
        /// The four bytes of a voice register are one number, high byte first.
        /// </summary>
        [Test]
        public void SoundChipVoice_IsOneNumber()
        {
            AppleSoundChip chip = new AppleSoundChip();
            chip.WriteByte(chip.StartAddress + 0x81D, 0x01);
            chip.WriteByte(chip.StartAddress + 0x81E, 0x23);
            chip.WriteByte(chip.StartAddress + 0x81F, 0x45);
            Assert.That(Look(chip, "Voice1Increment"), Is.EqualTo(0x012345));
        }

        private static void Knock(SWIM1Controller swim, uint start)
        {
            // Mode register writes with bit 6 = 1, 0, 1, 1 select the second register set.
            swim.ReadByte(start + 0x1000);
            swim.ReadByte(start + 0x1A00);
            swim.WriteByte(start + 0x1E00, 0x57);
            swim.WriteByte(start + 0x1E00, 0x17);
            swim.WriteByte(start + 0x1E00, 0x57);
            swim.WriteByte(start + 0x1E00, 0x57);
        }

        private static void Send(MacRTC clock, byte value)
        {
            for (int bit = 7; bit >= 0; bit--)
            {
                clock.SetDataIn(((value >> bit) & 1) != 0);
                clock.SetClock(false);
                LookAtAll(clock);
                clock.SetClock(true);
                LookAtAll(clock);
            }
        }

        private static ulong Look(object chip, string register)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? found), Is.True, register);
            return ChipRegisterInspection.ReadRegister(chip, found!, 0, live: false);
        }

        private static void LookAtAll(object chip)
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            for (int i = 0; i < registers.Length; i++) ChipRegisterInspection.ReadRegister(chip, registers[i], 0, live: false);
        }
    }
}
