//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// A DATA page fault in the middle of an instruction must record the START of that
    /// instruction as the P to restart at - the trap record, the stop message and the saved
    /// context all take it from the <c>A,IAC,P</c> port, read twice (ND5000-ND100 reference
    /// section 4.5), and the context load after the page-in resumes there.
    /// </summary>
    /// <remarks>
    /// Rung 16 of the octobus swapper ladder (ND5000UC, 2026-09-09, run696). The microword
    /// round page-faulted ONCE on CPU-STAT's stack fill (`w bmove` at 0x0800467F, LA=4) and
    /// CNTXTSAVE stored P=0x08004689 - the byte AFTER the bmove - so after the page-in the
    /// process resumed past the fill; the store at 0x0800453B (LA=0x08000E28) was skipped the
    /// same way (resume at 0x08004542). The macro control re-executes both (TRAP 46B
    /// pc=0x0800467F once per page, pc=0x0800453B). The engine's A,IAC,P was a plain read of the
    /// fetch pointer, which sits past the operands once the instruction is decoded.
    /// <para>
    /// The bed is the segment-0 process of <see cref="MmsSegmentZeroDataMappingTests"/>, data
    /// paging on; only page 0 of segment 0 is present. The program stores to page 1 (zero PTE):
    /// <code>
    ///   08000100: 0C CE 12 34            w1 := $0x1234
    ///   08000104: 20 C4 00 00 08 04      w1 =: $0x00000804      (page fault, data side, write)
    /// </code>
    /// The microcode's own trap path then runs (TRAP_SAM -> TRAP_DFC -> TRAP_PGF0 -> TRAP_ENT ->
    /// CNTXTSAVE) and saves the context block of the running process (SRF11 = 0 in this bed) at
    /// the microcode's constant base 0x2A000; the P slot is at +0.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class DataFaultRestartAddressTests
    {
        private const uint StoreInstruction = 0x08000104;   // the faulting instruction's start
        private const uint NextInstruction = 0x0800010A;    // where the old engine resumed
        // Where CNTXTSAVE puts the running process's block in THIS bed: CNTXTSAVE+5 computes
        // DPA := SC12 (process index * 0x100, 0 here) + SC13, and SC13 is 0x800 with the bed's zeroed
        // SRF (0x2A000 on the live machine). Measured from the bed's own trace
        // (StoreToAbsentPage_TracePath_Dump: `CNTXTSAVE+5 ... DPA:00000000->00000800`). P is slot +0.
        private const uint ContextBase = 0x800;

        /// <summary>
        /// Observational: where does the bed's trap path go after the store faults? Writes the
        /// microword state trace to %TEMP%\rung16-bed-trace.log (the .LABE from ND5000UC).
        /// </summary>
        [Test]
        public void StoreToAbsentPage_TracePath_Dump()
        {
            byte[] program = { 0x0C, 0xCE, 0x12, 0x34, 0x20, 0xC4, 0x00, 0x00, 0x08, 0x04 };
            CpuND5000UC cpu = MmsSegmentZeroDataMappingTests.Build(out ArrayMicroMemory mem, program);
            cpu.Regs.Mod |= CpuND5000UC.ModPondBit;
            string path = System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("TEMP") ?? ".", "rung16-bed-trace.log");
            using (MicroStateTrace trace = MicroStateTrace.ToFile(path, System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd5000Microcode"), "MICRO-5800-B30.LABE")))
            {
                cpu.StateTrace = trace;
                string outcome;
                try { cpu.Run(4000); outcome = "ran 4000 ticks"; }
                catch (System.InvalidOperationException ex) { outcome = "stopped: " + ex.Message; }
                cpu.StateTrace = null;
                TestContext.Out.WriteLine($"{outcome}; Mpc=0o{System.Convert.ToString(cpu.State.Mpc, 8)} P=0x{cpu.Regs.P:X8} DMM,LA=0x{cpu.Regs.Dmm[2]:X8} DMM,STS=0x{cpu.Regs.Dmm[11]:X8} lines={trace.Lines} -> {path}");
            }
            Assert.Pass("observational");
        }

        [Test]
        public void StoreToAbsentPage_SavedContextP_IsTheFaultingInstructionStart()
        {
            byte[] program = { 0x0C, 0xCE, 0x12, 0x34, 0x20, 0xC4, 0x00, 0x00, 0x08, 0x04 };
            CpuND5000UC cpu = MmsSegmentZeroDataMappingTests.Build(out ArrayMicroMemory mem, program);
            cpu.Regs.Mod |= CpuND5000UC.ModPondBit;   // DMON: data paging on

            string outcome;
            try
            {
                cpu.Run(4000);
                outcome = "ran 4000 ticks";
            }
            catch (System.InvalidOperationException ex)
            {
                outcome = "stopped: " + ex.Message;
            }

            Assert.That(cpu.Regs.Dmm[2], Is.EqualTo(0x804u), "DMM,LA: the store to page 1 of segment 0 faulted (" + outcome + ")");

            // The saved P of whichever context block CNTXTSAVE wrote (process 0..7).
            StringBuilder seen = new StringBuilder();
            uint savedP = 0;
            for (uint k = 0; k < 8; k++)
            {
                uint p = mem.Read(ContextBase + (k * 0x100u), 4);
                seen.Append($" ctx{k}.P=0x{p:X8}");
                if (p != 0 && savedP == 0) savedP = p;
            }
            Assert.That(savedP, Is.Not.EqualTo(NextInstruction), "the context was saved with the NEXT instruction's address - the faulting store would be skipped after the page-in (" + seen + "; " + outcome + ")");
            Assert.That(savedP, Is.EqualTo(StoreInstruction), "the saved P is the start of the faulting instruction, so it restarts after the page-in (" + seen + "; " + outcome + ")");
        }
    }
}
