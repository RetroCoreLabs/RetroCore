//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.M68000.Tests
{
    /// <summary>
    /// End-to-end boot test for the M68000 machine.
    /// </summary>
    /// <remarks>
    /// Constructs <see cref="Machine68000"/>, captures the UART transmit stream into
    /// a <see cref="StringBuilder"/>, runs enough instructions for Tiny BASIC to print
    /// its banner, then asserts the expected text appeared.
    ///
    /// This is the canonical proof that the full Nuget stack runs end-to-end:
    /// SystemBus + MachineBuilder + MC68KCpu (via CpuBase + MachineBase) + the
    /// Generic68000Serial UART chip.
    /// </remarks>
    [TestFixture]
    public class Machine68000BootTest
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the Tiny BASIC image is
        /// not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Machine68000));
        }

        [Test]
        public void Boot_PrintsTinyBasicBanner()
        {
            Machine68000 machine = new Machine68000();
            StringBuilder captured = new StringBuilder(256);
            machine.PrimaryConsole.OnByteOutput += b => captured.Append((char)b);

            machine.Run(maxInstructions: 200_000);

            string output = captured.ToString();
            TestContext.Out.WriteLine($"PC after run = ${machine.Cpu68000.State.PC:X8}");
            TestContext.Out.WriteLine($"SP after run = ${machine.Cpu68000.State.SSP:X8}");
            string escaped = output.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\0", "\\0");
            TestContext.Out.WriteLine($"Captured output ({output.Length} chars, escaped): \"{escaped}\"");
            // Note: the original ROM banner reads "Gordo's" (no 'n') — preserved
            // verbatim from the legacy EmulatedMachines.Machine.TinyBasic68kROM
            // image so any change here would be a real bug, not a typo fix.
            Assert.That(output, Does.Contain("MC68000 Tiny BASIC"),
                $"Expected Tiny BASIC banner in UART output. Got: \"{output}\"");
            Assert.That(output, Does.Contain("OK"),
                "Expected the BASIC OK prompt after the banner.");
            Assert.That(output.TrimEnd(), Does.EndWith(">"),
                "Expected the BASIC '> ' command prompt at the tail of the boot output.");
        }
    }
}
