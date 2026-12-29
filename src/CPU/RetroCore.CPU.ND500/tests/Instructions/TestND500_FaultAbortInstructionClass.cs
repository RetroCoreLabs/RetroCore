//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Regression suite for the "an instruction that faults must ABORT, not finish" bug CLASS.
    ///
    /// On the ND-500 a memory access can page-fault mid-instruction; the fault is dispatched
    /// SYNCHRONOUSLY from inside the access helper (installs the handler PC / parks to the ND-100,
    /// and CLEARS the live trap state). Control returns to the middle of the instruction, which
    /// must NOT carry on and commit results computed from the faulted (garbage) read - and must
    /// above all NOT overwrite the freshly installed handler PC. The fix is the sticky
    /// per-instruction <see cref="CpuND500.InstructionAborted"/> flag (mirrors nd500x
    /// cpu-&gt;instr_aborted), checked after every operand/memory access and before every commit.
    ///
    /// HOW THE FAULT IS ARMED HERE (no page tables needed): with the DATA MMU enabled and the
    /// shadow capability table left all-zero, every DATA access to a non-zero address raises a
    /// Protect Violation (PV, non-ignorable). A <see cref="CountingTrapSink"/> stands in for the
    /// ND-100 trap consumer: RaiseTrap sets InstructionAborted, finds no THA handler, and hands
    /// the trap to the sink (which counts calls and optionally installs a "handler PC"). So:
    ///   - a helper/instruction that STOPS at the first fault calls the sink ONCE;
    ///   - the buggy pre-fix code that keeps accessing calls it MULTIPLE times (one per sub-access),
    ///     which is exactly the double-fault the guard prevents.
    ///
    /// Each test documents the observed PRE-FIX behaviour it locks out.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Traps")]
    public class TestND500_FaultAbortInstructionClass : ND500InstructionTestBase
    {
        // A NON-ZERO data address whose logical segment's shadow capability is zero -> a Protect
        // Violation (not the ignorable Address-Zero condition, which is only for VA 0). Kept inside
        // the 16MB test memory so the restart test can read it back once the MMU is turned off.
        private const uint SEG1 = 0x00004000;

        // Sentinel the sink installs as the "handler PC" a real trap dispatch would install.
        private const uint HANDLER_PC = 0x00007777;

        /// <summary>
        /// Stand-in for the ND-100 trap consumer. Counts how many unhandled traps the CPU raised
        /// during one logical access and (optionally) installs a handler PC the way a real dispatch
        /// would, so a test can prove an instruction did NOT overwrite it.
        /// </summary>
        private sealed class CountingTrapSink : ITrapSink
        {
            private readonly CpuND500 _cpu;
            private readonly uint? _installPc;

            public int Count;
            public ushort LastTrapNumber;

            public CountingTrapSink(CpuND500 cpu, uint? installPc = null)
            {
                _cpu = cpu;
                _installPc = installPc;
            }

            public bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress)
            {
                Count++;
                LastTrapNumber = trapNumber;
                // Model the microcode's TRAP dispatch installing the handler PC. If the faulting
                // instruction later overwrites regs.P, this sentinel is destroyed - which is the bug.
                if (_installPc.HasValue)
                    _cpu.regs.PC = _installPc.Value;
                // RaiseTrap parks the CPU (StopMode.WAIT) before calling us; a real THA handler
                // dispatch does NOT park (it just installs the handler PC and continues), so clear
                // WAIT here to model that path and let the single-instruction test loop terminate.
                _cpu.SetStopMode(_cpu.StopMode & ~RetroCore.CPU.Base.StopMode.WAIT);
                return true;
            }
        }

        private CountingTrapSink ArmDataFault(uint? installPc = null)
        {
            var sink = new CountingTrapSink(cpu, installPc);
            cpu.TrapSink = sink;
            cpu.EnableDataMMU();   // data accesses now translate; shadow caps are all zero -> PV
            return sink;
        }

        // ============================================================
        // (a) page-straddling 16/32-bit access faulting on the 2nd page
        // ============================================================

        [Test]
        [Description("A page-straddling 32-bit read must STOP at the first faulting byte, not read all four (pre-fix: 4 dispatches = the double fault)")]
        public void ReadVirtualMemory32_PageStraddle_StopsAtFirstFault()
        {
            var sink = ArmDataFault();

            // 0x080007FE + 4 bytes crosses the 2KB (0x800) page boundary -> per-byte split loop.
            uint addr = SEG1 + 0x7FE;
            uint v = cpu.ReadVirtualMemory32(addr);

            Assert.That(cpu.InstructionAborted, Is.True, "the fault must have set the sticky abort flag");
            Assert.That(sink.Count, Is.EqualTo(1),
                "the split loop must stop at the FIRST faulting byte; pre-fix it read all 4 (Count==4)");
            Assert.That(v, Is.EqualTo(0u), "the partial result carries only the (zero) faulted first byte");
        }

        [Test]
        [Description("A page-straddling 16-bit read must stop at the first faulting byte (pre-fix: 2 dispatches)")]
        public void ReadVirtualMemory16_PageStraddle_StopsAtFirstFault()
        {
            var sink = ArmDataFault();

            uint addr = SEG1 + 0x7FF; // 0x7FF + 2 crosses the 0x800 boundary
            ushort v = cpu.ReadVirtualMemory16(addr);

            Assert.That(cpu.InstructionAborted, Is.True);
            Assert.That(sink.Count, Is.EqualTo(1),
                "the 16-bit split must stop at the first faulting byte; pre-fix Count==2");
        }

        [Test]
        [Description("A page-straddling 32-bit WRITE must stop at the first faulting byte (pre-fix: 4 dispatches)")]
        public void WriteVirtualMemory32_PageStraddle_StopsAtFirstFault()
        {
            var sink = ArmDataFault();

            uint addr = SEG1 + 0x7FE;
            cpu.WriteVirtualMemory32(addr, 0xDEADBEEF);

            Assert.That(cpu.InstructionAborted, Is.True);
            Assert.That(sink.Count, Is.EqualTo(1),
                "the 32-bit write split must stop at the first faulting byte; pre-fix Count==4");
        }

        // ============================================================
        // (b) 64-bit access faulting on the 2nd half
        // ============================================================

        [Test]
        [Description("ReadVirtualMemory64 must stop after the first (high) 32-bit half faults, not issue the second (pre-fix pair-of-32 idiom: 2 dispatches)")]
        public void ReadVirtualMemory64_FaultOnFirstHalf_DoesNotIssueSecond()
        {
            var sink = ArmDataFault();

            // Aligned, non-straddling: each half is a single 32-bit access; the FIRST faults.
            ulong v = cpu.ReadVirtualMemory64(SEG1);

            Assert.That(cpu.InstructionAborted, Is.True);
            Assert.That(sink.Count, Is.EqualTo(1),
                "the 64-bit read must not issue the low half after the high half faulted; pre-fix Count==2");
            Assert.That(v, Is.EqualTo(0ul));
        }

        [Test]
        [Description("WriteVirtualMemory64 must stop after the first (high) half faults (pre-fix: 2 dispatches)")]
        public void WriteVirtualMemory64_FaultOnFirstHalf_DoesNotIssueSecond()
        {
            var sink = ArmDataFault();

            cpu.WriteVirtualMemory64(SEG1, 0x1122334455667788ul);

            Assert.That(cpu.InstructionAborted, Is.True);
            Assert.That(sink.Count, Is.EqualTo(1),
                "the 64-bit write must not issue the low half after the high half faulted; pre-fix Count==2");
        }

        // ============================================================
        // Restart-safety: after "pagein", the access completes identically
        // ============================================================

        [Test]
        [Description("After a fault, paging the region in and re-executing the access must complete and read the intended bytes")]
        public void FaultingAccess_RestartsAndCompletesIdentically()
        {
            var sink = ArmDataFault();

            uint addr = SEG1 + 0x7FE;
            uint faulted = cpu.ReadVirtualMemory32(addr);
            Assert.That(sink.Count, Is.EqualTo(1), "faulted at the first byte");
            Assert.That(faulted, Is.EqualTo(0u));

            // "Page in": make the region present (identity map) and lay down the real value.
            cpu.DisableDataMMU();
            WriteWord(addr, 0xCAFEF00D);

            uint restarted = cpu.ReadVirtualMemory32(addr);
            Assert.That(restarted, Is.EqualTo(0xCAFEF00Du),
                "the re-executed access must read the paged-in bytes in full");
            Assert.That(sink.Count, Is.EqualTo(1), "no new fault on the restarted, now-mapped access");
        }

        // ============================================================
        // JUMPG: a faulting target read must NOT overwrite the handler PC
        // ============================================================

        [Test]
        [Description("JUMPG whose target operand read page-faults must NOT overwrite the installed handler PC with the garbage target (the ND-500 self-hosting bug)")]
        public void Jumpg_FaultingTargetRead_DoesNotOverwriteHandlerPc()
        {
            // The sink models trap dispatch INSTALLING a handler PC (HANDLER_PC). Program MMU stays
            // OFF so the JUMPG at TEST_CODE_ADDRESS fetches physically; DATA MMU is ON so the
            // operand read (target address at B+0) faults.
            var sink = ArmDataFault(installPc: HANDLER_PC);

            // "jumpg b.0" reads the absolute target from data memory at B+0. Point B into the
            // faulting segment so that read page-faults.
            regs.B = SEG1;

            var asm = ND500Assembler.AssembleSingleStatement("jumpg b.0");
            Assert.That(asm.Success, Is.True, $"assemble failed: {string.Join("; ", asm.Errors)}");
            WriteInstruction(TEST_CODE_ADDRESS, asm.Bytes);

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.That(cpu.InstructionAborted, Is.True, "the faulting operand read must set the abort flag");
            Assert.That(sink.Count, Is.EqualTo(1), "exactly one trap dispatched");
            // THE ASSERTION: the handler PC the dispatch installed must survive. Pre-fix, JUMPG ran
            // `regs.P = <garbage target>` unconditionally and clobbered it (regs.P became 0).
            Assert.That(regs.P, Is.EqualTo(HANDLER_PC),
                "JUMPG must NOT overwrite the installed handler PC after a faulting target read");
        }

        // ============================================================
        // Positive control: with NO fault, JUMPG still jumps normally
        // ============================================================

        [Test]
        [Description("Control: with the target readable (no fault), JUMPG commits the jump as normal")]
        public void Jumpg_NoFault_JumpsNormally()
        {
            // No MMU, no sink: a plain successful JUMPG.
            regs.B = TEST_DATA_ADDRESS;
            WriteWord(TEST_DATA_ADDRESS, 0x00003456); // target address at B+0

            var asm = ND500Assembler.AssembleSingleStatement("jumpg b.0");
            Assert.That(asm.Success, Is.True, $"assemble failed: {string.Join("; ", asm.Errors)}");
            WriteInstruction(TEST_CODE_ADDRESS, asm.Bytes);

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.That(cpu.InstructionAborted, Is.False, "no fault -> not aborted");
            Assert.That(regs.P, Is.EqualTo(0x00003456u), "JUMPG must jump to the target read from memory");
        }
    }
}
