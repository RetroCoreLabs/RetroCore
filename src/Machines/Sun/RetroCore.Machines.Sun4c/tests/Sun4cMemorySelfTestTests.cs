//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.Sun;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// The OpenBoot 2.9 power-on memory test on a 32 MB SPARCstation 2.
    /// </summary>
    /// <remarks>
    /// On 2026-10-29 the SS2 POST printed "Memory mats test fail at longword 1000000, Expected: 0
    /// Observed: ffffffff" (the IPX the same at 0x1400000) while the 16 MB SS1 passed. Measured: the
    /// PROM's mats routine tests one megabyte per call in six ascending passes and keeps its pass
    /// number in %l6; a level 14 tick that arrived between an untaken "bcc,a" and its annulled
    /// "inc %l6" made the handler return INTO the annulled slot, so %l6 stepped mid-pass and the
    /// next pass expected the wrong pattern. The CPU saved PC and nPC where the SPARC V8 manual
    /// (Appendix C.8) saves nPC and nPC + 4 for an annulled slot.
    /// </remarks>
    [TestFixture]
    public class Sun4cMemorySelfTestTests
    {
        // 32 one-megabyte calls of six passes over 256K longwords, about 17 million instructions
        // each, plus the boot before them (measured 2026-10-29: the first call starts near 241M).
        private const int Instructions = 900_000_000;

        // The mats routine in the SS2 OpenBoot 2.9 PROM (read from the PROM 2026-10-29): entry
        // "save %sp, -0x40, %sp" at 0xFFE8EA48, "ret" at 0xFFE8EB0C with the result in %i5 (0 when
        // the megabyte passed, 1 when it stored the failing address, expected and observed words).
        private const uint MatsEntry = 0xFFE8_EA48;
        private const uint MatsReturn = 0xFFE8_EB0C;

        // 32 MB, tested one megabyte per call.
        private const int MegabytesTested = 32;

        // The first longword the POST reported, watched so the report shows who wrote it. Watched
        // with a peek: a real read in the middle of the POST's parity tests would take part in them.
        private const uint WatchedPa = 0x0100_0000;
        private const int ChangesKept = 40;

        [Test]
        [Explicit("Boots the SS2 PROM for up to 900 million instructions (several minutes); run by name.")]
        public void OpenBoot29_Ss2With32MB_PassesTheMemoryTest()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            string root = RetroCorePaths.GetMachineHome("Sun4c");
            m.ConfigureFromArgs(new[] { "--slot1=turbogx+" });
            // The SS2 PROM is not kept in the repository; it is in the machine's ROM folder in the
            // data folder. Require fails the test, naming the file and the folder, when it is missing.
            TestRoms.Require(typeof(Sun4cMachine));
            Assert.That(m.TryLoadRomFromDirectory(root), Is.True,
                $"the ROM lookup found the ss2 PROM, but the machine's own loader did not find it under {root}");
            m.Reset();

            SystemBus.SystemBus bus = (SystemBus.SystemBus)m.Bus;
            StringBuilder log = new StringBuilder();
            uint last = bus.PeekPhysical32(WatchedPa, (int)Sun4cMemorySpace.OBMEM);
            log.AppendLine($"PA 0x{WatchedPa:X8} starts 0x{last:X8}");
            int changes = 0;
            int calls = 0;
            int passed = 0;
            int failed = 0;
            int executed = 0;
            for (; executed < Instructions && passed + failed < MegabytesTested; executed++)
            {
                uint pc = m.Sparc.State.PC;
                if (pc == MatsEntry)
                {
                    calls++;
                    log.AppendLine($"#{executed:N0}  mats call {calls}: VA 0x{m.Sparc.Registers.O0:X8}, 0x{m.Sparc.Registers.O1:X} bytes");
                }
                else if (pc == MatsReturn)
                {
                    uint result = m.Sparc.Registers.I5;
                    if (result == 0) passed++; else failed++;
                    log.AppendLine($"#{executed:N0}  mats call {calls} returns {result}");
                }
                m.Step();
                uint now = bus.PeekPhysical32(WatchedPa, (int)Sun4cMemorySpace.OBMEM);
                if (now != last)
                {
                    if (changes < ChangesKept) log.AppendLine($"#{executed:N0}  PA 0x{WatchedPa:X8}: 0x{last:X8} -> 0x{now:X8} by PC 0x{pc:X8}");
                    changes++;
                    last = now;
                }
            }
            log.AppendLine($"{calls} mats calls, {passed} passed, {failed} failed, in {executed:N0} instructions");
            File.WriteAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "sun4c-ss2-memory-selftest.txt"), log.ToString());
            TestContext.Out.WriteLine(log.ToString());

            Assert.That(failed, Is.EqualTo(0), log.ToString());
            Assert.That(passed, Is.EqualTo(MegabytesTested), log.ToString());
        }
    }
}
