//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The mouse of the SPARCstation 10 and 20: channel B of the serial chip at the start of the
    /// board's I/O space, the one whose channel A is the keyboard. Their boot PROM calls that chip
    /// "/obio/zs@0,0" and "kbdmouse-tty", and a real machine's device tree gives it level 12
    /// (0x2C in its "intr").
    /// </summary>
    [TestFixture]
    public class Sun4mSuperSparcMouseTests
    {
        private const int ObioSpace = 0xF;
        private const uint MouseControl = 0xF100_0000u;
        private const uint MouseData = 0xF100_0002u;
        private const uint SystemPending = 0xF141_0000u;

        /// <summary>
        /// A move with the left button held arrives as one Mouse Systems packet of five characters:
        /// header 0x83 (left pressed = bit 2 clear), then 5 to the right and 3 down.
        /// </summary>
        /// <param name="model">The model.</param>
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void AMove_ArrivesOnTheKeyboardsSerialChip_ChannelB(string model)
        {
            using Sun4mMediaFolder media = new Sun4mMediaFolder();
            media.Write("ss10_v2.25_rom", SpinningProm());
            media.Write("ss20_v2.25_rom", SpinningProm());
            Sun4mMachine machine = model == "ss10" ? new Sun4mSS10Machine(media.Path) : new Sun4mSS20Machine(media.Path);
            RetroCore.SystemBus.SystemBus bus = (RetroCore.SystemBus.SystemBus)machine.Bus;
            Select(bus, 3, 0xC1);   // 8 bits, receiver on
            Select(bus, 1, 0x10);   // interrupt on every character
            Select(bus, 9, 0x08);   // the chip's interrupts on

            Assert.That(machine, Is.InstanceOf<IPointerInputMachine>());
            ((IPointerInputMachine)machine).MovePointer(5, 3, button1: true, button2: false);

            List<byte> packet = new List<byte>();
            bool interrupt = false;
            for (int i = 0; i < 400 && packet.Count < 5; i++)
            {
                machine.Run(20_000);
                interrupt |= (bus.ReadPhysical32(SystemPending, ObioSpace) & (1u << 14)) != 0;
                while ((bus.ReadPhysical(MouseControl, ObioSpace) & 1) != 0) packet.Add(bus.ReadPhysical(MouseData, ObioSpace));
            }

            Assert.That(packet, Is.EqualTo(new byte[] { 0x83, 5, 0xFD, 0, 0 }));
            Assert.That(interrupt, Is.True, "the keyboard and mouse interrupt");
        }

        private static void Select(RetroCore.SystemBus.SystemBus bus, byte register, byte value)
        {
            bus.WritePhysical(MouseControl, ObioSpace, register);
            bus.WritePhysical(MouseControl, ObioSpace, value);
        }

        // ba . ; nop, from the reset vector to the end.
        private static byte[] SpinningProm()
        {
            byte[] prom = new byte[0x80000];
            for (int i = 0; i < prom.Length; i += 8)
            {
                prom[i] = 0x10;
                prom[i + 1] = 0x80;
                prom[i + 4] = 0x01;
            }
            return prom;
        }
    }
}
