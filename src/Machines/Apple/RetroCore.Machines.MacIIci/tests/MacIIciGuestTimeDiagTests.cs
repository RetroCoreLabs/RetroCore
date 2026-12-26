//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.IO;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Measures how much time passes INSIDE the Mac IIci for each real second.
    /// </summary>
    /// <remarks>
    /// The frame rate and the missing clock readout are both host-side numbers. What actually
    /// decides whether a machine feels right is how fast its own clock runs, so this reads the
    /// guest's own 60 Hz tick counter at <c>$016A</c> and compares it with a stopwatch. A result
    /// of 1.00 means the machine keeps real time; 0.20 means everything inside it takes five
    /// times too long.
    /// </remarks>
    [TestFixture]
    public class MacIIciGuestTimeDiagTests
    {
        /// <summary>Low-memory Ticks: incremented 60 times per second of GUEST time.</summary>
        private const uint TicksAddress = 0x016A;

        /// <summary>Instructions the host engine hands the machine per frame at 60 fps.</summary>
        private const int FrameBudget = 25_000_000 / 60;

        /// <summary>Reads Ticks through the MMU, as the CPU sees it.</summary>
        /// <param name="machine">Machine to read.</param>
        /// <returns>The tick count, or 0 when the address does not translate.</returns>
        private static uint ReadTicks(MacIIciMachine machine)
        {
            if (!machine.Cpu68030.TryTranslateLogicalToPhysical(TicksAddress, true, out uint phys)) return 0;
            uint v = 0;
            for (int b = 0; b < 4; b++) v = (v << 8) | machine.Bus.ReadMemory(phys + (uint)b);
            return v;
        }

        /// <summary>
        /// Reports guest seconds per real second on a booted IIci.
        /// </summary>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Boots the real IIci ROM and times it; run by name on a quiet box.")]
        public void Report_HowMuchGuestTimePassesPerRealSecond()
        {
            string home = RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));
            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(home)) { Assert.Pass("No ROM."); return; }
            machine.Reset();

            string img = Path.Combine(home, "Media", "HardDisks", "hd1.img");
            if (File.Exists(img)) machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, img, readOnly: true);

            for (int frame = 0; frame < 900; frame++) machine.Run(FrameBudget);
            TestContext.Out.WriteLine("booted: PC = 0x" + machine.Cpu68030.State.PC.ToString("X8"));

            for (int sample = 0; sample < 3; sample++)
            {
                uint before = ReadTicks(machine);
                Stopwatch sw = Stopwatch.StartNew();
                for (int frame = 0; frame < 120; frame++) machine.Run(FrameBudget);
                sw.Stop();
                uint after = ReadTicks(machine);

                double guestSeconds = (after - before) / 60.0;
                double realSeconds = sw.Elapsed.TotalSeconds;
                double ratio = realSeconds > 0.0 ? guestSeconds / realSeconds : 0.0;
                TestContext.Out.WriteLine("sample " + sample + ": guest ticks " + before + " -> " + after
                    + " = " + guestSeconds.ToString("0.000") + "s guest in "
                    + realSeconds.ToString("0.000") + "s real  ->  "
                    + ratio.ToString("0.00") + "x real time");
            }
            Assert.Pass("Reported.");
        }
    }
}
