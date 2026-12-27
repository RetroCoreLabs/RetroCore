//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using NUnit.Framework;

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The C64Machine's own Commodore 1351 mouse (the <c>mouse</c> option), moved the way a host
    /// moves it (<see cref="IPointerInputMachine.MovePointer"/>) and read through the machine's
    /// bus the way the GEOS driver reads it (GEOS source <c>input/mse1351.s</c>): the button at
    /// <c>$DC01</c> bit 4 with both data direction registers 0, then <c>$DC02 = $FF</c>,
    /// <c>$DC00 = $40</c> and the counters at <c>$D419</c> / <c>$D41A</c>. No ROM.
    /// </summary>
    [TestFixture]
    public class C64Mouse1351Tests
    {
        // Time for the mouse to count out everything a test moved: the mouse counts one count
        // every two samples of 512 clock cycles (Commodore1351Mouse.DefaultSamplesPerCount), and
        // no test moves more than 40 counts.
        private const int CountOutTicks = 100 * Commodore1351Mouse.CyclesPerSample;

        private static C64Machine NewMachine(string? mouse)
        {
            C64Machine c64 = new C64Machine(basicRom: null);
            if (mouse != null)
            {
                c64.ConfigureFromArgs(new[] { "--mouse=" + mouse });
            }
            c64.Run(1);          // takes the RESET that building the machine left waiting
            return c64;
        }

        // Lets the machine's clock run without running the processor, so the mouse (registered
        // with the machine's scheduler) takes its samples.
        private static void CountOut(C64Machine c64)
        {
            c64.DeviceScheduler!.ProcessTicks(CountOutTicks);
        }

        /// <summary>The default of the mouse option, and what the machine tells a host about its mouse.</summary>
        [Test]
        public void Default_IsNone_AndTheMachineTakesAPointer()
        {
            C64Machine c64 = NewMachine(null);
            Assert.That(c64.Mouse.Port, Is.EqualTo(0));
            Assert.That(c64, Is.InstanceOf<IPointerInputMachine>());
            MachineAttribute attribute = (MachineAttribute)Attribute.GetCustomAttribute(typeof(C64Machine), typeof(MachineAttribute))!;
            Assert.That(attribute.Mouse, Is.EqualTo(MouseType.Commodore1351));
        }

        /// <summary>
        /// A host takes the user's pointer only for a machine with a mouse plugged in
        /// (<see cref="IPluggablePointerMachine"/>): not with the setting at none.
        /// </summary>
        [Test]
        public void PointerPluggedIn_FollowsTheSetting()
        {
            IPluggablePointerMachine machine = NewMachine(null);
            Assert.That(machine.PointerPluggedIn, Is.False, "the default");
            machine = NewMachine("none");
            Assert.That(machine.PointerPluggedIn, Is.False);
            machine = NewMachine("port2");
            Assert.That(machine.PointerPluggedIn, Is.True);
        }

        /// <summary>Mouse in control port 1: MovePointer shows at $DC01 (buttons) and, with $DC00 bit 6, at $D419/$D41A.</summary>
        [Test]
        public void Port1_MovePointer_IsReadAtDC01AndD419D41A()
        {
            C64Machine c64 = NewMachine("port1");
            IPointerInputMachine pointer = c64;

            // UM_1 of the GEOS driver: both data direction registers 0, the button at $DC01 bit 4.
            c64.Poke(0xDC02, 0x00);
            c64.Poke(0xDC03, 0x00);
            Assert.That(c64.Peek(0xDC01) & 0x11, Is.EqualTo(0x11), "both buttons up: bits 4 and 0 high");

            pointer.MovePointer(9, -4, true, false);     // 9 right, 4 up the screen, left button held
            Assert.That(c64.Peek(0xDC01) & 0x10, Is.EqualTo(0x00), "left button held: bit 4 low at once");
            Assert.That(c64.Peek(0xDC01) & 0x01, Is.EqualTo(0x01), "right button up: bit 0 high");
            Assert.That(c64.Peek(0xDC00) & 0x10, Is.EqualTo(0x10), "control port 2 is free");
            CountOut(c64);

            // UM_2: port A all outputs, bit 6 high: control port 1's paddle lines.
            c64.Poke(0xDC02, 0xFF);
            c64.Poke(0xDC00, 0x40);
            Assert.That(c64.Peek(0xD419), Is.EqualTo(Commodore1351Mouse.PotValue(9)), "X counter 9");
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0x92), "X counter 9 is the byte $92");
            Assert.That(c64.Peek(0xD41A), Is.EqualTo(0x88), "Y counter 4 (up the screen counts up)");

            c64.Poke(0xDC00, 0x80);            // control port 2: empty
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0xFF));
            Assert.That(c64.Peek(0xD41A), Is.EqualTo(0xFF));

            pointer.MovePointer(0, 0, false, true);      // right button: the UP line, bit 0
            c64.Poke(0xDC02, 0x00);
            Assert.That(c64.Peek(0xDC01) & 0x11, Is.EqualTo(0x10), "right held, left up");

            pointer.MovePointer(0, 0, false, false);
            Assert.That(c64.Peek(0xDC01) & 0x11, Is.EqualTo(0x11), "both up again");
        }

        /// <summary>Mouse in control port 2: the buttons are at $DC00 and $DC00 bit 7 selects its counters.</summary>
        [Test]
        public void Port2_MovePointer_IsReadAtDC00AndWithBit7()
        {
            C64Machine c64 = NewMachine("port2");
            IPointerInputMachine pointer = c64;
            pointer.MovePointer(-3, 5, true, false);     // 3 left, 5 down the screen
            CountOut(c64);

            c64.Poke(0xDC02, 0x00);
            c64.Poke(0xDC03, 0x00);
            Assert.That(c64.Peek(0xDC00) & 0x10, Is.EqualTo(0x00), "left button on $DC00 bit 4");
            Assert.That(c64.Peek(0xDC01) & 0x10, Is.EqualTo(0x10), "port 1 is free");

            c64.Poke(0xDC02, 0xFF);
            c64.Poke(0xDC00, 0x80);
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0x7A), "X counter 0 - 3 = 61");
            Assert.That(c64.Peek(0xD41A), Is.EqualTo(0x76), "Y counter 0 - 5 = 59");

            c64.Poke(0xDC00, 0x40);
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0xFF), "port 1 selected: no mouse there");
        }

        /// <summary>Mouse setting none: nothing a host does with its mouse reaches the machine.</summary>
        [Test]
        public void None_MovePointer_ChangesNothing()
        {
            C64Machine c64 = NewMachine("none");
            IPointerInputMachine pointer = c64;
            pointer.MovePointer(9, 9, true, true);
            CountOut(c64);

            c64.Poke(0xDC02, 0x00);
            c64.Poke(0xDC03, 0x00);
            Assert.That(c64.Peek(0xDC01) & 0x11, Is.EqualTo(0x11), "no button on control port 1");
            Assert.That(c64.Peek(0xDC00) & 0x11, Is.EqualTo(0x11), "no button on control port 2");
            c64.Poke(0xDC02, 0xFF);
            c64.Poke(0xDC00, 0x40);
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0xFF), "port 1 paddle lines: nothing connected");
            c64.Poke(0xDC00, 0x80);
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0xFF), "port 2 paddle lines: nothing connected");
        }

        /// <summary>The setting takes effect at once: the mouse moves from port 1 to port 2 and its button with it.</summary>
        [Test]
        public void Setting_ChangedWhileAButtonIsHeld_MovesTheButtonToTheOtherPort()
        {
            C64Machine c64 = NewMachine("port1");
            IPointerInputMachine pointer = c64;
            c64.Poke(0xDC02, 0x00);
            c64.Poke(0xDC03, 0x00);
            pointer.MovePointer(0, 0, true, false);
            Assert.That(c64.Peek(0xDC01) & 0x10, Is.EqualTo(0x00));

            c64.ConfigureFromArgs(new[] { "--mouse=port2" });
            Assert.That(c64.Peek(0xDC01) & 0x10, Is.EqualTo(0x10), "port 1 let go");
            Assert.That(c64.Peek(0xDC00) & 0x10, Is.EqualTo(0x00), "port 2 pulled low");

            c64.ConfigureFromArgs(new[] { "--mouse=none" });
            Assert.That(c64.Peek(0xDC00) & 0x10, Is.EqualTo(0x10), "pulled out: port 2 let go");
        }

        /// <summary>A joystick in the same port as the mouse: both pull the port's lines low.</summary>
        [Test]
        public void Port1_JoystickAndMouse_BothPullTheLines()
        {
            C64Machine c64 = NewMachine("port1");
            IPointerInputMachine pointer = c64;
            c64.Poke(0xDC02, 0x00);
            c64.Poke(0xDC03, 0x00);
            ControllerPort port1 = c64.ControllerPorts.Find(CommodoreControlPorts.Port1Id)!;

            port1.Set(new ControllerPortState(ControllerDirections.Left, 0, 0, 0));    // LEFT: bit 2
            pointer.MovePointer(0, 0, true, false);                                      // FIRE: bit 4
            Assert.That(c64.Peek(0xDC01) & 0x1F, Is.EqualTo(0x0B), "left and fire low");

            port1.Release();
            Assert.That(c64.Peek(0xDC01) & 0x1F, Is.EqualTo(0x0F), "the mouse button is still held");
        }

        /// <summary>A machine reset leaves the mouse where it is: it is not powered off, and a held button is still held.</summary>
        [Test]
        public void MachineReset_KeepsTheMouseCountersAndButtons()
        {
            C64Machine c64 = NewMachine("port1");
            IPointerInputMachine pointer = c64;
            pointer.MovePointer(7, 0, true, false);
            CountOut(c64);

            c64.Reset();
            c64.Run(1);

            // After a reset port A is all inputs, so both ports are connected; port 2 is empty.
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0x8E), "X counter 7");
            Assert.That(c64.Peek(0xDC01) & 0x10, Is.EqualTo(0x00), "left button still held");
        }

        /// <summary>A value that is not none, port1 or port2 is refused and changes nothing.</summary>
        [Test]
        public void UnknownValue_IsRefused()
        {
            C64Machine c64 = NewMachine("port2");
            ArgumentException? refused = Assert.Throws<ArgumentException>(() => c64.ConfigureFromArgs(new[] { "--mouse=port3" }));
            Assert.That(refused!.Message, Does.Contain("none, port1 or port2"));
            Assert.That(c64.Mouse.Port, Is.EqualTo(2));
        }
    }
}
