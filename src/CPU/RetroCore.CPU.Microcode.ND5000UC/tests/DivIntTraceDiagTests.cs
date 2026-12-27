//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Tick-by-tick diagnostic trace of the W1 integer divide (opcode 0x78 = "W1 /", DIVW
    /// entry @002430, DIV_INT @024120, DIVINTLO loop @024144/024145) - the integer sibling of
    /// <c>FppHostMathCrossCheckTests.TraceDoubleDivide_Diag</c>. Enable the console dump with
    /// env <c>ND5000_DIVTRACE=1</c>; operands via <c>ND5000_DIVTRACE_A</c> (dividend) /
    /// <c>ND5000_DIVTRACE_B</c> (single-byte divisor), default 42/5. No result assertion (the
    /// divide only has to terminate) so the trace stays usable while red.
    /// Built 2026-08-03 during the DIVD (double divide) EXCYC2 / LCZ-timing work - it is how
    /// "Div_W1 regressed" was unmasked as the pre-existing 0xE8-is-D1 dispatch truth (the
    /// Div_W1 tests still write 0xE8 and were already red at the 35-failure baseline).
    /// </summary>
    [TestFixture]
    public class DivIntTraceDiagTests
    {
        private const uint Program = 0x5000;
        private const int NoopEntry = 130;

        [Test]
        public void TraceIntDivide_Diag()
        {
            if (Environment.GetEnvironmentVariable("ND5000_DIVTRACE") != "1")
            {
                Assert.Pass("set ND5000_DIVTRACE=1 to run the trace");
            }
            uint a = 42;
            byte b = 5;
            string? ea = Environment.GetEnvironmentVariable("ND5000_DIVTRACE_A");
            string? eb = Environment.GetEnvironmentVariable("ND5000_DIVTRACE_B");
            if (!string.IsNullOrEmpty(ea)) a = (uint)long.Parse(ea);
            if (!string.IsNullOrEmpty(eb)) b = byte.Parse(eb);

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.Regs.P = Program;
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.Wrf[0] = a;
            mem.Write(Program, 1, 0x78);      // W1 / (0x78; 0xE8 is the DOUBLE divide D1 /)
            mem.Write(Program + 1, 1, b);     // constant :S
            mem.Write(Program + 2, 1, 0x03);  // NOOP

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== INT DIVIDE trace: {a}/{b} (true q={(int)a / b}) ===");
            sb.AppendLine("  step  CS(oct)  Q        SC1      SC5      SC6      SC7      SC10     SC13     SC14     X1       LC        MSgn MCry MZro");
            for (int t = 0; t < 700; t++)
            {
                int csAddr = cpu.State.Mpc;
                try
                {
                    cpu.Tick();
                }
                catch (InvalidOperationException ex)
                {
                    sb.AppendLine($"  STOP @{Convert.ToString(csAddr, 8)}: {ex.Message}");
                    break;
                }
                // Print everything - the failure mode under investigation is a mis-dispatch, so
                // no address filter (the program is 3 bytes, the whole run is short).
                if (true)
                {
                    sb.AppendLine(
                        $"  {t,4}  {Convert.ToString(csAddr, 8),7}  " +
                        $"{cpu.Regs.Q:X8} {cpu.Regs.Wrf[8]:X8} {cpu.Regs.Wrf[16]:X8} {cpu.Regs.Wrf[17]:X8} " +
                        $"{cpu.Regs.Wrf[18]:X8} {cpu.Regs.Wrf[19]:X8} {cpu.Regs.Wrf[22]:X8} {cpu.Regs.Wrf[23]:X8} " +
                        $"{cpu.Regs.Wrf[0]:X8} {cpu.Regs.Lc:X8}  {cpu.Regs.MSgn,4} {cpu.Regs.MCry,4} {cpu.Regs.MZro,4}");
                }
                if (cpu.State.Stopped != 0) break;
            }
            sb.AppendLine($"RESULT X1 = 0x{cpu.Regs.Wrf[0]:X8} ({(int)cpu.Regs.Wrf[0]})");
            TestContext.Out.WriteLine(sb.ToString());
        }
    }
}
