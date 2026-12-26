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

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Verifies the two C64 control ports pull CIA1 port bits low, including control port 2 on
    /// Port A, which the KERNAL drives as a keyboard-column output (so the joystick must override
    /// via the external-input mask). C64 Programmer's Reference Guide pages 343-344: port 2 is
    /// $DC00, port 1 is $DC01, bits 0-4 up, down, left, right, fire, 0 while pressed.
    /// </summary>
    [TestFixture]
    public class C64JoystickTests
    {
        // C64 control-port bits: 0=Up 1=Down 2=Left 3=Right 4=Fire (active low).
        private const int FireBit = 1 << 4;
        private const int UpBit = 1 << 0;
        private const int RightBit = 1 << 3;

        /// <summary>
        /// Control port 2 (CIA1 Port A) reads its switches low even with Port A configured as an
        /// output driving high: the joystick is an external pull-down on the pins.
        /// </summary>
        [Test]
        public void ControlPort2_PullsPortABitsLow_EvenWhenPortAIsOutput()
        {
            C64Machine c64 = new C64Machine();
            ControllerPort port2 = Port(c64, CommodoreControlPorts.Port2Id);

            // Mimic the KERNAL: Port A all outputs (keyboard columns), driven high.
            c64.Poke(0xDC02, 0xFF);   // DDRA = output
            c64.Poke(0xDC00, 0xFF);   // drive all column lines high

            Assert.That(c64.Peek(0xDC00) & FireBit, Is.Not.EqualTo(0), "no fire: bit 4 high");

            port2.Set(new ControllerPortState(ControllerDirections.None, 1, 0, 0));
            Assert.That(c64.Peek(0xDC00) & FireBit, Is.EqualTo(0), "fire on port 2: Port A bit 4 low");

            port2.Set(new ControllerPortState(ControllerDirections.Right, 1, short.MaxValue, 0));
            Assert.That(c64.Peek(0xDC00) & RightBit, Is.EqualTo(0), "right on port 2: Port A bit 3 low");

            port2.Release();
            Assert.That(c64.Peek(0xDC00), Is.EqualTo(0xFF), "all released: Port A reads high again");
        }

        /// <summary>
        /// Control port 1 (CIA1 Port B) pulls its switch bits low while Port B is the keyboard-row
        /// input.
        /// </summary>
        [Test]
        public void ControlPort1_PullsPortBBitsLow()
        {
            C64Machine c64 = new C64Machine();
            ControllerPort port1 = Port(c64, CommodoreControlPorts.Port1Id);

            c64.Poke(0xDC03, 0x00);   // DDRB = input (keyboard rows)
            c64.Poke(0xDC00, 0xFF);   // no keyboard column strobed

            Assert.That(c64.Peek(0xDC01) & UpBit, Is.Not.EqualTo(0), "no up: bit 0 high");

            port1.Set(new ControllerPortState(ControllerDirections.Up, 0, 0, short.MinValue));
            Assert.That(c64.Peek(0xDC01) & UpBit, Is.EqualTo(0), "up on port 1: Port B bit 0 low");

            port1.Release();
            Assert.That(c64.Peek(0xDC01) & UpBit, Is.Not.EqualTo(0), "released: bit 0 high again");
        }

        /// <summary>
        /// The two control ports are independent: port 1 input does not affect Port A.
        /// </summary>
        [Test]
        public void ControlPorts_AreIndependent()
        {
            C64Machine c64 = new C64Machine();
            c64.Poke(0xDC02, 0xFF);
            c64.Poke(0xDC00, 0xFF);
            c64.Poke(0xDC03, 0x00);

            Port(c64, CommodoreControlPorts.Port1Id).Set(new ControllerPortState(ControllerDirections.None, 1, 0, 0));

            Assert.That(c64.Peek(0xDC00), Is.EqualTo(0xFF), "port-1 fire must not touch Port A (port 2)");
            Assert.That(c64.Peek(0xDC01) & FireBit, Is.EqualTo(0), "port-1 fire: Port B bit 4 low");
        }

        /// <summary>
        /// The machine lists control port 1 then control port 2, both on/off switches with one
        /// fire button.
        /// </summary>
        [Test]
        public void Machine_ListsTwoControlPorts()
        {
            C64Machine c64 = new C64Machine();
            IReadOnlyList<ControllerPort> ports = c64.ControllerPorts.Ports;

            Assert.That(ports.Count, Is.EqualTo(2));
            Assert.That(ports[0].Id, Is.EqualTo("control1"));
            Assert.That(ports[1].Id, Is.EqualTo("control2"));
            Assert.That(ports[0].Info.Kind, Is.EqualTo(ControllerPortKind.Switches));
            Assert.That(ports[1].Info.FireButtons, Is.EqualTo(1));
        }

        /// <summary>
        /// By default the first game pad drives control port 2 (the one most games read) through
        /// the host's controller router: its d-pad up and A button pull $DC00 bits 0 and 4 low,
        /// and port 1 stays untouched.
        /// </summary>
        [Test]
        public void DefaultMapping_FirstPadDrivesControlPort2()
        {
            C64Machine c64 = new C64Machine();
            c64.Poke(0xDC02, 0xFF);
            c64.Poke(0xDC00, 0xFF);
            c64.Poke(0xDC03, 0x00);

            GamepadInbox pads = new GamepadInbox();
            ControllerRouter router = new ControllerRouter(pads);
            router.Attach(c64);
            pads.Connect(42, "test pad");
            pads.Publish(42, new GamepadState(GamepadButtons.DPadUp | GamepadButtons.South, 0, 0, 0, 0, 0, 0));
            router.Update();

            Assert.That(c64.Peek(0xDC00) & (UpBit | FireBit), Is.EqualTo(0), "pad 1: port 2 up and fire");
            Assert.That(c64.Peek(0xDC01) & 0x1F, Is.EqualTo(0x1F), "port 1 untouched");

            pads.Disconnect(42);
            router.Update();
            Assert.That(c64.Peek(0xDC00), Is.EqualTo(0xFF), "pad gone: port 2 let go");
        }

        /// <summary>
        /// A stick held across a reset is still held afterwards: the CIA reset clears its external
        /// masks, and the machine drives them again from the ports.
        /// </summary>
        [Test]
        public void Reset_KeepsHeldStick()
        {
            C64Machine c64 = new C64Machine();
            Port(c64, CommodoreControlPorts.Port1Id).Set(new ControllerPortState(ControllerDirections.Up, 0, 0, short.MinValue));

            c64.Reset();
            c64.Poke(0xDC03, 0x00);
            c64.Poke(0xDC00, 0xFF);

            Assert.That(c64.Peek(0xDC01) & UpBit, Is.EqualTo(0), "up still held after reset");
        }

        private static ControllerPort Port(C64Machine c64, string id)
        {
            ControllerPort? port = c64.ControllerPorts.Find(id);
            Assert.That(port, Is.Not.Null, "the machine has " + id);
            return port!;
        }
    }
}
