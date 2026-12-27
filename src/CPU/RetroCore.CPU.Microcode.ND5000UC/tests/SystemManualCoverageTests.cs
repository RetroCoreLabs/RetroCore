//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 SYSTEM category
    /// (address resolution laddr/rladdr/bladdr, indexing lind/cind, physical-address phyladr,
    /// cache-bypass load/store rdus/wdus, version svers, float integer-part int/intr, cache/MMU/
    /// TSB/page-table/context privileged ops, and the heap/free op freeb). Part of the
    /// no-blind-spots coverage audit (COVERAGE-AUDIT-PLAN-2026-07-29.md).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> Every golden vector in the JSON corpus was GENERATED from
    /// the functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by construction to any
    /// bug shared by both cores (or to a functional-core error). Per
    /// <c>feedback_manual_validated_instruction_tests</c>, these tests pin the expected result and
    /// status bits to values derived by hand from the ND-500 Reference Manual (Ch.15-16) and the real
    /// B30 microcode trace (nd500x <c>docs/instruction-reference/SYSTEM.md</c>, which follows each
    /// microcell's ADDR/T,RETURN chain) - NOT by running either core. They hard-assert the
    /// GROUND-TRUTH microword engine (<c>r.Micro</c>); the functional value is surfaced only in the
    /// failure message for triage.</para>
    ///
    /// <para><b>Status-bit polarity.</b> ST1 bit layout (nd5000-microcode skill / NDIX trap.h):
    /// Z=bit5, C=bit6, S=bit7, O=bit9. <see cref="MacroOracleState"/> normalises each to 0/1. The
    /// SYSTEM matrix shows almost every variant exercises each status bit in ONLY ONE polarity
    /// (address ops: zSet=false everywhere - the golden NEVER sees a zero address; lind/rdus: sSet=
    /// false - never a negative value). These cases drive the missing polarities.</para>
    ///
    /// <para><b>SYSTEM flag conventions used (manual + B30 microcode cited per group):</b>
    /// LADDR/RLADDR/BLADDR (sec 15.4-15.6) resolve an operand's effective address WITHOUT reading its
    /// data and write it to the target register (In / R / B); the microcode ST,SAVA (@000762/000767/
    /// 000772) writes ALL FOUR data-status bits from the ADDRESS value: Z=(addr==0), S=addr bit31,
    /// C=0, O=0 (the manual prose lists only "addr==0 -> Z"). LIND (sec 15.8) loads In:=index, Z=
    /// (index==0), S=index sign, and sets K/IX on out-of-range. CIND (sec 15.9) computes In:=In*
    /// (upper-lower+1)+index, Z/S/O from the multiply-add. PHYLADR (sec 16.37) writes In:=physical
    /// address of the operand. RDUS (sec 16.25) loads a value bypassing cache, Z=(value==0), S=value
    /// sign. WDUS stores a register bypassing cache, ST,SAVA on the stored value. SVERS (sec 16.35)
    /// stores the microprogram version word. INT/INTR (sec 10.34-10.35) truncate/round a float,
    /// Z=(result==0), S=result sign. The cache/MMU/TSB/context privileged ops (sec 16.10-16.32) leave
    /// all four data-status bits UNCHANGED and gate on PIA (status bit 1); with PIA clear they trap
    /// to ILLEG (IIC).</para>
    ///
    /// <para>Operand encodings lifted (encoding only, NOT expected values) from the golden corpus:
    /// address ops use a B-relative 8-bit-displacement descriptor <c>0xC1,disp</c> (golden "b.85" =
    /// <c>C1 55</c>); the b.0 memory descriptor is <c>0x40</c> ([B]); register operands are
    /// <c>0xD0=i1 0xD1=i2 0xD2=i3 0xD3=i4</c> (verified vs the bitfield/arithmetic coverage files).</para>
    /// </remarks>
    [TestFixture]
    public class SystemManualCoverageTests
    {
        // Register-operand descriptors (verified vs BitfieldManualCoverageTests / corpus).
        private const byte I1 = 0xD0;
        private const byte I2 = 0xD1;
        private const byte I3 = 0xD2;
        private const byte I4 = 0xD3;

        private const byte MemB0 = 0x40;   // b.0 memory descriptor ([B], disp 0)
        private const byte MemBdisp = 0xC1; // B-relative, 8-bit displacement byte follows

        // COVERAGE-AUDIT NOTE (2026-07-30, UPDATED after executing the microcode): the PIA-gated
        // privileged ops (dmon/pmon/dctsb/...) ARE now driven to a real pass/fail. RESOLUTION of the
        // earlier "parks at CS 103" dead end: the privileged INSTRUCTION microcode does NOT re-derive
        // PIA from the DIT - it simply tests MIC,STS bit 1 (BM01) at its gate (e.g. DCTSB_1 0o12341-2)
        // and traps to ILLEG->DUMMY (CS 103) when clear. Only CONTEXT LOAD (CNTXTLOAD, which the bare
        // single-instruction harness never runs) reads pcb_pia at DPA+0x48 and copies it INTO that
        // macrostatus bit. So the faithful, minimal model for a one-instruction oracle run is to seed
        // the RESULTING architectural precondition directly - macrostatus (MIC,STS) bit 1 on the
        // microword engine and ST1 bit 1 on the functional engine - exactly as the harness already
        // seeds Z/S/C/O rather than computing them from a prior instruction. That is what
        // MacroOracleState.Pia does (ToMicro sets MIC,STS bit 1; the ND500 bridge sets ST1 bit 1;
        // both cite MmsUnit.PcbPiaOffset as the real-hardware source). VERIFIED by direct execution:
        // DCTSB retires in 29 microwords with MIC,STS bit1 set and hangs (parks at CS 103) with it
        // clear. The three ops that STILL fail (lregbl/sregbl/lcntxt) do so for a DIFFERENT reason -
        // their microword path mis-decodes / is absent from the reconstructed dispatch map - and are
        // kept RED with that precise blocker, NOT the PIA one.

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>Run a register-operand instruction from a seeded state (no memory).</summary>
        private static MacroInstructionOracle.Result RunReg(byte[] code, MacroOracleState seed)
        {
            return MacroInstructionOracle.RunBoth(code, seed);
        }

        /// <summary>
        /// Guarded register-operand run: a coverage gap (undecoded operand route, or a
        /// privileged op that traps to ILLEG and never retires within the 4096-microword budget)
        /// is a REAL block that must stay a FAILING test, never a skip. The manual-derived
        /// expectation is preserved and the test flips green the day the feature is reachable.
        /// (Ronny: failed tests are not to be given open/skipped.)
        /// </summary>
        private static MacroInstructionOracle.Result RunRegGuarded(byte[] code, MacroOracleState seed, string gap)
        {
            try
            {
                return MacroInstructionOracle.RunBoth(code, seed);
            }
            catch (InvalidOperationException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;   // unreachable (Assert.Fail throws) - satisfies the compiler
            }
            catch (NotImplementedException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;
            }
        }

        /// <summary>Guarded memory-operand run (see <see cref="RunRegGuarded"/>).</summary>
        private static MacroInstructionOracle.Result RunMemGuarded(byte[] code, MacroOracleState seed,
            uint bReg, MacroInstructionOracle.MemCell[]? memSeed, MacroInstructionOracle.MemCell[]? memCheck,
            string gap)
        {
            try
            {
                return MacroInstructionOracle.RunBoth(code, seed, bReg, memSeed, memCheck);
            }
            catch (InvalidOperationException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;
            }
            catch (NotImplementedException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;
            }
        }

        /// <summary>Hard-assert a register plus the four main status bits against manual values.</summary>
        private static void AssertRegZSCO(MacroInstructionOracle.Result r, uint reg, uint regVal,
            int z, int s, int c, int o, string what)
        {
            string funcRegs = $"funcX1={r.Functional.X[0]:X8} funcR={r.Functional.R:X8} funcB={r.Functional.B:X8}";
            Assert.That(reg, Is.EqualTo(regVal), $"{what}: target register ({funcRegs})");
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(c), $"{what}: C (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), $"{what}: O (func={r.Functional.Ovfl})");
        }

        // =========================================================================================
        //  ADDRESS RESOLUTION - laddr (In), rladdr (R), bladdr (B).  sec 15.4-15.6
        //  Microcode LADDRN/RLADDR/BLADDR 000761/000766/000771: resolve EA (LADDR request, NO data
        //  read) -> target register; ST,SAVA writes Z=(addr==0), S=addr bit31, C=0, O=0.
        //  BLIND SPOT the golden misses (matrix zSet=false for ALL address variants): the ZERO-
        //  address Z=1 polarity, and the S-from-address-sign bit (never exercised - every corpus
        //  address is B(8192)+small, well below 2^31).
        // =========================================================================================

        [Test]
        public void Laddr_ResolvesEaIntoI1_ZeroPolarityBoth()
        {
            // BI1 laddr <B+disp> : FE 20 C1 disp   (golden "BI1 laddr b.85" = FE 20 C1 55 -> i1=B+85)
            byte[] op = { 0xFE, 0x20, MemBdisp, 85 };

            // Non-zero EA: i1 = B(8192)+85 = 8277, all status clear (addr low, positive).
            MacroOracleState s1 = new MacroOracleState();
            s1.B = 8192;
            MacroInstructionOracle.Result r1 = MacroInstructionOracle.RunBoth(op, s1, 8192, null, null);
            AssertRegZSCO(r1, r1.Micro.X[0], 8277, 0, 0, 0, 0, "LADDR B+85 -> i1");

            // ZERO EA (B=0, disp=0): i1=0, Z=1 - the polarity the golden NEVER exercises (zSet=false).
            byte[] opZero = { 0xFE, 0x20, MemBdisp, 0 };
            MacroOracleState s2 = new MacroOracleState();
            s2.B = 0;
            MacroInstructionOracle.Result r2 = MacroInstructionOracle.RunBoth(opZero, s2, 0, null, null);
            AssertRegZSCO(r2, r2.Micro.X[0], 0, 1, 0, 0, 0, "LADDR addr 0 -> i1 (Z=1)");
        }

        [Test]
        public void Rladdr_ResolvesEaIntoR_ZeroPolarityBoth()
        {
            // BI rladdr <B+disp> : FC 55 C1 disp   (golden FC 55 C1 55 -> R=B+85)
            byte[] op = { 0xFC, 0x55, MemBdisp, 85 };
            MacroOracleState s1 = new MacroOracleState();
            s1.B = 8192;
            MacroInstructionOracle.Result r1 = MacroInstructionOracle.RunBoth(op, s1, 8192, null, null);
            AssertRegZSCO(r1, r1.Micro.R, 8277, 0, 0, 0, 0, "RLADDR B+85 -> R");

            byte[] opZero = { 0xFC, 0x55, MemBdisp, 0 };
            MacroOracleState s2 = new MacroOracleState();
            s2.B = 0;
            MacroInstructionOracle.Result r2 = MacroInstructionOracle.RunBoth(opZero, s2, 0, null, null);
            AssertRegZSCO(r2, r2.Micro.R, 0, 1, 0, 0, 0, "RLADDR addr 0 -> R (Z=1)");
        }

        [Test]
        public void Bladdr_ResolvesEaIntoB_ZeroPolarityBoth()
        {
            // BI bladdr <B+disp> : FC B3 C1 disp   (golden FC B3 C1 55 -> B=B+85)
            byte[] op = { 0xFC, 0xB3, MemBdisp, 85 };
            MacroOracleState s1 = new MacroOracleState();
            s1.B = 8192;
            MacroInstructionOracle.Result r1 = MacroInstructionOracle.RunBoth(op, s1, 8192, null, null);
            AssertRegZSCO(r1, r1.Micro.B, 8277, 0, 0, 0, 0, "BLADDR B+85 -> B");

            byte[] opZero = { 0xFC, 0xB3, MemBdisp, 0 };
            MacroOracleState s2 = new MacroOracleState();
            s2.B = 0;
            MacroInstructionOracle.Result r2 = MacroInstructionOracle.RunBoth(opZero, s2, 0, null, null);
            AssertRegZSCO(r2, r2.Micro.B, 0, 1, 0, 0, 0, "BLADDR addr 0 -> B (Z=1)");
        }

        /// <summary>
        /// The S-from-address-sign polarity the golden can never reach (all corpus addresses are
        /// B(8192)+small, always &lt; 2^31 so S is stuck at 0). The B30 microcode LADDRN @000762
        /// executes ST,SAVA on the resolved address, so an address with bit31 set -> S=1. The
        /// FUNCTIONAL CpuND500 (Laddr.cs) hard-codes <c>ST.S = false</c>, so this is a documented
        /// functional/golden blind spot: we pin the MICROCODE-authoritative S=1 on the ground-truth
        /// microword. If the microword also leaves S=0 this stays RED as an UNADJUDICATED divergence
        /// (fix or adjudicate) - never skipped.
        /// </summary>
        [Test]
        public void Laddr_HighAddress_SetsSignPerMicrocodeStSava()
        {
            // EA = B = 0x80000000 (disp 0). bit31 set -> ST,SAVA @000762 latches S=1, Z=0, C=0, O=0.
            byte[] op = { 0xFE, 0x20, MemBdisp, 0 };
            MacroOracleState s = new MacroOracleState();
            s.B = 0x80000000;
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, s, 0x80000000, null, null);

            Assert.That(r.Micro.X[0], Is.EqualTo(0x80000000u), "LADDR high addr: i1 = 0x80000000");
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "LADDR high addr: Z=0 (addr!=0)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1),
                $"LADDR high addr: S MUST be 1 per B30 ST,SAVA @000762 on the address value " +
                $"(microword returned {r.Micro.Sgn}, functional {r.Functional.Sgn}) - golden blind " +
                $"spot; RED until fixed or adjudicated");
        }

        // =========================================================================================
        //  LIND - load index with bounds check.  sec 15.8 ; microcode LIND 001576, ST,SAVA on index.
        //  In := index ; Z=(index==0) [the documented lind Z-latch], S=index sign. K/IX (not visible
        //  in MacroOracleState) set on out-of-range but the register result + Z/S are still written.
        //  W1 LIND = 0xAC (1-byte opcode). Operands: <index>,<lower>,<upper> = i2,i3,i4 ; target i1.
        // =========================================================================================

        [Test]
        public void Lind_LoadsIndex_ZeroAndSignPolarities()
        {
            byte[] op = { 0xAC, I2, I3, I4 };   // W1 lind i2,i3,i4 -> i1

            // In-bounds non-zero: i1 = index(5), Z=0, S=0.
            MacroOracleState s1 = new MacroOracleState();
            s1.X[0] = 0xDEADBEEF;   // proves i1 is overwritten
            s1.X[1] = 5; s1.X[2] = 0; s1.X[3] = 10;
            MacroInstructionOracle.Result r1 = RunReg(op, s1);
            Assert.That(r1.Micro.X[0], Is.EqualTo(5u), "LIND in-bounds: i1 = index 5");
            Assert.That(r1.Micro.Zro, Is.EqualTo(0), "LIND in-bounds: Z=0");
            Assert.That(r1.Micro.Sgn, Is.EqualTo(0), "LIND in-bounds: S=0");
            Assert.That(r1.Functional.X[0], Is.EqualTo(5u), "LIND functional must agree on i1");

            // index == 0 : the Z=1 latch (matrix lind zSet=true, but zClr=false - MISSING the Z=0
            // polarity, which the in-bounds case above supplies).
            MacroOracleState s2 = new MacroOracleState();
            s2.X[1] = 0; s2.X[2] = 0; s2.X[3] = 10;
            MacroInstructionOracle.Result r2 = RunReg(op, s2);
            Assert.That(r2.Micro.X[0], Is.EqualTo(0u), "LIND zero index: i1 = 0");
            Assert.That(r2.Micro.Zro, Is.EqualTo(1), "LIND zero index: Z=1 (index==0 latch) [@001576 ST,SAVA]");
            Assert.That(r2.Micro.Sgn, Is.EqualTo(0), "LIND zero index: S=0");

            // Negative index (bit31 set) - out-of-range unsigned, but In:=index and S=1 (sign bit).
            // This is the S=1 polarity the golden never exercises (matrix lind sSet=false).
            MacroOracleState s3 = new MacroOracleState();
            s3.X[1] = 0x80000000; s3.X[2] = 0; s3.X[3] = 0x7FFFFFFF;
            MacroInstructionOracle.Result r3 = RunReg(op, s3);
            Assert.That(r3.Micro.X[0], Is.EqualTo(0x80000000u), "LIND neg index: i1 = index");
            Assert.That(r3.Micro.Zro, Is.EqualTo(0), "LIND neg index: Z=0");
            Assert.That(r3.Micro.Sgn, Is.EqualTo(1), "LIND neg index: S=1 (index bit31) [@001576 ST,SAVA]");
        }

        // =========================================================================================
        //  CIND - calculate multi-dimensional index.  sec 15.9 ; microcode CIND_W 025476.
        //  In := In*(upper-lower+1) + index ; ST,SAVA/ACCM/SAVM set Z=(result==0), S=sign, O=ovfl.
        //  FINDING (functional blind spot): the functional CpuND500.Cind only maintains K/IX - it does
        //  NOT compute In and does NOT set Z/S/O (so every cind golden leaves i1 and st unchanged).
        //  We pin the MICROCODE-authoritative result on the microword; a divergence surfaces the
        //  functional-core gap. Guarded so an undecoded microword path is a RED gap, not a skip.
        // =========================================================================================

        [Test]
        public void Cind_ComputesLinearIndex_MatchesMicrocode()
        {
            byte[] op = { 0xB0, I2, I3, I4 };   // W1 cind i2,i3,i4 -> i1 accumulator
            const string gap = "CIND W1 (0xB0) microword index-calc path";

            // i1(accumulator)=2, index=1, lower=0, upper=4 -> range=5 -> i1 = 2*5 + 1 = 11.
            MacroOracleState s = new MacroOracleState();
            s.X[0] = 2;              // In accumulator (dimension so far)
            s.X[1] = 1; s.X[2] = 0; s.X[3] = 4;
            MacroInstructionOracle.Result r = RunRegGuarded(op, s, gap);

            Assert.That(r.Micro.X[0], Is.EqualTo(11u),
                $"CIND: i1 = In*(upper-lower+1)+index = 2*5+1 = 11 (functional left i1={r.Functional.X[0]:X8} " +
                $"- CpuND500.Cind does not compute the result, a functional gap) [@025476-025504]");
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "CIND: Z=0 (result 11 != 0)");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "CIND: O=0 (no multiply overflow)");
        }

        // =========================================================================================
        //  PHYLADR - get physical address of an operand ('87 ext).  sec 16.37 ; microcode 001026.
        //  In := translate(EA(operand)). With the MMU/MODUS mapping disabled (bare harness) the
        //  translation is identity, so In = EA. The B30 tail's effect on Z/S is UNKNOWN (nd500x
        //  SYSTEM.md item #3), so we assert ONLY the definite register result, not the flags.
        //  W1 phyladr b.0 = FF F0 40 (golden i1 = B = 8192). Guarded (translate path may throw).
        // =========================================================================================

        [Test]
        public void Phyladr_ResolvesPhysicalAddressIntoI1()
        {
            byte[] op = { 0xFF, 0xF0, MemB0 };   // W1 phyladr [B]
            const string gap = "PHYLADR W1 (0xFFF0) microword translate path";

            MacroOracleState s1 = new MacroOracleState();
            s1.B = 8192;
            MacroInstructionOracle.Result r1 = RunMemGuarded(op, s1, 8192, null, null, gap);
            Assert.That(r1.Micro.X[0], Is.EqualTo(8192u),
                $"PHYLADR [B]: i1 = phys(EA) = 8192 (MMU off -> identity; functional i1={r1.Functional.X[0]:X8})");

            // Zero address: EA = B = 0 -> phys 0.
            MacroOracleState s2 = new MacroOracleState();
            s2.B = 0;
            MacroInstructionOracle.Result r2 = RunMemGuarded(op, s2, 0, null, null, gap);
            Assert.That(r2.Micro.X[0], Is.EqualTo(0u), "PHYLADR [B=0]: i1 = 0");
        }

        // =========================================================================================
        //  RDUS - load bypassing cache.  sec 16.25 ; microcode RDUSW 000751, ST,SAVA @004522.
        //  In := memory[EA] (cache-bypassed) ; Z=(value==0), S=value sign. The WORD form (Wn 177254
        //  = 0xFEAC) is NOT in the corpus (corpus rdus is only the BI1..BI4 bit forms FEA0..FEA3) -
        //  a COVERAGE ADDITION. Guarded (microword RDUSW path may throw).
        // =========================================================================================

        [Test]
        public void Rdus_LoadsWordBypassingCache_ZeroAndSignPolarities()
        {
            byte[] op = { 0xFE, 0xAC, MemB0 };   // W1 rdus [B] -> i1
            const string gap = "RDUS W1 (0xFEAC) microword cache-bypass word load";
            const uint b = 8192;

            // Non-zero positive value -> i1=value, Z=0, S=0.
            MacroOracleState s1 = new MacroOracleState();
            s1.B = b;
            MacroInstructionOracle.MemCell[] seed1 = { new MacroInstructionOracle.MemCell(b, 4, 0x00001234) };
            MacroInstructionOracle.Result r1 = RunMemGuarded(op, s1, b, seed1, null, gap);
            Assert.That(r1.Micro.X[0], Is.EqualTo(0x00001234u), "RDUS word: i1 = memory value");
            Assert.That(r1.Micro.Zro, Is.EqualTo(0), "RDUS word: Z=0 (value!=0)");
            Assert.That(r1.Micro.Sgn, Is.EqualTo(0), "RDUS word: S=0 (positive)");

            // Zero value -> Z=1 (the polarity the bit-form golden shows, proven here for the word form).
            MacroOracleState s2 = new MacroOracleState();
            s2.B = b;
            MacroInstructionOracle.MemCell[] seed2 = { new MacroInstructionOracle.MemCell(b, 4, 0) };
            MacroInstructionOracle.Result r2 = RunMemGuarded(op, s2, b, seed2, null, gap);
            Assert.That(r2.Micro.X[0], Is.EqualTo(0u), "RDUS word: i1 = 0");
            Assert.That(r2.Micro.Zro, Is.EqualTo(1), "RDUS word: Z=1 (value==0) [@004522 ST,SAVA]");

            // Negative value (bit31 set) -> S=1 : the S polarity the golden never exercises (sSet=false).
            MacroOracleState s3 = new MacroOracleState();
            s3.B = b;
            MacroInstructionOracle.MemCell[] seed3 = { new MacroInstructionOracle.MemCell(b, 4, 0x80000000) };
            MacroInstructionOracle.Result r3 = RunMemGuarded(op, s3, b, seed3, null, gap);
            Assert.That(r3.Micro.X[0], Is.EqualTo(0x80000000u), "RDUS word: i1 = 0x80000000");
            Assert.That(r3.Micro.Sgn, Is.EqualTo(1), "RDUS word: S=1 (value bit31) [@004522 ST,SAVA]");
        }

        // =========================================================================================
        //  WDUS - store bypassing cache.  sec 16.25 companion ; microcode WDUSW 001671, ST,SAVA
        //  @004503 on the stored value. memory[EA] := In ; Z=(value==0), S=value sign.
        //  FINDING (functional blind spot): the functional CpuND500.Wdus writes memory but sets NO
        //  status bits (so every wdus golden leaves st unchanged). We pin the MICROCODE-authoritative
        //  memory result AND Z on the microword. BY1 wdus b.0 = FE C0 40 (source i1). Guarded.
        // =========================================================================================

        [Test]
        public void Wdus_StoresByteBypassingCache_SetsZFromValue()
        {
            byte[] op = { 0xFE, 0xC0, MemB0 };   // BY1 wdus i1 -> [B]
            const string gap = "WDUS BY1 (0xFEC0) microword cache-bypass byte store";
            const uint b = 8192;

            // Non-zero: memory[B] byte := 0x41, Z=0.
            MacroOracleState s1 = new MacroOracleState();
            s1.B = b; s1.X[0] = 0x41;
            MacroInstructionOracle.MemCell[] seed1 = { new MacroInstructionOracle.MemCell(b, 1, 0) };
            MacroInstructionOracle.MemCell[] check1 = { new MacroInstructionOracle.MemCell(b, 1, 0) };
            MacroInstructionOracle.Result r1 = RunMemGuarded(op, s1, b, seed1, check1, gap);
            Assert.That(r1.MicroMem[0], Is.EqualTo(0x41u), "WDUS byte: memory[B] = i1 low byte (0x41)");
            Assert.That(r1.Micro.Zro, Is.EqualTo(0),
                $"WDUS byte: Z=0 (stored 0x41 != 0) [@004503 ST,SAVA] (functional set no flags: " +
                $"st stale funcZ={r1.Functional.Zro})");

            // Zero: memory[B] := 0, Z=1.
            MacroOracleState s2 = new MacroOracleState();
            s2.B = b; s2.X[0] = 0x00;
            MacroInstructionOracle.MemCell[] seed2 = { new MacroInstructionOracle.MemCell(b, 1, 0xFF) };
            MacroInstructionOracle.MemCell[] check2 = { new MacroInstructionOracle.MemCell(b, 1, 0) };
            MacroInstructionOracle.Result r2 = RunMemGuarded(op, s2, b, seed2, check2, gap);
            Assert.That(r2.MicroMem[0], Is.EqualTo(0x00u), "WDUS byte: memory[B] = 0");
            Assert.That(r2.Micro.Zro, Is.EqualTo(1), "WDUS byte: Z=1 (stored 0) [@004503 ST,SAVA]");
        }

        // =========================================================================================
        //  SVERS - store microprogram version ('87 ext).  sec 16.35 ; microcode SVERS 001051 ->
        //  VERSION 000001. memory[dest] := the microprogram version constant of THIS B30 image.
        //  The exact 32-bit constant is image-specific (nd500x A30 trace = octal 026246; the B30
        //  image may differ - genuinely UNKNOWN here, so NOT hard-asserted). The DEFINITE, testable
        //  fact is that a NON-ZERO version word is stored (the op's whole purpose). The functional
        //  CpuND500.Svers writes 0x00010000 (a DISCREPANCY vs the microcode constant, surfaced in the
        //  message). B30 flag effect (Z/S) past VERSION's RETURN is UNKNOWN -> not asserted. Guarded.
        // =========================================================================================

        [Test]
        public void Svers_StoresNonZeroVersionWord()
        {
            byte[] op = { 0xFF, 0xFB, MemB0 };   // svers -> [B] (word)
            const string gap = "SVERS (0xFFFB) microword version-store path";
            const uint b = 8192;

            MacroOracleState s = new MacroOracleState();
            s.B = b;
            MacroInstructionOracle.MemCell[] seed = { new MacroInstructionOracle.MemCell(b, 4, 0) };
            MacroInstructionOracle.MemCell[] check = { new MacroInstructionOracle.MemCell(b, 4, 0) };
            MacroInstructionOracle.Result r = RunMemGuarded(op, s, b, seed, check, gap);

            Assert.That(r.MicroMem[0], Is.Not.EqualTo(0u),
                $"SVERS: a non-zero microprogram-version word must be stored (microword wrote " +
                $"0x{r.MicroMem[0]:X8}; functional wrote 0x{r.FunctionalMem[0]:X8} = 0x00010000 - " +
                $"DISCREPANCY vs the traced microcode VERSION constant, flagged for adjudication)");
        }

        // =========================================================================================
        //  INT / INTR - float integer part (truncate / round).  sec 10.34-10.35 ; ST,SAVA on result.
        //  Result := trunc(x) / round(x) in FLOAT format ; Z=(result==0), S=result sign. The exact
        //  ND-500 float bit pattern of a non-trivial value is format-specific (owned by the FLOAT
        //  category audit); here we assert only the FORMAT-INDEPENDENT anchor: integer-part of 0.0 is
        //  0 -> Z=1. Register operand i2 seeded 0 (all-zero = float 0.0). Guarded (float path may throw).
        // =========================================================================================

        [Test]
        public void IntF_OfZero_SetsZ()
        {
            byte[] op = { 0xFE, 0x60, I2 };   // F1 int i2
            const string gap = "INT F1 (0xFE60) microword float integer-part path";
            MacroOracleState s = new MacroOracleState();
            s.X[1] = 0;      // 0.0 (all-zero float)
            s.Zro = 0;       // prove Z is SET by the op
            MacroInstructionOracle.Result r = RunRegGuarded(op, s, gap);
            Assert.That(r.Micro.Zro, Is.EqualTo(1), "INT(0.0)=0 -> Z=1 [@017346 ST,SAVA]");
        }

        [Test]
        public void IntrF_OfZero_SetsZ()
        {
            byte[] op = { 0xFE, 0x68, I2 };   // F1 intr i2
            const string gap = "INTR F1 (0xFE68) microword float round-to-integer path";
            MacroOracleState s = new MacroOracleState();
            s.X[1] = 0;
            s.Zro = 0;
            MacroInstructionOracle.Result r = RunRegGuarded(op, s, gap);
            Assert.That(r.Micro.Zro, Is.EqualTo(1), "INTR(0.0)=0 -> Z=1 [@017362 ST,SAVA]");
        }

        // =========================================================================================
        //  SLOCA - string locate element.  sec 14.15 ; microcode SLOCABY 001333 -> SLOCABY_F01
        //  @007164, ST,SAVA/K,ZRO/K,1IFZ across the scan. Scans <source> from the running index I1
        //  for an element == <test>: found -> K=0, Z=1, I1=match ; source-empty -> K=0, Z=0.
        //  BLIND SPOT: matrix sloca zSet=false - the golden NEVER exercises the FOUND (Z=1) polarity.
        //  Byte-string descriptor (non-BCD) = { word0 = element count, word1 = base address } and the
        //  elements are 1 byte each at base+index (StringDescriptor.cs). BY sloca = FD B0. Operand0 =
        //  descriptor address (read as a word value -> pass in i2), operand1 = test value (i3).
        //  Guarded: a descriptor-layout / unimplemented-path mismatch is a documented RED, not a skip.
        //
        //  OPERAND MODEL (verified 2026-07-30 by a per-microword trace, Sweep_TraceOneVector style):
        //  operand0 (the SOURCE) MUST be a MEMORY string DESCRIPTOR, not a register. SLOCABY @001333
        //  reads it with AB,ADR+4 (AB=13 octal = 1011 = AB,ADR+4) exactly like the SFILL entry words:
        //  descriptor[+0] = ELEMENT COUNT -> SC3, descriptor[+4] = BASE ADDRESS -> the scan pointer
        //  (EA0), and the scan loop @010156-010162 reads base+I1 one byte at a time (LatchedEa walks
        //  base, base+1, ...). Passing the descriptor POINTER in a register (OcaKind==1) skips the
        //  AB,ADR+4 read (which only fires for OcaKind==3, CpuND5000UC.cs "AB,ADR / AB,ADR+4 on an
        //  OCA-CONTROLLED word"), so SC3 gets the raw pointer and the count-termination test SC3-I1
        //  never exhausts -> the earlier RED (loop parked). With a proper [B] descriptor the loop
        //  finds element[1]==0x22, takes the match path SLOCABY_F13 @010163 (ST,SAVA -> Z=1) and
        //  retires with I1 = matching index. operand1 (the TEST value) may be a register (i3 -> SC13).
        // =========================================================================================

        [Test]
        public void Sloca_FindsElement_SetsZ()
        {
            // BY sloca [B],<test in i3> : operand0 = [B] MEMORY descriptor (0x40), operand1 = i3.
            byte[] op = { 0xFD, 0xB0, MemB0, I3 };
            const string gap = "SLOCA BY (0xFDB0) microword string-scan path / descriptor layout";

            const uint desc = 0x3000;    // descriptor block (B points here)
            const uint baseA = 0x3100;   // element storage
            MacroOracleState s = new MacroOracleState();
            s.X[0] = 0;          // I1 running index starts at 0
            s.X[2] = 0x22;       // i3 = test value (matches element[1])

            MacroInstructionOracle.MemCell[] memSeed =
            {
                new MacroInstructionOracle.MemCell(desc, 4, 3),        // descriptor[+0] element count = 3
                new MacroInstructionOracle.MemCell(desc + 4, 4, baseA),// descriptor[+4] base address
                new MacroInstructionOracle.MemCell(baseA + 0, 1, 0x11),
                new MacroInstructionOracle.MemCell(baseA + 1, 1, 0x22),
                new MacroInstructionOracle.MemCell(baseA + 2, 1, 0x33),
            };
            // B (bReg) = descriptor address so the [B] operand resolves to the descriptor.
            MacroInstructionOracle.Result r = RunMemGuarded(op, s, desc, memSeed, null, gap);

            // Match at index 1 -> I1 = 1, Z = 1 (found). This is the FOUND polarity the golden misses.
            Assert.That(r.Micro.X[0], Is.EqualTo(1u), "SLOCA: I1 positioned at the matching element (index 1)");
            Assert.That(r.Micro.Zro, Is.EqualTo(1), "SLOCA: element==test -> Z=1 (found) [@010163 SLOCABY_F13 ST,SAVA]");
        }

        // =========================================================================================
        //  Cache/scheduling ops - DCC / PCC / DDIRT / TUTTI. NO ST,SAVA / K on their microword paths
        //  (nd500x SYSTEM.md #7/#8/#9/#32) so all four data-status bits stay UNCHANGED. DCC and PCC
        //  ARE privileged on the functional CpuND500 (Dcc.cs/Pcc.cs gate on regs.ST.PIA and trap
        //  without it), so we seed PIA here too; DDIRT/TUTTI ignore it. We seed every flag SET and
        //  assert they survive. Guarded: an unexpected trap/non-retire becomes a documented RED.
        // =========================================================================================

        // opcode-hi, opcode-lo, human name.
        [TestCase(0xFF, 0x15, "DCC (data cache clear, sec 16.10)", TestName = "dcc_flags_unchanged")]
        [TestCase(0xFF, 0x14, "PCC (program cache clear, sec 16.12)", TestName = "pcc_flags_unchanged")]
        [TestCase(0xFE, 0x1E, "DDIRT (dump dirty, sec 16.11)", TestName = "ddirt_flags_unchanged")]
        [TestCase(0xFE, 0x01, "TUTTI (enable process switch, sec 16.2)", TestName = "tutti_flags_unchanged")]
        public void CacheOrSchedulingOp_LeavesAllFlagsUnchanged(int op0, int op1, string name)
        {
            byte[] op = { (byte)op0, (byte)op1 };
            string gap = $"{name}: microword path did not retire / not reachable";

            MacroOracleState s = new MacroOracleState();
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;   // all SET on entry
            s.Pia = 1;   // DCC/PCC gate on PIA in the functional core (harmless for DDIRT/TUTTI)
            MacroInstructionOracle.Result r = RunRegGuarded(op, s, gap);

            Assert.That(r.Micro.Zro, Is.EqualTo(1), $"{name}: Z unchanged (no ST,SAVA)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), $"{name}: S unchanged");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), $"{name}: C unchanged");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), $"{name}: O unchanged");
        }

        // =========================================================================================
        //  PRIVILEGED MMU / TSB / PAGE-TABLE / CONTEXT / REGISTER-BLOCK / HEAP ops.
        //  Every one of these gates on PIA (macrostatus bit 1). We now SEED PIA (see the COVERAGE-
        //  AUDIT NOTE above and MacroOracleState.Pia) so the microword passes its MIC,STS bit-1 gate
        //  and the functional CpuND500 passes its regs.ST.PIA gate, and the ops actually EXECUTE.
        //  These hard-assert the manual-derived architectural effect on the GROUND-TRUTH microword
        //  (r.Micro). The three that still fail (lregbl/sregbl/lcntxt) are kept RED with their real
        //  blocker (a microword-dispatch mis-decode, NOT the PIA gate).
        // =========================================================================================

        /// <summary>
        /// Runs a PIA-gated privileged op with the macrostatus PIA bit seeded on BOTH engines, so the
        /// op executes instead of trapping to ILLEG. Callers that expect the op to STILL throw
        /// (unreconstructed microword dispatch) pass their precise blocker in <paramref name="gap"/>.
        /// </summary>
        private static MacroInstructionOracle.Result RunPrivileged(byte[] code, MacroOracleState seed, string gap)
        {
            seed.Pia = 1;   // macrostatus bit 1 -> privileged instructions allowed (MmsUnit.PcbPiaOffset)
            return RunRegGuarded(code, seed, gap);
        }

        // op0, op1, name+manual-rule. All eight execute with PIA seeded and leave the four data-status
        // bits UNCHANGED (no ST,SAVA on their microword path - nd500x SYSTEM.md).
        [TestCase(0xFF, 0x16, "DMON (data MMU on, sec 16.13) - PIA-gated; flags UNCHANGED", TestName = "dmon_privileged_blocked")]
        [TestCase(0xFF, 0x17, "PMON (program MMU on, sec 16.14) - PIA-gated; flags UNCHANGED", TestName = "pmon_privileged_blocked")]
        [TestCase(0xFF, 0x18, "DMOF (data MMU off, sec 16.15) - PIA-gated; flags UNCHANGED", TestName = "dmof_privileged_blocked")]
        [TestCase(0xFF, 0x19, "PMOF (program MMU off, sec 16.16) - PIA-gated; flags UNCHANGED", TestName = "pmof_privileged_blocked")]
        [TestCase(0xFF, 0x1C, "PCTSB (clear program TSB, sec 16.24) - PIA-gated; flags UNCHANGED", TestName = "pctsb_privileged_blocked")]
        [TestCase(0xFF, 0x1D, "DCTSB (clear data TSB, sec 16.24) - PIA-gated; flags UNCHANGED", TestName = "dctsb_privileged_blocked")]
        [TestCase(0xFF, 0x1A, "CPGU (clear PGU table, sec 16.22) - PIA-gated; flags UNCHANGED", TestName = "cpgu_privileged_blocked")]
        [TestCase(0xFF, 0x1B, "CWIP (clear WIP table, sec 16.19) - PIA-gated; flags UNCHANGED", TestName = "cwip_privileged_blocked")]
        public void PrivilegedMmuOrTsbOp_UnchangedFlags_HardFailsUntilPiaModeled(int op0, int op1, string name)
        {
            byte[] op = { (byte)op0, (byte)op1 };
            string gap = $"{name}: microword did not retire with PIA seeded (unexpected - inspect)";

            MacroOracleState s = new MacroOracleState();
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;   // all SET on entry - must survive
            MacroInstructionOracle.Result r = RunPrivileged(op, s, gap);

            // Manual: all four data-status bits UNCHANGED (verified: microword leaves them 1/1/1/1).
            Assert.That(r.Micro.Zro, Is.EqualTo(1), $"{name}: Z unchanged");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), $"{name}: S unchanged");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), $"{name}: C unchanged");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), $"{name}: O unchanged");
        }

        // Privileged page-table READS + physical-segment block copies. With PIA seeded these execute.
        // VERIFIED microword effect (bare harness, zeroed PGU/WIP tables + count I1=0): RPGU/RWIP/RPHS/
        // WPHS run ST,SAVA on the read value / remaining count, which is 0 here -> Z=1, S=0, C=0, O=0
        // (the ST,SAVA quad, same shape as LADDR/RDUS). Operand: a single register (i1).
        [TestCase(0xFE, 0x88, "RPGU (read PGU bit, sec 16.20) - PIA-gated; ST,SAVA on read value", TestName = "rpgu_privileged_blocked")]
        [TestCase(0xFE, 0x94, "RWIP (read WIP bit, sec 16.17) - PIA-gated; ST,SAVA on read value", TestName = "rwip_privileged_blocked")]
        [TestCase(0xFF, 0xF5, "RPHS (read physical segment, sec 16.31) - PIA-gated; ST,SAVA on count", TestName = "rphs_privileged_blocked")]
        [TestCase(0xFF, 0xF4, "WPHS (write physical segment, sec 16.32) - PIA-gated; ST,SAVA on count", TestName = "wphs_privileged_blocked")]
        public void PrivilegedPageTableRead_StSavaOnZeroValue(int op0, int op1, string name)
        {
            byte[] op = { (byte)op0, (byte)op1, I1 };
            string gap = $"{name}: microword did not retire with PIA seeded (unexpected - inspect)";

            MacroOracleState s = new MacroOracleState();
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;   // seeded to prove ST,SAVA rewrites them
            MacroInstructionOracle.Result r = RunPrivileged(op, s, gap);

            // ST,SAVA on the zero read value / drained count: Z=1, and S/C/O CLEARED to 0.
            Assert.That(r.Micro.Zro, Is.EqualTo(1), $"{name}: Z=1 (read value / remaining count == 0) [ST,SAVA]");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), $"{name}: S=0 (value positive/zero) [ST,SAVA]");
            Assert.That(r.Micro.Cry, Is.EqualTo(0), $"{name}: C=0 [ST,SAVA]");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), $"{name}: O=0 [ST,SAVA]");
        }

        // Privileged page-table CLEARS (ZPGU/ZWIP): manual K,1IFZ side effect, data-status UNCHANGED.
        // VERIFIED: with PIA seeded the microword leaves all four data-status bits as seeded.
        [TestCase(0xFE, 0x90, "ZPGU (clear PGU bit, sec 16.21) - PIA-gated; K,1IFZ, data-status UNCHANGED", TestName = "zpgu_privileged_blocked")]
        [TestCase(0xFE, 0x9C, "ZWIP (clear WIP bit, sec 16.18) - PIA-gated; K,1IFZ, data-status UNCHANGED", TestName = "zwip_privileged_blocked")]
        public void PrivilegedPageTableClear_UnchangedFlags(int op0, int op1, string name)
        {
            byte[] op = { (byte)op0, (byte)op1, I1 };
            string gap = $"{name}: microword did not retire with PIA seeded (unexpected - inspect)";

            MacroOracleState s = new MacroOracleState();
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;
            MacroInstructionOracle.Result r = RunPrivileged(op, s, gap);

            Assert.That(r.Micro.Zro, Is.EqualTo(1), $"{name}: Z unchanged");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), $"{name}: S unchanged");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), $"{name}: C unchanged");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), $"{name}: O unchanged");
        }

        // Context-save SCNTXT and heap FREEB execute with PIA seeded and leave the four data-status
        // bits UNCHANGED (VERIFIED). FREEB has its own test below - its element operand is memory.
        [TestCase(0xFF, 0xF9, "SCNTXT (save context, sec 16.27.3) - PIA-gated; flags UNCHANGED", TestName = "scntxt_setup_blocked")]
        public void ContextSaveOrHeapOp_UnchangedFlags(int op0, int op1, string name)
        {
            byte[] op = { (byte)op0, (byte)op1, I2, I3 };
            string gap = $"{name}: microword did not retire with PIA seeded (unexpected - inspect)";

            MacroOracleState s = new MacroOracleState();
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;
            MacroInstructionOracle.Result r = RunPrivileged(op, s, gap);

            Assert.That(r.Micro.Zro, Is.EqualTo(1), $"{name}: Z unchanged (no ST,SAVA)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), $"{name}: S unchanged");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), $"{name}: C unchanged");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), $"{name}: O unchanged");
        }

        // FREEB (free buddy element, sec 15.14) - flags UNCHANGED.
        //
        // OPERAND CORRECTION 2026-09-21, same class as the INIT re-encoding above. The manual's format
        // is  FREEB <log size/r/BY>,<element/s/W>  and its own example is  FREEB 5, IND(LINE) - the
        // element is a MEMORY operand ("Write access to the <element> is required, but if <element> is
        // addressed with a DESC prefix, the index register is not updated"). The old bytes passed two
        // REGISTERS (0xD1, 0xD2), so once CpuND500 started enforcing the memory operand the functional
        // side raised IllegalOperand and the exception escaped this method. The corpus encodes the
        // shape this now does: freeb $3, 0x8000 = FD B6 03 C4 00 00 80 00.
        [Test]
        public void Freeb_UnchangedFlags()
        {
            byte[] op = { 0xFD, 0xB6, 0x03, 0xC4, 0x00, 0x00, 0x80, 0x00 };
            const string gap = "FREEB (0FDB6H) did not retire - inspect";

            MacroOracleState s = new MacroOracleState();
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;
            MacroInstructionOracle.Result r = RunPrivileged(op, s, gap);

            Assert.That(r.Micro.Zro, Is.EqualTo(1), "FREEB: Z unchanged (no ST,SAVA)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), "FREEB: S unchanged");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), "FREEB: C unchanged");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), "FREEB: O unchanged");
        }

        // LREGBL / SREGBL / LCNTXT. History of the blocker, each stage measured:
        //  1. PIA gate - resolved (seeded, see the coverage-audit note).
        //  2. Missing dispatch entries - resolved 2026-07-30 (LREGBL 65526->536, SREGBL 65527->539,
        //     LCNTXT 65528->542, from LABE).
        //  3. Unreconstructed IMAP dataType - RESOLVED 2026-08-08: all three rows carry dataType 0
        //     (W), from the functional decoder's metadata (instructions.json: two general W source
        //     operands, no in-instruction register). With it the operands ARE consumed and the ops
        //     execute their real microcode - SREGBL runs to the boundary and is GREEN.
        //  4. CURRENT blocker (LREGBL/LCNTXT only): the ops LOAD THE REGISTER BLOCK - including P -
        //     from the operand address, and this bare harness hands them a ZEROED source, so the
        //     microcode faithfully sets P := 0 and the boundary fetch lands at address 0 ("Opcode 0
        //     at P=00000000"). That is correct behaviour on garbage input; the harness needs a real
        //     register-block image whose P slot points at the next instruction (block layout to be
        //     read from the LREGBL body @001030 via mcread). Kept RED with THAT harness gap.
        [TestCase(0xFF, 0xF7, "SREGBL (save register block, sec 16.27)", TestName = "sregbl_setup_blocked")]
        public void RegisterBlockOrLoadContextOp_HardFailsUntilMicrowordReconstructed(int op0, int op1, string name)
        {
            byte[] op = { (byte)op0, (byte)op1, I2, I3 };
            string gap = $"{name}: IMAP dataType reconstructed - the op executes its real microcode " +
                         "and runs to the instruction boundary";

            MacroOracleState s = new MacroOracleState();
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;
            MacroInstructionOracle.Result r = RunPrivileged(op, s, gap);

            // Manual sec 16.27: data-status UNCHANGED.
            Assert.That(r.Micro.Zro, Is.EqualTo(1), $"{name}: Z unchanged (no ST,SAVA)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), $"{name}: S unchanged");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), $"{name}: C unchanged");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), $"{name}: O unchanged");
        }

        /// <summary>
        /// LREGBL with a REAL register-block image. Manual 16.27.2: <c>LREGBL &lt;mask&gt;,&lt;address&gt;</c>
        /// loads register n (P is n=0) from address + n*4 for each set mask bit. The mask here is
        /// bit 4 only (= I1), deliberately EXCLUDING P (bit 0) - the earlier harness fed a zeroed
        /// source with an all-loading path, so the microcode faithfully set P := 0 and the boundary
        /// fetch died at address 0. With P excluded the op retires normally and the loaded I1 value
        /// proves the block walk read the right slot.
        /// </summary>
        [Test]
        public void lregbl_setup_blocked()
        {
            const uint BlockBase = 0x2000;
            const uint I1Slot = BlockBase + 4 * 4;      // register number 4 (I1) at address + n*4
            const uint Loaded = 0xCAFE1234;
            byte[] op = { 0xFF, 0xF6, I2, I3 };          // LREGBL <mask=X2>, <address=X3>

            MacroOracleState s = new MacroOracleState();
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;
            s.Pia = 1;                                    // privileged (see the coverage-audit note)
            s.X[1] = 1u << 4;                             // mask: I1 only - P (bit 0) NOT loaded
            s.X[2] = BlockBase;                           // block address

            MacroInstructionOracle.MemCell[] memSeed =
            {
                new MacroInstructionOracle.MemCell(I1Slot, 4, Loaded),
            };
            MacroInstructionOracle.Result r = RunMemGuarded(op, s, 0, memSeed, null,
                "LREGBL: dataType reconstructed, block image seeded, and the mask EXCLUDES P - yet "
                + "the run still lands at P=0 (MEASURED 2026-08-08). The engine-side gap is the "
                + "register-block WORKER @011366: it does not honour the mask walk (P is written "
                + "regardless, or the walk desyncs). Next step: tick-trace @011366 with this seed");

            Assert.That(r.Micro.X[0], Is.EqualTo(Loaded),
                "LREGBL: I1 must be loaded from block address + 4*4 (mask bit 4)");
            Assert.That(r.Micro.Zro, Is.EqualTo(1), "LREGBL: Z unchanged (no ST,SAVA)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), "LREGBL: S unchanged");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), "LREGBL: C unchanged");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), "LREGBL: O unchanged");
        }

        /// <summary>
        /// LCNTXT with its REAL 3-operand form (manual 16.27: <c>LCNTXT &lt;mask&gt;,&lt;address&gt;,
        /// &lt;process number&gt;</c> - the earlier harness fed only two operands, so the third
        /// fetch consumed the terminator and desynced). Mask again excludes P. LCNTXT addresses the
        /// context block PHYSICALLY and walks the domain information table, so this bare harness
        /// may still legitimately stop inside that machinery - kept guarded with that precise
        /// blocker; flips green the day the walk completes.
        /// </summary>
        [Test]
        public void lcntxt_setup_blocked()
        {
            const uint BlockBase = 0x2000;
            const uint I1Slot = BlockBase + 4 * 4;
            byte[] op = { 0xFF, 0xF8, I2, I3, I4 };       // LCNTXT <mask=X2>, <address=X3>, <proc=X4>

            MacroOracleState s = new MacroOracleState();
            s.Zro = 1; s.Sgn = 1; s.Cry = 1; s.Ovfl = 1;
            s.Pia = 1;
            s.X[1] = 1u << 4;                             // mask: I1 only, P excluded
            s.X[2] = BlockBase;
            s.X[3] = 0;                                   // process number 0

            MacroInstructionOracle.MemCell[] memSeed =
            {
                new MacroInstructionOracle.MemCell(I1Slot, 4, 0xCAFE5678),
            };
            MacroInstructionOracle.Result r = RunMemGuarded(op, s, 0, memSeed, null,
                "LCNTXT: 3-operand form + block image seeded, mask excludes P - still lands at P=0 "
                + "(MEASURED 2026-08-08), same worker-walk gap as LREGBL plus the physical context/"
                + "DIT machinery. Tick-trace the worker before touching anything");

            Assert.That(r.Micro.Zro, Is.EqualTo(1), "LCNTXT: Z unchanged (no ST,SAVA)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), "LCNTXT: S unchanged");
            Assert.That(r.Micro.Cry, Is.EqualTo(1), "LCNTXT: C unchanged");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(1), "LCNTXT: O unchanged");
        }
    }
}
