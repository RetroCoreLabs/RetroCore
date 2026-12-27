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
    /// Diagnostic reproduction of the ND-5000 swapper bring-up throws. The octobus harness drives
    /// the real swapper macro-by-macro; each stop is a microword CpuND5000UC gap. This runs the exact
    /// swapper opcodes+operands (from swapper-k01-pseg.asm) STANDALONE on the microword CPU so the
    /// throwing microword (Mpc) can be observed without the full octobus/MMU boot. [2026-07-22]
    /// </summary>
    [TestFixture]
    public class SwapperInstructionDiagTests
    {
        private const uint Program = 0x5000;
        private const int NoopEntry = 130;

        /// <summary>Runs one macro instruction; returns the throw message + Mpc, or "OK".</summary>
        private static string RunOne(string label, byte[] code, uint bReg, uint rReg)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.P = Program;
            cpu.Regs.B = bReg;
            cpu.Regs.R = rReg;

            // Lay the instruction bytes at Program, followed by NOOP (0x03) terminators.
            for (uint i = 0; i < code.Length; i++)
            {
                mem.Write(Program + i, 1, code[i]);
            }
            for (uint i = 0; i < 8; i++)
            {
                mem.Write(Program + (uint)code.Length + i, 1, 0x03);
            }

            try
            {
                cpu.StepOneMacroInstruction();   // prime: fetch instruction 1
                cpu.StepOneMacroInstruction();   // retire instruction 1
                return $"[OK    ] {label}";
            }
            catch (Exception ex)
            {
                return $"[THROW ] {label} @Mpc={cpu.State.Mpc} (0o{Convert.ToString(cpu.State.Mpc, 8)}): {ex.Message}";
            }
        }

        /// <summary>Runs a SEQUENCE of macro instructions on ONE CPU (state carries across
        /// boundaries, like the real swapper) and reports the step + Mpc where it throws.</summary>
        [Test]
        [Explicit("diagnostic: reproduces the state-dependent cross-instruction throw")]
        public void Swapper_Sequence_LocateThrow()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.P = Program;
            cpu.Regs.B = 0x1000;
            cpu.Regs.R = 0x2000;

            // move $0x1A,b.24 ; stz b.34 ; comp2 b.34,$REV.  (all in-range local memory operands)
            byte[] code =
            {
                0x1A, 0x1A, 0x45,                         // move $0x1A, b.24
                0x4A, 0x47,                               // stz  b.34
                0x2E, 0x47, 0xCF, 0x2E, 0x56, 0x45, 0x52, // comp2 b.34, $REV.
            };
            for (uint i = 0; i < code.Length; i++) mem.Write(Program + i, 1, code[i]);
            for (uint i = 0; i < 8; i++) mem.Write(Program + (uint)code.Length + i, 1, 0x03);

            try
            {
                cpu.StepOneMacroInstruction();   // prime
                for (int step = 1; step <= 4; step++)
                {
                    cpu.StepOneMacroInstruction();
                    TestContext.Out.WriteLine($"[step {step}] retired OK, P=0x{cpu.Regs.P:X}, Mpc={cpu.State.Mpc}");
                }
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"[THROW ] @Mpc={cpu.State.Mpc} (0o{Convert.ToString(cpu.State.Mpc, 8)}), P=0x{cpu.Regs.P:X}: {ex.Message}");
            }
        }

        /// <summary>
        /// REGRESSION for the INIT B-latch prefetch bug (2026-08-21). The INIT (0xDC) B-latch first
        /// committed B at INIT's DISPATCH - which happens at the terminating G,OOPS of the PRIOR
        /// instruction (that word fetches AND dispatches the next). So an INIT merely PREFETCHED at a
        /// branch target - e.g. a CALL to a page that holds INIT bytes, with no further execution -
        /// corrupted B even though the INIT never ran. The fix DEFERS the commit to the top of the next
        /// Tick, which runs only if INIT's body executes.
        ///
        /// This test reproduces the exact trigger: a CALL to a target loaded with an INIT whose
        /// operand-0 is 0x00010020, and asserts B is UNTOUCHED (0x00010000) because that INIT is only
        /// prefetched, never run. Also keeps the per-microword B trace for diagnosis.
        ///
        /// NOTE: this is a DIFFERENT bug from the corpus sweep's Call_1100 B=0x10020 divergence. That
        /// one is NOT this latch and NOT memory pollution (the sweep clears memory per vector): it is a
        /// prefetch-boundary artifact where the CALL's armed pending-ENTER frame machinery processes
        /// the branch TARGET (which the golden's maxInstr=1 never reaches) - see the memory note
        /// nd5000-sweep-shared-memory-pollution and Trace_Call1100_BRegister_RealSetup. [#51/#50 2026-08-21]
        /// </summary>
        [Test]
        public void Call_ToPrefetchedInit_DoesNotCorruptB()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            // Corpus Call_1100 seed: pc=0x1000, b=0x10000, tos=0x10100 (SRF[10] is the microword TOS home).
            cpu.Regs.P = 0x1000;
            cpu.Regs.B = 0x10000;
            cpu.Regs.Srf[10] = 0x10100;

            // call $4352,$0,$0 = bytes C3 00 00 11 00 00 00 (target 0x00001100, argcount 0).
            byte[] code = { 0xC3, 0x00, 0x00, 0x11, 0x00, 0x00, 0x00 };
            for (uint i = 0; i < code.Length; i++) mem.Write(0x1000 + i, 1, code[i]);
            for (uint i = 0; i < 8; i++) mem.Write(0x1000 + (uint)code.Length + i, 1, 0x03);

            // HYPOTHESIS PROBE: the sweep reuses ONE ArrayMicroMemory across vectors, so the CALL's
            // branch target 0x1100 can hold a prior vector's leftover INIT (0xDC). Lay an INIT there
            // whose operand-0 is exactly 0x00010020, so if the B-latch wrongly fires on the PREFETCH of
            // a never-executed INIT, B lands on 0x00010020 - the exact value the sweep reported.
            mem.Write(0x1100, 1, 0xDC);            // INIT opcode at the branch target
            mem.Write(0x1101, 1, 0x00);
            mem.Write(0x1102, 1, 0x01);
            mem.Write(0x1103, 1, 0x00);
            mem.Write(0x1104, 1, 0x20);            // operand-0 bare inline addr = 0x00010020 (big-endian)

            cpu.StepOneMacroInstruction();   // prime: fetch the CALL
            TestContext.Out.WriteLine($"[after prime] P=0x{cpu.Regs.P:X8} B=0x{cpu.Regs.B:X8} Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)}");

            // Tick the CALL retire one microword at a time; log every B change with its Mpc.
            uint lastB = cpu.Regs.B;
            for (int t = 0; t < 400; t++)
            {
                ushort mpcBefore = (ushort)cpu.State.Mpc;
                try { cpu.Tick(); }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine($"[tick {t}] THROW @Mpc=0o{Convert.ToString(mpcBefore, 8)}: {ex.Message}");
                    break;
                }
                if (cpu.Regs.B != lastB)
                {
                    TestContext.Out.WriteLine($"[tick {t}] B changed 0x{lastB:X8} -> 0x{cpu.Regs.B:X8} at Mpc=0o{Convert.ToString(mpcBefore, 8)} (P=0x{cpu.Regs.P:X8})");
                    lastB = cpu.Regs.B;
                }
                if (cpu.Regs.GoopsFlag == 1 && t > 0)
                {
                    TestContext.Out.WriteLine($"[tick {t}] macro boundary (G,OOPS) reached, P=0x{cpu.Regs.P:X8} B=0x{cpu.Regs.B:X8}");
                    break;
                }
            }
            TestContext.Out.WriteLine($"[final] P=0x{cpu.Regs.P:X8} B=0x{cpu.Regs.B:X8} (corpus golden expects B=0x00010000)");

            // The INIT at the branch target 0x1100 is only PREFETCHED by the CALL's terminating G,OOPS;
            // maxInstructions=1 means its body never executes. The deferred B-latch must therefore NOT
            // commit, so B stays the seeded bottom-of-stack. Before the deferral fix this asserted 0x10020.
            Assert.That(cpu.Regs.B, Is.EqualTo(0x00010000u),
                "a CALL to a target holding an unexecuted (prefetched-only) INIT must NOT corrupt B " +
                "[INIT B-latch prefetch regression, deferred-commit fix 2026-08-21]");
        }

        /// <summary>Dumps the decoded Microword fields for the SET1/SET1F/MOVE words so the
        /// ORCON / OR_ENABLE / Dest / DataType of each can be read directly from the B30 image.</summary>
        [Test]
        [Explicit("diagnostic: decode SET1F path microwords")]
        public void Dump_Set1F_Microwords()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            foreach (int a in new[] { 153, 154, 213, 214, 215, 216 }) // 0o231 MOVE,0o232,0o325 SET1,0o326 SET1F,0o327,0o330
            {
                Microword w = new Microword(cpu.Cs.Hi[a], cpu.Cs.Lo[a]);
                TestContext.Out.WriteLine(
                    $"Mpc={a} (0o{Convert.ToString(a, 8)}): Dest={w.Dest} OrEnable={w.OrEnable} Orcon=0o{Convert.ToString(w.Orcon, 8)} DataType={w.DataType} AOp={w.AOp} Get={w.Get} MemOp={w.MemOp} Adact={w.Adact} AdArti={w.AdArti}");
            }
        }

        [Test]
        [Explicit("diagnostic: reproduces swapper macro throws to locate the failing microword")]
        public void Swapper_FirstInstructions_LocateThrow()
        {
            // b.34 = B + 0x1C ; seed B into the writable Program area so the memory write lands in range.
            uint b = 0x1000;
            uint r = 0x2000;
            // set1 b.34  = 0o115 0o107  (opcode 0x4D, local:S operand 0x47 -> B + 7*4 = B+0x1C)
            TestContext.Out.WriteLine(RunOne("set1 b.34 (0x4D 0x47)", new byte[] { 0x4D, 0x47 }, b, r));
            // stz b.34   = 0o112 0o107  (opcode 0x4A)
            TestContext.Out.WriteLine(RunOne("stz  b.34 (0x4A 0x47)", new byte[] { 0x4A, 0x47 }, b, r));
            // move $32,b.24 = 0o032 0o032 0o105 (opcode 0x1A, const:S 0x1A, local:S 0x45 -> B+0x14)
            TestContext.Out.WriteLine(RunOne("move $0x1A,b.24 (0x1A 0x1A 0x45)", new byte[] { 0x1A, 0x1A, 0x45 }, b, r));
            // comp2 b.34,$REV.  = 0o056 <mem op1> 0o317 <const:W 4 bytes>
            //   opcode 0x2E (W COMP2), op1 = local:S 0x47 (b.34, memory), op2 = const:W 0xCF + 0x5245562E ('REV.')
            //   This mirrors the swapper build-tag compare (op1 absolute mem, op2 constant) using an
            //   in-range local memory operand so the compare hits the same OcaKind path (3 then 2).
            TestContext.Out.WriteLine(RunOne("comp2 b.34,$REV. (0x2E 0x47 0xCF ..)",
                new byte[] { 0x2E, 0x47, 0xCF, 0x2E, 0x56, 0x45, 0x52 }, b, r));
            // comp2 with BOTH operands the swapper's exact forms: op1 absolute:W (0xC4 + addr), op2 const:W.
            // Use an in-range absolute address (0x00006000) so the read lands in the 256K array.
            TestContext.Out.WriteLine(RunOne("comp2 $abs,$REV. (0x2E 0xC4 ..)",
                new byte[] { 0x2E, 0xC4, 0x00, 0x60, 0x00, 0x00, 0xCF, 0x2E, 0x56, 0x45, 0x52 }, b, r));
        }

        /// <summary>
        /// Regression for the swapper's very first instruction: INIT (opcode 0o334 = 0xDC)
        /// whose operand 0 is a BARE 4-byte inline address (no address-code specifier), then
        /// two normal constant operands. Real encoding is 13 bytes:
        ///   DC | &lt;4-byte bottom-of-stack&gt; | CF &lt;4-byte main demand&gt; | CE &lt;2-byte total&gt;
        /// (from swapper-k01-pseg.asm 1000000004: init $1000441124,$44,$17504). Before the
        /// direct-operand fix the microword decoder misread the first inline byte as a 1-byte
        /// const:S and retired INIT after only 4 bytes, desyncing the whole operand stream -
        /// which surfaced 5 instructions later as the phantom "ORD,OP with a constant operand"
        /// throw in F SET1. This asserts INIT now consumes exactly 13 bytes AND sets B from the
        /// inline address (proving the eager DPA / AA,DISP path). In-range addresses so the
        /// stack-frame writes land inside the 256 KB test memory. [2026-07-22]
        ///
        /// Scope: this asserts the OPERAND-DECODE fix - exact 13-byte consumption (P stays in
        /// sync) and that the bare inline address reaches INIT's address arithmetic (EA0/EA1).
        /// It ALSO asserts Regs.B == the bottom-of-stack: the microword INIT now lands the
        /// bottom-of-stack in B via the eager-DPA latch in FetchAndDispatch (opcode 0xDC), the
        /// missing stack-base write that left the booted swapper's stack in the mailbox page and
        /// killed it with SWPFATAL "13". Before the latch INIT built the frame header but never
        /// wrote Regs.B; the functional CpuND500 Init.cs always did. [B-latch fix 2026-08-21]
        /// </summary>
        [Test]
        public void Init_ConsumesInlineAddressOperand_NoDesync()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.P = Program;

            // INIT bottomOfStack=0x1000, mainDemand=0x40, total=0x0800 (main < total, no STO).
            // Same operand SHAPE as the swapper (bare 4-byte addr, CF const:W, CE const:H),
            // just with in-range values.
            byte[] init =
            {
                0xDC,                         // INIT opcode
                0x00, 0x00, 0x10, 0x00,       // operand 0: bare 4-byte address 0x00001000
                0xCF, 0x00, 0x00, 0x00, 0x40, // operand 1: const:W 0x00000040 (main demand)
                0xCE, 0x08, 0x00,             // operand 2: const:H 0x0800 (total demand)
            };
            Assert.That(init.Length, Is.EqualTo(13), "INIT real encoding is 13 bytes");

            for (uint i = 0; i < init.Length; i++) mem.Write(Program + i, 1, init[i]);
            for (uint i = 0; i < 8; i++) mem.Write(Program + (uint)init.Length + i, 1, 0x03); // NOOP terminators

            cpu.StepOneMacroInstruction();   // prime: fetch + eager-decode INIT operand 0
            Assert.DoesNotThrow(() => cpu.StepOneMacroInstruction(), "INIT must retire without a throw");

            // After INIT retires, its terminating G,OOPS has fetched the following NOOP at
            // Program+13 (past INIT's 13 bytes) and advanced P one byte past that opcode.
            Assert.That(cpu.Regs.P, Is.EqualTo(Program + 13u + 1u),
                "INIT must consume exactly 13 bytes (opcode + 4-byte inline addr + CF+4 + CE+2), " +
                "then fetch the next opcode - proving the operand stream stayed in sync");

            // The bare inline bottom-of-stack address must have reached INIT's address
            // arithmetic: 0o654 (CS 655) computes the EA via AA,DISP (= the eager-decoded DPA)
            // and EA1SAVE latches it into the STABLE save register EA1. This proves the eager-DPA
            // path end to end.
            Assert.That(cpu.Regs.Ea[1], Is.EqualTo(0x00001000u),
                "INIT's EA1SAVE must latch the inline bottom-of-stack address (eager DPA -> AA,DISP)");

            // INIT must LAND the bottom-of-stack in the frame-base register B (functional Init.cs:110
            // `regs.B = bottomOfStack`). Without this the booted swapper's stack built in the mailbox
            // page (B stayed 0 -> first ENTS based its frame at [0+8]) and it died with SWPFATAL "13".
            // The B-latch in FetchAndDispatch (opcode 0xDC, eager DPA) supplies the missing write.
            Assert.That(cpu.Regs.B, Is.EqualTo(0x00001000u),
                "INIT must latch the bottom-of-stack into the frame-base register B [B-latch fix 2026-08-21]");

            // FULL FRAME CONTRACT (functional oracle Init.cs STEP 3/4 + line 118). INIT builds the
            // initial stack-frame header at the bottom-of-stack so the FIRST ENTS/CALL can chain off
            // it. These are the exact cells the swapper's first ENTS reads via [B+8]; when B stayed 0
            // the header was still written here at 0x1000 but the ENTS rebased off the mailbox page
            // instead and read garbage -> SWPFATAL "13". Pin the header so a future change that moves
            // or drops these writes is caught immediately, not 12000 ticks downstream in a live boot.
            //   B+0 PREVB = 0 (bottom-of-call-chain sentinel; RET past it traps stack-underflow)
            //   B+4 RETA  = 0 (bottom sentinel)
            //   B+8 SP    = bottom-of-stack + main demand = 0x1000 + 0x40 = 0x1040
            Assert.That(mem.Read(0x00001000u, 4), Is.EqualTo(0x00000000u),
                "INIT: PREVB header cell (B+0) must be the 0 bottom-of-chain sentinel");
            Assert.That(mem.Read(0x00001004u, 4), Is.EqualTo(0x00000000u),
                "INIT: RETA header cell (B+4) must be the 0 bottom sentinel");
            Assert.That(mem.Read(0x00001008u, 4), Is.EqualTo(0x00001040u),
                "INIT: SP header cell (B+8) must be bottom-of-stack + main stack demand (0x1000 + 0x40)");

            // INIT clears L to 0 (oracle Init.cs line 118). L is the macro-visible link register the
            // first ENTS/RET pairs against; leaving it stale would corrupt the very first return.
            Assert.That(cpu.Regs.L, Is.EqualTo(0x00000000u),
                "INIT must clear L to 0 (bottom-of-call-chain)");

            // EA0 is NOT a post-retire equality check. EA1SAVE latches EA0 AND EA1 to 0x1000 at
            // the instant of the save (CS 655), but EA0 is the DAC's TRANSIENT primary output that
            // EVERY subsequent ADACT overwrites (CpuND5000UC ~line 763, "EA1/2/3SAVE also latch EA0"
            // - EA0 is the common output all saves copy FROM, not a stable register). Traced
            // cell-by-cell for this exact INIT (2026-08-04): CS 655 EA0=EA1=0x1000, then the
            // stack-header microwords CS 3733/3734/3735 drive EA0 to 0x1008/0x1004/0x1000 (writes),
            // and CS 3737 leaves EA0=0xBC while EA1 stays 0x1000. So the OLD assertion
            // "Ea[0]==0x1000 after retire" was over-specified and contradicted the traced microcode;
            // the operand-0 address is proven stable by EA1 above. EA1 (the save register) is the
            // correct, stable anchor - EA0's post-retire value is an internal transient.
        }

        /// <summary>
        /// ENTM (0xDF, entry 0o656) shares INIT's operand shape: operand 0 is a bare 4-byte
        /// inline address (O_DIR / AddressingModes.NONE, NO specifier byte). Its entry microword
        /// 0o656 actualizes that operand exactly like INIT@0o654 - AD_ARTI=1 EA1SAVE ADACT AA=2,
        /// then 0o657 does G,OPS to advance the operand cursor. Without the directMask/directSizes
        /// metadata the decoder would misread the first inline byte (0x00) as a 1-byte const:S and
        /// desync the whole operand stream. This asserts ENTM now consumes exactly 13 bytes (P stays
        /// in sync) and that the bare inline address reaches ENTM's address arithmetic via EA1SAVE.
        ///
        /// Scope: OPERAND-DECODE only. Like the INIT test it does NOT assert Regs.B - the microword
        /// ENT/INIT B-write is a separate known microcode-completeness gap unrelated to operand decode.
        /// [2026-07-22]
        /// </summary>
        [Test]
        public void Entm_ConsumesInlineAddressOperand_NoDesync()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.P = Program;

            // Same operand SHAPE as INIT: bare 4-byte addr, CF const:W, CE const:H, in-range values.
            byte[] entm =
            {
                0xDF,                         // ENTM opcode
                0x00, 0x00, 0x10, 0x00,       // operand 0: bare 4-byte address 0x00001000
                0xCF, 0x00, 0x00, 0x00, 0x40, // operand 1: const:W 0x00000040
                0xCE, 0x08, 0x00,             // operand 2: const:H 0x0800
            };
            Assert.That(entm.Length, Is.EqualTo(13), "ENTM test encoding is 13 bytes");

            for (uint i = 0; i < entm.Length; i++) mem.Write(Program + i, 1, entm[i]);
            for (uint i = 0; i < 8; i++) mem.Write(Program + (uint)entm.Length + i, 1, 0x03); // NOOP terminators

            cpu.StepOneMacroInstruction();   // prime: fetch + eager-decode ENTM operand 0
            Assert.DoesNotThrow(() => cpu.StepOneMacroInstruction(), "ENTM must retire without a throw");

            // ENTM consumes exactly its 13 bytes (opcode + 4-byte inline addr + CF+4 + CE+2); P then
            // sits in the NOOP-terminator run, proving the operand stream stayed in sync. Two P values
            // are both valid depending on which path handled ENTM:
            //   Program+14 - the real ENTM microcode retires ENTM itself, its terminating G,OOPS fetches
            //                the following NOOP and advances one byte past it.
            //   Program+15 - Macro frame-op mode: the ENTM stand-in (TryHandleFrameOp) consumes ENTM's
            //                operands at the PRIME fetch (like RET/RETB), so the RETIRE step then runs
            //                the first NOOP and boundary-fetches the next - one byte further along.
            // Either way the 13 ENTM bytes are consumed (a real desync would move P by a non-NOOP
            // amount); the +1 is only which NOOP the single-step boundary landed on. Same convention as
            // Ret_RestoresFrame_ManualLinkage's P range. [ENTM stand-in 2026-08-04]
            Assert.That(cpu.Regs.P, Is.AnyOf(Program + 14u, Program + 15u),
                "ENTM must consume exactly 13 bytes then fetch into the NOOP run - operand stream in sync");

            // NOTE: unlike INIT, this test does NOT assert Regs.Ea[1] == the inline address.
            // ENTM@0o656 does EA1SAVE of operand 0, but ENTM's later microwords reuse the EA
            // registers (ENTM_1@004113 EA3SAVE, ENTM_2@004155 / ENTM_3@004157 EA2SAVE, ...), so
            // by retirement operand 0's address no longer sits in Ea[1]. Observed Ea[1]==0 at
            // retirement - the operand-decode fix is proven by the exact-13-byte P sync above,
            // not by a residual EA value. [2026-07-22]
        }
    }
}
