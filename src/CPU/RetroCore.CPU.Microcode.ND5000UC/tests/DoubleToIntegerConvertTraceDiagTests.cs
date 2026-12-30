//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Observational: the microword path of `d wconv r4,r1` (0xFD60, DCONVW 0o2741 -> DFL_INT
    /// 0o23675) with D4 = 1.0, written as a register-delta state trace to
    /// %TEMP%\dconvw-trace.log, so the word that loses the value can be named.
    /// </summary>
    /// <remarks>
    /// B31 cause 4 (ND5000UC BUGS.md, 2026-09-27): every double-to-integer conversion returns 0
    /// on the microword engine (DoubleToIntegerConvertTests). CpuND5000UC's AAP block documents the
    /// gap - AAP2,CTI with the DOUBLE data type is excluded and "produces 0" - and DCONVBY's own
    /// words are a two-word operand read (TYP,DR high half -> SC5, TYP,F low half -> SC6) followed
    /// by the DFL_INT tail of ALU/shift words. Whether DFL_INT consumes an AAP result or does the
    /// whole conversion in the ALU decides what the fix is; the trace says which.
    /// </remarks>
    [TestFixture]
    public class DoubleToIntegerConvertTraceDiagTests
    {
        [TestCase(0x60, "dconvw", TestName = "dconvw_r4_r1_of_1_trace")]
        [TestCase(0x5E, "dconvby", TestName = "dconvby_r4_r1_of_1_trace")]
        public void DoubleToInteger_R4_to_R1_of_1_TraceDump(int secondOpcodeByte, string name)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            const uint Program = 0x5000;
            byte[] op = { 0xFD, (byte)secondOpcodeByte, 0xD3, 0xD0, 0x03 };   // d <w|by>conv r4,r1 ; NOOP
            for (int i = 0; i < op.Length; i++) mem.Write(Program + (uint)i, 1, op[i]);
            ulong one = Aap.DoubleFromDouble(1.0, out _, out _);
            cpu.Regs.Wrf[4 + 3] = (uint)(one >> 32);   // A4 (D4 high) - A bank base 4
            cpu.Regs.Wrf[12 + 3] = (uint)one;          // E4 (D4 low)  - E bank base 12
            cpu.Regs.P = Program;
            cpu.State.Mpc = 130;                       // 0o202 NOOP
            cpu.StopOnTrapIdle = true;

            string path = Path.Combine(Environment.GetEnvironmentVariable("TEMP") ?? ".", name + "-trace.log");
            string outcome;
            using (MicroStateTrace trace = MicroStateTrace.ToFile(path, System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd5000Microcode"), "MICRO-5800-B30.LABE")))
            {
                cpu.StateTrace = trace;
                // The first step retires the NOOP the CPU is parked on; the second is the convert itself.
                try { int t0 = cpu.StepOneMacroInstruction(4096); int t1 = cpu.StepOneMacroInstruction(4096); outcome = $"retired after {t0}+{t1} ticks"; }
                catch (Exception ex) { outcome = "stopped: " + ex.Message; }
                cpu.StateTrace = null;
            }
            TestContext.Out.WriteLine($"{outcome}; X1=0x{cpu.Regs.Wrf[0]:X8} A1:E1=0x{cpu.Regs.Wrf[4]:X8}:{cpu.Regs.Wrf[8]:X8} Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)} P=0x{cpu.Regs.P:X8} -> {path}");
            Assert.Pass("observational");
        }
    }
}
