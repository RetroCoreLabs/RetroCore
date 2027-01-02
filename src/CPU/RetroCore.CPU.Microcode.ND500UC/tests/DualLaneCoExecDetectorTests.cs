//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The DUAL-LANE CO-EXECUTION DETECTOR: a differential harness that runs a
    /// WHOLE nested-call SEQUENCE (not a single instruction from a clean state)
    /// on both the functional answer key and the microword engine, and reports
    /// the first place the two lanes disagree.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b>: the CALL/ENTS/RET oracles in
    /// <see cref="CallFrameFamilyOracleTests"/> test one call from a clean
    /// state, and they all pass. But the microword loader diverges from the
    /// functional lane only when a call is made from INSIDE an already-entered
    /// frame, with tightly-packed frames - a STATEFUL handshake bug the
    /// clean-state unit oracles structurally cannot reach. The loader's own
    /// shape was: a CALL enters an outer frame at 0xB001D319, then a 6-argument
    /// CALL at 0xB001D34D is made from inside that frame to the ENTS at
    /// 0xB001DD6F, where the microword engine pushed TWO frames where the
    /// functional lane pushed one.</para>
    /// <para><b>The reproduction</b>: <see cref="NestedCallProgram"/> assembles
    /// exactly that shape - an outer <c>CALL -&gt; ENTS</c>, then an inner
    /// <c>CALL(argCount) -&gt; ENTS</c> from inside the outer callee's frame,
    /// with the SP chain seeded so the frames pack tightly like the loader's
    /// 0x74 / 0x64 gaps. Because the generator emits the program itself, the
    /// exact functional-instruction and microword-completion counts are known
    /// by construction (no decode accounting needed): each CALL contributes
    /// ZERO PRF,EOP completions (002347B dispatches the target ENTS with
    /// PRF,PCONT), every other instruction contributes one.</para>
    /// <para><b>The signal</b>: after both RETs unwind the frames, B must return
    /// to the outermost seed. If the microword engine over-pushes a frame, the
    /// PREVB chain is corrupted and the final B differs -
    /// <see cref="OracleRunner.RunBoth"/> compares B, L and P and reports it as a
    /// DIVERGE. The sentinel cell (a third frame base the SP chain points at)
    /// catches an over-push directly.</para>
    /// </remarks>
    [TestFixture]
    public sealed class DualLaneCoExecDetectorTests
    {
        private const uint Program = OracleRunner.Program;      // 0x5000
        private const uint OuterCallee = 0x5080;                // outer ENTS entry
        private const uint InnerCallee = 0x5100;                // inner ENTS entry
        private const uint Tos = 0xF000;                        // stack limit (AM#7)

        // The seeded stack-pointer chain. Frame bases pack tightly, mirroring
        // the loader's measured 0x74 (outer) and 0x64 (inner) gaps.
        private const uint B0 = 0x6000;                         // outermost frame base (seed)
        private const uint OuterFrame = 0x6074;                 // outer ENTS newB = mem32[B0+8]
        private const uint InnerFrame = 0x60D8;                 // inner ENTS newB = mem32[OuterFrame+8]
        private const uint Sentinel = 0x9000;                   // a THIRD push would land here

        /// <summary>
        /// Assembles the two-level nested-call program and reports the exact
        /// engine step counts (correct by construction).
        /// </summary>
        /// <param name="argCount">Argument count of the INNER call (0-31).</param>
        /// <param name="innerArgs">The inner call's argument specifier bytes;
        /// its length must equal <paramref name="argCount"/>.</param>
        /// <param name="funcInstr">Functional macro instructions executed.</param>
        /// <param name="microCompletions">Microword PRF,EOP completions.</param>
        /// <returns>The program bytes based at <see cref="Program"/>.</returns>
        private static byte[] NestedCallProgram(byte argCount, byte[] innerArgs,
            out int funcInstr, out int microCompletions)
        {
            // Default inner callee: ENTS 24 / W1 := 7 / RET (three completing
            // instructions, no CALL inside).
            byte[] defaultCallee = { 0xB8, 0x18, 0x0C, 0x07, 0x80 };
            return NestedCallProgram(argCount, innerArgs, defaultCallee, out funcInstr, out microCompletions);
        }

        /// <summary>
        /// Assembles the two-level nested-call program with a caller-supplied
        /// inner-callee body.
        /// </summary>
        /// <param name="argCount">Argument count of the INNER call (0-31).</param>
        /// <param name="innerArgs">The inner call's argument specifier bytes.</param>
        /// <param name="innerCalleeBody">The bytes placed at
        /// <see cref="InnerCallee"/>. It must be EXACTLY three completing
        /// instructions (an ENTS, one middle instruction, a RET) and contain no
        /// CALL, so the fixed step counts below stay correct by construction.</param>
        /// <param name="funcInstr">Functional macro instructions executed.</param>
        /// <param name="microCompletions">Microword PRF,EOP completions.</param>
        /// <returns>The program bytes based at <see cref="Program"/>.</returns>
        private static byte[] NestedCallProgram(byte argCount, byte[] innerArgs, byte[] innerCalleeBody,
            out int funcInstr, out int microCompletions)
        {
            byte[] code = new byte[(int)(InnerCallee - Program) + innerCalleeBody.Length + 4];
            int i = 0;

            // --- outermost CALL (no args) -> OuterCallee ---
            code[i++] = 0xC3;                                   // CALL (303B)
            code[i++] = (byte)(OuterCallee >> 24);
            code[i++] = (byte)(OuterCallee >> 16);
            code[i++] = (byte)(OuterCallee >> 8);
            code[i++] = (byte)(OuterCallee & 0xFF);
            code[i++] = 0x00;                                   // argument count 0
            // return site of the outermost CALL: W2 := 5
            code[i++] = 0x0D;                                  // W2 :=
            code[i++] = 0x05;
            while (i < OuterCallee - Program)
            {
                code[i++] = 0x03;                              // NOOP pad
            }

            // --- outer callee at OuterCallee: ENTS, inner CALL, RET ---
            code[i++] = 0xB8;                                  // ENTS (270B)
            code[i++] = 0x18;                                  // stack demand 24
            code[i++] = 0xC3;                                  // inner CALL (303B)
            code[i++] = (byte)(InnerCallee >> 24);
            code[i++] = (byte)(InnerCallee >> 16);
            code[i++] = (byte)(InnerCallee >> 8);
            code[i++] = (byte)(InnerCallee & 0xFF);
            code[i++] = argCount;                              // inner argument count
            for (int a = 0; a < innerArgs.Length; a++)
            {
                code[i++] = innerArgs[a];
            }
            code[i++] = 0x80;                                  // RET (200B) - outer
            while (i < InnerCallee - Program)
            {
                code[i++] = 0x03;                              // NOOP pad
            }

            // --- inner callee at InnerCallee: caller-supplied body ---
            for (int a = 0; a < innerCalleeBody.Length; a++)
            {
                code[i++] = innerCalleeBody[a];
            }

            // Functional executes, in order: outerCALL, outerENTS, innerCALL,
            // innerENTS, W1:=7, innerRET, outerRET, W2:=5 = 8 instructions.
            // Microword completes each of those EXCEPT the two CALLs (a CALL
            // never runs its own PRF,EOP) = 6 completions.
            funcInstr = 8;
            microCompletions = 6;
            return code;
        }

        /// <summary>Seeds the outermost frame base and stack limit.</summary>
        private static OracleState Seed()
        {
            return new OracleState { B = B0, Tos = Tos };
        }

        /// <summary>
        /// Seeds the tightly-packed SP chain: each frame's SP cell (at base+8)
        /// points at the next frame base, and the innermost points at a
        /// <see cref="Sentinel"/> that only a spurious THIRD push would touch.
        /// </summary>
        private static OracleRunner.MemCell[] ChainSeed()
        {
            return new[]
            {
                new OracleRunner.MemCell(B0 + 8, 4, OuterFrame),
                new OracleRunner.MemCell(OuterFrame + 8, 4, InnerFrame),
                new OracleRunner.MemCell(InnerFrame + 8, 4, Sentinel),
                new OracleRunner.MemCell(Sentinel + 8, 4, 0),        // no fourth base
            };
        }

        /// <summary>
        /// The loader's exact shape - a 6-argument inner call from inside an
        /// outer frame - co-executed on both lanes. This is the regression guard
        /// for the double-frame-push handshake bug: after both RETs, B must
        /// return to the seed on BOTH engines.
        /// </summary>
        [Test]
        public void CoExec_NestedSixArgCall_LoaderShape_LanesAgree()
        {
            byte[] args6 = { 0x5B, 0x4E, 0x4A, 0x4B, 0x4C, 0x4D };  // loader's specifiers
            byte[] code = NestedCallProgram(6, args6, out int funcInstr, out int microCompletions);

            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(InnerFrame + 0, 4, 0),     // inner PREVB (expect OuterFrame)
                new OracleRunner.MemCell(InnerFrame + 4, 4, 0),     // inner RETA
                new OracleRunner.MemCell(Sentinel + 0, 4, 0),       // over-push tell: PREVB written here?
            };

            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), ChainSeed(), check,
                functionalInstructions: funcInstr, microCompletions: microCompletions,
                budgetOverride: 4000);

            Assert.That(r.Outcome, Is.Not.EqualTo(OracleRunner.Outcome.Unsupported),
                "microword engine threw: " + r.UnsupportedReason);
            Assert.That(r.Micro, Is.Not.Null);
            // The detector's verdict: the two lanes must agree end to end. A
            // DIVERGE here IS the reproduction of the loader's double-push.
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "nested 6-arg call diverged (loader double-push reproduced): " + r.Diff);
            Assert.That(r.Micro!.B, Is.EqualTo(B0),
                "final B must unwind to the seed after both RETs");
        }

        /// <summary>
        /// The loader-FAITHFUL callee: the inner ENTS uses the loader's exact
        /// large demand (<c>ENTS $0x64</c> as a 4-byte immediate, not a short
        /// constant) and is followed by the loader's <c>tha=: b.54</c> write -
        /// the two things the plain reproduction omitted. If the double-push is
        /// tied to the large frame or the THA store after a nested enter, this
        /// is where it surfaces (THA is in the compared state).
        /// </summary>
        [Test]
        public void CoExec_NestedSixArgCall_LoaderFaithfulCallee_LanesAgree()
        {
            byte[] args6 = { 0x5B, 0x4E, 0x4A, 0x4B, 0x4C, 0x4D };
            // Inner callee body mirroring the loader at 0xB001DD6F:
            //   b8 cf 00 00 00 64   ENTS $0x64 (4-byte immediate demand = 100)
            //   fd cb 54            tha=: b.54
            //   80                  RET
            byte[] innerCallee = { 0xB8, 0xCF, 0x00, 0x00, 0x00, 0x64, 0xFD, 0xCB, 0x54, 0x80 };
            byte[] code = NestedCallProgram(6, args6, innerCallee, out int funcInstr, out int microCompletions);

            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(InnerFrame + 0, 4, 0),     // inner PREVB
                new OracleRunner.MemCell(Sentinel + 0, 4, 0),       // over-push tell
            };

            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), ChainSeed(), check,
                functionalInstructions: funcInstr, microCompletions: microCompletions,
                budgetOverride: 6000);

            Assert.That(r.Outcome, Is.Not.EqualTo(OracleRunner.Outcome.Unsupported),
                "microword engine threw: " + r.UnsupportedReason);
            Assert.That(r.Micro, Is.Not.Null);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "loader-faithful nested call diverged (double-push reproduced): " + r.Diff);
            Assert.That(r.Micro!.B, Is.EqualTo(B0),
                "final B must unwind to the seed after both RETs");
        }

        // ── Translated (MMU-on) frame chain ──────────────────────────────────
        // The loader runs with DATA PAGING ON; every frame read/write (B+8,
        // PREVB, RETA, SP, the argument EAs) crosses the DIT walker. The
        // untranslated runs above cannot reach that path. Here the whole frame
        // chain lives in ONE logical page of data segment 0 (page 4 -> physical
        // page 16), so a single mapping covers it. Physical = logical + 0x6000.
        private static readonly OracleRunner.MmuPage[] TransMap =
        {
            new OracleRunner.MmuPage(4, 16),        // LA 0x2000-0x27FF -> phys 0x8000-0x87FF
        };

        private const uint LB0 = 4 * 2048 + 0x30;   // outermost frame base   (logical 0x2030)
        private const uint LOuter = LB0 + 0x74;     // outer ENTS newB        (logical 0x20A4)
        private const uint LInner = LOuter + 0x64;  // inner ENTS newB        (logical 0x2108)
        private const uint LSentinel = LInner + 0xF8; // a THIRD push target  (logical 0x2200)
        private const uint LTos = 4 * 2048 + 0x400; // stack limit (AM#7)     (logical 0x2400)

        /// <summary>Translates a logical page-4 data address to the physical
        /// cell the mapping backs it with (physical = logical + 0x6000).</summary>
        private static uint Phys(uint logical)
        {
            return logical + 0x6000;
        }

        /// <summary>
        /// The loader's shape run UNDER MMU TRANSLATION: the frame chain lives in
        /// mapped data-segment-0 pages, so every frame access crosses the DIT
        /// walker exactly as it does in the real loader. This tests the strongest
        /// remaining hypothesis for the double-push - that it is a
        /// translated-memory artifact of the CALL/ENTS reparse handshake, a path
        /// none of the untranslated reproductions above could reach.
        /// </summary>
        [Test]
        public void CoExec_NestedSixArgCall_Translated_LanesAgree()
        {
            byte[] args6 = { 0x5B, 0x4E, 0x4A, 0x4B, 0x4C, 0x4D };
            byte[] innerCallee = { 0xB8, 0xCF, 0x00, 0x00, 0x00, 0x64, 0xFD, 0xCB, 0x54, 0x80 };
            byte[] code = NestedCallProgram(6, args6, innerCallee, out int funcInstr, out int microCompletions);

            // Seed the SP chain as LOGICAL bases (the CPU re-translates each on
            // use); the cells themselves are seeded at the PHYSICAL addresses.
            OracleRunner.MemCell[] seed =
            {
                new OracleRunner.MemCell(Phys(LB0 + 8), 4, LOuter),
                new OracleRunner.MemCell(Phys(LOuter + 8), 4, LInner),
                new OracleRunner.MemCell(Phys(LInner + 8), 4, LSentinel),
                new OracleRunner.MemCell(Phys(LSentinel + 8), 4, 0),
            };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(Phys(LInner + 0), 4, 0),   // inner PREVB (expect LOuter)
                new OracleRunner.MemCell(Phys(LSentinel + 0), 4, 0), // over-push tell
            };

            OracleRunner.Result r = OracleRunner.RunBoth(code,
                new OracleState { B = LB0, Tos = LTos }, seed, check, TransMap,
                functionalInstructions: funcInstr, microCompletions: microCompletions,
                budgetOverride: 12000);

            Assert.That(r.Outcome, Is.Not.EqualTo(OracleRunner.Outcome.Unsupported),
                "microword engine threw: " + r.UnsupportedReason);
            Assert.That(r.Micro, Is.Not.Null);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "translated nested call diverged (double-push reproduced under MMU): " + r.Diff);
            Assert.That(r.Micro!.B, Is.EqualTo(LB0),
                "final B must unwind to the seed after both RETs");
        }

        /// <summary>
        /// Replays the loader's EXACT instruction run-up (0xB001D319..0xB001D34D
        /// verbatim from the linkage-loader PSEG) before the six-argument CALL,
        /// to test whether the double frame push is caused by the residual
        /// prefetch/reparse state that this specific sequence leaves - the one
        /// thing the clean synthetic reproductions above never recreated.
        /// </summary>
        /// <remarks>
        /// <para>The run-up, decoded: <c>D319 ENTS $0x74</c> / <c>D31F tha=: b.45</c>
        /// / <c>D322 tha=: (abs)</c> / <c>D329</c> / <c>D32C</c> / <c>D333</c> /
        /// <c>D335</c> jump -&gt; <c>D348 move</c> / <c>D34D CALL 0xB001DD6F, 6
        /// args</c>. The bytes are copied VERBATIM; only absolute-address operand
        /// VALUES are rebased into the in-range scratch/callee region (a value
        /// rewrite never changes an instruction's decoded length, so the
        /// prefetch/reparse decode sequence is preserved exactly). If the
        /// microword lane enters the callee ENTS twice, B over-pushes into the
        /// sentinel and diverges from the functional lane.</para>
        /// </remarks>
        [Test]
        public void CoExec_LoaderRunUpThenCall_ReparseState()
        {
            // 64 bytes: the run-up D319..D34C (52) + the CALL at D34D (12), copied
            // verbatim from the PSEG (file offset = virtual and 0xFFFFFF).
            byte[] prog =
            {
                // D319: b8 cf 00 00 00 74   ENTS $0x74
                0xB8, 0xCF, 0x00, 0x00, 0x00, 0x74,
                // D31F: fd cb 45            tha=: b.45
                0xFD, 0xCB, 0x45,
                // D322: fd cb c4 <abs>      tha=: (abs, value rebased below)
                0xFD, 0xCB, 0xC4, 0xB0, 0x01, 0x28, 0x3C,
                // D329: fe 24 51
                0xFE, 0x24, 0x51,
                // D32C: fd 20 c5 <4-byte>   (operand value rebased below)
                0xFD, 0x20, 0xC5, 0x14, 0xF4, 0x00, 0x0C,
                // D333: 44 51
                0x44, 0x51,
                // D335: c6 13               jump -> D348 (relative, skips D337..D347)
                0xC6, 0x13,
                // D337..D347 (17 bytes, jumped OVER - never executed)
                0xFD, 0x20, 0xC4, 0xB0, 0x01, 0x28, 0xB8, 0x51, 0x0C, 0x0D,
                0x45, 0xFD, 0x20, 0x51, 0xF5, 0x00, 0x0C,
                // D348: 1a ce 0f 80 5b      move (operand value rebased below)
                0x1A, 0xCE, 0x0F, 0x80, 0x5B,
                // D34D: c3 b0 01 dd 6f 06 <6 args>  CALL 0xB001DD6F, 6 args
                0xC3, 0xB0, 0x01, 0xDD, 0x6F, 0x06, 0x5B, 0x4E, 0x4A, 0x4B, 0x4C, 0x4D,
            };

            // Rebase absolute-address operand VALUES into the in-range region
            // (length-preserving - the decode sequence is untouched).
            WriteBE32(prog, 12, 0x00003000);   // D322 abs -> scratch 0x3000
            WriteBE32(prog, 22, 0x00003000);   // D32C operand -> scratch 0x3000
            prog[49] = 0x00; prog[50] = 0x30; prog[51] = 0x00;  // D348 move (3-byte operand) -> 0x3000
            WriteBE32(prog, 53, InnerCallee);  // CALL target -> our callee (0x5100)

            // Program image at OracleRunner.Program (0x5000); callee at InnerCallee.
            byte[] code = new byte[(int)(InnerCallee - Program) + 8];
            for (int a = 0; a < prog.Length; a++)
            {
                code[a] = prog[a];
            }
            int i = prog.Length;
            code[i++] = 0x0D;                  // after-CALL return site: W2 := 5
            code[i++] = 0x05;
            while (i < InnerCallee - Program)
            {
                code[i++] = 0x03;             // NOOP pad
            }
            code[i++] = 0xB8;                  // callee ENTS 24
            code[i++] = 0x18;
            code[i++] = 0x0C;                  // W1 := 7
            code[i++] = 0x07;
            code[i++] = 0x80;                  // RET

            // Frame chain (untranslated): the run-up ENTS reads mem[B0+8], the
            // CALL reads mem[<its B>+8], the callee ENTS reads mem[<its B>+8].
            // Seed a tightly-packed chain plus a sentinel a spurious push lands on.
            OracleRunner.MemCell[] seed =
            {
                new OracleRunner.MemCell(B0 + 8, 4, OuterFrame),        // run-up ENTS newB
                new OracleRunner.MemCell(OuterFrame + 8, 4, InnerFrame),// CALL frame newB
                new OracleRunner.MemCell(InnerFrame + 8, 4, Sentinel),  // callee ENTS newB
                new OracleRunner.MemCell(Sentinel + 8, 4, 0),
                new OracleRunner.MemCell(0x3000, 4, 0),                 // scratch for rebased writes
            };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(InnerFrame + 0, 4, 0),         // callee PREVB
                new OracleRunner.MemCell(Sentinel + 0, 4, 0),          // over-push tell
            };

            // Functional executes: 8 run-up instrs + CALL + calleeENTS + W1 + RET
            // + W2 = 13; microword completes all but the CALL = 12.
            // THE FINDING: the run-up cannot be replayed in the oracle, because it
            // does real device I/O. One of its instructions latches TAG 201B (a MAR
            // write) and strobes W,IO at CS 7564B - the loader is programming a
            // device (DMA/disk) and then polling it (with a zero-returning sink the
            // microword engine instead spins in the status-poll that never sees
            // "ready"). Either way the exact loader state before the CALL is
            // entangled with device state a synthetic oracle has no way to
            // reproduce. So the double frame push cannot be isolated by replaying
            // the run-up - it needs the real loader (device + memory) running, which
            // is what real-loader co-execution is for. This assertion pins the
            // blocker so it stays visible: with no device model the run-up is
            // reported UNSUPPORTED on the unhandled I/O strobe.
            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), seed, check, null,
                functionalInstructions: 13, microCompletions: 12, budgetOverride: 20000);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Unsupported),
                "expected the run-up to block on device I/O (no device model)");
            Assert.That(r.UnsupportedReason, Does.Contain("TAG-OUT strobe"),
                "expected an unhandled I/O strobe; got: " + r.UnsupportedReason);
        }

        /// <summary>Writes a 32-bit big-endian value into a byte buffer.</summary>
        private static void WriteBE32(byte[] buf, int offset, uint value)
        {
            buf[offset + 0] = (byte)(value >> 24);
            buf[offset + 1] = (byte)(value >> 16);
            buf[offset + 2] = (byte)(value >> 8);
            buf[offset + 3] = (byte)(value & 0xFF);
        }

        /// <summary>
        /// The detector swept across inner-call argument counts 0..6, all from
        /// the nested (inside-a-frame) context. If the double-push is triggered
        /// by a specific argument count, the sweep localizes which - each count
        /// must leave B unwound to the seed on both lanes.
        /// </summary>
        [Test]
        public void CoExec_NestedCall_ArgCountSweep_LanesAgree(
            [Values(0, 1, 2, 3, 4, 6)] int argCount)
        {
            byte[] all = { 0x5B, 0x4E, 0x4A, 0x4B, 0x4C, 0x4D };
            byte[] args = new byte[argCount];
            for (int a = 0; a < argCount; a++)
            {
                args[a] = all[a];
            }

            byte[] code = NestedCallProgram((byte)argCount, args, out int funcInstr, out int microCompletions);
            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), ChainSeed(), null,
                functionalInstructions: funcInstr, microCompletions: microCompletions,
                budgetOverride: 4000);

            Assert.That(r.Outcome, Is.Not.EqualTo(OracleRunner.Outcome.Unsupported),
                "microword engine threw: " + r.UnsupportedReason);
            Assert.That(r.Micro, Is.Not.Null);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                $"nested call with {argCount} args diverged: " + r.Diff);
        }
    }
}
