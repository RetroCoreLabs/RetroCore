//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Host mouse movement must reach the Macintosh's quadrature lines.
    /// </summary>
    /// <remarks>
    /// <para><b>The port regression this pins</b></para>
    /// The legacy machine fed the mouse from its tick loop into
    /// MachineMac128Memory.MouseMove, which drove VIA Port B bits 4 and 5 and the SCC's DCD
    /// lines. The NuGet machine did not implement IPointerInputMachine at all, so the host had
    /// nothing to call: the mouse was dead on the 128K, 512K, Plus and SE. Measured 2026-09-06 —
    /// every one of them reported "does NOT implement IPointerInputMachine".
    ///
    /// <para>These tests work at the CHIP boundary rather than by booting an OS and looking for a
    /// cursor. That is deliberate: a boot-based check needs a disk, several seconds and a healthy
    /// System file, and when it fails it cannot say whether the mouse, the disk or the OS was at
    /// fault. Toggling lines is the thing the port actually lost, and it either happens or it
    /// does not.</para>
    /// </remarks>
    [TestFixture]
    public class MacQuadratureMouseTests
    {
        /// <summary>VIA Port B bit 4 — mouse X2.</summary>
        private const byte MouseX2 = 1 << 4;

        /// <summary>VIA Port B bit 5 — mouse Y2.</summary>
        private const byte MouseY2 = 1 << 5;

        /// <summary>VIA Port B bit 3 — mouse button, LOW while pressed.</summary>
        private const byte MouseButton = 1 << 3;

        /// <summary>Address of VIA register B on the compact Macintosh.</summary>
        /// <remarks>
        /// The VIA registers sit at $E8_0000 with a 0x200 stride (address bits 9-12 select), so
        /// register 0 (ORB/IRB) is at the base itself.
        /// </remarks>
        private const uint ViaPortB = 0xE8_0000;

        /// <summary>Instructions to run so the mouse poll fires several times.</summary>
        /// <remarks>
        /// The machine hands the guest one quadrature transition every 2000 instructions, matching
        /// legacy. Ten thousand covers several steps without depending on the exact rate.
        /// </remarks>
        private const int StepInstructions = 10_000;

        /// <summary>
        /// Every compact Macintosh must expose a pointer for the host to drive.
        /// </summary>
        /// <param name="configId">Model to check.</param>
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        [TestCase("SE")]
        public void EveryCompactMacAcceptsAPointer(string configId)
        {
            MacClassicMachine machine = new MacClassicMachine(configId, MacFloppyMode.EmulatedChip);

            Assert.That(machine, Is.InstanceOf<IPointerInputMachine>(),
                configId + " does not implement IPointerInputMachine, so the host has no way to "
                + "deliver mouse movement to it at all. The legacy machine did "
                + "(MachineMachintosh.cs called mem.MouseMove); this is what the port dropped.");
        }

        /// <summary>
        /// Horizontal movement must toggle the X quadrature line the ROM samples.
        /// </summary>
        [Test]
        public void HorizontalMovement_TogglesTheXQuadratureLine()
        {
            MacClassicMachine machine = Booted();

            byte before = ReadPortB(machine);
            machine.MovePointer(20, 0, false, false);

            bool toggled = RunUntilBitChanges(machine, before, MouseX2);

            Assert.That(toggled, Is.True,
                "PB4 (mouse X2) never changed after 20 pixels of horizontal movement. The ROM "
                + "reads direction from the phase of this line against SCC DCD-A, so a line that "
                + "never moves is a mouse that never moves.");
        }

        /// <summary>
        /// Vertical movement must toggle the Y quadrature line.
        /// </summary>
        [Test]
        public void VerticalMovement_TogglesTheYQuadratureLine()
        {
            MacClassicMachine machine = Booted();

            byte before = ReadPortB(machine);
            machine.MovePointer(0, 20, false, false);

            bool toggled = RunUntilBitChanges(machine, before, MouseY2);

            Assert.That(toggled, Is.True,
                "PB5 (mouse Y2) never changed after 20 pixels of vertical movement.");
        }

        /// <summary>
        /// The button is active LOW: the bit is high when released and low when held.
        /// </summary>
        /// <remarks>
        /// Worth its own test because getting the polarity backwards produces a machine that
        /// believes the button is permanently held, which does not look like a mouse fault at all
        /// — it looks like the OS is ignoring the mouse.
        /// </remarks>
        [Test]
        public void TheButtonIsActiveLow()
        {
            MacClassicMachine machine = Booted();

            machine.MovePointer(0, 0, false, false);
            machine.Run(StepInstructions);
            byte released = ReadPortB(machine);

            machine.MovePointer(0, 0, true, false);
            machine.Run(StepInstructions);
            byte pressed = ReadPortB(machine);

            Assert.That(released & MouseButton, Is.Not.Zero,
                "PB3 must be HIGH while the button is released");
            Assert.That(pressed & MouseButton, Is.Zero,
                "PB3 must be LOW while the button is held — the Macintosh button is active low");
        }

        /// <summary>
        /// Movement is handed over one step at a time, not in a single jump.
        /// </summary>
        /// <remarks>
        /// The ROM infers direction from the phase between two lines. Applying a whole delta at
        /// once would move the pointer by one transition and throw the rest away, which reads as a
        /// mouse that barely responds. Legacy stepped one pixel per poll and so does this.
        /// </remarks>
        [Test]
        public void MovementIsHandedOverOneTransitionAtATime()
        {
            MacClassicMachine machine = Booted();

            machine.MovePointer(30, 0, false, false);

            int changes = 0;
            byte previous = ReadPortB(machine);
            for (int i = 0; i < 40; i++)
            {
                machine.Run(2500);
                byte now = ReadPortB(machine);
                if (((now ^ previous) & MouseX2) != 0) changes++;
                previous = now;
            }

            Assert.That(changes, Is.GreaterThan(3),
                "expected the X line to keep toggling as the queued movement drains, but it "
                + "changed " + changes + " times — a single jump would change it at most once.");
        }

        /// <summary>Builds a machine and runs it far enough to be past reset.</summary>
        /// <returns>A running machine.</returns>
        private static MacClassicMachine Booted()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            machine.Reset();

            // No ROM is needed: these tests read the VIA through the bus, and the mouse path runs
            // from the machine's own run loop rather than from guest code.
            machine.Run(1000);
            return machine;
        }

        /// <summary>Reads VIA Port B through the bus, as the guest would.</summary>
        /// <param name="machine">The machine.</param>
        /// <returns>Port B's value.</returns>
        private static byte ReadPortB(MacClassicMachine machine)
        {
            return machine.Bus.ReadMemory(ViaPortB);
        }

        /// <summary>Runs the machine until the given Port B bit differs from its starting value.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="before">Port B before the movement.</param>
        /// <param name="bit">Bit mask to watch.</param>
        /// <returns>True when the bit changed within the budget.</returns>
        private static bool RunUntilBitChanges(MacClassicMachine machine, byte before, byte bit)
        {
            for (int i = 0; i < 20; i++)
            {
                machine.Run(StepInstructions);
                byte now = ReadPortB(machine);
                if (((now ^ before) & bit) != 0) return true;
            }
            return false;
        }
    }
}
