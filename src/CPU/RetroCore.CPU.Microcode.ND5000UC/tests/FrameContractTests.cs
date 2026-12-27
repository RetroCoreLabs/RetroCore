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
    /// FRAME-INSTRUCTION CONTRACT tests (2026-08-21). Every frame-op bug this session was the same
    /// shape: a MULTI-PART documented contract where ONE part was missing, hidden because the test
    /// only checked a SUBSET of the outputs. This suite asserts the FULL documented contract of each
    /// frame instruction on the microword CpuND5000UC - seed every input the manual names, assert every
    /// output it names. The contracts are transcribed from the ND-500 Reference Manual ch.13 via the
    /// functional core's instruction files (Emulated.HW\...\Instructions\CALL\{Ents,Entm,...}.cs and
    /// \CONTROL\Init.cs), which cite the Ref sections.
    ///
    /// Tests that assert a contract the microword DOES honour are regression locks. Tests that assert
    /// a contract the microword does NOT yet honour (the StackOverflow trap; ENTM's TOS) are marked
    /// [Explicit] KNOWN-GAP detectors - they document the gap and are the bug-finder; flip them to
    /// [Test] (green) as the microword gains the behaviour. See the method note
    /// method-full-contract-testing. [full-contract testing 2026-08-21]
    /// </summary>
    [TestFixture]
    public class FrameContractTests
    {
        private const int NoopEntry = 130;

        /// <summary>Builds a microword CpuND5000UC with the real B30 store loaded and a 256 KB RAM,
        /// primed at the NoopEntry prologue exactly like the corpus sweep's SetupPrimedCpu.</summary>
        private static CpuND5000UC NewCpu(out ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            return cpu;
        }

        /// <summary>Lays instruction bytes at pc followed by NOOP (0x03) terminators.</summary>
        private static void LayCode(ArrayMicroMemory mem, uint pc, byte[] code)
        {
            for (uint i = 0; i < code.Length; i++) mem.Write(pc + i, 1, code[i]);
            for (uint i = 0; i < 8; i++) mem.Write(pc + (uint)code.Length + i, 1, 0x03);
        }

        /// <summary>
        /// ENTS full frame-build contract (Ref 13.10, functional Ents.cs). Models the passing corpus
        /// vector ENTS_StackDemand_0x20: oldB=0x10000, TOS=0x20000, [oldB+8]=0x10200 (=newB via the old
        /// SP), a 0-arg CALL context (PendingCallReturn=0x5000), demand=0x20. Asserts EVERY documented
        /// output: newB from old SP, PREVB=oldB, RETA=ret, SP=newB+demand, AUX=0, N=argCount, B=newB,
        /// L=ret. This is the regression lock that would have caught "INIT forgot B" applied to ENTS.
        /// </summary>
        [Test]
        public void Ents_FullFrameContract()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, oldB = 0x10000, newB = 0x10200, ret = 0x5000, tos = 0x20000, demand = 0x20;

            cpu.Regs.P = pc;
            cpu.Regs.B = oldB;
            cpu.Regs.Srf[10] = tos;                 // TOS home on the microword (SRF[10])
            cpu.Regs.PendingCallReturn = ret;       // a 0-arg CALL preceded this ENTS
            cpu.Regs.PendingCallArgCount = 0;
            mem.Write(oldB + 8, 4, newB);           // old SP -> becomes newB

            // ents $32  = 0xB8 0xCD 0x20 (opcode 0xB8, const stack-demand 0x20)
            LayCode(mem, pc, new byte[] { 0xB8, 0xCD, 0x20 });

            cpu.StepOneMacroInstruction();  // prime: fetch ENTS
            cpu.StepOneMacroInstruction();  // retire ENTS

            // ---- assert the FULL documented contract ----
            Assert.That(cpu.Regs.B, Is.EqualTo(newB), "ENTS: B := old B.SP (new frame base)");
            Assert.That(cpu.Regs.L, Is.EqualTo(ret), "ENTS: L := return address (terminal-microword effect)");
            Assert.That(mem.Read(newB + 0, 4), Is.EqualTo(oldB), "ENTS: PREVB (newB+0) := old B");
            Assert.That(mem.Read(newB + 4, 4), Is.EqualTo(ret), "ENTS: RETA (newB+4) := return address");
            Assert.That(mem.Read(newB + 8, 4), Is.EqualTo(newB + demand), "ENTS: SP (newB+8) := newB + stack demand");
            Assert.That(mem.Read(newB + 12, 4), Is.EqualTo(0u), "ENTS: AUX (newB+12) := 0");
            Assert.That(mem.Read(newB + 16, 4), Is.EqualTo(0u), "ENTS: N (newB+16) := argument count (0 here)");
        }

        /// <summary>
        /// KNOWN GAP (Ref 13.10 trap condition): ENTS must raise StackOverflow (STO) when
        /// newB + demand >= TOS. The functional Ents.cs does; the microword stand-in does NOT model it
        /// (surfaced as the ents_documented_StackOverflow trap-miss in the corpus sweep). This test
        /// seeds an overflowing frame (TOS just below newB+demand) and asserts the STO condition is
        /// signalled. [Explicit] until the microword models the STO trap - flip to [Test] when it does.
        ///
        /// WHY THIS IS STILL BLOCKED (2026-08-21, do NOT just "add the gate"): the sweep replays the
        /// microword with SRF[10] (its TOS home) = 0 on every vector that does not carry an explicit
        /// "tos" property (~12 of 40082 do). A gate keyed on "newB+demand >= TOS" would therefore fire
        /// on EVERY unseeded ENTS vector (anything >= 0), take the early-return-no-frame path, and
        /// diverge B/L/RAM from the golden - which built the frame because its functional TOS was seeded
        /// high. So the STO trap cannot enter the microword shortcut until the corpus emits the
        /// per-vector TOS the golden used AND the sweep seeds SRF[10] to match (P6.4 Layer-1 full-state
        /// oracle). A "skip STO when SRF[10]==0" guard is a plausible-WRONG hack (TOS=0 is a legitimate
        /// limit on the real chip) and is rejected. This isolated test DOES seed SRF[10] (line below),
        /// so it is the right home to validate the gate once the sweep can carry TOS.
        /// </summary>
        [Test]
        [Explicit("KNOWN GAP: microword ENTS does not model the StackOverflow (STO) trap yet (Ref 13.10)")]
        public void Ents_StackOverflow_Trap_KnownGap()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, oldB = 0x10000, newB = 0x10200, ret = 0x5000;
            uint tos = newB + 0x10;                 // TOS below newB+demand(0x40) => overflow

            cpu.Regs.P = pc;
            cpu.Regs.B = oldB;
            cpu.Regs.Srf[10] = tos;
            cpu.Regs.PendingCallReturn = ret;
            cpu.Regs.PendingCallArgCount = 0;
            mem.Write(oldB + 8, 4, newB);
            LayCode(mem, pc, new byte[] { 0xB8, 0xCD, 0x40 });

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            // The STO status bit is macrostatus bit for stack overflow; the corpus checks mask 0x8000000.
            Assert.That((cpu.Regs.MicSts & 0x8000000u), Is.Not.EqualTo(0u),
                "ENTS must raise the StackOverflow (STO) status when newB+demand >= TOS (Ref 13.10)");
        }

        /// <summary>
        /// ENTM full frame-build contract (Ref 13.10, functional Entm.cs). Models the corpus vector
        /// ENTM_MainDemand_0x100_Total_0x1000: entm $0x20000,$0x100,$0x1000 preceded by a 0-arg CALL,
        /// oldB=0x10000, old SP [oldB+8]=0x10200. newB = bottom-of-stack (operand 0). Asserts the frame
        /// header the microword DOES build: B=newB, PREVB=oldB, RETA=ret, SP=bottom+main, AUX=0, N=0,
        /// L=ret. (TOS is a separate known gap - see Entm_SetsTos_KnownGap.)
        /// </summary>
        [Test]
        public void Entm_FullFrameContract()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, oldB = 0x10000, oldSP = 0x10200, ret = 0x5000;
            const uint bottom = 0x20000, main = 0x100;

            cpu.Regs.P = pc;
            cpu.Regs.B = oldB;
            cpu.Regs.PendingCallReturn = ret;
            cpu.Regs.PendingCallArgCount = 0;
            mem.Write(oldB + 8, 4, oldSP);          // old SP (ENTM saves old TOS here)

            // entm $0x20000,$0x100,$0x1000 = DF | 00 02 00 00 | CE 01 00 | CE 10 00
            LayCode(mem, pc, new byte[] { 0xDF, 0x00, 0x02, 0x00, 0x00, 0xCE, 0x01, 0x00, 0xCE, 0x10, 0x00 });

            cpu.StepOneMacroInstruction();  // prime
            cpu.StepOneMacroInstruction();  // retire ENTM

            Assert.That(cpu.Regs.B, Is.EqualTo(bottom), "ENTM: B := bottom-of-stack (operand 0)");
            Assert.That(cpu.Regs.L, Is.EqualTo(ret), "ENTM: L := return address");
            Assert.That(mem.Read(bottom + 0, 4), Is.EqualTo(oldB), "ENTM: PREVB (newB+0) := old B");
            Assert.That(mem.Read(bottom + 4, 4), Is.EqualTo(ret), "ENTM: RETA (newB+4) := return address");
            Assert.That(mem.Read(bottom + 8, 4), Is.EqualTo(bottom + main), "ENTM: SP (newB+8) := bottom + main demand");
            Assert.That(mem.Read(bottom + 12, 4), Is.EqualTo(0u), "ENTM: AUX (newB+12) := 0");
            Assert.That(mem.Read(bottom + 16, 4), Is.EqualTo(0u), "ENTM: N (newB+16) := argument count (0 here)");
        }

        /// <summary>
        /// ENTM sets the new stack limit TOS := bottom + total demand (= 0x21000 for this vector),
        /// Ref 13.10 ("&lt;&lt;bottom of stack&gt;&gt; + &lt;total stack demand&gt; -> TOS"). The microword has no
        /// dedicated TOS register; its TOS home is SRF[10] (the same cell the sweep seeds/reads). This
        /// was a KNOWN GAP until 2026-08-21 (surfaced as TOS=00021000!=00000000 in the corpus sweep);
        /// the ENTM stand-in now writes SRF[10], which strictly improves oracle alignment because the
        /// functional golden already carries this value. [full-contract testing 2026-08-21]
        /// </summary>
        [Test]
        public void Entm_SetsTos_Contract()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, oldB = 0x10000, oldSP = 0x10200, ret = 0x5000;
            const uint bottom = 0x20000, total = 0x1000, expectedTos = bottom + total; // 0x21000

            cpu.Regs.P = pc;
            cpu.Regs.B = oldB;
            cpu.Regs.PendingCallReturn = ret;
            cpu.Regs.PendingCallArgCount = 0;
            mem.Write(oldB + 8, 4, oldSP);
            LayCode(mem, pc, new byte[] { 0xDF, 0x00, 0x02, 0x00, 0x00, 0xCE, 0x01, 0x00, 0xCE, 0x10, 0x00 });

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            // TOS home on the microword is SRF[10] (matching the sweep's seed/read convention).
            Assert.That(cpu.Regs.Srf[10], Is.EqualTo(expectedTos),
                "ENTM must set TOS := bottom + total demand (Ref 13.10); microword has no TOS register yet");
        }

        // ---- RET family (Ref 13.11) : the frame TEARDOWN half of the lifecycle ----
        // Seeds a frame at B whose PREVB=0x10100 and RETA=0x2000 (the passing corpus ret_To2000 shape),
        // lays a NOOP at the return target so the post-RET prefetch does not throw, then asserts the
        // documented teardown. RET clears K, RETK sets K, IFKRET keeps K set and is CONDITIONAL on it.

        private static void SeedReturnFrame(CpuND5000UC cpu, ArrayMicroMemory mem, uint pc, uint b, uint prevB, uint reta)
        {
            cpu.Regs.P = pc;
            cpu.Regs.B = b;
            mem.Write(b + 0, 4, prevB);   // PREVB
            mem.Write(b + 4, 4, reta);    // RETA
            mem.Write(reta, 1, 0x03);     // NOOP at the return target so the prefetch is clean
            mem.Write(reta + 1, 1, 0x03);
        }

        [Test]
        public void Ret_FullContract()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, b = 0x10000, prevB = 0x10100, reta = 0x2000;
            SeedReturnFrame(cpu, mem, pc, b, prevB, reta);
            cpu.Regs.K = 1;                       // RET must CLEAR it regardless of the initial value
            LayCode(mem, pc, new byte[] { 0x80 }); // RET

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            Assert.That(cpu.Regs.B, Is.EqualTo(prevB), "RET: B := PREVB (caller frame restored)");
            Assert.That(cpu.Regs.L, Is.EqualTo(reta), "RET: L := RETA (return address)");
            Assert.That(cpu.Regs.K, Is.EqualTo(0), "RET clears the K flag (Ref 13.11)");
        }

        [Test]
        public void Retk_FullContract()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, b = 0x10000, prevB = 0x10100, reta = 0x2000;
            SeedReturnFrame(cpu, mem, pc, b, prevB, reta);
            cpu.Regs.K = 0;                        // RETK must SET it
            LayCode(mem, pc, new byte[] { 0x81 }); // RETK

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            Assert.That(cpu.Regs.B, Is.EqualTo(prevB), "RETK: B := PREVB (same restore as RET)");
            Assert.That(cpu.Regs.L, Is.EqualTo(reta), "RETK: L := RETA");
            Assert.That(cpu.Regs.K, Is.EqualTo(1), "RETK SETS the K flag (Ref 13.11)");
        }

        [Test]
        public void Retd_FullContract()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, b = 0x10000, l = 0x2000;
            cpu.Regs.P = pc;
            cpu.Regs.B = b;
            cpu.Regs.L = l;                        // RETD returns via L (leaf, no frame)
            mem.Write(l, 1, 0x03);                 // NOOP at the return target
            mem.Write(l + 1, 1, 0x03);
            LayCode(mem, pc, new byte[] { 0x82 }); // RETD

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            // RETD is the leaf return: P := L, B UNCHANGED, no frame memory touched (Ref 13.11 / Retd.cs).
            Assert.That(cpu.Regs.B, Is.EqualTo(b), "RETD: B is UNCHANGED (leaf return, no frame)");
        }

        /// <summary>
        /// RETB block-return contract (Ref 3.3, functional Retb.cs; microword CpuND5000UC.cs case 0xFE1C).
        /// RETB does the SAME return linkage as RET - PREVB=[B+0], RETA=[B+4], then B:=PREVB, P:=RETA:=L -
        /// and clears K. It additionally frees the ENTB buddy block (a heap side effect the stand-in does
        /// not model; not architecturally visible in B/L/P/K). Two-byte opcode 0xFE1C =&gt; bytes {0xFE,0x1C}
        /// (FetchAndDispatch packs b0&lt;&lt;8 | next). Locks the block-return linkage + K polarity. [P6.3 2026-08-21]
        /// </summary>
        [Test]
        public void Retb_FullContract()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, b = 0x10000, prevB = 0x10100, reta = 0x2000;
            SeedReturnFrame(cpu, mem, pc, b, prevB, reta);
            cpu.Regs.K = 1;                              // RETB must CLEAR K regardless of the initial value
            LayCode(mem, pc, new byte[] { 0xFE, 0x1C }); // RETB (two-byte opcode 0xFE1C)

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            Assert.That(cpu.Regs.B, Is.EqualTo(prevB), "RETB: B := PREVB (same linkage as RET)");
            Assert.That(cpu.Regs.L, Is.EqualTo(reta), "RETB: L := RETA (return address)");
            Assert.That(cpu.Regs.K, Is.EqualTo(0), "RETB clears the K flag (Ref 3.3)");
        }

        /// <summary>
        /// RETBK block-return contract (Ref 3.3, functional Retbk.cs; microword CpuND5000UC.cs case 0xFE1D).
        /// Identical linkage to RETB (B:=PREVB, L:=RETA) EXCEPT it SETS K instead of clearing it - the same
        /// RET-vs-RETK polarity split, one level down for buddy blocks. Two-byte opcode 0xFE1D. [P6.3 2026-08-21]
        /// </summary>
        [Test]
        public void Retbk_FullContract()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, b = 0x10000, prevB = 0x10100, reta = 0x2000;
            SeedReturnFrame(cpu, mem, pc, b, prevB, reta);
            cpu.Regs.K = 0;                              // RETBK must SET K
            LayCode(mem, pc, new byte[] { 0xFE, 0x1D }); // RETBK (two-byte opcode 0xFE1D)

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            Assert.That(cpu.Regs.B, Is.EqualTo(prevB), "RETBK: B := PREVB (same restore as RETB)");
            Assert.That(cpu.Regs.L, Is.EqualTo(reta), "RETBK: L := RETA");
            Assert.That(cpu.Regs.K, Is.EqualTo(1), "RETBK SETS the K flag (Ref 3.3)");
        }

        [Test]
        public void Ifkret_KeySet_TakesReturn()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, b = 0x10000, prevB = 0x10100, reta = 0x2000;
            SeedReturnFrame(cpu, mem, pc, b, prevB, reta);
            cpu.Regs.K = 1;                        // K set -> IFKRET takes the return
            LayCode(mem, pc, new byte[] { 0x9D }); // IFKRET

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            Assert.That(cpu.Regs.B, Is.EqualTo(prevB), "IFKRET (K set): B := PREVB (return taken)");
            Assert.That(cpu.Regs.L, Is.EqualTo(reta), "IFKRET (K set): L := RETA");
            Assert.That(cpu.Regs.K, Is.EqualTo(1), "IFKRET keeps K set on the taken return (Ref 13.11)");
        }

        [Test]
        public void Ifkret_KeyClear_NoReturn()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, b = 0x10000, prevB = 0x10100, reta = 0x2000;
            SeedReturnFrame(cpu, mem, pc, b, prevB, reta);
            cpu.Regs.K = 0;                        // K clear -> IFKRET does NOT return
            LayCode(mem, pc, new byte[] { 0x9D }); // IFKRET

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            // K clear: no return, B unchanged. This is the exact case the sweep's K-seeding gap hid -
            // when K was never seeded, EVERY Ifkret looked like this (no return) even when it should
            // have returned. Locking both polarities makes that seeding bug impossible to reintroduce.
            Assert.That(cpu.Regs.B, Is.EqualTo(b), "IFKRET (K clear): no return, B unchanged");
        }

        /// <summary>
        /// ENTSN arg-CAP contract (Ref 13.10, functional Entsn.cs): B.N := min(actual args, max args),
        /// and only the first N argument addresses are copied. This is ENTSN's whole reason to exist
        /// vs ENTS. Seeds a 5-arg CALL context and ENTSN max=3, then asserts N==3 and the 3 kept arg
        /// addresses. If the microword copies all 5 (no cap), this fails and has FOUND that gap.
        /// </summary>
        [Test]
        public void Entsn_ArgCap_Contract()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, oldB = 0x10000, newB = 0x10200, ret = 0x5000, tos = 0x20000, maxArgs = 3;

            cpu.Regs.P = pc;
            cpu.Regs.B = oldB;
            cpu.Regs.Srf[10] = tos;
            cpu.Regs.PendingCallReturn = ret;
            cpu.Regs.PendingCallArgCount = 5;                 // caller passed 5, ENTSN caps to 3
            for (uint i = 0; i < 5; i++) cpu.Regs.PendingCallArgAddresses[i] = 0x1000 + i;
            mem.Write(oldB + 8, 4, newB);

            // entsn $0x20,$3 = BA CD 20 03
            LayCode(mem, pc, new byte[] { 0xBA, 0xCD, 0x20, 0x03 });

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            Assert.That(cpu.Regs.B, Is.EqualTo(newB), "ENTSN: B := old B.SP");
            Assert.That(mem.Read(newB + 16, 4), Is.EqualTo(maxArgs),
                "ENTSN: B.N := min(actual=5, max=3) = 3 (the arg cap - the point of ENTSN)");
            Assert.That(mem.Read(newB + 20, 4), Is.EqualTo(0x1000u), "ENTSN: arg[0] address copied");
            Assert.That(mem.Read(newB + 24, 4), Is.EqualTo(0x1001u), "ENTSN: arg[1] address copied");
            Assert.That(mem.Read(newB + 28, 4), Is.EqualTo(0x1002u), "ENTSN: arg[2] address copied");
        }

        /// <summary>
        /// CALL contract (Ref 13, functional Call.cs / RouteCallSubroutine): a bare CALL saves the
        /// return address into L, arms the following ENTER's frame-build (PendingCallReturn), and jumps
        /// to the target - it MUST NOT touch B (the callee's ENTER builds the frame). Locks the exact
        /// invariant behind this session's Call_1100 false-divergence adjudication: B stays put. A NOOP
        /// at the target keeps the post-jump prefetch clean.
        /// </summary>
        [Test]
        public void Call_LeavesBUnchanged_ArmsReturn()
        {
            CpuND5000UC cpu = NewCpu(out ArrayMicroMemory mem);
            const uint pc = 0x1000, b = 0x10000, target = 0x2000;

            cpu.Regs.P = pc;
            cpu.Regs.B = b;
            mem.Write(target, 1, 0x03);            // NOOP at the CALL target
            mem.Write(target + 1, 1, 0x03);

            // call $0x2000,$0 = C3 | 00 00 20 00 | 00 00  (target 0x2000, argcount 0)
            LayCode(mem, pc, new byte[] { 0xC3, 0x00, 0x00, 0x20, 0x00, 0x00, 0x00 });

            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            Assert.That(cpu.Regs.B, Is.EqualTo(b),
                "CALL must NOT change B (the callee's ENTER builds the frame) - the Call_1100 invariant");
            Assert.That(cpu.Regs.L, Is.Not.EqualTo(0u), "CALL saves a return address into L");
        }
    }
}
