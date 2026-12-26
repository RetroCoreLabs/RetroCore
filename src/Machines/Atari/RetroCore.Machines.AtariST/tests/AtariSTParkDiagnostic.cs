//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.MC68K;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Explicit boot-park diagnostic — runs TOS to its current stable park and
    /// dumps the registers + the disassembly of the surrounding ROM through the
    /// (now translator-aware) disassembler. Not part of the normal suite; run on
    /// demand to investigate where the boot is stuck.
    /// </summary>
    [TestFixture, Explicit("Diagnostic — run on demand to inspect the current boot park.")]
    public class AtariSTParkDiagnostic
    {
        [Test]
        public void DumpPark()
        {
            AtariSTMachine machine = new AtariSTMachine();
            uint pc0 = machine.Cpu68000.State.PC;
            if (pc0 != 0xE00030u)
            {
                Assert.Ignore($"No TOS 2.06 ROM (reset PC=0x{pc0:X6}).");
            }

            machine.Run(5_000_000);
            uint park5 = machine.Cpu68000.State.PC;
            machine.Run(15_000_000);
            uint park20 = machine.Cpu68000.State.PC;
            ref CpuState st = ref machine.Cpu68000.State;

            TestContext.Out.WriteLine($"PC @5M=0x{park5:X6}  @20M=0x{park20:X6}  ({(park5 == park20 ? "STABLE PARK" : "still moving")})");
            TestContext.Out.WriteLine($"PARK PC = 0x{st.PC:X6}");
            TestContext.Out.WriteLine(
                $"D0={st.D0:X8} D1={st.D1:X8} D2={st.D2:X8} D3={st.D3:X8} D4={st.D4:X8} D5={st.D5:X8} D6={st.D6:X8} D7={st.D7:X8}");
            TestContext.Out.WriteLine(
                $"A0={st.A0:X8} A1={st.A1:X8} A2={st.A2:X8} A3={st.A3:X8} A4={st.A4:X8} A5={st.A5:X8} A6={st.A6:X8}");
            TestContext.Out.WriteLine($"SSP={st.SSP:X8} USP={st.USP:X8}");

            MC68KDisassembler d = (MC68KDisassembler)machine.Cpu68000.DebuggerDisassembler!;

            // Disassemble the region around the actual park PC.
            uint from = (st.PC & 0xFFFFFF) - 0x30;
            uint to = (st.PC & 0xFFFFFF) + 0x12;
            TestContext.Out.WriteLine($"--- disasm 0x{from:X6}..0x{to:X6} ---");
            Dictionary<uint, string> lines = d.Disassemble(from, to);
            // Dictionary order is not guaranteed; walk addresses in order.
            for (uint a = from; a < to;)
            {
                if (!lines.TryGetValue(a, out string? text))
                {
                    a += 2;
                    continue;
                }
                string bytes = d.FormatBytes(a, InstrLen(lines, a));
                TestContext.Out.WriteLine($"  0x{a:X6}: {bytes,-20} {text}");
                a += (uint)InstrLen(lines, a);
            }

            Assert.Pass("diagnostic dump complete");
        }

        // Length of the instruction at addr = gap to the next disassembled address.
        private static int InstrLen(Dictionary<uint, string> lines, uint addr)
        {
            for (int len = 2; len <= 12; len += 2)
            {
                if (lines.ContainsKey(addr + (uint)len)) return len;
            }
            return 2;
        }
    }
}
