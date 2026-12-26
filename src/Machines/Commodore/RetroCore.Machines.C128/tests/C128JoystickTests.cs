//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using RetroCore.Chips.MOS.CIA.MOS6526;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Verifies the C128's two control ports reach CIA #1 as on the C64: port 2 on Port A
    /// ($DC00), port 1 on Port B ($DC01), bits 0-4 up, down, left, right, fire, 0 while pressed
    /// (C128 Programmer's Reference Guide pages 390-391 and its memory map; the guide's own
    /// conflicting register table is in Nuget/BUGS.md). Before the shared controller code the C128
    /// joystick did nothing at all.
    /// </summary>
    [TestFixture]
    public class C128JoystickTests
    {
        // Control-port bits: 0=Up 1=Down 2=Left 3=Right 4=Fire (active low).
        private const int UpBit = 1 << 0;
        private const int LeftBit = 1 << 2;
        private const int FireBit = 1 << 4;

        // CIA #1 registers.
        private const uint Pra = 0xDC00;
        private const uint Prb = 0xDC01;
        private const uint Ddra = 0xDC02;
        private const uint Ddrb = 0xDC03;

        /// <summary>
        /// Control port 2 pulls Port A bits low even while Port A drives the keyboard columns high.
        /// </summary>
        [Test]
        public void ControlPort2_PullsPortABitsLow_EvenWhenPortAIsOutput()
        {
            C128Machine c128 = new C128Machine();
            MOS6526 cia1 = c128.Cia1;
            cia1.WriteByte(Ddra, 0xFF);
            cia1.WriteByte(Pra, 0xFF);

            Port(c128, CommodoreControlPorts.Port2Id).Set(new ControllerPortState(ControllerDirections.Left, 1, short.MinValue, 0));

            Assert.That(cia1.ReadByte(Pra) & (LeftBit | FireBit), Is.EqualTo(0), "left and fire on port 2: Port A bits 2 and 4 low");
            Assert.That(cia1.ReadByte(Pra) & UpBit, Is.Not.EqualTo(0), "up not pressed: bit 0 high");
        }

        /// <summary>
        /// Control port 1 pulls Port B bits low, and leaves Port A alone.
        /// </summary>
        [Test]
        public void ControlPort1_PullsPortBBitsLow_AndLeavesPortAAlone()
        {
            C128Machine c128 = new C128Machine();
            MOS6526 cia1 = c128.Cia1;
            cia1.WriteByte(Ddra, 0xFF);
            cia1.WriteByte(Pra, 0xFF);
            cia1.WriteByte(Ddrb, 0x00);
            ControllerPort port1 = Port(c128, CommodoreControlPorts.Port1Id);

            port1.Set(new ControllerPortState(ControllerDirections.Up, 1, 0, short.MinValue));
            Assert.That(cia1.ReadByte(Prb) & (UpBit | FireBit), Is.EqualTo(0), "up and fire on port 1: Port B bits 0 and 4 low");
            Assert.That(cia1.ReadByte(Pra), Is.EqualTo(0xFF), "port 1 does not touch Port A");

            port1.Release();
            Assert.That(cia1.ReadByte(Prb) & 0x1F, Is.EqualTo(0x1F), "released: Port B bits 0-4 high again");
        }

        /// <summary>
        /// The machine lists control port 1 then control port 2, and by default the first game pad
        /// drives control port 2 through the host's controller router.
        /// </summary>
        [Test]
        public void DefaultMapping_FirstPadDrivesControlPort2()
        {
            C128Machine c128 = new C128Machine();
            IReadOnlyList<ControllerPort> ports = c128.ControllerPorts.Ports;
            Assert.That(ports.Count, Is.EqualTo(2));
            Assert.That(ports[0].Id, Is.EqualTo("control1"));
            Assert.That(ports[1].Id, Is.EqualTo("control2"));

            MOS6526 cia1 = c128.Cia1;
            cia1.WriteByte(Ddra, 0xFF);
            cia1.WriteByte(Pra, 0xFF);

            GamepadInbox pads = new GamepadInbox();
            ControllerRouter router = new ControllerRouter(pads);
            router.Attach(c128);
            pads.Connect(7, "test pad");
            pads.Publish(7, new GamepadState(GamepadButtons.East, 0, short.MinValue, 0, 0, 0, 0));
            router.Update();

            Assert.That(cia1.ReadByte(Pra) & (UpBit | FireBit), Is.EqualTo(0), "pad 1 stick up and B: port 2 up and fire");
        }

        /// <summary>
        /// A stick held across a reset is still held afterwards.
        /// </summary>
        [Test]
        public void Reset_KeepsHeldStick()
        {
            C128Machine c128 = new C128Machine();
            Port(c128, CommodoreControlPorts.Port1Id).Set(new ControllerPortState(ControllerDirections.None, 1, 0, 0));

            c128.Reset();
            c128.Cia1.WriteByte(Ddrb, 0x00);

            Assert.That(c128.Cia1.ReadByte(Prb) & FireBit, Is.EqualTo(0), "fire still held after reset");
        }

        private static ControllerPort Port(C128Machine c128, string id)
        {
            ControllerPort? port = c128.ControllerPorts.Find(id);
            Assert.That(port, Is.Not.Null, "the machine has " + id);
            return port!;
        }
    }
}
