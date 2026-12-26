//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// The Sun-3 mouse: host pointer input reaches the Mouse Systems encoder on zs1
    /// channel B, and the machine's scheduler sends its packets.
    /// </summary>
    [TestFixture]
    public sealed class Sun3MachineMouseTests
    {
        [Test]
        public void Machine_DeclaresSunMouse_AndAcceptsPointerInput()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(machine, Is.InstanceOf<IPointerInputMachine>());
            MachineAttribute? attr = (MachineAttribute?)System.Attribute.GetCustomAttribute(typeof(Sun3Machine), typeof(MachineAttribute));
            Assert.That(attr, Is.Not.Null);
            Assert.That(attr!.Mouse, Is.EqualTo(MouseType.SunMouseSystems));
        }

        /// <summary>
        /// A move with the left button held is sent as one packet on the next 24 Hz tick:
        /// header 0x83 (0x80, left pressed = bit 2 clear, middle and right released).
        /// </summary>
        [Test]
        public void MovePointer_IsSentByTheScheduler_WithLeftButtonInTheHeader()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();
            machine.MovePointer(5, 3, button1: true, button2: false);
            Assert.That(machine.Mouse.HasPendingState, Is.True);

            // 16.67 MHz / 24 Hz is about 695 000 scheduler ticks per packet; give it two.
            for (int i = 0; i < 24 && machine.Mouse.HasPendingState; i++) machine.Run(65536);

            Assert.That(machine.Mouse.HasPendingState, Is.False, "the scheduler never ticked the mouse");
            Assert.That(machine.Mouse.LastButtonByte, Is.EqualTo((byte)0x83));
        }
    }
}
