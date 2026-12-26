//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The compact Macintosh pointer must actually move when the host mouse moves.
    /// </summary>
    /// <remarks>
    /// <para><b>The regression this pins</b></para>
    /// Reported 2026-09-08: the 128K and 512K took mouse CLICKS but the pointer stood still.
    /// The cause was VIA Port A. PA7 is SCC W/REQ, an INPUT the SCC drives to say a
    /// character is waiting without raising an interrupt. The port had it as "PA7 low pulses the
    /// SCC reset" and called <c>Reset()</c> from the Port A output handler. PA7 is low in
    /// virtually every value the ROM writes to Port A, so the SCC was reset on very nearly every
    /// Port A write, clearing WR9 MIE, WR1 ExtIntEnable and WR15 DCD_IE within microseconds of
    /// the ROM setting all three. The mouse quadrature lines then toggled DCD for ever and no
    /// transition ever became an interrupt.
    ///
    /// <para>The button kept working throughout, which is what made the fault look like a mouse
    /// problem rather than an SCC problem: the button is a level on VIA PB3 that the ROM polls,
    /// and it needs nothing at all from the SCC.</para>
    ///
    /// <para><b>Why this asserts on guest memory</b></para>
    /// The chip-level quadrature tests passed the whole time the pointer was frozen — the lines
    /// really did wiggle. Only the System's own cursor globals can tell "the pins moved" from
    /// "the pointer moved", so that is what is asserted here. The Mac keeps them in low memory:
    /// RawMouse at $082C, a Point of vertical word then horizontal word, big-endian.
    /// </remarks>
    [TestFixture]
    public class MacCompactMousePointerMovesTests
    {
        /// <summary>
        /// Low-memory RawMouse — the pointer position before jerk and acceleration.
        /// </summary>
        private const uint RawMouse = 0x082C;

        /// <summary>
        /// Instructions per Run call while settling the boot.
        /// </summary>
        private const int BootChunkInstructions = 130_560;

        /// <summary>
        /// Run calls needed to reach the Finder desktop, measured on the 128K.
        /// </summary>
        private const int BootChunks = 400;

        /// <summary>
        /// Reads a Mac Point out of guest memory as vertical and horizontal.
        /// </summary>
        /// <param name="machine">
        /// The machine to read.
        /// </param>
        /// <param name="address">
        /// Low-memory address of the Point.
        /// </param>
        /// <param name="vertical">
        /// Vertical coordinate.
        /// </param>
        /// <param name="horizontal">
        /// Horizontal coordinate.
        /// </param>
        private static void ReadPoint(MacClassicMachine machine, uint address,
                                      out int vertical, out int horizontal)
        {
            uint packed = 0;
            for (int b = 0; b < 4; b++)
            {
                packed = (packed << 8) | machine.Bus.ReadMemory(address + (uint)b);
            }
            vertical = (short)((packed >> 16) & 0xFFFF);
            horizontal = (short)(packed & 0xFFFF);
        }

        /// <summary>
        /// Builds a compact Mac with its real ROM and boots it to the desktop.
        /// </summary>
        /// <param name="configId">
        /// Model id, such as "128" or "Plus".
        /// </param>
        /// <returns>
        /// The booted machine, or null when its ROM is not installed.
        /// </returns>
        private static MacClassicMachine? Booted(string configId)
        {
            string romsDir = RetroCorePaths.GetMachineRomsRoot("Macintosh");
            uint expected = MacRomLoader.GetExpectedChecksum(configId);
            if (!MacRomLoader.TryLoadRomByChecksum(romsDir, expected, out byte[] rom)) return null;

            // The Plus boots System Tools through the patched ROM path; the 128K and 512K have the
            // chip path only (their 64 KB ROM has no driver the patch knows) and boot System 1.1
            // from a 400K image through the IWM.
            bool chipOnly = configId == "128" || configId == "512";
            MacClassicMachine machine = new MacClassicMachine(configId, chipOnly ? MacFloppyMode.EmulatedChip : MacFloppyMode.PatchedRom);
            if (!machine.LoadRom(rom)) return null;
            machine.Reset();

            string disks = Path.Combine(RetroCorePaths.GetMachineHome("Macintosh"), "Media", "Disks");
            string image = Path.Combine(disks, chipOnly ? "System 1.1g (400K).img" : "SystemTools.img");
            if (!File.Exists(image)) return null;

            if (chipOnly)
            {
                using FileStream fs = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (!machine.Storage.Mount("floppy", 0, fs, Path.GetFileName(image), readOnly: true)) return null;
            }
            else
            {
                machine.HostFloppyDriver.LoadFloppyImage(0, File.ReadAllBytes(image), readOnly: false);
            }
            for (int i = 0; i < BootChunks; i++) machine.Run(BootChunkInstructions);
            return machine;
        }

        /// <summary>
        /// A steady drag right and down moves the System's pointer right and down.
        /// </summary>
        /// <param name="configId">
        /// Model to check.
        /// </param>
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        public void DraggingTheHostMouse_MovesTheGuestPointer(string configId)
        {
            MacClassicMachine? machine = Booted(configId);
            if (machine == null)
            {
                Assert.Pass(configId + ": ROM or boot floppy not installed — nothing to measure.");
                return;
            }

            // Count the interrupts as well as the movement. If the pointer ever stops moving
            // again, this says immediately whether the quadrature lines stopped toggling or the
            // toggles stopped reaching the CPU — the two failures need opposite fixes.
            int sccInterrupts = 0;
            machine.SCC.OnInterruptChanged += asserted => { if (asserted) sccInterrupts++; };

            ReadPoint(machine, RawMouse, out int beforeVertical, out int beforeHorizontal);

            // A steady drag, the way a hand moves: many small steps with the machine running
            // between them, so the interrupt path has somewhere to run.
            for (int step = 0; step < 400; step++)
            {
                machine.MovePointer(3, 2, false, false);
                machine.Run(20_000);
            }

            ReadPoint(machine, RawMouse, out int afterVertical, out int afterHorizontal);

            Assert.That(sccInterrupts, Is.GreaterThan(0),
                configId + ": the mouse quadrature lines produced no SCC interrupt at all. "
                + "Check that nothing resets the SCC behind the ROM's back — VIA PA7 is SCC "
                + "W/REQ, an input, and must not reset anything.");

            Assert.That(afterHorizontal, Is.GreaterThan(beforeHorizontal),
                configId + ": dragging right left the pointer at horizontal " + afterHorizontal
                + ", starting from " + beforeHorizontal + ".");

            Assert.That(afterVertical, Is.GreaterThan(beforeVertical),
                configId + ": dragging down left the pointer at vertical " + afterVertical
                + ", starting from " + beforeVertical + ".");
        }
    }
}
