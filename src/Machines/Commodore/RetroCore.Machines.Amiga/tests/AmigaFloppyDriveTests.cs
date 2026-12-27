//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The lines of an empty drive: Amiga Hardware Reference Manual, chapter 8, table 8-5.
    /// </summary>
    [TestFixture]
    public class AmigaFloppyDriveTests
    {
        private const uint Control = 0xBFD100;
        private const uint Status = 0xBFE001;

        // All lines high but the ones in "low".
        private static void Lines(Amiga500Machine machine, int low) => machine.Bus.WriteMemory(Control, (byte)(0xFF & ~low));

        private static int Read(Amiga500Machine machine) => machine.Bus.ReadMemory(Status) & 0x3C;

        [Test]
        public void EmptyDrive_SaysChangedAndProtected_AndTrackZeroFollowsTheHead()
        {
            const int select = 0x08, step = 0x01, inward = 0x02;
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            // The value first, then the pins become outputs: the other way round STEP goes low and high.
            Lines(machine, 0);
            machine.Bus.WriteMemory(0xBFD300, 0xFF);

            Assert.That(Read(machine), Is.EqualTo(0x3C), "not selected: all lines high");
            Lines(machine, select);
            Assert.That(Read(machine), Is.EqualTo(0x20), "changed, protected, track 0; not ready");

            Lines(machine, select | inward);
            Lines(machine, select | inward | step);
            Lines(machine, select | inward);
            Assert.That(machine.Drive0.Cylinder, Is.EqualTo(1));
            Assert.That(Read(machine), Is.EqualTo(0x30), "off track 0; no disk, so the step does not clear changed");

            Lines(machine, select);
            Lines(machine, select | step);
            Lines(machine, select);
            Assert.That(machine.Drive0.Cylinder, Is.Zero);
            Lines(machine, select | step);
            Lines(machine, select);
            Assert.That(machine.Drive0.Cylinder, Is.Zero, "it does not go below 0");

            Lines(machine, inward | step);
            Lines(machine, inward);
            Assert.That(machine.Drive0.Cylinder, Is.Zero, "another drive's step");
        }
    }
}
