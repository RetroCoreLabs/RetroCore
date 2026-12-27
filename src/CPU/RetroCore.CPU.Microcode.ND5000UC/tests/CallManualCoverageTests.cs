//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using Cell = RetroCore.CPU.Microcode.ND5000UC.Tests.MacroInstructionOracle.MemCell;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 CALL / ENTER / RETURN family
    /// (callg / chain / entd / entm / entsn / entt / ifkret / ret / retb / retbk / retd / retk / rett).
    /// Part of the no-blind-spots coverage audit (COVERAGE-AUDIT-PLAN-2026-07-29.md).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> Every golden vector in the JSON corpus was GENERATED from the
    /// functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by construction to any bug
    /// shared by both cores. For the CALL category the corpus is even weaker than usual: EVERY golden
    /// I inspected is DEGENERATE - it runs the return/enter with <c>B=0</c> and an all-zero frame, so
    /// the instruction hits its stack-underflow / no-preceding-CALL / target-is-zero early-out and
    /// changes almost nothing. Examples straight out of the corpus:
    /// <list type="bullet">
    ///   <item><c>CALL_ret.json[0]</c>: <c>B=0</c>, PREVB/RETA both 0 -&gt; RET underflow no-op
    ///         (final <c>b=0</c>, only K cleared). NO real B.PREVB-&gt;B / B.RETA-&gt;P restore is ever
    ///         exercised.</item>
    ///   <item><c>CALL_callg.json[0]</c>: <c>CALLG b.0,$0</c> with <c>[B+0]=0</c> -&gt; target 0 -&gt;
    ///         "call failed" early return. NO jump, NO L set.</item>
    ///   <item><c>CALL_entd.json[0]</c>: standalone ENTD, no preceding CALL -&gt; ISE, does nothing.</item>
    /// </list>
    /// So the corpus proves NONE of the frame semantics. The tests below seed a REAL frame in memory
    /// and hard-assert the linkage (PREVB-&gt;B, RETA-&gt;P/L) against values derived by hand from the
    /// ND-500 Reference Manual Ch.13.7/13.10/13.11 and §15.7 - NOT by running either core. They assert
    /// the GROUND-TRUTH microword engine (<c>r.Micro</c>); the functional value is surfaced in the
    /// failure message for triage.</para>
    ///
    /// <para><b>Frame geometry (Ref 13.10/13.11, mirrored in Ret.cs / Ents.cs headers):</b>
    /// <c>[B+0]=PREVB, [B+4]=RETA(=L), [B+8]=SP, [B+12]=AUX/LOG, [B+16]=N, args@[B+20 + i*4]</c>.
    /// A return does <c>0/1 -&gt; K ; B.RETA -&gt; P -&gt; L ; B.PREVB -&gt; B</c>.</para>
    ///
    /// <para><b>Microword driving model.</b> <c>CpuND5000UC.FrameOps</c> defaults to
    /// <see cref="FrameOpMode.Macro"/>, whose <c>TryHandleFrameOp</c> stand-in intercepts ONLY
    /// <c>ENTS (0xB8)</c> and <c>RET (0x80)</c>. So <b>RET</b> below is a real, GREEN round-trip.
    /// Every OTHER CALL opcode (callg/chain/entd/entm/entsn/entt/ifkret/retd/retk/rett/retb/retbk)
    /// falls through to the REAL B30 microcode, whose ENTER/RETURN frame path is documented as BLOCKED
    /// on the DAC-descriptor indirection that is not yet modelled
    /// (docs\CARVER-REQUEST-CALL-RET-FRAME-2026-07-23.md, memory project_nd5000_call_ents_ret_frame).
    /// Those runs are therefore expected to throw or diverge. Per the audit rule (Ronny: a
    /// known-broken/blocked case is a HARD-FAIL, RED until fixed - it is NEVER skipped / ignored),
    /// each is a guarded run whose manual expectation flips green the day the feature works.</para>
    ///
    /// <para><b>Harness limitations recorded as HARD-FAILs (not skips).</b>
    /// <list type="bullet">
    ///   <item>ENTD/ENTM/ENTSN establish a frame FROM the pending-call state a preceding CALL/CALLG
    ///         arms (<c>PendingCallReturn</c>/<c>PendingCallArg*</c>). The single-instruction oracle
    ///         retires exactly ONE macro instruction and <see cref="MacroOracleState"/> has no
    ///         pending-call field, so that state cannot be seeded - frame ESTABLISHMENT cannot be
    ///         driven here. HARD-FAIL, cited.</item>
    ///   <item>ENTT/RETT require in-trap-handler context (<c>pcb.InsideTrapHandler</c>) that only a
    ///         real trap dispatch sets and the oracle cannot seed. HARD-FAIL, cited.</item>
    ///   <item>The K flag (ST1 bit 8) is NOT part of <see cref="MacroOracleState"/>, so RET-clears-K /
    ///         RETK-sets-K / RETBK-sets-K / IFKRET-keeps-K polarity cannot be asserted through the
    ///         oracle - recorded as an OPEN gap in CALL.json (needs K in the oracle state or a direct
    ///         CpuND5000UC read).</item>
    /// </list></para>
    /// </remarks>
    [TestFixture]
    public class CallManualCoverageTests
    {
        // Frame / address layout used by the round-trip tests. Program (the instruction) is at 0x5000
        // (MacroInstructionOracle.Program); keep the frame and return target well clear of it.
        private const uint FrameB = 0x2000;    // current frame base B
        private const uint PrevB = 0x1000;     // caller's frame base (goes to B.PREVB)
        private const uint RetAddr = 0x6000;   // return address (goes to B.RETA)

        // Stack-frame offsets (Ref 13.10/13.11).
        private const uint OFF_PREVB = 0;
        private const uint OFF_RETA = 4;
        private const uint OFF_SP = 8;
        private const uint OFF_AUXLOG = 12;

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>Run one instruction through both engines (memory-aware).</summary>
        private static MacroInstructionOracle.Result Run(byte[] code, MacroOracleState seed, uint bReg,
            Cell[]? memSeed, Cell[]? memCheck)
        {
            return MacroInstructionOracle.RunBoth(code, seed, bReg, memSeed, memCheck);
        }

        /// <summary>
        /// Guarded run that HARD-FAILS (red) when the microword engine throws (unimplemented real-
        /// microcode frame op / DAC indirection / runaway budget). A blocked feature is a REAL defect
        /// that must stay a visible failing test - never a skip. The manual-derived expectation is
        /// preserved by the caller and the test flips green the day the feature is decoded.
        /// (Ronny: failed tests are not to be given open/skipped.)
        /// </summary>
        private static MacroInstructionOracle.Result RunGuarded(byte[] code, MacroOracleState seed,
            uint bReg, Cell[]? memSeed, Cell[]? memCheck, string gap)
        {
            try
            {
                return Run(code, seed, bReg, memSeed, memCheck);
            }
            catch (System.Exception ex)
            {
                Assert.Fail($"{gap}: microword engine threw ({ex.GetType().Name}: {ex.Message})");
                throw;   // unreachable (Assert.Fail throws) - satisfies the compiler
            }
        }

        /// <summary>A run of four NOOP (0x03) bytes seeded at <paramref name="addr"/> so the microword
        /// boundary fetch of the instruction AFTER a taken return/call lands on a defined, decodable
        /// byte. A frame op is consumed at the PRIME fetch, so the RETIRE step executes a NOOP at the
        /// target and then boundary-fetches the byte after it; a 4-byte run (0x03030303) covers both.
        /// The microword ArrayMicroMemory.Write is big-endian, so all four bytes are 0x03.</summary>
        private static Cell Noop(uint addr) => new Cell(addr, 4, 0x03030303u);

        // =========================================================================================
        // RET  (0x80)  Ref 13.11 :  0 -> K ; B.RETA -> P -> L ; B.PREVB -> B
        //   DRIVABLE + GREEN: FrameOps==Macro intercepts RET via TryHandleFrameOp (the real stand-in).
        //   The corpus NEVER exercises this - CALL_ret.json runs B=0 (underflow no-op). We seed a REAL
        //   frame and assert the full restore.
        // =========================================================================================

        [Test]
        public void Ret_RestoresFrame_ManualLinkage()
        {
            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(FrameB + OFF_PREVB, 4, PrevB),    // B.PREVB = caller base
                new Cell(FrameB + OFF_RETA, 4, RetAddr),   // B.RETA  = return address
                Noop(RetAddr),                             // decodable byte at the return target
            };
            MacroInstructionOracle.Result r = Run(new byte[] { 0x80 }, seed, FrameB, memSeed, null);

            // B.PREVB -> B (Ref 13.11). This is the frame restore the corpus never covers.
            Assert.That(r.Micro.B, Is.EqualTo(PrevB), $"RET: B <- B.PREVB (func={r.Functional.B:X8})");
            Assert.That(r.Functional.B, Is.EqualTo(PrevB), "RET functional: B <- B.PREVB");
            // B.RETA -> L (P is also RetAddr; the microword runs one prefetch byte ahead at the boundary).
            Assert.That(r.Micro.L, Is.EqualTo(RetAddr), $"RET: L <- B.RETA (func={r.Functional.L:X8})");
            Assert.That(r.Functional.L, Is.EqualTo(RetAddr), "RET functional: L <- B.RETA");
            // B.RETA -> P.
            Assert.That(r.Functional.P, Is.EqualTo(RetAddr), "RET functional: P <- B.RETA");
            // P: the frame-op stand-in is consumed at the PRIME fetch and REDIRECTS P to RetAddr, so
            // the same prime step then fetches the NOOP at the target (P -> RetAddr+1) and the RETIRE
            // step executes that NOOP and boundary-fetches the next (P -> RetAddr+2). The exact offset
            // at this artificial single-step boundary is a convention (P is excluded from the semantic
            // oracle diff); the architectural results B<-PREVB and L<-RETA above are what matter.
            Assert.That(r.Micro.P, Is.AnyOf(RetAddr, RetAddr + 1, RetAddr + 2),
                "RET: P <- B.RETA (microword is up to two prefetched-NOOP bytes ahead after a redirect)");
            // RET clears the K flag (Ref 13.11) - now oracle-visible via MacroOracleState.K.
            Assert.That(r.Micro.K, Is.EqualTo(0), "RET: K cleared (0 -> K)");
        }

        [Test]
        public void Ret_UnderflowSentinel_PrevBZero_LeavesFrame()
        {
            // PREVB == 0 is the bottom-of-chain sentinel: RET is a stack underflow and must NOT restore
            // a frame (Ret.cs: return after the STU trap; stand-in: leave B/P as-is). Both engines keep
            // B at the current frame base. Manual: Ref 13.11 "control reverts... when PREVB is zero"
            // requires a domain to return to; single-domain here -> underflow, no register change.
            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(FrameB + OFF_PREVB, 4, 0),        // PREVB = 0 -> underflow sentinel
                new Cell(FrameB + OFF_RETA, 4, 0),         // RETA  = 0
            };
            MacroInstructionOracle.Result r = Run(new byte[] { 0x80 }, seed, FrameB, memSeed, null);

            Assert.That(r.Micro.B, Is.EqualTo(FrameB), $"RET underflow: B unchanged (func={r.Functional.B:X8})");
            Assert.That(r.Functional.B, Is.EqualTo(FrameB), "RET underflow functional: B unchanged");
        }

        // =========================================================================================
        // RETD  (0x82)  Ref 13.11 :  L -> P   (return from ENTD - no stack frame)
        //   Real-microcode path (dispatch entry 448). Manual: P simply reloads from L. GUARDED.
        // =========================================================================================

        [Test]
        public void Retd_LoadsPFromL_ManualLinkage()
        {
            const string gap = "RETD (0x82) real-microcode return - blocked frame path (coverage gap)";
            MacroOracleState seed = new MacroOracleState { L = RetAddr };   // ENTD leaves the return addr in L
            Cell[] memSeed = { Noop(RetAddr) };
            MacroInstructionOracle.Result r = RunGuarded(new byte[] { 0x82 }, seed, 0, memSeed, null, gap);

            // L -> P (Ref 13.11). L itself is unchanged.
            Assert.That(r.Micro.L, Is.EqualTo(RetAddr), $"RETD: L preserved (func={r.Functional.L:X8})");
            // P up to two NOOP bytes ahead of the target after the redirect (see Ret_RestoresFrame).
            Assert.That(r.Micro.P, Is.AnyOf(RetAddr, RetAddr + 1, RetAddr + 2),
                $"RETD: P <- L (func P={r.Functional.P:X8})");
            Assert.That(r.Functional.P, Is.EqualTo(RetAddr), "RETD functional: P <- L");
        }

        // =========================================================================================
        // RETK  (0x81)  Ref 13.11 :  1 -> K ; B.RETA -> P -> L ; B.PREVB -> B  (RET + set K)
        //   Real-microcode path (dispatch entry 450). Same frame restore as RET. GUARDED.
        //   NOTE: the "1 -> K" polarity cannot be asserted (K not in MacroOracleState) - see CALL.json.
        // =========================================================================================

        [Test]
        public void Retk_RestoresFrame_ManualLinkage()
        {
            const string gap = "RETK (0x81) real-microcode return - blocked frame path (coverage gap)";
            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(FrameB + OFF_PREVB, 4, PrevB),
                new Cell(FrameB + OFF_RETA, 4, RetAddr),
                Noop(RetAddr),
            };
            MacroInstructionOracle.Result r = RunGuarded(new byte[] { 0x81 }, seed, FrameB, memSeed, null, gap);

            Assert.That(r.Micro.B, Is.EqualTo(PrevB), $"RETK: B <- B.PREVB (func={r.Functional.B:X8})");
            Assert.That(r.Micro.L, Is.EqualTo(RetAddr), $"RETK: L <- B.RETA (func={r.Functional.L:X8})");
            Assert.That(r.Micro.P, Is.AnyOf(RetAddr, RetAddr + 1, RetAddr + 2), "RETK: P <- B.RETA");
            // RETK sets the K flag (Ref 13.11) - now oracle-visible via MacroOracleState.K.
            Assert.That(r.Micro.K, Is.EqualTo(1), "RETK: K set (1 -> K)");
            Assert.That(r.Functional.B, Is.EqualTo(PrevB), "RETK functional: B <- B.PREVB");
            Assert.That(r.Functional.L, Is.EqualTo(RetAddr), "RETK functional: L <- B.RETA");
        }

        // =========================================================================================
        // IFKRET  (0x9D)  Ref 13.11 :  if K set { B.RETA -> P -> L ; B.PREVB -> B ; K REMAINS set }
        //   Real-microcode path (dispatch entry 451). The oracle cannot seed K=1 (K not in
        //   MacroOracleState), so only the K=0 FALL-THROUGH is drivable: IFKRET must do nothing.
        //   The K=1 TAKEN path is recorded as an explicit HARD-FAIL below.
        // =========================================================================================

        [Test]
        public void Ifkret_KClear_FallsThrough_NoFrameChange()
        {
            const string gap = "IFKRET (0x9D) real-microcode conditional return (coverage gap)";
            MacroOracleState seed = new MacroOracleState();   // K defaults to 0 (not seedable)
            Cell[] memSeed =
            {
                new Cell(FrameB + OFF_PREVB, 4, PrevB),   // present but MUST be ignored when K=0
                new Cell(FrameB + OFF_RETA, 4, RetAddr),
            };
            MacroInstructionOracle.Result r = RunGuarded(new byte[] { 0x9D }, seed, FrameB, memSeed, null, gap);

            // K clear -> no return: B (and L) unchanged, both engines. (Ref 13.11 "if K = 1 then ...".)
            Assert.That(r.Micro.B, Is.EqualTo(FrameB), $"IFKRET K=0: B unchanged (func={r.Functional.B:X8})");
            Assert.That(r.Functional.B, Is.EqualTo(FrameB), "IFKRET K=0 functional: B unchanged");
        }

        [Test]
        public void Ifkret_KSet_TakenReturn_RestoresFrame_KeepsK()
        {
            // NOW DRIVABLE: MacroOracleState carries K (seeded into both engines), and the microword
            // FrameOps=Macro stand-in models IFKRET (0x9D) as a pure local frame op. Seed K=1 and a
            // real frame; assert the taken return (B.RETA->P->L, B.PREVB->B) with K REMAINING set
            // (Ref 13.11 line 8158 - the error-propagation contract). [coverage audit 2026-07-30]
            const string gap = "IFKRET (0x9D) K=1 taken-return frame path";
            MacroOracleState seed = new MacroOracleState { K = 1 };
            Cell[] memSeed =
            {
                new Cell(FrameB + OFF_PREVB, 4, PrevB),
                new Cell(FrameB + OFF_RETA, 4, RetAddr),
                Noop(RetAddr),
            };
            MacroInstructionOracle.Result r = RunGuarded(new byte[] { 0x9D }, seed, FrameB, memSeed, null, gap);

            Assert.That(r.Micro.B, Is.EqualTo(PrevB), $"IFKRET K=1: B <- B.PREVB (func={r.Functional.B:X8})");
            Assert.That(r.Micro.L, Is.EqualTo(RetAddr), $"IFKRET K=1: L <- B.RETA (func={r.Functional.L:X8})");
            Assert.That(r.Micro.P, Is.AnyOf(RetAddr, RetAddr + 1, RetAddr + 2), "IFKRET K=1: P <- B.RETA");
            Assert.That(r.Micro.K, Is.EqualTo(1), "IFKRET K=1: K REMAINS set on the taken return (Ref 13.11)");
        }

        // =========================================================================================
        // CALLG  (0xB5)  Ref 13.7 :  resolve <subr addr> (general operand), validate ENTER entry
        //   point, then  return address -> L ;  entry -> P .  Real-microcode path (dispatch entry
        //   424). The corpus only runs the target-is-zero no-op; we seed a real target. GUARDED.
        //   RED FINDING (2026-07-30): the real-microcode CALLG does NOT set L in the bare harness
        //   (micro L=0 vs functional/manual returnAddr) - the CALLG transfer's L-latch is on the
        //   part of the real ENTER/CALL microcode path blocked by the DAC-descriptor indirection
        //   (project_nd5000_call_ents_ret_frame). NOT modelled in the Macro stand-in either: unlike
        //   RET/RETK/RETD/IFKRET, CALLG needs a GENERAL-operand address resolve (operand 0), an
        //   entry-point opcode validation (target must be ENTx), and a multi-operand return-address
        //   computation that the single-operand stand-in is not structured for. Left RED.
        // =========================================================================================

        [Test]
        public void Callg_JumpsToEntryPoint_SetsL_ManualLinkage()
        {
            // b.0 (operand 0x40) reads the subroutine address from [B+0]; seed it to a target that
            // holds a valid ENTER opcode (ENTS 0xB8) so the entry-point validation passes. argcount=0.
            const uint Target = RetAddr;         // subroutine entry (0x6000)
            const uint SubrPtr = FrameB;         // [B+0] holds the target address
            const string gap = "CALLG (0xB5) real-microcode call transfer - blocked frame path (coverage gap)";

            byte[] code = { 0xB5, 0x40, 0x00 };  // CALLG b.0, $0
            uint returnAddr = MacroInstructionOracle.Program + (uint)code.Length;   // 0x5003

            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(SubrPtr, 4, Target),    // [B+0] = subroutine address
                new Cell(Target, 1, 0xB8),       // target's first byte = ENTS entry point (also decodable)
            };
            MacroInstructionOracle.Result r = RunGuarded(code, seed, FrameB, memSeed, null, gap);

            // return address -> L (Ref 13.7); entry -> P.
            Assert.That(r.Micro.L, Is.EqualTo(returnAddr),
                $"CALLG: L <- return address 0x{returnAddr:X8} (func={r.Functional.L:X8})");
            Assert.That(r.Micro.P, Is.AnyOf(Target, Target + 1),
                $"CALLG: P <- entry 0x{Target:X8} (func P={r.Functional.P:X8})");
            Assert.That(r.Functional.L, Is.EqualTo(returnAddr), "CALLG functional: L <- return address");
            Assert.That(r.Functional.P, Is.EqualTo(Target), "CALLG functional: P <- entry point");
        }

        // =========================================================================================
        // CALLG WITH ONE ARGUMENT (0xB5) - the cross-core guard for the microword CALLG-args bug
        //   (fixed 2026-08-10, RetroCore 04215c62c). Unlike the b.0 case above (blocked by DAC
        //   indirection), the target here is a CONSTANT (0xCE $0x7000) so no descriptor indirection
        //   is needed, and the ONE argument is a local MEMORY operand (b.16). The whole point: the
        //   return address in L must advance PAST the argument operand. Program is at 0x5000 and the
        //   instruction is 6 bytes (B5 CE 70 00 01 44), so BOTH engines must leave L = 0x5006. The
        //   pre-fix microword left it at 0x5005 (never consumed the b.16 arg). This is exactly the
        //   3-cores-one-vector check SYNC-2 generalises: functional CpuND500 == microword CpuND5000UC
        //   on the arg'd-CALLG return address. [CALLG arg-passing cross-core guard 2026-08-10]
        // =========================================================================================

        [Test]
        public void Callg_OneArg_ReturnAddressPastArg_BothEnginesAgree()
        {
            const uint Target = 0x7000;          // constant subroutine entry (NOT FrameB/Program)
            uint expectedL = MacroInstructionOracle.Program + 6;   // 0x5006 = past the 6-byte instruction

            // callg $0x7000,$1,b.16  =  B5 CE 7000 01 44  (opcode, const:H target, argcount 1, arg b.16)
            byte[] code = { 0xB5, 0xCE, 0x70, 0x00, 0x01, 0x44 };

            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(Target, 1, 0xB8),       // target's first byte = ENTS entry point (validation)
            };
            MacroInstructionOracle.Result r = Run(code, seed, FrameB, memSeed, null);

            // The guard: both engines put the return address (past the argument) in L.
            Assert.That(r.Micro.L, Is.EqualTo(expectedL),
                $"CALLG+1arg microword: L must be 0x{expectedL:X} (past the arg), was 0x{r.Micro.L:X}");
            Assert.That(r.Functional.L, Is.EqualTo(expectedL),
                $"CALLG+1arg functional: L must be 0x{expectedL:X}, was 0x{r.Functional.L:X}");
            // And both engines must land on the entry point.
            Assert.That(r.Micro.P, Is.AnyOf(Target, Target + 1),
                $"CALLG+1arg microword: P -> entry 0x{Target:X} (was 0x{r.Micro.P:X})");
            Assert.That(r.Functional.P, Is.EqualTo(Target),
                $"CALLG+1arg functional: P -> entry 0x{Target:X} (was 0x{r.Functional.P:X})");
        }

        // =========================================================================================
        // SYNC-4 SEED - deterministic differential fuzz of the CALLG argument-decode space (the exact
        //   area the microword bug lived in). Sweeps the ONE argument's operand FORM (local b.N at
        //   several displacements + a record r.N) against two constant targets, runs each vector
        //   through BOTH engines, and asserts they agree on the return address in L (= past the
        //   6-byte instruction). Any operand form where the two cores decode the argument's length
        //   differently would desync L and fail here. Deterministic (no RNG): the vectors are indexed,
        //   so the run is reproducible. [CALLG arg-decode differential fuzz 2026-08-10]
        // =========================================================================================

        [Test]
        public void Callg_OneArg_OperandFormSweep_BothEnginesAgree()
        {
            // Argument operand specifier bytes (all 6-byte instructions, so L is the same for each):
            //   local :S shorts  b.16=0x44, b.32=0x48, b.48=0x4C, b.64=0x50  (0x40 | displacement/4).
            // These all take the same B-relative decode path (B is seeded via bReg); only the
            // displacement varies, which is exactly what fuzzes the argument-length advance. The
            // record form r.N is intentionally NOT swept here: it resolves against R, which the bare
            // oracle harness does not seed, so the functional engine faults on the unset base - a
            // harness limit, not a CPU divergence. [record-operand harness gap noted 2026-08-10]
            byte[] argForms = { 0x44, 0x48, 0x4C, 0x50 };
            // Constant :H targets (2-byte), each holding a valid ENTS entry byte.
            (byte hi, byte lo, uint target)[] targets =
            {
                (0x70, 0x00, 0x7000),
                (0x74, 0x00, 0x7400),
            };

            uint expectedL = MacroInstructionOracle.Program + 6;   // 0x5006 - past the 6-byte CALLG

            for (int t = 0; t < targets.Length; t++)
            {
                for (int a = 0; a < argForms.Length; a++)
                {
                    byte[] code = { 0xB5, 0xCE, targets[t].hi, targets[t].lo, 0x01, argForms[a] };
                    MacroOracleState seed = new MacroOracleState();
                    Cell[] memSeed = { new Cell(targets[t].target, 1, 0xB8) };   // ENTS at the entry
                    MacroInstructionOracle.Result r = Run(code, seed, FrameB, memSeed, null);

                    string tag = $"target=0x{targets[t].target:X} argForm=0x{argForms[a]:X2}";
                    Assert.That(r.Micro.L, Is.EqualTo(expectedL),
                        $"[{tag}] microword L must be 0x{expectedL:X} (past the arg), was 0x{r.Micro.L:X}");
                    Assert.That(r.Functional.L, Is.EqualTo(expectedL),
                        $"[{tag}] functional L must be 0x{expectedL:X}, was 0x{r.Functional.L:X}");
                    Assert.That(r.Micro.L, Is.EqualTo(r.Functional.L),
                        $"[{tag}] the two engines disagree on the CALLG return address");
                }
            }
        }

        // =========================================================================================
        // CHAIN  (0xFD6C, W1)  Ref 15.7 :  <address> -> Wn ; follow static link <levels> times.
        //   With levels=0 (unseeded link-count operand = 0) CHAIN == LADDR: Wn := EA(operand0),
        //   S := EA.signbit. Real-microcode path (dispatch entry 491) - this one WORKS (LADDR-class,
        //   no DAC frame indirection) and is already partly locked by ChainAddressOperandTests.
        //   We add the S-flag polarity the corpus misses (matrix sSet=false for CHAIN).
        // =========================================================================================

        // Exact golden encoding: W1 CHAIN B.100, B.200, B.300 -> operand0 EA = B + 100 (0x64).
        private static readonly byte[] W1Chain = { 0xFD, 0x6C, 0x59, 0x72, 0xC2, 0x01, 0x2C };

        [Test]
        public void Chain_LevelsZero_LoadsEffectiveAddress_SClear()
        {
            const string gap = "CHAIN (0xFD6C) real-microcode LADDR path (coverage gap)";
            // B forced to 0x2000 by the harness -> EA(operand0) = 0x2000 + 0x64 = 0x2064, bit31 clear.
            MacroInstructionOracle.Result r = RunGuarded(W1Chain, new MacroOracleState(), 0x2000, null, null, gap);

            Assert.That(r.Micro.X[0], Is.EqualTo(0x2064u),
                $"CHAIN levels=0: X1 <- EA(op0) = B+100 = 0x2064 (func={r.Functional.X[0]:X8})");
            Assert.That(r.Functional.X[0], Is.EqualTo(0x2064u), "CHAIN functional: X1 <- EA(op0)");
            // S = EA.signbit = 0 (Ref 15.7 "last address.signbit -> S"). CLEAR polarity - corpus misses it.
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), $"CHAIN: S=0 for EA<0x80000000 (func={r.Functional.Sgn})");
            // NOTE: the S=1 polarity is NOT drivable with this golden encoding: forcing EA's bit31 set
            // needs B>=0x80000000, but CHAIN's levels operand (B.300) is a MEMORY read at [B+300] that
            // would then land out of range of both engines' backing memory. Recorded OPEN in CALL.json;
            // closing it needs a CHAIN encoding whose address operand carries a bit31-set EA while its
            // levels operand is a register/immediate (no far memory read).
        }

        // =========================================================================================
        // RETB / RETBK  (0xFE1C / 0xFE1D)  Ref 3.3 :  free the ENTB heap block, then
        //   B.PREVB -> B ; B.RETA -> P -> L ; RETB clears K, RETBK sets K.
        //   Real-microcode path (entries 454/455) AND the free-list (buddy allocator) needs a valid
        //   heap the oracle cannot fully establish (no TOS field in MacroOracleState). GUARDED - the
        //   manual linkage flips green once both the microcode frame op and a heap seed exist.
        // =========================================================================================

        [Test]
        public void Retb_FreesBlockAndReturns_ManualLinkage()
        {
            const string gap =
                "RETB (0xFE1C) needs a valid ENTB heap block + free-list (no TOS/heap seed in the oracle) " +
                "AND the real-microcode frame path (blocked) - coverage gap";
            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(FrameB + OFF_PREVB, 4, PrevB),
                new Cell(FrameB + OFF_RETA, 4, RetAddr),
                new Cell(FrameB + OFF_AUXLOG, 4, 6),   // B.LOG log-size (buddy list index)
                Noop(RetAddr),
            };
            MacroInstructionOracle.Result r = RunGuarded(new byte[] { 0xFE, 0x1C }, seed, FrameB, memSeed, null, gap);

            Assert.That(r.Micro.B, Is.EqualTo(PrevB), $"RETB: B <- B.PREVB (func={r.Functional.B:X8})");
            Assert.That(r.Micro.L, Is.EqualTo(RetAddr), $"RETB: L <- B.RETA (func={r.Functional.L:X8})");
            // P: same redirect convention as RET (see Ret_RestoresFrame_ManualLinkage) - the frame-op
            // stand-in is consumed at the PRIME fetch and redirects P to RetAddr, so the prime fetches
            // the NOOP at the target (RetAddr+1) and the RETIRE executes it and boundary-fetches the
            // next (RetAddr+2). P is excluded from the semantic oracle diff; B<-PREVB and L<-RETA are
            // the architectural results. Allow up to +2, matching RET.
            Assert.That(r.Micro.P, Is.AnyOf(RetAddr, RetAddr + 1, RetAddr + 2), "RETB: P <- B.RETA");
        }

        [Test]
        public void Retbk_FreesBlockAndReturns_ManualLinkage()
        {
            const string gap =
                "RETBK (0xFE1D) needs a valid ENTB heap block + free-list (no TOS/heap seed in the oracle) " +
                "AND the real-microcode frame path (blocked) - coverage gap";
            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(FrameB + OFF_PREVB, 4, PrevB),
                new Cell(FrameB + OFF_RETA, 4, RetAddr),
                new Cell(FrameB + OFF_AUXLOG, 4, 6),
                Noop(RetAddr),
            };
            MacroInstructionOracle.Result r = RunGuarded(new byte[] { 0xFE, 0x1D }, seed, FrameB, memSeed, null, gap);

            Assert.That(r.Micro.B, Is.EqualTo(PrevB), $"RETBK: B <- B.PREVB (func={r.Functional.B:X8})");
            Assert.That(r.Micro.L, Is.EqualTo(RetAddr), $"RETBK: L <- B.RETA (func={r.Functional.L:X8})");
            // P up to +2, same redirect convention as RET (see RETB above); P is excluded from the
            // semantic oracle diff, B<-PREVB and L<-RETA are the asserted architectural results.
            Assert.That(r.Micro.P, Is.AnyOf(RetAddr, RetAddr + 1, RetAddr + 2), "RETBK: P <- B.RETA");
        }

        // =========================================================================================
        // ENTD / ENTM / ENTSN  (0x9C / 0xDF / 0xBA)  Ref 13.10 - ESTABLISH a frame from the
        //   pending-call state a preceding CALL/CALLG armed. NOT DRIVABLE by the single-instruction
        //   oracle: it retires ONE instruction and MacroOracleState has no PendingCallReturn/Arg
        //   field, so the CALL context ENT* consumes cannot be seeded. HARD-FAIL (not skipped).
        // =========================================================================================

        [Test]
        public void Entd_EstablishesFrame_SetsLinkFromPendingCall()
        {
            // Manual (Ref 13.10): ENTD does  return address -> L  (no stack frame, 0 args). It
            // establishes FROM the pending-call state a preceding 0-arg CALL arms. Now DRIVABLE: the
            // pending-call-aware oracle seeds PendingCallReturn = RetAddr on BOTH engines (as a
            // preceding CALL would), then both must put that return address in L. This exercises the
            // exact "return address -> L" establishment the hard-fail placeholder could not drive
            // before the oracle gained pending-call seeding. [ENTD drivable 2026-08-04]
            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed = { Noop(RetAddr) };   // decodable byte at the return target
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                new byte[] { 0x9C }, seed, 0, memSeed, null, /*pendingCallReturn:*/ RetAddr, /*args:*/ 0, /*tos:*/ 0);

            Assert.That(r.Micro.L, Is.EqualTo(RetAddr), $"ENTD: L <- return address (func={r.Functional.L:X8})");
            Assert.That(r.Functional.L, Is.EqualTo(RetAddr), "ENTD functional: L <- return address");
        }

        [Test]
        public void Entm_EstablishesFrame_FromPendingCall()
        {
            // Manual (Ref 13.10): ENTM <<bottom>>,<demand main>,<total demand> initialises a NEW stack
            // - <<bottom>> -> B, oldB -> B.PREVB, return address -> B.RETA -> L, bottom+demandMain ->
            // B.SP, AUX=0, N + arg EAs written. Operand 0 is a BARE 4-byte inline address (like INIT).
            // Now DRIVABLE via the pending-call-aware oracle (+ high TOS so the functional STO gate
            // does not fire). With 0 pending args, B.N = 0. Asserts BOTH engines agree (r.Match) AND the
            // manual-derived NEW-stack frame. The "save old TOS at [oldB.SP]" and "TOS <- bottom+total"
            // steps are functional-only (micro has no TOS register) and are deliberately NOT memChecked.
            // [ENTM drivable 2026-08-04]
            const uint Bottom = 0x3000;          // operand 0: bottom-of-stack (bare inline) -> new B
            const uint DemandMain = 0x100;       // operand 1: main stack demand
            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(FrameB + OFF_SP, 4, 0x2500),  // old B.SP (functional saves old TOS there)
                Noop(RetAddr),                          // decodable byte at the return target
            };
            Cell[] memCheck =
            {
                new Cell(Bottom + OFF_PREVB, 4, 0),    // read back PREVB
                new Cell(Bottom + OFF_RETA, 4, 0),     // read back RETA
                new Cell(Bottom + OFF_SP, 4, 0),       // read back SP
                new Cell(Bottom + 16, 4, 0),           // read back N (offset 16)
            };
            // ENTM 0xDF, bare-inline bottom 0x00003000, const:W demandMain 0x100, const:H total 0x0800.
            byte[] code = { 0xDF, 0x00, 0x00, 0x30, 0x00, 0xCF, 0x00, 0x00, 0x01, 0x00, 0xCE, 0x08, 0x00 };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                code, seed, FrameB, memSeed, memCheck,
                /*pendingCallReturn:*/ RetAddr, /*args:*/ 0, /*tosSeed:*/ 0x10000);

            Assert.That(r.Match, Is.True, $"ENTM: engines diverged: {r.Diff}");
            Assert.That(r.Micro.B, Is.EqualTo(Bottom), "ENTM: B <- <<bottom>> (new stack base)");
            Assert.That(r.Micro.L, Is.EqualTo(RetAddr), "ENTM: L <- return address");
            Assert.That(r.MicroMem[0], Is.EqualTo(FrameB), "ENTM: B.PREVB <- old base");
            Assert.That(r.MicroMem[1], Is.EqualTo(RetAddr), "ENTM: B.RETA <- return address");
            Assert.That(r.MicroMem[2], Is.EqualTo(Bottom + DemandMain), "ENTM: B.SP <- bottom + demandMain");
            Assert.That(r.MicroMem[3], Is.EqualTo(0u), "ENTM: B.N <- argcount (0)");
        }

        [Test]
        public void Entsn_EstablishesFrame_FromPendingCall()
        {
            // Manual (Ref 13.10): ENTSN <demand>,<max args> does  B.SP -> B, oldB -> B.PREVB,
            // return address -> B.RETA -> L, newB+demand -> B.SP, min(actual,max) -> B.N, arg EAs
            // copied. Now DRIVABLE via the pending-call-aware oracle (seeds the return address a
            // preceding 0-arg CALL armed) plus a high TOS seed so the functional STO gate does not
            // fire. With 0 pending args, B.N = min(0,max) = 0. Asserts BOTH engines agree (r.Match)
            // AND the manual-derived frame values. [ENTSN drivable 2026-08-04]
            const uint NewB = 0x3000;            // the SP field points here; the new frame is built here
            const uint Demand = 0x100;           // operand 0: stack demand (bytes)
            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(FrameB + OFF_SP, 4, NewB),  // B.SP of the current frame -> becomes new B
                Noop(RetAddr),                       // decodable byte at the return target
            };
            Cell[] memCheck =
            {
                new Cell(NewB + OFF_PREVB, 4, 0),    // read back PREVB
                new Cell(NewB + OFF_RETA, 4, 0),     // read back RETA
                new Cell(NewB + OFF_SP, 4, 0),       // read back SP
                new Cell(NewB + 16, 4, 0),           // read back N (offset 16)
            };
            // ENTSN 0xBA, const:W demand (0xCF + 4), const:W maxArgs=3 (0xCF + 4).
            byte[] code = { 0xBA, 0xCF, 0x00, 0x00, 0x01, 0x00, 0xCF, 0x00, 0x00, 0x00, 0x03 };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                code, seed, FrameB, memSeed, memCheck,
                /*pendingCallReturn:*/ RetAddr, /*args:*/ 0, /*tosSeed:*/ 0x10000);

            Assert.That(r.Match, Is.True, $"ENTSN: engines diverged: {r.Diff}");
            Assert.That(r.Micro.B, Is.EqualTo(NewB), "ENTSN: B <- B.SP (new frame base)");
            Assert.That(r.Micro.L, Is.EqualTo(RetAddr), "ENTSN: L <- return address");
            Assert.That(r.MicroMem[0], Is.EqualTo(FrameB), "ENTSN: B.PREVB <- old base");
            Assert.That(r.MicroMem[1], Is.EqualTo(RetAddr), "ENTSN: B.RETA <- return address");
            Assert.That(r.MicroMem[2], Is.EqualTo(NewB + Demand), "ENTSN: B.SP <- newB + demand");
            Assert.That(r.MicroMem[3], Is.EqualTo(0u), "ENTSN: B.N <- min(actual=0, max) = 0");
        }

        // =========================================================================================
        // ENTT / RETT  (0xBC / 0x83)  Ref 6.4 / 13.10-13.11 - trap-handler entry/return.
        //
        // THESE WERE HARD-FAILS ("not drivable: the oracle cannot seed in-trap-handler context").
        // That was true of the ORACLE'S API, never of the machine. Both instructions are dispatched
        // and fully implemented in the real B30 - map[188]=ENTT entry 000673, map[131]=RETT entry
        // 000710, both [labe] - and driving them from those entries with a recording memory showed
        // NEITHER hits an unimplemented microword (EnttReadTraceDiagTests, standoff 140).
        //
        // What the trace also showed is why seeding from Entt.cs would have been wrong: the
        // microword engine reads its trap context out of the PCB IN MEMORY (pcb_ith 0xBB, pcb_md
        // 0xBA, pcb_ote2 0x9A, pcb_tha 0xB6), and pcb_md is not in the functional engine's model at
        // all. MacroInstructionOracle.TrapSeed now seeds both engines to the same state through
        // whichever door each one uses.
        // =========================================================================================

        /// <summary>
        /// Trap handler address used by the ENTT/RETT drives. The frame lands at THA + 256.
        /// </summary>
        private const uint TrapTha = 0x5000;

        /// <summary>
        /// Builds the in-trap-handler context both engines need.
        /// </summary>
        /// <returns>
        /// A seed describing trap 9 (integer overflow) taken at 0x1234, resuming at 0x1238.
        /// </returns>
        /// <remarks>
        /// Trap 9 is a real, enableable, IGNORABLE condition, so nothing about this state is
        /// architecturally impossible - it is the state a dispatched overflow trap leaves behind.
        /// PCB base 0 is what the microword engine addresses with default registers, measured.
        /// </remarks>
        private static MacroInstructionOracle.TrapSeed TrapContext()
        {
            return new MacroInstructionOracle.TrapSeed
            {
                PcbBase = 0,
                Tha = TrapTha,
                TrapNumber = 9,          // Integer Overflow - bit 9, Ignorable
                TrappingPc = 0x1234,     // trap frame arg1
                ResumePc = 0x1238,       // trap frame arg2
                Md = 0,
                Ote2 = 0,
            };
        }

        /// <summary>
        /// ENTT is ARRIVED at through the real trap path, and builds the trap-handler frame.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this is not a two-engine comparison</b></para>
        /// The version of this test that seeded an in-trap-handler context and compared engines
        /// could never pass, and the reason is architectural rather than a fixture shortcoming.
        /// ENTT's gate is <c>COND,SAVC1</c> at ENTT1 014042, an INTERNAL saved condition with no
        /// memory address, written only by the <c>CSAVE COND,ENTT</c> at 014040 - a word reached
        /// solely from TRAP_START. So ENTT cannot be seeded into legality by any amount of PCB
        /// writing; it has to be arrived at. Driven as a plain instruction it goes
        /// <c>673 -> 674 -> 675 -> 14042 -> 14043 -> TRAP_ISE</c>, and that is CORRECT: an ENTT
        /// outside a trap handler is an illegal sequence.
        ///
        /// This test therefore drives the arrival and asserts the microword engine reaches the
        /// frame build. The functional engine has no equivalent trap-arrival seam the oracle can
        /// drive, so a cross-engine ENTT comparison stays open - and saying so is better than a
        /// green test that compares two refusals.
        ///
        /// <para><b>The arrival recipe, every step of it measured</b></para>
        ///  - The stimulus is an ENTT executed OUTSIDE a handler. Its own ISE (trap 35 = 0x23, the
        ///    number the microcode writes into the record at 0x89C) is a real trap, so the real
        ///    trap pipeline runs - no second mechanism to get wrong.
        ///  - <c>pcb_ote1</c>/<c>pcb_ote2</c> at 0x96/0x9A are the own-trap-enable words. Left at
        ///    zero the search routes the trap to the ACCP/mailbox region instead ("no local
        ///    handler, tell the ND-100"), which is why TRAP_START was never reached.
        ///  - <c>pcb_tha</c> at 0xB6 points at a TABLE of handler addresses, one 32-bit entry per
        ///    trap number, NOT at a handler. TRAP_START reads <c>THA + trapNumber * 4</c>
        ///    (measured: <c>CS 14032: [0000508C]</c> with THA 0x5000 and trap 0x23) and a zero
        ///    entry drops out to TRAP_ERR. This is ND-05.020.01:3222's "THM, trap handler missing
        ///    ... when no ENTT instruction ... is found as a trap handler entry", seen from the
        ///    microcode side.
        ///  - The handler's first instruction must BE an ENTT, because 014036's G,TOOPS looks at
        ///    it and 014037/014040 save that answer as the gate.
        ///
        /// <para><b>Two engine defects had to be fixed to get here, both named in the code</b></para>
        ///  - <c>COND,ENTT</c> and its three siblings were hard-coded <c>false</c> in
        ///    <c>Conditions.cs</c>, so the CSAVE saved "not an ENTT" and every ENTT was refused.
        ///  - <c>G,TOOPS</c> was treated as identical to <c>G,OOPS</c> (the code said
        ///    "[D: same]") and DISPATCHED to the looked-at instruction, jumping from 014036
        ///    straight to 000673 and skipping the CSAVE at 014040 altogether.
        /// </remarks>
        [Test]
        public void Entt_ArrivesThroughTheTrapPath_AndBuildsTheFrame()
        {
            const uint Tha = 0x5000;
            const uint Program = 0x7000;
            const uint Handler = Tha + 0x400;
            const int NoopEntry = 130;
            const int IseTrap = 0x23;       // 35 - Instruction Sequence Error
            const int EnttRegs = 0x1826;    // 0o14046 ENTT_REGS - the frame build
            const int TrapIse = 0x15B6;     // 0o12666 TRAP_ISE

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(System.IO.Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;

            mem.Write(0xB6, 4, Tha);            // pcb_tha - base of the handler-entry table
            mem.Write(0xBB, 1, 0);              // pcb_ith - not already inside a handler
            mem.Write(0x96, 4, 0xFFFFFFFF);     // pcb_ote1 - traps 0-31 enabled
            mem.Write(0x9A, 4, 0xFFFFFFFF);     // pcb_ote2 - traps 32-63 enabled
            MmsUnit.SetDomainPia(mem, 0, 0);
            mem.Write(Tha + IseTrap * 4, 4, Handler);   // the ISE slot -> our handler

            // ENTT 0xBC, const:W local data size, const:W stack demand. The same bytes twice: one
            // to raise the ISE, one as the handler the trap dispatches to.
            byte[] code = { 0xBC, 0xCF, 0x00, 0x00, 0x00, 0x40, 0xCF, 0x00, 0x00, 0x01, 0x00 };
            for (int i = 0; i < code.Length; i++)
            {
                mem.Write(Program + (uint)i, 1, code[i]);
                mem.Write(Handler + (uint)i, 1, code[i]);
            }

            cpu.State.Mpc = NoopEntry;
            cpu.Regs.P = Program;
            cpu.StepOneMacroInstruction();      // prime: fetch the ENTT that will be refused

            bool reachedEnttRegs = false;
            int iseCount = 0;
            for (int i = 0; i < 3000 && !reachedEnttRegs; i++)
            {
                if (cpu.State.Mpc == EnttRegs)
                {
                    reachedEnttRegs = true;
                    break;
                }
                if (cpu.State.Mpc == TrapIse)
                {
                    iseCount++;
                }
                cpu.Tick();
            }

            TestContext.Out.WriteLine($"  reached ENTT_REGS 014046: {reachedEnttRegs}");
            TestContext.Out.WriteLine($"  TRAP_ISE 012666 entries on the way: {iseCount}");
            TestContext.Out.WriteLine($"  SavedCond1 = {cpu.Regs.SavedCond1}, InstrOpcode = 0x{cpu.Regs.InstrOpcode:X}");

            Assert.That(iseCount, Is.EqualTo(1),
                "exactly ONE ISE is expected - the deliberate one that starts the trap. A second "
                + "means the handler's own ENTT was refused too and the trap re-entered itself.");
            Assert.That(reachedEnttRegs, Is.True,
                "ENTT reached through the trap path must pass the COND,SAVC1 gate at ENTT1 014042 "
                + "and start building the frame at ENTT_REGS 014046");
            Assert.That(cpu.Regs.SavedCond1, Is.EqualTo(1),
                "the gate itself: CSAVE COND,ENTT at 014040 must have saved TRUE");
        }

        /// <summary>
        /// RETT returns from the trap handler, and both engines must do it the same way.
        /// </summary>
        /// <remarks>
        /// <para><b>The frame is B-relative, and that was MEASURED, not assumed</b></para>
        /// RETT restores a contiguous block starting at <c>B + 0x14</c>. The first read trace showed
        /// reads at 0x14, 0x18, 0x1C ... but it ran with <b>B = 0 AND THA = 0</b>, so "B-relative"
        /// and "THA+256-relative" predicted identical addresses and the trace could not tell them
        /// apart. Re-run with B = 0x2000 and THA = 0x5000 the reads land at 0x2014, 0x2018, 0x201C
        /// ... 0x205C - B-relative, decisively (<c>Rett_WhichBaseDoesItRestoreFrom</c>).
        ///
        /// Seeding the frame at the wrong base would have made RETT restore zeros, and that would
        /// have read as a RETT defect rather than a fixture mistake.
        ///
        /// <para><b>Slot meanings</b></para>
        /// From the ENTT layout in <c>Entt.cs</c> (Ref 6.4 / 13.10): <c>B+20</c> (0x14) is arg1, the
        /// trapping P, and <c>B+24</c> (0x18) is arg2, the resume P that RETT loads into P.
        ///
        /// <para><b>What is asserted, and what is not</b></para>
        /// Engine agreement, which is what this oracle exists for. The manual's individual slot
        /// semantics are printed rather than asserted: pinning them needs an adjudicated answer, and
        /// taking whichever engine is read first as the answer is how a wrong expectation gets
        /// frozen into a passing test.
        /// </remarks>
        [Test]
        public void Rett_TrapReturn_BothEnginesAgree()
        {
            const uint TrapFrameArg1 = FrameB + 0x14;   // trapping P
            const uint TrapFrameArg2 = FrameB + 0x18;   // resume P - RETT loads this into P

            MacroOracleState seed = new MacroOracleState();
            Cell[] memSeed =
            {
                new Cell(TrapFrameArg1, 4, 0x1234),     // where the trap was taken
                new Cell(TrapFrameArg2, 4, RetAddr),    // where RETT must resume
                Noop(RetAddr),                          // a decodable byte at the resume target,
                                                        // so the step ends on an instruction rather
                                                        // than on "opcode 0 has no entry"
            };
            // THE PCB BYTES ARE DELIBERATELY *NOT* IN memCheck, and this is not laziness.
            //
            // The two engines store the trap flag in different places: the microword engine
            // keeps it in the PCB IN MEMORY, the functional engine in a ProcessControlBlock
            // object field. So after RETT, memory 0xBB holds the microword engine's REAL
            // state but only the functional engine's STALE SEED - it cleared its object and
            // never touched the byte. Comparing that cell compares a live value against a
            // seed and reports a divergence that does not exist.
            //
            // MEASURED 2026-08-31: doing exactly that produced "mem[BB]=00000001!=00000000"
            // and "mem[B6]=00005000!=00000000", which read as "the functional engine fails to
            // clear the trap bit". It does clear it - in the object. Only a cell BOTH engines
            // write for the same reason can be compared, and PCB fields are not that.
            Cell[] memCheck = System.Array.Empty<Cell>();

            byte[] code = { 0x83 };

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(
                code, seed, FrameB, memSeed, memCheck, TrapContext());

            TestContext.Out.WriteLine($"  RETT micro P=0x{r.Micro.P:X8} functional P=0x{r.Functional.P:X8} (resume seeded 0x{RetAddr:X8})");
            TestContext.Out.WriteLine($"  RETT micro B=0x{r.Micro.B:X8} functional B=0x{r.Functional.B:X8}");

            // THE 2026-08-31 CARVE WAS INCOMPLETE - CORRECTED 2026-09-27 (B31 cause 3).
            //
            // This test used to pin "the microword engine leaves B alone: B has exactly ONE write
            // port on the B30 (destination 228, D,DAC,REG04), none inside RETT". That counted the
            // ALU-bus port only. B has a SECOND port, destination 229 D,DAC,REG05, loaded from the
            // address unit's result in the same word; DacReg05SweepTests lists its 12 writers and
            // every one is a frame-base commit - ENTS_END, ENTF_1/2, ENTSN_END, ENTFN_4, ENTM_4,
            // INIT_3, RET_SU, ENTT_STARTE+10 and RETT_USTS+16 (0o14504, inside RETT). Measured on
            // CPU-STAT's trap handler on the ND-5000 harness: ENTT never moved B to THA+256 while
            // that port was a dead latch, the `call` after it framed at old-B+0x18 and RETT
            // restored P from old-B+20 (0x000001A4), which SINTRAN reported as "Illegal physical
            // segment". With the port modelled, RETT restores B from the frame's arg4 slot
            // exactly as the functional engine's `regs.B = savedB` does - that assignment was
            // never scaffolding, it was the hardware. NDIX's `lregbl` at the end of ITS handler
            // restores the register BLOCK; B is restored by RETT itself either way.
            //
            // So the two engines now agree on everything; seeded arg4 is 0, so B comes back 0 on
            // both. RettRestoresFrameTests pins the non-zero case (P, L and B from the frame).
            Assert.That(r.Micro.B, Is.EqualTo(r.Functional.B),
                $"RETT must restore B from the frame's arg4 slot on BOTH engines (D,DAC,REG05 at RETT_USTS+16); micro=0x{r.Micro.B:X8} functional=0x{r.Functional.B:X8}");
            Assert.That(r.Functional.B, Is.EqualTo(0u), "seeded arg4 is 0, so the restored B is 0");
            Assert.That(r.Diff, Is.Empty,
                $"RETT: no state may differ between the engines any more: {r.Diff}");
        }
    }
}
