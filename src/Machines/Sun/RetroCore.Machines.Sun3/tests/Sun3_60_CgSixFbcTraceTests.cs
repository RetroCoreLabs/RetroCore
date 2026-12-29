//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Records, in order, every CPU access the Sun-3/60 v3.0.1 PROM makes to the CG6 register
    /// window (Bt458, FHC, THC, FBC, TEC) while it starts with only a CG6.
    /// </summary>
    /// <remarks>
    /// Diagnostic for the CG6 drawing engine: the PROM draws its banner through the FBC
    /// instead of writing VRAM, so this log is what an FBC model has to answer. The list is
    /// written to <c>Sun3_60_cgsix_register_accesses.txt</c> next to the test binary, one byte
    /// access per line: instruction count, R or W, offset from the CG6 base, value.
    /// </remarks>
    [TestFixture]
    public sealed class Sun3_60_CgSixFbcTraceTests
    {
        /// <summary>CG6 base on OBMEM (Sun3Machine.Sun3_Cg6_Base).</summary>
        private const uint Cg6Base = 0xFF00_0000;

        /// <summary>First register byte: the Bt458 at +0x200000.</summary>
        private const uint RegStart = Cg6Base + 0x20_0000;

        /// <summary>End of the TEC page at +0x702000, exclusive.</summary>
        private const uint RegEnd = Cg6Base + 0x70_2000;

        /// <summary>THC HCMISC, the register the PROM polls for vertical sync.</summary>
        private const uint HcmiscStart = Cg6Base + 0x30_1818;

        /// <summary>Instructions to run, the same as the CG6 display test.</summary>
        private const long Budget = 100_000_000;

        /// <summary>Most accesses kept, so a polling loop cannot fill memory.</summary>
        private const int LineMax = 400_000;

        /// <summary>
        /// Start the PROM with the CG6 and write the register access log.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: writes a register access log, asserts nothing.")]
        public void Sun3_60_Prom_CgSix_RegisterAccesses()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgsix" });

            StringBuilder log = new StringBuilder();
            int lines = 0;
            long dropped = 0;
            long hcmiscReads = 0;
            long retired = 0;

            MemoryMapper obmem = ((SystemBus.SystemBus)machine.M68K.State.PhysicalBus!).GetSpaceMapper(Sun3Machine.SpaceObmem);
            obmem.DebuggingEnabled = true;
            obmem.MemoryAccessed += (address, value, isWrite) =>
            {
                if (address < RegStart || address >= RegEnd) return;
                // The PROM waits for sixteen vertical syncs by reading THC HCMISC in a loop
                // (PROM routine 0FEF66E6). Those reads are counted, not listed, or they fill
                // the whole log.
                if (!isWrite && address >= HcmiscStart && address < HcmiscStart + 4)
                {
                    hcmiscReads++;
                    return;
                }
                if (lines >= LineMax)
                {
                    dropped++;
                    return;
                }
                lines++;
                // The PC is the CPU's view at the time of the access, so it can sit a few
                // bytes past the start of the instruction making it.
                log.Append(retired.ToString() + (isWrite ? " W +" : " R +") + (address - Cg6Base).ToString("X6") + " " + value.ToString("X2")
                    + " pc=" + machine.M68K.State.PC.ToString("X8") + "\n");
            };

            while (retired < Budget)
            {
                long n = machine.Run(4096);
                retired += n;
                if (n == 0 || machine.M68K.State.HaltedFlag != 0) break;
            }
            obmem.DebuggingEnabled = false;

            log.Append("end: instructions=" + retired.ToString() + " lines=" + lines + " dropped=" + dropped + " hcmiscReadBytes=" + hcmiscReads + "\n");
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Sun3_60_cgsix_register_accesses.txt");
            File.WriteAllText(path, log.ToString());
            Assert.Pass("Diagnostic. See " + path);
        }
    }
}
