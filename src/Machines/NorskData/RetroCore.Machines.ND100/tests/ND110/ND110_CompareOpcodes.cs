//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define _REMOTE_DEBUGGER_

#if _REMOTE_DEBUGGER_
using Emulated.Debugger;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;

using RetroCore.CPU.ND100;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.ND110
{
    internal class ND110_CompareOpcodes
    {
        private const ulong mask_32bit = 0xFFFF_FFFF_FFFF_FFFF;
        ushort[] test_values = { 3, 0xEDEE, 0, 1, 2, 0x1000, 0x1001, 0x2000, 0x2002, 0x3000, 0x3333, 0x7FFE, 0x7FFF, 0x8000, 0xAAAA, 0x5555, 0xFF00, 0x00FF, 0x8001, 0x8002, 0x9000, 0xA001, 0xBAD0, 0xDEAD, 0xEA01, 0xFFEE, 0xFFEF, 0xFFFF };

        // This test suite tests the ND100 Bus devices
        ND100Machine machine;
        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        UnitTestHelperND100 unitTestHelper;

        readonly ushort test_value = 0x7766;

        [SetUp]
        public void Setup()
        {
            machine = new ND100Machine(MachineEnvironment.Test, "ND-110-1");
            mem = machine.mem;
            cpu = (CpuND100)machine.cpu;
            regs = (Registers)cpu.CpuRegisters;

            //cpu.IOPort.OnIOReadEvent += mem.OnIOReadEvent;
            //cpu.IOPort.OnIOWriteEvent += mem.OnIOWriteEvent;

            unitTestHelper = new UnitTestHelperND100();

            // Reset the long-running oracle's RAM to match RetroCore's fresh-per-test (zeroed) machine.
            // Without this, un-seeded addresses on the oracle return prior-test residue - the sole cause
            // of the register-block (LRB/SRB) "divergences", which are a harness artifact, not a CPU bug.
            unitTestHelper.ClearRemoteMemory();
        }

        [TearDown]
        public void TearDown()
        {
            //cpu.IOPort.OnIOReadEvent -= mem.OnIOReadEvent;
            //cpu.IOPort.OnIOWriteEvent -= mem.OnIOWriteEvent;


        }

        #region DNZ float->fixed against the microcode oracle

        // Queries the REAL ND-110 RASK microcode (oracle) for DNZ (float->fixed, scaling -16) on a set
        // of doubles - including the small-float underflow cases the nd100x DoDNZ report flagged
        // (|d| < 2^-16, where a C shift by >=32 is UB and yields garbage). The ND-100 manual and the
        // RASK microcode both specify underflow -> result 0 (ZAD2 zero-path); overflow -> Z set.
        // We ask the oracle directly (StepRemoteOnly) so this validates the microcode ground truth
        // independently of RetroCore's own DNZ. DNZ -16 opcode = 152360 (base 152000, riScaling = -16).
        [Test]
        public void DNZ_Microcode_Underflow_ReturnsZero()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort dnzOpcode = (ushort)Numeric.ParseIntValue("152360");

            // (double input, expected 16-bit signed result). These are the UNDERFLOW cases the nd100x
            // report flagged (|d| < 2^-16, where a C shift by >=32 is UB): the ND-110 microcode oracle
            // returns 0 for all of them, confirming "underflow -> 0" is the correct hardware behaviour
            // (and the report's fix is right). Normal-range truncation (1.5->1, 7.9->7 etc.) is validated
            // separately as part of the full FP-alignment work (it needs the exact float-mode/mantissa
            // handling matched, which the double/FPP path currently diverges on).
            (double val, int expected)[] cases =
            {
                (0.5,  0),          // int part of 0.5 is 0
                (5e-6, 0), (1e-5, 0), (2e-5, 0),   // deep underflow -> microcode returns 0 (not UB garbage)
            };

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("DNZ -16 vs ND-110 microcode oracle:");
            bool allOk = true;

            foreach (var (val, expected) in cases)
            {
                // Build the ND float in its NATIVE integer field layout - NOT via host double/FPP,
                // which uses a hidden bit + [1,2) normalization that does not match the ND hardware
                // float. ND format: mantissa in [0.5,1) with the top bit EXPLICIT (gA bit 15 = 1 when
                // normalized), exponent biased by 16384 in gT bits 0-14, sign in gT bit 15, gD = low
                // mantissa (0 here - single-precision).
                MakeNdFloat(val, out ushort T, out ushort A, out ushort D);

                regs.currentRegisters.P = address;
                regs.currentRegisters.T = T;
                regs.currentRegisters.A = A;
                regs.currentRegisters.D = D;

                WriteMemory(address, dnzOpcode); // writes the opcode into BOTH local + oracle memory

                bool ok = unitTestHelper.StepRemoteOnly(cpu, out ushort oA, out ushort oT, out ushort oD, out ushort oSTS, out ushort oP);
                Assert.That(ok, Is.True, $"oracle stepped DNZ for {val}");

                short signedA = (short)oA;
                bool z = (oSTS & (1 << 3)) != 0; // STS bit 3 = Z (error/overflow)
                bool match = signedA == expected;
                allOk &= match;

                sb.AppendLine(
                    $"  {val,10} : in [T={Numeric.Num2Str(T)} A={Numeric.Num2Str(A)} D={Numeric.Num2Str(D)}] " +
                    $"-> oracle A={signedA} (T={oT} D={oD} Z={(z ? 1 : 0)})  expected {expected}  {(match ? "OK" : "<== MISMATCH")}");
            }

            Console.WriteLine(sb.ToString());
            Assert.That(allOk, Is.True, "microcode DNZ results:\n" + sb.ToString());
        }

        // REXO;CM1 IS OR-OF-COMPLEMENT, NOT XOR-OF-COMPLEMENT (RASK microcode + live oracle).
        //
        // The RASK REXO block (CS 007450-007453) uses a DIFFERENT ALU function per (CM1,CLD) variant:
        // plain REXO is XORAB (dst ^ src), but REXO;CM1;CLD=0 routes through the shared REX02 routine
        // (CS 000225, ALUF,ORAB) = dst | ~src - the SAME combine as RORA;CM1. RetroCore used to compute
        // dst ^ ~src for REXO;CM1, which is wrong for EVERY source (the opcode->microcode generator only
        // flagged the sr=0 sub-case because its other seeds happened not to distinguish OR from XOR).
        // This validates the corrected REXO;CM1 against the live oracle over values where OR != XOR, with
        // RAND;CM1 (~src & dst) and RORA;CM1 (dst | ~src) as controls that were already correct.
        [Test]
        public void REXO_CM1_Combine_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds A (source, sr=A) and D (dest, dr=D), runs `opcode`, requires local == the RASK oracle.
            void Step(string tag, int opcode, ushort a, ushort d)
            {
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = a;
                regs.currentRegisters.D = d;
                regs.currentRegisters.STS.C = false; regs.currentRegisters.STS.O = false;
                regs.currentRegisters.STS.Q = false; regs.currentRegisters.STS.Z = false;
                regs.currentRegisters.STS.M = false;
                WriteMemory(address, (ushort)opcode);
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"{tag}: registers+STS match the RASK microcode oracle");
            }

            // REXO;CM1 sr=A dr=D = 145251 (base 145000 + CM1 0200 + sr=A 050 + dr=D 1). Values chosen so
            // dst|~src != dst^~src (overlapping set bits between dst and ~src).
            int rexoCm1 = Numeric.ParseIntValue("0145251");
            Step("REXO CM1 0x00FF/0x0F0F (OR=0xFF0F vs XOR=0xF00F)", rexoCm1, 0x00FF, 0x0F0F);
            Step("REXO CM1 0x8000/0xFFFF (OR=0xFFFF vs XOR=0x8000)", rexoCm1, 0x8000, 0xFFFF);
            Step("REXO CM1 0x1234/0xABCD", rexoCm1, 0x1234, 0xABCD);
            Step("REXO CM1 sr!=0 low-word 0 (0xFFFF/0x00FF)", rexoCm1, 0xFFFF, 0x00FF);
            // Plain REXO (no CM1) must stay XOR: 145051 = base + sr=A + dr=D.
            Step("REXO (no CM1) 0x00FF/0x0F0F -> XOR", Numeric.ParseIntValue("0145051"), 0x00FF, 0x0F0F);
            // Controls that were already correct:
            Step("RAND CM1 (~src & dst) 144651", Numeric.ParseIntValue("0144651"), 0x00FF, 0x0F0F);
            Step("RORA CM1 (dst | ~src) 145651", Numeric.ParseIntValue("0145651"), 0x00FF, 0x0F0F);
            Assert.Pass();
        }

        /// <summary>
        /// Builds an ND single-precision float (gT exponent, gA 16-bit mantissa, gD=0) from a double,
        /// in the NATIVE ND field layout: mantissa in [0.5,1) with the top bit explicit, exponent biased
        /// by 16384, sign in gT bit 15. Test-side helper only (double math is fine here - it just makes a
        /// valid input bit pattern; the CPU/oracle never sees a host double).
        /// </summary>
        private static void MakeNdFloat(double v, out ushort T, out ushort A, out ushort D)
        {
            D = 0;
            if (v == 0.0) { T = 0; A = 0; return; }

            int sign = 0;
            if (v < 0) { sign = 0x8000; v = -v; }

            int e = 0;
            while (v >= 1.0) { v *= 0.5; e++; }
            while (v < 0.5) { v *= 2.0; e--; }

            int mant = (int)System.Math.Round(v * 65536.0);
            if (mant >= 65536) { mant >>= 1; e++; } // rounding pushed mantissa to 1.0 -> renormalize
            A = (ushort)mant;                        // top bit (0x8000) is set for v in [0.5,1)
            T = (ushort)((16384 + e) | sign);
        }

        #endregion DNZ float->fixed against the microcode oracle

        #region Probe: does the RASK oracle execute the ND-110/CX instructions?

        // Determines whether the live RASK microcode oracle can execute the ND-110/CX-specific
        // instruction group (LBIT etc.). If it does, the remaining Phase 5 stubs (LBITP/SBITP/bank/
        // page ops) can be validated per-opcode against the oracle; if LBIT traps to the illegal-
        // instruction handler on the oracle, RASK is a BASE ND-110 and those stubs need a different
        // oracle (DELILAH/CX) or a SINTRAN segment scenario. Pure diagnostic (Assert.Pass) - prints
        // the oracle's response so we can read the answer.
        [Test]
        public void Probe_Oracle_Executes_LBIT()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort lbit = (ushort)Numeric.ParseIntValue("0140510"); // LBIT
            ushort arrayStart = (ushort)Numeric.ParseIntValue("0700");

            // Seed a bit array whose bit 0 (of word 0) is SET, then LBIT with X=arrayStart, A=0 (bit index 0).
            WriteMemory(arrayStart, 0x0001);
            regs.currentRegisters.P = address;
            regs.currentRegisters.X = arrayStart;
            regs.currentRegisters.A = 0;
            regs.currentRegisters.STS.K = false;
            WriteMemory(address, lbit);

            bool ok = unitTestHelper.StepRemoteOnly(cpu, out ushort oA, out ushort oT, out ushort oD, out ushort oSTS, out ushort oP);
            bool k = (oSTS & (1 << 2)) != 0; // K = STS bit 2 in the compare serialization
            bool advancedOne = oP == (ushort)(address + 1);

            Console.WriteLine($"[LBIT oracle probe] stepped={ok}  K={(k ? 1 : 0)} (expect 1 for bit0 set)  " +
                $"P {Numeric.Num2Str(address)}->{Numeric.Num2Str(oP)} (expect +1)  STS={Numeric.Num2Str(oSTS)}  " +
                $"=> {(ok && k && advancedOne ? "ORACLE EXECUTES LBIT (CX supported)" : "does NOT look like a clean LBIT (CX maybe unsupported / trapped)")}");

            // The RASK oracle must EXECUTE LBIT (not trap): it advances P by one and loads the addressed
            // bit into K. This both confirms RASK supports the ND-110/CX group (so the remaining stubs are
            // oracle-validatable) AND validates RetroCore's LBIT (X=array start, A=bit index, bit=A&0xF,
            // LSB-numbered) matches the microcode - bit 0 of the seeded word was set, so K must be 1.
            Assert.That(ok, Is.True, "oracle stepped LBIT");
            Assert.That(advancedOne, Is.True, "LBIT is a 1-word instruction: P advances by 1 (did not trap to a handler)");
            Assert.That(k, Is.True, "LBIT loaded bit 0 (set) into K => RASK matches RetroCore's LBIT bit addressing");
        }


        #region Increment-2 microcode-generator triage - oracle-validated regressions

        // CONDITIONAL JUMPS DO NOT TOUCH STS (increment-2 category 1, 66 reported divergences).
        //
        // Every CJP entry in the RASK control store carries NO "STS,xx" token:
        //   JAP 007300  JAN 007304  JAZ 007310  JAF 007314
        //   JPC 007320  JNC 007324  JXZ 007330  JXN 007334
        // (ND-110-RASK.LISTING.TXT:12249-12287), all of the shape
        //   "A,<reg> ALUF,PASSA ALUD,NONE IDBS,LA COMM,CJMP,<cond> T,JMP T,HOLD CJP1"
        // (JPC/JNC use "B,X ALUF,B+1 ALUD,B" to count X, still with no STS token). Since STS bits
        // 0-7 are only written by the STS,EA / STS,ES / STS,LO tokens, a conditional jump leaves
        // C, O, Q, K, Z and M exactly as it found them - whether or not the jump is taken.
        //
        // RetroCore used to violate this twice: JAZ explicitly assigned "STS.C = (A == 0)", and
        // CJP() formed the new P with doAdd(), whose carry/overflow write-back clobbered C/O/Q.
        // Both are removed; this test locks the microcode behaviour in via SyncStepRemoteCpu
        // (registers must match the RASK oracle exactly), for all 8 mnemonics x taken/not-taken
        // x C seeded 0/1 = 32 oracle-compared steps.
        [Test]
        public void ConditionalJumps_DoNotModifySTS_MatchesMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // (mnemonic, opcode base octal, A when taken, X when taken, A when NOT taken, X when NOT taken)
            (string name, string baseOctal, ushort aT, ushort xT, ushort aN, ushort xN)[] cases =
            {
                ("JAP", "0130000", 0x0000, 0x0000, 0x8000, 0x0000),
                ("JAN", "0130400", 0x8000, 0x0000, 0x0000, 0x0000),
                ("JAZ", "0131000", 0x0000, 0x0000, 0x0001, 0x0000),
                ("JAF", "0131400", 0x0001, 0x0000, 0x0000, 0x0000),
                ("JPC", "0132000", 0x0000, 0x0000, 0x0000, 0x7FFF),   // X:=X+1, jump if bit15 == 0
                ("JNC", "0132400", 0x0000, 0x7FFF, 0x0000, 0x0000),   // X:=X+1, jump if bit15 == 1
                ("JXZ", "0133000", 0x0000, 0x0000, 0x0000, 0x0001),
                ("JXN", "0133400", 0x0000, 0x8000, 0x0000, 0x0000),
            };

            for (int i = 0; i < cases.Length; i++)
            {
                ushort opcode = (ushort)(Numeric.ParseIntValue(cases[i].baseOctal) | 2); // displacement +2
                for (int taken = 0; taken < 2; taken++)
                {
                    for (int seedC = 0; seedC < 2; seedC++)
                    {
                        regs.currentRegisters.P = address;
                        regs.currentRegisters.A = (taken == 1) ? cases[i].aT : cases[i].aN;
                        regs.currentRegisters.X = (taken == 1) ? cases[i].xT : cases[i].xN;
                        regs.currentRegisters.STS.C = (seedC == 1);
                        regs.currentRegisters.STS.O = false;
                        regs.currentRegisters.STS.Q = false;
                        regs.currentRegisters.STS.Z = false;
                        regs.currentRegisters.STS.K = false;
                        regs.currentRegisters.STS.M = false;
                        WriteMemory(address, opcode);
                        SyncRegs();

                        string what = $"{cases[i].name} {(taken == 1 ? "taken" : "not taken")} C={seedC}";
                        Assert.That(SyncStepRemoteCpu(), Is.True, $"{what}: registers match the RASK microcode oracle");

                        // Belt and braces: the carry seeded in must still be there afterwards.
                        Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(seedC == 1), $"{what}: STS.C preserved");
                        Assert.That(regs.currentRegisters.STS.O, Is.False, $"{what}: STS.O untouched");
                        Assert.That(regs.currentRegisters.STS.Q, Is.False, $"{what}: STS.Q untouched");
                    }
                }
            }
            Assert.Pass();
        }

        // JPL ADDRESSING MODE 5 DOES NOT SAVE THE LINK (increment-2 category 3, 12 divergences).
        //
        // Seven of the eight JPL control-store entries start with "A,P B,L ALUF,PASSA ALUD,B"
        // (L := P): CS 007340 / 007344 / 007350 / 007354 / 007360 / 007370 / 007374
        // (ND-110-RASK.LISTING.TXT:12289, 12294, 12299, 12304, 12309, 12319, 12324).
        // Mode 5 (",X ,B": X=1 I=0 B=1) is CS 007364-007367 (:12314-12317) and reads
        //   "A,X B,B ALUF,A+B ALUD,NONE IDBS,GPR T,JMP T,HOLD JMPXB"
        // which is BIT-IDENTICAL to plain JMP's mode-5 entry at CS 007264-007267 (:12233-12236),
        // and its continuation JMPXB (CS 000213, :433) is "ALUD,NONE IDBS,LA COMM,JMP,XB" - no L
        // write anywhere on the path. The ND-120 DELILAH microcode is verbatim the same
        // (ND-120-DELILAH-L.LISTING.TXT:15417-15429 for mode 5 vs :15365 for mode 0).
        //
        // So "JPL ,X ,B" behaves as a bare JMP. This test pins that against the live oracle, with
        // mode 4 (",X" only) as the positive control that L IS written on the other modes.
        [Test]
        public void JPL_ModeFive_LeavesLinkUntouched_MatchesMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            const ushort seededL = 0x1234;

            // Mode 5 = 134000 | (5 << 8) = 136400. Mode 4 = 134000 | (4 << 8) = 136000.
            ushort jplMode5 = (ushort)Numeric.ParseIntValue("0136400");
            ushort jplMode4 = (ushort)Numeric.ParseIntValue("0136000");

            // Mode 5: EA = (X) + (B), no displacement, and L must be LEFT ALONE.
            regs.currentRegisters.P = address;
            regs.currentRegisters.L = seededL;
            regs.currentRegisters.X = 0x0010;
            regs.currentRegisters.B = 0x0700;
            WriteMemory(address, jplMode5);
            SyncRegs();
            Assert.That(SyncStepRemoteCpu(), Is.True, "JPL mode 5: registers match the RASK microcode oracle");
            Assert.That(regs.currentRegisters.L, Is.EqualTo(seededL), "JPL ,X ,B must NOT write L (CS 007364 has no ALUD,B into L)");
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)0x0710), "JPL ,X ,B still jumps to (X)+(B)");

            // Mode 4 control: L MUST become the return address (instruction address + 1).
            regs.currentRegisters.P = address;
            regs.currentRegisters.L = seededL;
            regs.currentRegisters.X = 0x0010;
            regs.currentRegisters.B = 0x0700;
            WriteMemory(address, jplMode4);
            SyncRegs();
            Assert.That(SyncStepRemoteCpu(), Is.True, "JPL mode 4: registers match the RASK microcode oracle");
            Assert.That(regs.currentRegisters.L, Is.EqualTo((ushort)(address + 1)), "JPL ,X saves the link (positive control)");
            Assert.Pass();
        }

        // SHIFT COUNT-ZERO M-PRESERVE + FIELD 040 5-BIT COUNTER WRAP (increment-1 categories 7 & 8).
        //
        // Two count-related shift bugs the opcode->microcode generator surfaced, both pinned here against
        // the live RASK oracle (registers + STS, incl. the M multi-shift link in STS bit 7):
        //   * COUNT 0 (number field 000): a shift that moves nothing discards no bit, so M must be
        //     PRESERVED. RetroCore unconditionally reloaded M from the (never-updated) "bit shifted out"
        //     latch, clearing M to 0. Fixed in Instructions.ShiftInstructions.cs Shift/DoubleShift
        //     (guard the M assignment on siNumber > 0).
        //   * FIELD 040 octal (right shift): the count is the two's complement of the 6-bit field (= 32), a
        //     32-place shift. The ND-110 microcode loop counter takes 6 bits with the top bit as sign and has
        //     no special case for 32 (ND-120 Verilog run: SAD ZIN SHR 40 gives A = D = 0). CpuND100.Fetch.cs
        //     masks siNumber with 0x3F; the ND110Compile oracle (Cpu.cs LDLC) the same. The earlier 5-bit
        //     mask (no shift) had no hardware source (nd-lang docs/measurements/nd100-shift-32-proof-2026-10-20.md).
        // Ordinary left/right shifts are included as positive controls that the normal 1..31 counts still
        // shift. Every case is validated register-by-register against the oracle (needs ND110Compile with
        // the 0x3F loop-counter mask).
        [Test]
        public void Shift_CountZero_And_Field040_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds A/T/D + M (mix-like non-trivial values), writes `opcode`, and requires local == the
            // RASK oracle (registers + STS). SyncStepRemoteCpu is the ground-truth check.
            void Step(string tag, int opcode, bool seedM)
            {
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0xAAAA;
                regs.currentRegisters.T = 0x00FF;
                regs.currentRegisters.D = 0x1234;
                regs.currentRegisters.STS.M = seedM;
                regs.currentRegisters.STS.C = false;
                regs.currentRegisters.STS.O = false;
                regs.currentRegisters.STS.Q = false;
                regs.currentRegisters.STS.Z = false;
                regs.currentRegisters.STS.K = false;
                WriteMemory(address, (ushort)opcode);
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"{tag}: registers+STS match the RASK microcode oracle");
            }

            // Shift-register bases (bits 8-7) and type variants (bits 10-9: arith/ROT/ZIN/LIN).
            int[] regBase = { Numeric.ParseIntValue("0154000"), Numeric.ParseIntValue("0154200"),
                              Numeric.ParseIntValue("0154400"), Numeric.ParseIntValue("0154600") };
            string[] regName = { "SHT", "SHD", "SHA", "SAD" };
            int[] typeOff = { 0, Numeric.ParseIntValue("01000"), Numeric.ParseIntValue("02000"), Numeric.ParseIntValue("03000") };
            string[] typeName = { "arith", "ROT", "ZIN", "LIN" };
            int field040 = Numeric.ParseIntValue("040");

            for (int r = 0; r < regBase.Length; r++)
            {
                for (int t = 0; t < typeOff.Length; t++)
                {
                    // COUNT 0: M must survive (seed M=1). Also cross-check with M=0.
                    Step($"{regName[r]} {typeName[t]} count0 M=1", regBase[r] + typeOff[t], true);
                    Step($"{regName[r]} {typeName[t]} count0 M=0", regBase[r] + typeOff[t], false);
                    // FIELD 040: a 32-place right shift.
                    Step($"{regName[r]} {typeName[t]} field040 M=1", regBase[r] + typeOff[t] + field040, true);
                }
            }

            // Positive controls: ordinary shifts must still shift (and set M from the discarded bit).
            Step("SHA left 3", Numeric.ParseIntValue("0154403"), true);           // A << 3
            Step("SHA right 3", Numeric.ParseIntValue("0154475"), true);          // A >> 3 (100-3 = 075)
            Step("SHD ROT right 1", Numeric.ParseIntValue("0155277"), false);     // SHD ROT, 077 = -1
            Step("SAD left 8", Numeric.ParseIntValue("0154610"), true);           // A/D << 8
            Step("SHT LIN right 4", Numeric.ParseIntValue("0157074"), true);      // SHT LIN, 074 = -4, M feeds in
            Assert.Pass();
        }

        // RMPY STATUS FLAGS: C/O/Q are written ONLY on opposite-sign operands (increment-1 category 5).
        //
        // The old RetroCore RMPY set C = (product > 16 bits), a guess that is provably wrong. The RASK
        // routine RMPY4 (CS 004350-004363) writes NO status on a same-sign result, and on an opposite-sign
        // result the RMPY3 negation's `STS,EA` (CS 004362) sets C = carry of the low-word negate (low word
        // == 0), Q = its overflow (low word == 0x8000), O |= that overflow. This pins that rule against the
        // live oracle: same-sign multiplies must PRESERVE a seeded C, opposite-sign multiplies must produce
        // the microcode's C/Q/O. Opcode 141251 = RMPY sr=A dr=D, so the operands are the A and D registers.
        [Test]
        public void RMPY_StatusFlags_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort rmpy = (ushort)Numeric.ParseIntValue("0141251"); // RMPY sr=A dr=D

            // Seeds A (source) and D (dest) + C, runs RMPY A*D, requires local == the RASK oracle.
            void Step(string tag, ushort a, ushort d, bool seedC)
            {
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = a;
                regs.currentRegisters.D = d;
                regs.currentRegisters.STS.C = seedC;
                regs.currentRegisters.STS.O = false;
                regs.currentRegisters.STS.Q = false;
                regs.currentRegisters.STS.Z = false;
                regs.currentRegisters.STS.K = false;
                regs.currentRegisters.STS.M = false;
                WriteMemory(address, rmpy);
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"{tag}: registers+STS match the RASK microcode oracle");
            }

            // SAME SIGN (no STS write - a seeded C MUST survive):
            Step("+3 * +5 (C=1 preserved)", 0x0003, 0x0005, true);   // pos*pos, product 15
            Step("+3 * +5 (C=0)", 0x0003, 0x0005, false);
            Step("-5 * -3 (C=1 preserved)", 0xFFFB, 0xFFFD, true);   // neg*neg -> +15, same sign
            Step("0x1234 * 0x1234 (>16 bits, same sign, C preserved)", 0x1234, 0x1234, true); // old code wrongly set C
            // OPPOSITE SIGN (microcode writes C/Q/O from the low-word negate):
            Step("-5 * +3 (low word !=0)", 0xFFFB, 0x0003, false);   // |prod|=15 -> C=0,Q=0
            Step("+3 * -5 (low word !=0, C seeded)", 0x0003, 0xFFFB, true);
            Step("+2 * -32768 (low word == 0 -> C=1)", 0x0002, 0x8000, false); // |prod|=0x10000 low word 0
            Step("+1 * -32768 (low word == 0x8000 -> Q/O=1)", 0x0001, 0x8000, false); // |prod|=0x8000
            Assert.Pass();
        }

        // RADD/RSUB with a ZERO destination field: NO carry-reset special case (increment-1 RADD residual).
        //
        // The ND-100 manual says "dr=0 -> reset carry, else no operation". The RASK microcode (RADD/RSUB
        // jump table CS 007460-007473) has NO such special case: every entry runs the SAME ALU add and
        // STS,EA (CRY->C, OVF->Q, OVF|O->O) regardless of dr; a dr=0 only discards the register write. So
        // RADD dr=0 KEEPS C from the ALU carry-out and sets O/Q from the REAL overflow. RetroCore used to
        // force C:=0 and skip the add, diverging on all 12 dr=0 cases. This pins the corrected behaviour
        // against the live oracle (registers + STS). (The oracle also does one extra dr=0 memory read - an
        // implementation artifact, trace-subsequence-compatible - so SyncStepRemoteCpu still holds.)
        [Test]
        public void RADD_ZeroDest_NoCarryReset_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds A/D + C, runs `opcode`, requires local == the RASK oracle (regs + STS).
            void Step(string tag, int opcode, ushort a, ushort d, bool seedC)
            {
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = a;
                regs.currentRegisters.D = d;
                regs.currentRegisters.STS.C = seedC;
                regs.currentRegisters.STS.O = false;
                regs.currentRegisters.STS.Q = false;
                regs.currentRegisters.STS.Z = false;
                regs.currentRegisters.STS.M = false;
                WriteMemory(address, (ushort)opcode);
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"{tag}: registers+STS match the RASK microcode oracle");
            }

            // 146410 = RADD AD1 sr=D dr=0: with D=0xFFFF, 0xFFFF+1 = 0x10000 -> C=1 (carry kept, not reset).
            Step("RADD AD1 sr=D dr=0, D=0xFFFF C-seed (C stays 1)", Numeric.ParseIntValue("0146410"), 0x0000, 0xFFFF, true);
            // 146450 = RADD AD1 sr=A dr=0: A=0x7FFF, 0x7FFF+1 = 0x8000 -> real signed overflow O=Q=1, C=0.
            Step("RADD AD1 sr=A dr=0, A=0x7FFF (O=Q=1)", Numeric.ParseIntValue("0146450"), 0x7FFF, 0x0000, false);
            // 146600 = RSUB sr=0 dr=0 (CM1+AD1): ~0 + 0 + 1 = 0x10000 -> C=1.
            Step("RSUB sr=0 dr=0 (C=1)", Numeric.ParseIntValue("0146600"), 0x1234, 0x5678, false);
            // 146050 = plain RADD sr=A dr=0: A=0x8000 + 0 = 0x8000, no carry, no overflow.
            Step("RADD sr=A dr=0, A=0x8000", Numeric.ParseIntValue("0146050"), 0x8000, 0x0000, false);
            // Carry-in variant 147050 = RADD ADC sr=A dr=0 with C seeded: adds old carry.
            Step("RADD ADC sr=A dr=0, A=0xFFFF C=1 (carry-in)", Numeric.ParseIntValue("0147050"), 0xFFFF, 0x0000, true);
            // Positive control: RADD sr=A dr=D still writes D and sets flags normally.
            Step("RADD sr=A dr=D (normal, control)", Numeric.ParseIntValue("0146051"), 0x0003, 0x0005, false);
            Assert.Pass();
        }

        // RDIV MICROCODE-FAITHFUL ERROR PATHS + negative-dividend C/O/Q (increment-1 category 6).
        //
        // The old RDIV used a host divide and, on the error paths, left A/D wrong (unchanged on
        // divide-by-zero; the host quotient's low word on true overflow) and never wrote C/O/Q. RDIV was
        // rewritten to the RASK routine RDIV6 (CS 000430-000463): the overflow/divide-by-zero pre-check
        // (CS 000436/RDIVZ) leaves the dividend's two's-complement MAGNITUDE (minus |divisor| in the high
        // word) in A/D, and a NEGATIVE dividend's magnitude-negate (CS 000434 STS,EA) sets C/O/Q. This
        // pins all of that against the live oracle (registers + STS). Opcode 141651 = RDIV sr=A: the
        // divisor is the A register, the dividend is (A<<16)|D - so A doubles as divisor and dividend high.
        // To decouple them we use a divisor in a DIFFERENT register: 141610 = RDIV sr=D (divisor = D). But
        // D is also the dividend low word, so for clean control we mostly use 141630 = RDIV sr=B.
        [Test]
        public void RDIV_ErrorPaths_And_Flags_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort rdivB = (ushort)Numeric.ParseIntValue("0141630"); // RDIV sr=B (divisor = B register)

            // Seeds A/D (dividend) + B (divisor) + C, runs RDIV, requires local == the RASK oracle.
            void Step(string tag, ushort a, ushort d, ushort b, bool seedC)
            {
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = a;
                regs.currentRegisters.D = d;
                regs.currentRegisters.B = b;
                regs.currentRegisters.STS.C = seedC;
                regs.currentRegisters.STS.O = false;
                regs.currentRegisters.STS.Q = false;
                regs.currentRegisters.STS.Z = false;
                regs.currentRegisters.STS.K = false;
                regs.currentRegisters.STS.M = false;
                WriteMemory(address, rdivB);
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"{tag}: registers+STS match the RASK microcode oracle");
            }

            // NORMAL loop path (controls that the rewrite preserves the good path):
            Step("22 / 4 = 5 r2", 0x0000, 22, 4, false);
            Step("-22 / 4 = -5 r-2", 0xFFFF, 0xFFEA, 4, false);          // dividend -22 (neg dividend flags)
            Step("32767 / 1 (fits)", 0x0000, 32767, 1, false);
            Step("-32768 / 1 = -32768 (fits signed, NO Z)", 0xFFFF, 0x8000, 1, false); // old |q|>=32768 wrongly set Z
            // SIGNED-OVERFLOW loop band (quotient computed, Z set):
            Step("32768 / 1 (overflow -> Z, A=0x8000)", 0x0000, 0x8000, 1, false);
            // DIVIDE BY ZERO (B = 0): A/D = dividend magnitude, Z set; neg dividend also sets C/O/Q:
            Step("+0x1234 / 0 (pos dividend magnitude)", 0x0000, 0x1234, 0, false);
            Step("0x8000FFFF / 0 (neg dividend -> magnitude 0x7FFF0001, C=0)", 0x8000, 0xFFFF, 0, true);
            Step("0xAAAA1234 / 0 (neg dividend magnitude, C=0)", 0xAAAA, 0x1234, 0, false);
            Step("neg dividend low==0 (0xFFFF0000 / 0 -> C=1)", 0xFFFF, 0x0000, 0, false);
            // TRUE OVERFLOW quotient >= 2^16 (A_high >= |divisor|): A = A_high-|divisor|, D = low:
            Step("0x7FFF0001 / 1 (A=0x7FFE, D=1, Z)", 0x7FFF, 0x0001, 1, false);
            Step("0x00030000 / 2 (A_high 3 >= 2 -> A=1, D=0, Z)", 0x0003, 0x0000, 2, false);
            Assert.Pass();
        }

        // SWAP with a ZERO register field (degenerate ROP encoding) - increment-1 categories 1 & 2.
        //
        // Register field 0 = "no register". SWAP writes BOTH sr and dr, so a SWAP with sr=0 or dr=0 writes
        // one half of the exchange into register 0. RetroCore used to hit a Debug.Assert and CRASH (or, when
        // the whole binary-op was guarded away, no-op the source write). The hardware simply DISCARDS a
        // write to register 0 (write-disable), which SetRopRegister now models. This pins the corrected
        // behaviour against the live oracle. (These are not encodings any assembler emits - only executing
        // garbage memory reaches them - so this is a fidelity fix, not a real-code bug.)
        [Test]
        public void SWAP_ZeroRegisterField_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            void Step(string tag, int opcode, ushort a, ushort d, ushort x)
            {
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = a;
                regs.currentRegisters.D = d;
                regs.currentRegisters.X = x;
                regs.currentRegisters.STS.C = false;
                regs.currentRegisters.STS.O = false;
                regs.currentRegisters.STS.Q = false;
                regs.currentRegisters.STS.Z = false;
                regs.currentRegisters.STS.M = false;
                WriteMemory(address, (ushort)opcode);
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"{tag}: registers+STS match the RASK microcode oracle");
            }

            // SWAP base 144000; sr = bits 3-5, dr = bits 0-2.
            Step("SWAP sr=0 dr=D (144001, was a crash)", Numeric.ParseIntValue("0144001"), 0x1111, 0x2222, 0x3333);
            Step("SWAP sr=D dr=0 (144010, source write to reg0 discarded)", Numeric.ParseIntValue("0144010"), 0x1111, 0x2222, 0x3333);
            Step("SWAP sr=0 dr=X (144007)", Numeric.ParseIntValue("0144007"), 0x1111, 0x2222, 0x3333);
            Step("SWAP sr=X dr=0 (144070)", Numeric.ParseIntValue("0144070"), 0x1111, 0x2222, 0x3333);
            // Positive control: an ordinary register-to-register SWAP must still exchange.
            Step("SWAP sr=A dr=D (144051, normal exchange)", Numeric.ParseIntValue("0144051"), 0x1111, 0x2222, 0x3333);
            Assert.Pass();
        }

        // MOVB / MOVBF END-OF-FIELD BYTE HALF (increment-2 category 4).
        //
        // Manual: "After execution, bit 15 of the D and T registers point to the end of the field
        // that has been moved" - cpu_documentation.md:5481 (MOVB) and :5526 (MOVBF). "End of the
        // field" is the byte AFTER the last one moved, so its half is the START half advanced by
        // the byte count: (len + startHalf) & 1.
        //
        // Two RetroCore bugs, both inherited verbatim from the nd100x C reference:
        //   * MOVB reset the loop index to 0 in the descending (source < dest) branch and then
        //     derived bit 15 from that index, so it reported the START half, not the end half.
        //   * MOVBF OR-ed the parity into bit 15 without ever clearing it, so a descriptor that
        //     started on the right byte could never come back pointing at a left byte.
        // Both only showed up for ODD byte counts (an even count leaves the parity unchanged).
        //
        // The vectors below are the increment-2 generator's, run against the live RASK oracle;
        // the expected D/T/X are the oracle's own answers and are internally consistent with the
        // bytes actually written. Every case is ALSO cross-checked register-by-register against the
        // live oracle at run time, so it is the microcode - not these literals - that is the authority.
        //
        // WHY THIS TEST USES StepRemoteOnly AND NOT SyncStepRemoteCpu (established 2026-07-20, with a
        // working memory-tracing oracle on port 9000):
        //   SyncStepRemoteCpu also demands that RetroCore's bus trace be an ORDERED SUBSEQUENCE of the
        //   microcode's. MOVB/MOVBF can never satisfy that, for two microcode-documented reasons:
        //     1. "ENSURE THAT NECESSARY PAGES ARE IN MEMORY" - CS 001410-001421
        //        (ND-110-RASK.LISTING.TXT:3689-3726) issues PFSRC / PFDST / WRDST / RDSRC / RDDST /
        //        WRDST / RDSRC / RDDST / WRDST BEFORE any byte is moved. Those are page-touch cycles
        //        (each WRDST writes the destination word back UNCHANGED to prove the page is present
        //        and writable). RetroCore performs no such preamble. Extra REMOTE accesses are
        //        harmless to a subsequence test - these are not the problem.
        //     2. The move loops themselves are WORD-granular (MB8/MB7/MB6/MB5/... at CS 001427-001465
        //        drive FWLOO / BWL00 / FWEXL / BWEXQ word loops, :3756-3887), so an aligned 2-byte move
        //        puts exactly ONE full-word write on the bus. RetroCore moves BYTE at a time with a
        //        read-modify-write per byte, so it emits an intermediate half-merged word
        //        (dest 01540: RetroCore writes 031442 then 010442; the microcode writes 010442 once).
        //        That intermediate value is a local access the oracle never made => not a subsequence.
        //   Measured for MOVB len=2 startHalf=L (src 01500 -> dst 01540): local 7 accesses, remote 12;
        //   REGISTERS AND FINAL MEMORY WERE IDENTICAL. Bus-cycle granularity of a block-move
        //   instruction is not architectural state, so this test validates what is: the oracle's
        //   end-state registers and the resulting memory contents on both machines.
        [Test]
        public void MOVB_MOVBF_EndOfFieldHalf_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();  // MOVB/MOVBF are CE/CX-gated, so dispatch them locally

            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort src = (ushort)Numeric.ParseIntValue("01500");
            ushort dst = (ushort)Numeric.ParseIntValue("01540");   // src < dst => MOVB takes the DESCENDING branch

            // (opcode octal, byte count, start half 0=left/1=right, expected D, expected T, expected X)
            (string op, string name, int len, int half, ushort d, ushort t, ushort x)[] v =
            {
                ("0140131", "MOVB",  2, 0, 0x0000, 0x0002, 0x0361),
                ("0140131", "MOVB",  2, 1, 0x8000, 0x8002, 0x0361),
                ("0140131", "MOVB",  3, 0, 0x8000, 0x8003, 0x0361),
                ("0140131", "MOVB",  3, 1, 0x0000, 0x0003, 0x0362),
                ("0140132", "MOVBF", 2, 0, 0x0000, 0x0000, 0x0361),
                ("0140132", "MOVBF", 2, 1, 0x8000, 0x8000, 0x0361),
                ("0140132", "MOVBF", 3, 0, 0x8000, 0x8000, 0x0361),
                ("0140132", "MOVBF", 3, 1, 0x0000, 0x0000, 0x0362),
            };

            // Puts BOTH machines (local + oracle) into the identical start state for vector `vi`:
            // the four source/destination words, the two byte descriptors (A,D = source; X,T = dest)
            // and the opcode itself. WriteMemory writes local AND remote, so the two sides always
            // start each run from the same memory image.
            void Seed(int vi)
            {
                for (int w = 0; w < 4; w++)
                {
                    WriteMemory((uint)(src + w), (ushort)(0x1122 + w));
                    WriteMemory((uint)(dst + w), (ushort)(0x3344 + w));
                }
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = src;                                               // source D1
                regs.currentRegisters.D = (ushort)((v[vi].half == 0 ? 0 : 0x8000) | v[vi].len); // source D2
                regs.currentRegisters.X = dst;                                               // dest D1
                regs.currentRegisters.T = (ushort)((v[vi].half == 0 ? 0 : 0x8000) | v[vi].len); // dest D2
                regs.currentRegisters.L = 0x0DEF;
                regs.currentRegisters.B = 0;
                regs.currentRegisters.STS.C = false; regs.currentRegisters.STS.M = false;
                regs.currentRegisters.STS.O = false; regs.currentRegisters.STS.Q = false;
                regs.currentRegisters.STS.Z = false; regs.currentRegisters.STS.K = false;
                WriteMemory(address, (ushort)Numeric.ParseIntValue(v[vi].op));
            }

            for (int i = 0; i < v.Length; i++)
            {
                string what = $"{v[i].name} len={v[i].len} startHalf={(v[i].half == 0 ? "L" : "R")}";

                // 1) ORACLE FIRST: StepRemoteOnly syncs the seeded registers over and runs ONE
                //    instruction on the real RASK microcode, returning its end-state registers.
                Seed(i);
                bool ok = unitTestHelper.StepRemoteOnly(cpu, out ushort oA, out ushort oT, out ushort oD,
                                                        out ushort oX, out ushort oSTS, out ushort oP);
                Assert.That(ok, Is.True, $"{what}: oracle stepped the instruction");

                // Capture the ORACLE's resulting destination words NOW - the re-seed below puts the
                // oracle's memory back to the start image, so this is the only chance to read them.
                ushort[] oracleDst = new ushort[4];
                for (int w = 0; w < 4; w++)
                    oracleDst[w] = (ushort)unitTestHelper.ReadRemoteMemory((uint)(dst + w), false, 0, true);

                // 2) Same start state again (this also restores the oracle's destination words), then
                //    run the instruction LOCALLY.
                Seed(i);
                machine.Run(address, 1, IsStepping: true);

                // 3) End-state registers must match the microcode exactly.
                Assert.That(regs.currentRegisters.P, Is.EqualTo(oP), $"{what}: P matches the RASK microcode oracle");
                Assert.That(regs.currentRegisters.A, Is.EqualTo(oA), $"{what}: A matches the RASK microcode oracle");
                Assert.That(regs.currentRegisters.D, Is.EqualTo(oD), $"{what}: D matches the RASK microcode oracle");
                Assert.That(regs.currentRegisters.T, Is.EqualTo(oT), $"{what}: T matches the RASK microcode oracle");
                Assert.That(regs.currentRegisters.X, Is.EqualTo(oX), $"{what}: X matches the RASK microcode oracle");
                Assert.That(regs.currentRegisters.STS.ReadBits(), Is.EqualTo((ushort)(oSTS & 0xFF)),
                            $"{what}: STS (low 8 bits) matches the RASK microcode oracle");

                // 4) ...and so must the bytes actually landed in memory (this is what the bus-trace
                //    comparison used to cover; granularity differs, the RESULT must not).
                for (int w = 0; w < 4; w++)
                    Assert.That((ushort)cpu.ReadPhysicalMemory((uint)(dst + w)), Is.EqualTo(oracleDst[w]),
                                $"{what}: destination word {w} identical to the microcode's result");

                // 5) Belt and braces: the recorded literals still describe the microcode's answer.
                Assert.That(regs.currentRegisters.D, Is.EqualTo(v[i].d), $"{what}: D end state");
                Assert.That(regs.currentRegisters.T, Is.EqualTo(v[i].t), $"{what}: T end state");
                Assert.That(regs.currentRegisters.X, Is.EqualTo(v[i].x), $"{what}: X end state");
            }
            Assert.Pass();
        }

        #endregion Increment-2 microcode-generator triage - oracle-validated regressions

        // Validates LBITP (140511) / SBITP (140513) - the PHYSICAL bit-accumulator pair - against the
        // RASK microcode oracle. (T)=bank, (X)=array start word, (A)=bit index; physical word =
        // (T&0xFF)<<16 | ((X+(A>>4))&0xFFFF); bit = A&0xF. Uses bank 0 so the physical address is the
        // plain offset. Confirms the oracle executes them (P+1, not trapped) and that K (LBITP) / the
        // written physical word (SBITP) match the exact semantics RetroCore's LBITP/SBITP implement.
        [Test]
        public void LBITP_SBITP_PhysicalBit_MatchesMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort lbitp = (ushort)Numeric.ParseIntValue("0140511");
            ushort sbitp = (ushort)Numeric.ParseIntValue("0140513");
            ushort arrayStart = (ushort)Numeric.ParseIntValue("0700");
            const ushort w0 = 0x1234;
            int[] bits = { 0, 1, 2, 4, 8, 12, 15 };

            // LBITP: K <- physical bit.
            foreach (int bi in bits)
            {
                WriteMemory(arrayStart, w0); // physical (bank 0) word, both sides
                regs.currentRegisters.P = address;
                regs.currentRegisters.T = 0; // bank 0
                regs.currentRegisters.X = arrayStart;
                regs.currentRegisters.A = (ushort)bi;
                regs.currentRegisters.STS.K = false;
                WriteMemory(address, lbitp);
                bool ok = unitTestHelper.StepRemoteOnly(cpu, out _, out _, out _, out ushort oSTS, out ushort oP);
                Assert.That(ok, Is.True, $"oracle stepped LBITP bit {bi}");
                Assert.That(oP, Is.EqualTo((ushort)(address + 1)), $"LBITP bit {bi}: P+1 (not trapped)");
                bool oracleK = (oSTS & (1 << 2)) != 0;
                bool expectedK = ((w0 >> bi) & 1) != 0;
                Assert.That(oracleK, Is.EqualTo(expectedK), $"LBITP bit {bi}: oracle K == physical bit of {Numeric.Num2Str(w0)}");
            }

            // SBITP: physical bit <- K (read-modify-write).
            foreach (int bi in bits)
            {
                foreach (bool kval in new[] { true, false })
                {
                    WriteMemory(arrayStart, w0);
                    regs.currentRegisters.P = address;
                    regs.currentRegisters.T = 0;
                    regs.currentRegisters.X = arrayStart;
                    regs.currentRegisters.A = (ushort)bi;
                    regs.currentRegisters.STS.K = kval;
                    WriteMemory(address, sbitp);
                    bool ok = unitTestHelper.StepRemoteOnly(cpu, out _, out _, out _, out _, out ushort oP);
                    Assert.That(ok, Is.True, $"oracle stepped SBITP bit {bi} K={kval}");
                    Assert.That(oP, Is.EqualTo((ushort)(address + 1)), $"SBITP bit {bi} K={kval}: P+1");
                    int readback = unitTestHelper.ReadRemoteMemory(arrayStart, false, 0, true); // physical
                    ushort expected = kval ? (ushort)(w0 | (1 << bi)) : (ushort)(w0 & ~(1 << bi));
                    Assert.That((ushort)readback, Is.EqualTo(expected),
                        $"SBITP bit {bi} K={kval}: physical word => {Numeric.Num2Str(expected)}");
                }
            }
            Assert.Pass();
        }

        // Validates LBYTP (140514) / SBYTP (140515) - the PHYSICAL byte load/store - against the RASK
        // oracle. (D)=bank, (T)=byte-array start word, (X)=byte index; physical word = (D&0xFF)<<16 |
        // ((T+(X>>1))&0xFFFF); even byte = high/MSB, odd = low/LSB. Bank 0 for a plain offset.
        [Test]
        public void LBYTP_SBYTP_PhysicalByte_MatchesMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort lbytp = (ushort)Numeric.ParseIntValue("0140514");
            ushort sbytp = (ushort)Numeric.ParseIntValue("0140515");
            ushort arrayStart = (ushort)Numeric.ParseIntValue("0700");
            const ushort w0 = 0xABCD; // byte 0 (even) = 0xAB (high), byte 1 (odd) = 0xCD (low)

            // LBYTP: A <- physical byte. Two bytes per word; test a spread of byte indices.
            int[] byteIdx = { 0, 1, 2, 3, 6, 7 };
            foreach (int xi in byteIdx)
            {
                // seed two consecutive words so byte indices 0..3 (and 6,7) are covered
                WriteMemory(arrayStart, w0);
                WriteMemory((uint)(arrayStart + 1), 0x1234);
                WriteMemory((uint)(arrayStart + 3), 0x5678);
                regs.currentRegisters.P = address;
                regs.currentRegisters.D = 0; // bank 0
                regs.currentRegisters.T = arrayStart;
                regs.currentRegisters.X = (ushort)xi;
                regs.currentRegisters.A = 0xFFFF;
                WriteMemory(address, lbytp);
                bool ok = unitTestHelper.StepRemoteOnly(cpu, out ushort oA, out _, out _, out _, out ushort oP);
                Assert.That(ok, Is.True, $"oracle stepped LBYTP byte {xi}");
                Assert.That(oP, Is.EqualTo((ushort)(address + 1)), $"LBYTP byte {xi}: P+1 (not trapped)");
                // expected: word = start + xi/2; even -> high byte, odd -> low byte
                ushort word = xi < 2 ? w0 : (xi < 4 ? (ushort)0x1234 : (ushort)0x5678);
                ushort expected = (xi & 1) != 0 ? (ushort)(word & 0xFF) : (ushort)((word >> 8) & 0xFF);
                Assert.That(oA, Is.EqualTo(expected), $"LBYTP byte {xi}: oracle A == physical byte");
            }

            // SBYTP: physical byte <- A (RMW).
            foreach (int xi in new[] { 0, 1, 2, 3 })
            {
                WriteMemory(arrayStart, w0);
                WriteMemory((uint)(arrayStart + 1), 0x1234);
                regs.currentRegisters.P = address;
                regs.currentRegisters.D = 0;
                regs.currentRegisters.T = arrayStart;
                regs.currentRegisters.X = (ushort)xi;
                regs.currentRegisters.A = 0x00A5; // byte to store
                WriteMemory(address, sbytp);
                bool ok = unitTestHelper.StepRemoteOnly(cpu, out _, out _, out _, out _, out ushort oP);
                Assert.That(ok, Is.True, $"oracle stepped SBYTP byte {xi}");
                Assert.That(oP, Is.EqualTo((ushort)(address + 1)), $"SBYTP byte {xi}: P+1");
                uint waddr = (uint)(arrayStart + (xi >> 1));
                ushort orig = xi < 2 ? w0 : (ushort)0x1234;
                ushort expectedWord = (xi & 1) != 0 ? (ushort)((orig & 0xFF00) | 0xA5) : (ushort)((orig & 0x00FF) | (0xA5 << 8));
                int readback = unitTestHelper.ReadRemoteMemory(waddr, false, 0, true);
                Assert.That((ushort)readback, Is.EqualTo(expectedWord), $"SBYTP byte {xi}: physical word => {Numeric.Num2Str(expectedWord)}");
            }
            Assert.Pass();
        }

        // Validates RDUSP (140517, read physical word bypassing cache) and TSETP (140516, atomic
        // test-and-set physical) against the RASK oracle. Both: (T)=bank, (X)=address within bank,
        // (A)<-word. TSETP additionally writes 0xFFFF back. Bank 0 for a plain offset.
        [Test]
        public void RDUSP_TSETP_Physical_MatchesMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort rdusp = (ushort)Numeric.ParseIntValue("0140517");
            ushort tsetp = (ushort)Numeric.ParseIntValue("0140516");
            ushort target = (ushort)Numeric.ParseIntValue("0700");
            const ushort val = 0x5AA5;

            // RDUSP: A <- physical word; memory unchanged.
            WriteMemory(target, val);
            regs.currentRegisters.P = address;
            regs.currentRegisters.T = 0; // bank 0
            regs.currentRegisters.X = target;
            regs.currentRegisters.A = 0;
            WriteMemory(address, rdusp);
            bool ok = unitTestHelper.StepRemoteOnly(cpu, out ushort oA, out _, out _, out _, out ushort oP);
            Assert.That(ok, Is.True, "oracle stepped RDUSP");
            Assert.That(oP, Is.EqualTo((ushort)(address + 1)), "RDUSP: P+1 (not trapped)");
            Assert.That(oA, Is.EqualTo(val), "RDUSP: A == physical word");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(target, false, 0, true), Is.EqualTo(val), "RDUSP: memory unchanged");

            // TSETP: A <- old word, memory <- 0xFFFF.
            WriteMemory(target, val);
            regs.currentRegisters.P = address;
            regs.currentRegisters.T = 0;
            regs.currentRegisters.X = target;
            regs.currentRegisters.A = 0;
            WriteMemory(address, tsetp);
            ok = unitTestHelper.StepRemoteOnly(cpu, out oA, out _, out _, out _, out oP);
            Assert.That(ok, Is.True, "oracle stepped TSETP");
            Assert.That(oP, Is.EqualTo((ushort)(address + 1)), "TSETP: P+1 (not trapped)");
            Assert.That(oA, Is.EqualTo(val), "TSETP: A == old word (test)");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(target, false, 0, true), Is.EqualTo((ushort)0xFFFF), "TSETP: memory set to all-ones");
            Assert.Pass();
        }

        // Validates the bank group (LASB/SASB/LACB/SACB/LXSB/LXCB/SZSB/SZCB) against the RASK oracle.
        // These access a physical word in the segment-table bank (STBNK) or core-map bank (CMBUK) at
        // ea = B + displacement (here displacement 0). The banks are internal MMS registers that
        // StepRemoteOnly does NOT sync, so we set them on the oracle by executing WGLOB (T=STBNK,
        // A=STSRT, D=CMBUK) first. Loads compare A/X; stores read the physical word back.
        [Test]
        public void BankGroup_SegmentAndCoreBank_MatchesMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort wglob = (ushort)Numeric.ParseIntValue("0140500");
            const ushort segBank = 1, coreBank = 2; // keep phys addresses within the oracle's RAM
            ushort B = (ushort)Numeric.ParseIntValue("0710");
            uint segPhys = ((uint)segBank << 16) | B;
            uint corePhys = ((uint)coreBank << 16) | B;

            void SetGlobals()
            {
                regs.currentRegisters.P = address;
                regs.currentRegisters.T = segBank;
                regs.currentRegisters.A = 0;
                regs.currentRegisters.D = coreBank;
                WriteMemory(address, wglob);
                Assert.That(unitTestHelper.StepRemoteOnly(cpu, out _, out _, out _, out _, out _), Is.True, "oracle stepped WGLOB");
            }

            // Runs a bank op (displacement 0) with the given B/X/A, returns oracle (A, X, P).
            (ushort A, ushort X, ushort P) Run(string octal, ushort b, ushort x, ushort a)
            {
                regs.currentRegisters.P = address;
                regs.currentRegisters.B = b;
                regs.currentRegisters.X = x;
                regs.currentRegisters.A = a;
                WriteMemory(address, (ushort)Numeric.ParseIntValue(octal));
                unitTestHelper.StepRemoteOnly(cpu, out ushort oA, out _, out _, out ushort oX, out _, out ushort oP);
                Assert.That(oP, Is.EqualTo((ushort)(address + 1)), $"{octal}: P+1 (not trapped)");
                return (oA, oX, oP);
            }

            ushort RB(uint p) => (ushort)unitTestHelper.ReadRemoteMemory(p, false, 0, true);

            // SEGMENT bank (bank = STBNK, index = B).
            SetGlobals(); WriteMemory(segPhys, 0x1111);
            Assert.That(Run("0140700", B, 0, 0).A, Is.EqualTo((ushort)0x1111), "LASB: A <- [STBNK:B]");
            SetGlobals(); WriteMemory(segPhys, 0x3333);
            Assert.That(Run("0140704", B, 0, 0).X, Is.EqualTo((ushort)0x3333), "LXSB: X <- [STBNK:B]");
            SetGlobals(); WriteMemory(segPhys, 0);
            Run("0140701", B, 0, 0x5555);
            Assert.That(RB(segPhys), Is.EqualTo((ushort)0x5555), "SASB: [STBNK:B] <- A");
            SetGlobals(); WriteMemory(segPhys, 0x7777);
            Run("0140706", B, 0, 0);
            Assert.That(RB(segPhys), Is.EqualTo((ushort)0), "SZSB: [STBNK:B] <- 0");

            // CORE-MAP bank (bank = CMBUK, index = X - the physical page number, NOT B).
            // corePhys uses the same offset value but supplied in X.
            SetGlobals(); WriteMemory(corePhys, 0x2222);
            Assert.That(Run("0140702", 0, B, 0).A, Is.EqualTo((ushort)0x2222), "LACB: A <- [CMBUK:X]");
            SetGlobals(); WriteMemory(corePhys, 0x4444);
            Assert.That(Run("0140705", 0, B, 0).X, Is.EqualTo((ushort)0x4444), "LXCB: X <- [CMBUK:X]");
            SetGlobals(); WriteMemory(corePhys, 0);
            Run("0140703", 0, B, 0x6666);
            Assert.That(RB(corePhys), Is.EqualTo((ushort)0x6666), "SACB: [CMBUK:X] <- A");
            SetGlobals(); WriteMemory(corePhys, 0x8888);
            Run("0140707", 0, B, 0);
            Assert.That(RB(corePhys), Is.EqualTo((ushort)0), "SZCB: [CMBUK:X] <- 0");

            Assert.Pass();
        }

        // Validates CLNREENT (140302) against the RASK microcode oracle. Paging is OFF at reset
        // (PONI=false), so the ALTERNATIVE-page-table accesses the microcode makes are identity to
        // physical low-64K - the page table (base 0177000 octal) and the RT-description bitmap all live
        // in seedable physical memory. We run BOTH the local RetroCore impl and the oracle for the same
        // instruction (SyncStepRemoteCpu compares registers AND the memory-access subsequence), then
        // independently confirm the oracle cleared exactly the page-table entries whose bitmap bit was
        // set. This both validates the impl and resolves the inner-gating question the static microcode
        // listing left open (condition-latch timing).
        [Test]
        public void CLNREENT_ClearsBitmapSelectedEntries_MatchesMicrocode()
        {
            Assert.That(regs.PONI, Is.False, "test relies on paging off (APT == physical identity)");

            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort clnreent = (ushort)Numeric.ParseIntValue("0140302");
            const ushort X = 0x200;
            const ushort T = 0x15;             // 025 octal -> exactly ONE bitmap word at X+025 = 0x215
            const ushort ptBase = 0xFE00;      // 0177000 octal
            const ushort bitmapWord = 0x0005;  // bits 0 and 2 set

            // Seed the 16 PT entries (stride 2) with distinct sentinels so we see which get cleared.
            for (int i = 0; i < 16; i++) WriteMemory((uint)(ptBase + i * 2), (ushort)(0xE000 + i));
            WriteMemory((uint)(X + 0x15), bitmapWord);   // the single RT-description bitmap word
            WriteMemory(0x100, 0x1234);                  // pointer word at APT[A] (read-only side effect)

            regs.currentRegisters.P = address;
            regs.currentRegisters.A = 0x100;
            regs.currentRegisters.X = X;
            regs.currentRegisters.T = T;
            WriteMemory(address, clnreent);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True,
                "CLNREENT: local impl matches the RASK microcode oracle (registers + memory accesses)");

            // Independently confirm the ORACLE cleared exactly the entries for the set bits (0 and 2).
            for (int i = 0; i < 16; i++)
            {
                ushort expected = (i == 0 || i == 2) ? (ushort)0 : (ushort)(0xE000 + i);
                int rb = unitTestHelper.ReadRemoteMemory((uint)(ptBase + i * 2), false, 0, true);
                Assert.That((ushort)rb, Is.EqualTo(expected), $"PT entry {i} @ 0x{ptBase + i * 2:X4}");
            }
            Assert.Pass();
        }

        // Validates CHREENTPAGES (140303) against the RASK microcode oracle. It walks a physical
        // segment:offset chain of page descriptors (LDSEG + EXAMINE/DEPOSIT, NOT the page table) and
        // unlinks the first page whose WIP bit (bit 12) is set; if the chain ends first it takes a SKIP
        // return (P+2). Paging is off (segment 0 == physical low-64K), so the chain lives in seedable
        // memory. SyncStepRemoteCpu compares the local impl and the oracle (registers + memory accesses).
        [Test]
        public void CHREENTPAGES_UnlinkWipPage_MatchesMicrocode()
        {
            Assert.That(regs.PONI, Is.False, "test relies on paging off (segment 0 == physical low 64K)");
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort chree = (ushort)Numeric.ParseIntValue("0140303");

            void Run()
            {
                regs.currentRegisters.P = address;
                regs.currentRegisters.T = 0;      // descriptor segment (bank 0)
                regs.currentRegisters.A = 0;
                WriteMemory(address, chree);
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True,
                    "CHREENTPAGES: local impl matches the RASK microcode oracle (registers + memory accesses)");
            }

            // Scenario A: the first page has WIP set -> unlink it, normal return (P+1).
            WriteMemory(0x100, 0x200);   // head link at D:X -> page at offset 0x200
            WriteMemory(0x202, 0x1000);  // page 0x200 status word: WIP (bit 12) set
            WriteMemory(0x200, 0x300);   // page 0x200 successor link
            regs.currentRegisters.D = 0; regs.currentRegisters.X = 0x100;
            Run();
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)(address + 1)), "A: normal return (P+1)");
            Assert.That(regs.currentRegisters.X, Is.EqualTo((ushort)0x200), "A: X = unlinked page offset");
            Assert.That(regs.currentRegisters.A, Is.EqualTo((ushort)0x100), "A: A = previous offset");
            Assert.That(regs.currentRegisters.D, Is.EqualTo((ushort)0), "A: D = previous segment");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x100, false, 0, true), Is.EqualTo((ushort)0x300),
                "A: head slot now points to the successor");

            // Scenario B: empty chain (head link zero) -> SKIP return (P+2), registers unchanged.
            WriteMemory(0x100, 0);
            regs.currentRegisters.D = 0; regs.currentRegisters.X = 0x100;
            Run();
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)(address + 2)), "B: SKIP return (P+2)");

            // Scenario C: first page NOT WIP, second page WIP -> walk one link, unlink the second.
            WriteMemory(0x100, 0x200);   // head -> page 0x200
            WriteMemory(0x202, 0);       // page 0x200 NOT WIP
            WriteMemory(0x200, 0x400);   // page 0x200 link -> page 0x400
            WriteMemory(0x402, 0x1000);  // page 0x400 WIP set
            WriteMemory(0x400, 0x500);   // page 0x400 successor
            regs.currentRegisters.D = 0; regs.currentRegisters.X = 0x100;
            Run();
            Assert.That(regs.currentRegisters.X, Is.EqualTo((ushort)0x400), "C: X = second page offset");
            Assert.That(regs.currentRegisters.A, Is.EqualTo((ushort)0x200), "C: A = previous offset (first page)");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x200, false, 0, true), Is.EqualTo((ushort)0x500),
                "C: previous slot now points to the successor");
            Assert.Pass();
        }

        // Validates the EXISTING CLEPT (140301) impl against the RASK microcode oracle. CLEPT walks a
        // chain from X: each node is [X]=next-pointer (0 terminates), [X+1]=PT index (-> APT entry at
        // 0177000|(2*idx)), [X+2]=scratch. Non-zero PT entries are saved to [X+2] and cleared to 0.
        // Paging off -> APT == physical low 64K. SyncStepRemoteCpu compares local impl vs oracle.
        [Test]
        public void CLEPT_ClearChain_MatchesMicrocode()
        {
            Assert.That(regs.PONI, Is.False, "test relies on paging off (APT == physical identity)");
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort clept = (ushort)Numeric.ParseIntValue("0140301");

            // Two-node chain at 0x100 -> 0x110 -> terminator.
            WriteMemory(0x100, 0x110); WriteMemory(0x101, 1); WriteMemory(0x102, 0); // node0: idx 1 -> B=0xFE02
            WriteMemory(0x110, 0x000); WriteMemory(0x111, 2); WriteMemory(0x112, 0); // node1: idx 2 -> B=0xFE04, next=0
            WriteMemory(0xFE02, 0xAAAA);   // PT entry for idx 1 (nonzero)
            WriteMemory(0xFE04, 0xBBBB);   // PT entry for idx 2 (nonzero)

            regs.currentRegisters.P = address;
            regs.currentRegisters.X = 0x100;
            regs.currentRegisters.T = 0;
            regs.currentRegisters.D = 0;
            regs.currentRegisters.A = 0;
            WriteMemory(address, clept);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True,
                "CLEPT: local impl matches the RASK microcode oracle (registers + memory accesses)");
            Assert.Pass();
        }

        // Validates CLEPU (140304) against the RASK microcode oracle. CLEPU = CLEPT plus: for each entry
        // whose PGU bit (bit 11) is set, set that page's bit in an 8-word working-set table at L (page-map
        // bank) before clearing the entry. Paging off -> APT == physical low 64K. SyncStepRemoteCpu
        // compares local impl vs oracle (registers + memory accesses), pinpointing any table-addressing error.
        [Test]
        public void CLEPU_ClearChainCollectPgu_MatchesMicrocode()
        {
            Assert.That(regs.PONI, Is.False, "test relies on paging off (APT == physical identity)");
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort clepu = (ushort)Numeric.ParseIntValue("0140304");

            // Single-node chain at 0x100 (next = 0 terminates). idx 1 -> entry at 0xFE02.
            WriteMemory(0x100, 0x000); WriteMemory(0x101, 1); WriteMemory(0x102, 0);
            WriteMemory(0xFE02, 0x0801);   // entry: PGU bit (0x800) set + nonzero
            WriteMemory(0x300, 0x0000);    // page-map table word at L+0

            regs.currentRegisters.P = address;
            regs.currentRegisters.X = 0x100;
            regs.currentRegisters.T = 0;
            regs.currentRegisters.D = 0;
            regs.currentRegisters.A = 0;
            regs.currentRegisters.L = 0x300;   // page-map table base
            WriteMemory(address, clepu);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True,
                "CLEPU: local impl matches the RASK microcode oracle (registers + memory accesses)");
            Assert.Pass();
        }

        // De-risks the ND110CX reconfigure that the 1405xx-group validations rely on: after reconfigure,
        // a hasND110Group instruction (LBIT 140510) must dispatch LOCALLY and match the oracle via
        // SyncStepRemoteCpu (which runs the local CPU). If this passes, the reconfigure path is sound.
        [Test]
        public void Reconfigure_Nd110Cx_DispatchesGroupInstruction()
        {
            ReconfigureToNd110Cx();
            Assert.That(regs.PONI, Is.False, "fresh ND110CX machine has paging off");
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort lbit = (ushort)Numeric.ParseIntValue("0140510");
            ushort arrayStart = (ushort)Numeric.ParseIntValue("0700");

            WriteMemory(arrayStart, 0x0002);   // bit-array word: bit 1 set
            regs.currentRegisters.P = address;
            regs.currentRegisters.X = arrayStart;
            regs.currentRegisters.A = 1;        // bit index 1
            WriteMemory(address, lbit);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True,
                "reconfigured ND110CX dispatches LBIT locally and matches the oracle");
            Assert.Pass();
        }

        // Validates CNREK (140504) against the RASK microcode oracle. CNREK reads the segment descriptor at
        // STBNK[A+2] (value dead in the clear path), then walks 8 RT-description bitmap words at T[X..X+8)
        // (physical, segment T) and clears the page-table entry (APT base 0174000) for each set bit. Paging
        // off + STBNK=T=0 -> all accesses are physical low-64K. SyncStepRemoteCpu compares local vs oracle.
        [Test]
        public void CNREK_ClearBitmapEntries_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();
            ZeroOracleGlobals();
            regs.STBNK = 0; regs.STSRT = 0; regs.CMBUK = 0;
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort cnrek = (ushort)Numeric.ParseIntValue("0140504");

            // A=0x10 -> descriptor at [0x12]; X=0x20 -> bitmap words [0x20..0x27]; T=0 (segment 0).
            WriteMemory(0x12, 0x0000);   // descriptor (value irrelevant)
            WriteMemory(0x20, 0x0001);   // bitmap word 0: bit 0 set -> clear entry 0 at base 0xFC00
            for (uint k = 0x21; k <= 0x27; k++) WriteMemory(k, 0x0000);
            WriteMemory(0xF800, 0xDEAD); // seed the target page-table entry (base 0174000) so we see it cleared

            regs.currentRegisters.P = address;
            regs.currentRegisters.A = 0x10;
            regs.currentRegisters.X = 0x20;
            regs.currentRegisters.T = 0;
            regs.currentRegisters.D = 0;
            WriteMemory(address, cnrek);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True,
                "CNREK: local impl matches the RASK microcode oracle (registers + memory accesses)");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0xF800, false, 0, true), Is.EqualTo((ushort)0),
                "page-table entry 0 cleared");
            Assert.Pass();
        }

        // Validates ENPT (140506) / REPT (140507) against the RASK microcode oracle. Each walks a core-map
        // linked list in CMBUK from X (null link terminates): reads descriptor word0 at [X+2] (masked into A),
        // word1 at [X+3]; writes A to APT[B] and X>>2 to APT[B+1] where B=(word1|0176000)<<1. ENPT clears bit
        // 11 of word0; REPT clears bits 15+11. Paging off + CMBUK=0 -> physical low-64K, APT identity.
        [Test]
        public void ENPT_REPT_EnterPageTable_MatchesMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            void Check(string octal, ushort r4mask, string name)
            {
                ReconfigureToNd110Cx();
                ZeroOracleGlobals();
                regs.STBNK = 0; regs.STSRT = 0; regs.CMBUK = 0;
                ushort opcode = (ushort)Numeric.ParseIntValue(octal);
                const ushort X = 0x40;
                WriteMemory(0x40, 0x0000);   // [X] forward link = 0 -> terminate
                WriteMemory(0x42, 0x8A5A);   // [X+2] descriptor word0 (bit15 set to distinguish the masks)
                WriteMemory(0x43, 0x0003);   // [X+3] descriptor word1 -> B = (3|0176000)<<1 = 0xF806
                ushort B = (ushort)(((0x0003 | 0xFC00) << 1) & 0xFFFF);
                WriteMemory(B, 0xFFFF); WriteMemory((uint)(B + 1), 0xFFFF);   // seed APT targets

                regs.currentRegisters.P = address;
                regs.currentRegisters.X = X; regs.currentRegisters.A = 0; regs.currentRegisters.T = 0; regs.currentRegisters.D = 0;
                WriteMemory(address, opcode);
                SyncRegs();

                Assert.That(SyncStepRemoteCpu(), Is.True,
                    $"{name}: local impl matches the RASK oracle (registers + memory accesses)");
                ushort expWord0 = (ushort)(0x8A5A & r4mask);
                Assert.That((ushort)unitTestHelper.ReadRemoteMemory(B, false, 0, true), Is.EqualTo(expWord0),
                    $"{name}: APT[B] = word0 & mask");
                Assert.That((ushort)unitTestHelper.ReadRemoteMemory((uint)(B + 1), false, 0, true), Is.EqualTo((ushort)(X >> 2)),
                    $"{name}: APT[B+1] = X>>2");
            }

            Check("0140506", 0xF7FF, "ENPT");   // clears bit 11
            Check("0140507", 0x77FF, "REPT");   // clears bits 15 and 11
            Assert.Pass();
        }

        // Validates CLPT (140505) against the RASK microcode oracle. Walks a core-map chain in CMBUK from X
        // (null next-pointer terminates); with bit 15 of A set it clears the page-table entry APT[B] to 0,
        // where B=(descriptor[X+3] | 0176000)<<1; then advances X:=[X]. Paging off + CMBUK=0 -> physical
        // low-64K, APT identity. SyncStepRemoteCpu compares local impl vs oracle.
        [Test]
        public void CLPT_ClearSegmentEntry_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();
            ZeroOracleGlobals();
            regs.STBNK = 0; regs.STSRT = 0; regs.CMBUK = 0;
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort clpt = (ushort)Numeric.ParseIntValue("0140505");

            const ushort X = 0x40;
            WriteMemory(0x40, 0x0000);   // [X] next-pointer = 0 -> terminate
            WriteMemory(0x43, 0x0001);   // [X+3] descriptor -> B = (1|0176000)<<1 = 0xF802
            ushort B = (ushort)(((0x0001 | 0xFC00) << 1) & 0xFFFF);
            WriteMemory(B, 0x1234);      // seed the APT entry so the clear is observable

            regs.currentRegisters.P = address;
            regs.currentRegisters.X = X;
            regs.currentRegisters.A = 0x8000;   // bit 15 set -> clear mode
            regs.currentRegisters.D = 0;
            WriteMemory(address, clpt);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True,
                "CLPT: local impl matches the RASK microcode oracle (registers + memory accesses)");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(B, false, 0, true), Is.EqualTo((ushort)0),
                "page-table entry cleared");
            Assert.Pass();
        }

        // Phase 3 BCD - measures the CURRENT decimal engine against the microcode oracle on the "clear"
        // (non-CONFIRM) vectors. BCD operands are register descriptors: op1 D1/D2 = A/D, op2 D1/D2 = X/T.
        // D2 bits 4-0 = field length in nibbles (incl sign). BCD word = [d2][d1][d0][sign]; +12=0x012C,
        // -5=0x005D, +5=0x005C. Paging off -> APT == physical. SyncStepRemoteCpu compares local vs oracle.
        [Test]
        public void BCD_ClearVectors_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Sets op1=(A=0x100,D=len), op2=(X=0x200,T=len), seeds the two BCD words, runs `opcode`, and
            // requires local==oracle. Returns the oracle's resulting op1 word and A register.
            (ushort op1Word, ushort A) Run(string opcodeOctal, ushort w1, ushort w2, ushort len)
            {
                WriteMemory(0x100, w1);
                WriteMemory(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = len;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = len;
                WriteMemory(address, (ushort)Numeric.ParseIntValue(opcodeOctal));
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"{opcodeOctal}: local decimal engine matches oracle");
                return ((ushort)unitTestHelper.ReadRemoteMemory(0x100, false, 0, true), regs.currentRegisters.A);
            }

            // V1 ADDD +12 + +5 = +17
            Assert.That(Run("0140120", 0x012C, 0x005C, 0x0004).op1Word, Is.EqualTo((ushort)0x017C), "V1 ADDD +12++5=+17");
            // V2 ADDD -5 + +12 = +7
            Assert.That(Run("0140120", 0x005D, 0x012C, 0x0004).op1Word, Is.EqualTo((ushort)0x007C), "V2 ADDD -5++12=+7");
            // V8 SUBD +12 - +5 = +7
            Assert.That(Run("0140121", 0x012C, 0x005C, 0x0004).op1Word, Is.EqualTo((ushort)0x007C), "V8 SUBD +12-+5=+7");
            // V10 SUBD +5 - +12 = -7
            Assert.That(Run("0140121", 0x005C, 0x012C, 0x0004).op1Word, Is.EqualTo((ushort)0x007D), "V10 SUBD +5-+12=-7");
            // V11 COMD +12 > +5 -> A=1
            Assert.That(Run("0140122", 0x012C, 0x005C, 0x0004).A, Is.EqualTo((ushort)0x0001), "V11 COMD gt -> A=1");
            // V12 COMD +5 < +12 -> A=0xFFFF
            Assert.That(Run("0140122", 0x005C, 0x012C, 0x0004).A, Is.EqualTo((ushort)0xFFFF), "V12 COMD lt -> A=0xFFFF");
            // V13 COMD +0 == -0 -> A=0
            Assert.That(Run("0140122", 0x000C, 0x000D, 0x0004).A, Is.EqualTo((ushort)0x0000), "V13 COMD +0=-0 -> A=0");
            Assert.Pass();
        }

        // Phase 3 BCD - OVERFLOW (B3), oracle-validated: +999 + +2 = 1001 overflows the 3-digit field ->
        // stores the truncated low digits (001 = 0x001C), NO skip (P+1), STS.O left clear.
        [Test]
        public void BCD_Overflow_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            WriteMemory(0x100, 0x999C);   // op1 = +999, field length 4 (3 digits + sign)
            WriteMemory(0x200, 0x002C);   // op2 = +2
            regs.currentRegisters.P = address;
            regs.currentRegisters.A = 0x100; regs.currentRegisters.D = 0x0004;
            regs.currentRegisters.X = 0x200; regs.currentRegisters.T = 0x0004;
            regs.currentRegisters.STS.O = false;
            WriteMemory(address, (ushort)Numeric.ParseIntValue("0140120"));
            SyncRegs();
            Assert.That(SyncStepRemoteCpu(), Is.True, "ADDD overflow matches oracle (registers + memory)");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x100, false, 0, true), Is.EqualTo((ushort)0x001C), "truncated low digits 001");
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)(address + 1)), "no skip on overflow (P+1)");
            Assert.That(regs.currentRegisters.STS.O, Is.False, "STS.O NOT set on decimal overflow");
            Assert.Pass();
        }

        // Phase 3 BCD (part 11) - SINGLE-WORD PACK (140124) vectors, ORACLE-VALIDATED via SyncStepRemoteCpu
        // (local impl must match the RASK microcode on registers AND the memory-access subsequence). PACK
        // converts op1 (ASCII SOURCE, A/D) -> op2 (packed BCD DESTINATION, X/T). All destination fields are
        // L=4 nibbles = exactly ONE word, so they are byte-aligned and NOT affected by the running oracle's
        // multi-word word-store bug (the ASCII source is only READ, so a source that spans two words is fine).
        //
        // The op2-before-op1 LOAD ORDER (see PACK() in Instructions.DecimalInstructions.cs) is what makes the
        // local memory-access trace (R op2, R op1, W op2) an ordered SUBSEQUENCE of the oracle's
        // (R op2, R op2, W-prep op2, R op1, W op2) - the RASK microcode reads the X.T destination FIRST
        // (CS 011542 "READ X.T-OPERAND FIRST..."), then the A.D ASCII source (CS 011570), then writes op2.
        //
        // ASCII source bytes are big-endian in memory (byte0 = HIGH byte of word0). D2(op1): b0-4 field
        // length in BYTES, b11-13 sign format (000 embedded-trailing, 001 separate-trailing, 010 embedded-
        // leading, 011 separate-leading, 100 unsigned). D2(op2 BCD): b0-4 length in NIBBLES, b13 unsigned.
        // Expected op2 BCD words are the oracle ground truth (sign nibble 0xC=+, 0xD=-, 0xF=unsigned).
        [Test]
        public void PACK_SingleWordVectors_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds op1 ASCII source (0x100 = w1a, 0x101 = w1b), op2 BCD dest (0x200 = w2), runs PACK,
            // requires local==oracle (regs + memory subsequence), returns op2's word and the P delta
            // (skip = +2 on success, +1 on the error return).
            (ushort op2Word, ushort pDelta) Run(ushort w1a, ushort w1b, ushort d, ushort w2, ushort t)
            {
                WriteMemory(0x100, w1a);
                WriteMemory(0x101, w1b);
                WriteMemory(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;   // op1 = ASCII source
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;   // op2 = BCD destination
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, (ushort)Numeric.ParseIntValue("0140124"));
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, "PACK: local decimal engine matches oracle (regs + memory)");
                return ((ushort)unitTestHelper.ReadRemoteMemory(0x200, false, 0, true),
                        (ushort)(regs.currentRegisters.P - address));
            }

            // P1 embedded-trailing POSITIVE: ASCII "123" (0x31,0x32,0x33), L=3 bytes -> BCD +123 = 0x123C.
            // (This is the old PACK_V1_ConversionResult case, now oracle-validated end to end.)
            var p1 = Run(0x3132, 0x3300, 0x0003, 0x0000, 0x0004);
            Assert.That(p1.op2Word, Is.EqualTo((ushort)0x123C), "P1 PACK '123' -> +123 (0x123C)");
            Assert.That(p1.pDelta, Is.EqualTo((ushort)2), "P1 clean -> P+2");

            // P2 embedded-trailing NEGATIVE via Table-5 overpunch: "12" + overpunch('3',-)=0x49+3=0x4C,
            // L=3 bytes -> BCD -123 = 0x123D.
            var p2 = Run(0x3132, 0x4C00, 0x0003, 0x0000, 0x0004);
            Assert.That(p2.op2Word, Is.EqualTo((ushort)0x123D), "P2 PACK '12'+overpunch(-3) -> -123 (0x123D)");
            Assert.That(p2.pDelta, Is.EqualTo((ushort)2), "P2 clean -> P+2");

            // P3 UNSIGNED dest (op2 D2 bit13, T=0x2004): ASCII "123" positive -> unsigned sign nibble 0xF
            // = 0x123F.
            var p3 = Run(0x3132, 0x3300, 0x0003, 0x0000, 0x2004);
            Assert.That(p3.op2Word, Is.EqualTo((ushort)0x123F), "P3 PACK '123' unsigned dest -> 0x123F");
            Assert.That(p3.pDelta, Is.EqualTo((ushort)2), "P3 clean -> P+2");

            // P4 SEPARATE-TRAILING POSITIVE: format 001, L=4 bytes = '1','2','3','+' (0x31,0x32,0x33,0x2B),
            // the trailing byte is the ASCII sign only -> BCD +123 = 0x123C. D2(op1) = (1<<11)|4 = 0x804.
            var p4 = Run(0x3132, 0x332B, 0x0804, 0x0000, 0x0004);
            Assert.That(p4.op2Word, Is.EqualTo((ushort)0x123C), "P4 PACK '123+' separate-trailing -> +123 (0x123C)");
            Assert.That(p4.pDelta, Is.EqualTo((ushort)2), "P4 clean -> P+2");

            // P5 SEPARATE-LEADING NEGATIVE: format 011, L=4 bytes = '-','1','2','3' (0x2D,0x31,0x32,0x33),
            // the LEADING byte is the ASCII sign only -> BCD -123 = 0x123D. D2(op1) = (3<<11)|4 = 0x1804.
            var p5 = Run(0x2D31, 0x3233, 0x1804, 0x0000, 0x0004);
            Assert.That(p5.op2Word, Is.EqualTo((ushort)0x123D), "P5 PACK '-123' separate-leading -> -123 (0x123D)");
            Assert.That(p5.pDelta, Is.EqualTo((ushort)2), "P5 clean -> P+2");
            Assert.Pass();
        }

        // Phase 3 BCD (part 7) - UPACK multiword ASCII layout, LOCKED to the TEXTBOOK-CORRECT result.
        //
        // UPACK (140125) converts op1(BCD, A/D) -> op2(ASCII, X/T = dest). For an embedded-trailing
        // ASCII field the destination is written big-endian, right-justified, ASCII-'0'-filled: each
        // BCD digit d -> 0x30|d, and the sign is folded into the trailing (LSD) byte as a Table-5
        // overpunch (positive 0x40+d, negative 0x49+d). The MSD goes into the LOW-address byte, so on
        // an ND-100 (BIG ENDIAN, word-addressed: byte0 = HIGH byte of word0) word0 carries the top two
        // characters and word1 carries the overpunched trailing character in its high byte.
        //
        // (a) CORRECT LAYOUT for BCD +123 -> embedded-trailing L=3 bytes (spans 2 memory words):
        //        byte0='1'(0x31), byte1='2'(0x32), byte2=overpunch('3',+)=0x43
        //     => word0(0x200)=0x3132, word1(0x201)=0x4300.
        //     For BCD -123 the trailing overpunch is 0x49+3=0x4C => word1=0x4C00 (word0 unchanged).
        //
        // (b) The word0:=word1 duplication we used to see on ASCII fields spanning >= 2 words was NOT a
        //     silicon quirk and NOT a compiler fault (the compiler is ROM-validated). It was a REAL BUG
        //     in the ND110Compile microcode-ORACLE interpreter: the LCOUNT at control-store 012465 was
        //     suppressed on a bare SCOND-armed F=0 (freshly armed at CS 012464, carrying no CONDENABL and
        //     no LOOP - never actually put through the condition TEST pipeline). With the count stuck, the
        //     top-word recovery at CS 012434 read the TRAILING word's RF-level-0 slot, so WRTOP (CS 012453)
        //     stored word1 over word0. For +123 the buggy oracle yielded word0=0x4300 AND word1=0x4300.
        //     It affected BOTH the ND-110 (RASK) and the ND-120 (DELILAH) microcode because they share the
        //     same UWRTS word-store idiom. This is NOT the right-adjusted layout the manual describes
        //     (cpu_documentation.md:9193-9218).
        //
        //     FIXED in ND110Compile commit f303e002de466db7437ba64e5d223863959f503b: a COND_FromBareArm
        //     pipeline bit (SCOND && !ECOND && !LOOP) marks a bare-armed condition as "not yet tested" so
        //     it no longer suppresses the count. Derived from ND-120 CGA_MIC.v GATES_5/6/8 (a bare SCOND
        //     word => condition not yet tested that cycle => must not suppress LCOUNT).
        //
        // (c) The textbook layout (word0 = the two most-significant chars) is confirmed CORRECT three ways:
        //     the ND manual (cpu_documentation.md:9193-9218), the REAL ND-110 TPE INSTRUCTION diagnostic
        //     (floppy Nd-210523I01-XX-01D.img - its BCD section flags only ADDD/SUBD; UPACK is silent =
        //     our bytes match real-hardware expected bytes), AND the now-fixed oracle. So textbook is what
        //     real hardware produces; the method's "_NotRaskQuirk" suffix is a historical label (kept to
        //     avoid touching other references) - there is no RASK quirk, only the oracle bug now fixed.
        //
        // This test runs LOCAL-ONLY (machine.Run, NOT SyncStepRemoteCpu) because the running port-9000
        // oracle server is still the OLD pre-fix build until it is rebuilt/redeployed. Once the fixed
        // ND110Compile is redeployed to port 9000, this can switch to SyncStepRemoteCpu oracle validation.
        // The textbook words are pinned so a future refactor cannot silently drift back to the buggy layout.
        [Test]
        public void UPACK_MultiwordAscii_TextbookLayout_NotRaskQuirk()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds BCD source word at 0x100, zeroes the 2-word ASCII dest (0x200/0x201), runs UPACK
            // locally, and returns the two destination words (word0, word1).
            (ushort word0, ushort word1) RunUpack(ushort srcBcd)
            {
                WriteMemory(0x100, srcBcd);        // op1 BCD, 3 digits + sign, L=4 nibbles (1 word)
                WriteMemory(0x200, 0x0000);        // op2 ASCII dest word0
                WriteMemory(0x201, 0x0000);        // op2 ASCII dest word1 (low byte must stay 0)
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = 0x0004;   // op1 BCD, L=4 nibbles
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = 0x0003;   // op2 ASCII, L=3 bytes, embedded-trailing
                WriteMemory(address, (ushort)Numeric.ParseIntValue("0140125"));
                machine.Run(address, 1, IsStepping: true);   // run UPACK locally (oracle diverges - see header)
                return ((ushort)cpu.ReadPhysicalMemory(0x200), (ushort)cpu.ReadPhysicalMemory(0x201));
            }

            // POSITIVE: BCD +123 (0x123C) -> ASCII "12" + overpunch('3',+)=0x43.
            var pos = RunUpack(0x123C);
            Assert.That(pos.word0, Is.EqualTo((ushort)0x3132), "UPACK +123: word0 = '1','2' (NOT the RASK 0x4300 word0-copy quirk)");
            Assert.That(pos.word1, Is.EqualTo((ushort)0x4300), "UPACK +123: word1 = overpunch('3',+)=0x43 in high byte");
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)(address + 2)), "UPACK success -> skip (P+2)");

            // NEGATIVE: BCD -123 (0x123D) -> ASCII "12" + overpunch('3',-)=0x49+3=0x4C.
            var neg = RunUpack(0x123D);
            Assert.That(neg.word0, Is.EqualTo((ushort)0x3132), "UPACK -123: word0 = '1','2' (top chars preserved)");
            Assert.That(neg.word1, Is.EqualTo((ushort)0x4C00), "UPACK -123: word1 = overpunch('3',-)=0x4C in high byte");
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)(address + 2)), "UPACK success -> skip (P+2)");
            Assert.Pass();
        }

        // Phase 3 BCD - oracle-validated EDGE vectors after the zero-sign + unsigned-output fixes.
        [Test]
        public void BCD_EdgeVectors_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            ushort Run(string opcodeOctal, ushort w1, ushort w2, ushort d, ushort t)
            {
                WriteMemory(0x100, w1); WriteMemory(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                WriteMemory(address, (ushort)Numeric.ParseIntValue(opcodeOctal));
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"{opcodeOctal}: local decimal engine matches oracle");
                return (ushort)unitTestHelper.ReadRemoteMemory(0x100, false, 0, true);
            }

            // V3: a zero result keeps op1's sign -> ADDD -5++5 = -0 (0x000D).
            Assert.That(Run("0140120", 0x005D, 0x005C, 0x0004, 0x0004), Is.EqualTo((ushort)0x000D), "V3 ADDD -5++5 = -0");
            // V9: SUBD +5-+5 = +0 (0x000C).
            Assert.That(Run("0140121", 0x005C, 0x005C, 0x0004, 0x0004), Is.EqualTo((ushort)0x000C), "V9 SUBD +5-+5 = +0");
            // V5: op1 D2 bit 13 (unsigned) -> sign nibble 0xF. ADDD +5++12 = +17 unsigned (0x017F).
            Assert.That(Run("0140120", 0x005C, 0x012C, 0x2004, 0x0004), Is.EqualTo((ushort)0x017F), "V5 ADDD unsigned -> 0xF");
            Assert.Pass();
        }

        // ============================================================================================
        //  Phase 3 BCD (part 8) - multi-word packed-BCD NIBBLE arithmetic (>15-digit precision) helpers
        // ============================================================================================

        // Packs a decimal magnitude (MSD-first digit string) + sign nibble into big-endian ND BCD words,
        // BYTE-ALIGNED exactly as the microcode / engine lays out a packed field. ND packed decimal is
        // byte-aligned: a descriptor field length of L nibbles (incl. sign) actually occupies
        // M = roundUpToEven(L) nibbles = M/2 whole bytes; the SIGN nibble sits at index M-1 and the
        // magnitude digits are RIGHT-ADJUSTED in nibbles 0..M-2 with a leading-ZERO pad for odd L.
        // (Proven bit-for-bit vs the live ND110==ND120 oracle: ADDD 12+5=17 => L=3 -> 0x017C,
        // L=5 -> 0x0001,0x7C00, L=7 -> 0x0000,0x017C.) For canonical EVEN L this is M==L, so every
        // even-field seed/expected value below is byte-for-byte identical to before. ND-100 is BIG ENDIAN,
        // word-addressed: nibble n lives in word n>>2 at shift (3-(n&3))*4 (nibble 0 = bits 15-12 of word0).
        // See Instructions.DecimalInstructions.cs -> DecimalOperand.ByteAlignedNibbles.
        static ushort[] PackBcd(string digits, int signNibble, int fieldNibbles)
        {
            int m = fieldNibbles + (fieldNibbles & 1);   // byte-aligned nibble extent (odd L rounds up)
            int words = (m + 3) / 4;
            ushort[] w = new ushort[words];
            int nDig = m - 1;                            // digit nibbles (last is the sign)
            int di = digits.Length - 1;                  // consume the magnitude string LSD..MSD
            int[] nib = new int[m];
            for (int p = nDig - 1; p >= 0; p--) nib[p] = (di >= 0) ? (digits[di--] - '0') : 0; // leading pad -> 0
            nib[m - 1] = signNibble & 0xF;               // sign at the byte-aligned LAST nibble (M-1)
            for (int n = 0; n < m; n++)
            {
                int sh = (3 - (n & 3)) * 4;
                w[n >> 2] |= (ushort)(nib[n] << sh);
            }
            return w;
        }

        // Decodes an ND BCD field (L nibbles at word[]) back to "sign digits" for printing, BYTE-ALIGNED
        // (sign at M-1, magnitude nibbles 0..M-2, M = roundUpToEven(L)). Even L is M==L, unchanged.
        static string DecodeBcd(ushort[] words, int fieldNibbles)
        {
            int m = fieldNibbles + (fieldNibbles & 1);
            var sb = new System.Text.StringBuilder();
            for (int n = 0; n < m - 1; n++)
            {
                int sh = (3 - (n & 3)) * 4;
                sb.Append((char)('0' + ((words[n >> 2] >> sh) & 0xF)));
            }
            int ssh = (3 - ((m - 1) & 3)) * 4;
            int sign = (words[(m - 1) >> 2] >> ssh) & 0xF;
            string s = sign switch { 0xC => "+", 0xD => "-", 0xF => "u", _ => "?" + sign.ToString("X") };
            return s + sb.ToString();
        }

        // Reads `words` consecutive ND words from the ORACLE physical memory at addr.
        ushort[] ReadRemoteWords(uint addr, int words)
        {
            ushort[] w = new ushort[words];
            for (int i = 0; i < words; i++) w[i] = (ushort)unitTestHelper.ReadRemoteMemory(addr + (uint)i, false, 0, true);
            return w;
        }

        // Writes a packed BCD field into BOTH local + oracle physical memory (WriteMemory mirrors both).
        void WriteWords(uint addr, ushort[] words)
        {
            for (int i = 0; i < words.Length; i++) WriteMemory(addr + (uint)i, words[i]);
        }

        // DIAGNOSTIC (Assert.Pass) - replays the EXACT ADDD/SUBD invocations the real ND TPE "INSTRUCTION"
        // diagnostic performs in its "Binary coded decimal instructions" section, captured live from the
        // TPE floppy by Nd110InstructionVerifyHarnessTests.Dump_Bcd_AddSub_Invocations (the descriptors are
        // built at run time from a parameter block, so they are not statically resolvable). Each case is run
        // on the ORACLE (real RASK microcode) and on RetroCore, and both results are printed side by side.
        // TPE reports *** ERROR *** for ADDD and SUBD on every level, so exactly one of these ten cases must
        // diverge from the hardware.
        [Test]
        public void BCD_TpeInstruction_AddSub_Probe_OracleVsLocal()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== TPE INSTRUCTION ADDD/SUBD cases: RASK oracle vs RetroCore ===");

            // Runs one captured TPE case on the oracle, then the identical case on RetroCore, and prints
            // both the resulting op1 field words and the P delta (+1 = error return, +2 = skip return).
            void Case(string tag, string opcodeOctal, ushort[] op1, ushort d, ushort[] op2, ushort t)
            {
                // How many words of op1 to read back: enough to cover the field, min 1, and always at
                // least 2 so an out-of-field write would be visible.
                int len1 = d & 0x1F;
                int words1 = len1 == 0 ? 2 : ((len1 + (len1 & 1)) + 3) / 4 + 1;

                // Seeds BOTH memories and both register sets, exactly as TPE had them.
                void Seed()
                {
                    for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                    WriteWords(0x100, op1);
                    WriteWords(0x200, op2);
                    WriteMemory(address, (ushort)Numeric.ParseIntValue(opcodeOctal));
                    regs.currentRegisters.P = address;
                    regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                    regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                    regs.currentRegisters.STS.O = false;
                }

                // ---- ORACLE ----
                Seed();
                SyncRegs();
                unitTestHelper.StepRemoteOnly(cpu, out _, out _, out ushort oD, out ushort oSTS, out ushort oP);
                var oHex = new System.Text.StringBuilder();
                for (int i = 0; i < words1; i++)
                    oHex.Append(((ushort)unitTestHelper.ReadRemoteMemory(0x100 + (uint)i, false, 0, true)).ToString("X4")).Append(' ');

                // ---- RETROCORE ----
                Seed();
                machine.Run((uint)address, 1, IsStepping: true);
                ushort lP = regs.currentRegisters.P;
                var lHex = new System.Text.StringBuilder();
                for (int i = 0; i < words1; i++)
                    lHex.Append(((ushort)cpu.ReadPhysicalMemory((uint)(0x100 + i))).ToString("X4")).Append(' ');

                bool same = string.Equals(oHex.ToString(), lHex.ToString(), StringComparison.Ordinal)
                            && (ushort)(oP - address) == (ushort)(lP - address);
                sb.AppendLine($"{tag,-34} {(same ? "OK  " : "DIFF")}  oracle: P+{(ushort)(oP - address)} op1=[{oHex.ToString().Trim()}] D={Numeric.Num2Str(oD)} STS={oSTS:X4}");
                sb.AppendLine($"{"",-34}        local : P+{(ushort)(lP - address)} op1=[{lHex.ToString().Trim()}] D={Numeric.Num2Str(regs.currentRegisters.D)}");
            }

            // The ten invocations TPE issues per level (5 ADDD then 5 SUBD), verbatim from the capture.
            Case("A1 +9999998 + +1  L8/L8", "0140120", new ushort[] { 0x9999, 0x998C }, 0x0008, new ushort[] { 0x0000, 0x001C }, 0x0008);
            Case("A2 empty + empty  L0/L0", "0140120", new ushort[] { }, 0x0000, new ushort[] { }, 0x0000);
            Case("A3 +097 + u+3    L4/L2lr", "0140120", new ushort[] { 0x097C }, 0x0004, new ushort[] { 0x003F }, 0xA002);
            Case("A4 +097 + empty  L4/L0", "0140120", new ushort[] { 0x097C }, 0x0004, new ushort[] { }, 0x0000);
            Case("A5 empty + +097  L0/L4", "0140120", new ushort[] { }, 0x0000, new ushort[] { 0x097C }, 0x0004);
            Case("S1 +9999998 - -1  L8/L8", "0140121", new ushort[] { 0x9999, 0x998C }, 0x0008, new ushort[] { 0x0000, 0x001D }, 0x0008);
            Case("S2 empty - empty  L0/L0", "0140121", new ushort[] { }, 0x0000, new ushort[] { }, 0x0000);
            Case("S3 -097 - u+3    L4/L2lr", "0140121", new ushort[] { 0x097D }, 0x0004, new ushort[] { 0x003F }, 0xA002);
            Case("S4 +097 - empty  L4/L0", "0140121", new ushort[] { 0x097C }, 0x0004, new ushort[] { }, 0x0000);
            Case("S5 empty - +097  L0/L4", "0140121", new ushort[] { }, 0x0000, new ushort[] { 0x097C }, 0x0004);

            Console.WriteLine(sb.ToString());
            Assert.Pass();
        }

        // ============================================================================================
        //  LOCKED REGRESSION VECTOR - the ADDD/SUBD cases the REAL ND TPE "INSTRUCTION" diagnostic runs
        // ============================================================================================
        // GROUND TRUTH = REAL HARDWARE DIAGNOSTIC, not the microcode-oracle server. These ten cases are
        // the exact ADDD/SUBD invocations (descriptors + operand field words) the TPE INSTRUCTION program
        // issues in its "Binary coded decimal instructions" section, captured live from the TPE floppy by
        // Nd110InstructionVerifyHarnessTests.Dump_Bcd_AddSub_Invocations (TPE builds its descriptors at
        // run time from a parameter block, so they are not statically resolvable from the image).
        //
        // TPE compares every one of these against its own built-in expected values and prints
        //     *** ERROR ***  Operation was: ADDD
        // if ANY of them diverges. With the expectations locked below, the TPE INSTRUCTION run is CLEAN
        // (zero *** ERROR *** lines) on both ND-110/CX and ND-120/CX - so TPE itself is the validator.
        //
        // THE DEFECT THIS PINS (the reason TPE flagged ADDD+SUBD on every level):
        //   cases A2/S2 - BOTH operand fields EMPTY (descriptor length 0). The decimal engine used to take
        //   the ERROR return (P+1) for ANY empty first operand. An empty op1 has a ZERO-digit capacity, so
        //   a ZERO result fits and must take the normal SKIP return (P+2); only a NONZERO result overflows.
        //   Cases A5/S5 (empty op1 + a nonzero op2) DO still take the error return, and TPE accepts that -
        //   which independently confirms the capacity rule rather than a blanket "empty op1 never errors".
        //   RASK microcode: TFIRE (CS 010563) routes an empty op1 into the ordinary driver (TNOEQ), not to
        //   an error exit; the only error return in the common exit is OVFLO (CS 011054, P := P-1 against
        //   UTGNG's P := P+1 at CS 010525).
        //
        // NOT oracle-validated via SyncStepRemoteCpu: the microcode-oracle server currently listening on
        // port 9000 does not perform ADDD/SUBD at all (it leaves op1 unchanged even for the trivial
        // +12 + +5, and fails the previously-locked BCD_ClearVectors_MatchMicrocode / BCD_Overflow_
        // MatchMicrocode / BCD_SingleWordVectors_MatchMicrocode vectors, and does not implement
        // ClearRemoteMemory). It is a different build from the one those vectors were locked against, so
        // it is NOT usable as ground truth here. This test is therefore LOCAL-ONLY and validated by TPE.
        [Test]
        public void BCD_TpeInstruction_AddSub_Vectors_MatchTpeHardware()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds op1 at 0x100 (A/D) and op2 at 0x200 (X/T) with the RAW words TPE had in memory, runs
            // the opcode LOCALLY, and asserts op1's field words plus the P delta (+1 = error return,
            // +2 = skip return). Two words of op1 are always checked so an out-of-field write would show.
            void Check(string tag, string opcodeOctal, ushort[] op1, ushort d, ushort[] op2, ushort t,
                       ushort[] expectedOp1, ushort expectedPdelta)
            {
                for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                WriteWords(0x100, op1);
                WriteWords(0x200, op2);
                WriteMemory(address, (ushort)Numeric.ParseIntValue(opcodeOctal));
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                regs.currentRegisters.STS.O = false;
                machine.Run(address, 1, IsStepping: true);

                for (int i = 0; i < expectedOp1.Length; i++)
                    Assert.That((ushort)cpu.ReadPhysicalMemory((uint)(0x100 + i)), Is.EqualTo(expectedOp1[i]),
                        $"{tag}: op1 word{i} must be {expectedOp1[i]:X4}");
                Assert.That((ushort)(regs.currentRegisters.P - address), Is.EqualTo(expectedPdelta),
                    $"{tag}: P delta ({(expectedPdelta == 2 ? "skip" : "error")} return)");
                Assert.That(regs.currentRegisters.STS.O, Is.False, $"{tag}: STS.O left clear");
            }

            // ---- the five ADDD invocations (140120) ----
            // A1: +9999998 + +1 = +9999999 in an L=8 (2-word) field.
            Check("A1 +9999998++1 L8", "0140120", new ushort[] { 0x9999, 0x998C }, 0x0008,
                  new ushort[] { 0x0000, 0x001C }, 0x0008, new ushort[] { 0x9999, 0x999C, 0x0000 }, 2);
            // A2: BOTH fields EMPTY (L=0) - result is zero, which fits a zero-digit field -> SKIP.
            //     THIS is the case that used to take the error return and made TPE report ADDD.
            Check("A2 empty++empty L0", "0140120", new ushort[] { }, 0x0000,
                  new ushort[] { }, 0x0000, new ushort[] { 0x0000, 0x0000 }, 2);
            // A3: +097 + an UNSIGNED (D2 bit13, sign nibble 0xF) L=2 op2 that starts in the RIGHT byte
            //     (D2 bit15 lr=1) = +3 -> +100. Exercises lr + the unsigned sign format together.
            Check("A3 +097+u3 L4/L2lr", "0140120", new ushort[] { 0x097C }, 0x0004,
                  new ushort[] { 0x003F }, 0xA002, new ushort[] { 0x100C, 0x0000 }, 2);
            // A4: +097 + an EMPTY op2 -> op1 unchanged, SKIP (microcode FIROC, CS 010535).
            Check("A4 +097+empty L4/L0", "0140120", new ushort[] { 0x097C }, 0x0004,
                  new ushort[] { }, 0x0000, new ushort[] { 0x097C, 0x0000 }, 2);
            // A5: EMPTY op1 + +097 -> the nonzero result cannot be represented in a zero-digit field:
            //     decimal OVERFLOW -> op1 untouched, ERROR return (P+1), STS.O still clear.
            Check("A5 empty++097 L0/L4", "0140120", new ushort[] { }, 0x0000,
                  new ushort[] { 0x097C }, 0x0004, new ushort[] { 0x0000, 0x0000 }, 1);

            // ---- the five SUBD invocations (140121), same shapes with the op2 sign flipped ----
            // S1: +9999998 - (-1) = +9999999.
            Check("S1 +9999998--1 L8", "0140121", new ushort[] { 0x9999, 0x998C }, 0x0008,
                  new ushort[] { 0x0000, 0x001D }, 0x0008, new ushort[] { 0x9999, 0x999C, 0x0000 }, 2);
            // S2: BOTH fields EMPTY -> zero result fits -> SKIP (the SUBD half of the same defect).
            Check("S2 empty--empty L0", "0140121", new ushort[] { }, 0x0000,
                  new ushort[] { }, 0x0000, new ushort[] { 0x0000, 0x0000 }, 2);
            // S3: -097 - (unsigned +3) = -100.
            Check("S3 -097-u3 L4/L2lr", "0140121", new ushort[] { 0x097D }, 0x0004,
                  new ushort[] { 0x003F }, 0xA002, new ushort[] { 0x100D, 0x0000 }, 2);
            // S4: +097 - EMPTY op2 -> op1 unchanged, SKIP.
            Check("S4 +097-empty L4/L0", "0140121", new ushort[] { 0x097C }, 0x0004,
                  new ushort[] { }, 0x0000, new ushort[] { 0x097C, 0x0000 }, 2);
            // S5: EMPTY op1 - +097 -> nonzero result overflows the zero-digit field -> ERROR return.
            Check("S5 empty--097 L0/L4", "0140121", new ushort[] { }, 0x0000,
                  new ushort[] { 0x097C }, 0x0004, new ushort[] { 0x0000, 0x0000 }, 1);

            Assert.Pass();
        }

        // DIAGNOSTIC (Assert.Pass) - queries the REAL ND-110 RASK microcode oracle (StepRemoteOnly, oracle
        // ONLY) for the multi-word / ambiguity BCD cases and PRINTS the ground truth. Resolves the four
        // design-flagged ambiguities (STS.O at scale, decimal_point alignment, rounding bit, illegal digit)
        // and gives the exact result the locked BCD_MultiWordVectors_MatchMicrocode test must match.
        [Test]
        public void BCD_MultiWord_Probe_OracleGroundTruth()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== ND-110 RASK oracle ground truth: multi-word BCD + ambiguities ===");

            // Runs one BCD op on the ORACLE only. op1 seeded at 0x100 (D2=d), op2 at 0x200 (D2=t).
            // Prints the oracle's op1 field, P delta, and STS.O.
            void Probe(string tag, string opcodeOctal, string m1, int sign1, ushort d, string m2, int sign2, ushort t)
            {
                int len1 = d & 0x1F, len2 = t & 0x1F;
                int words1 = len1 == 0 ? 1 : (len1 + 3) / 4;
                ushort[] w1 = len1 == 0 ? new ushort[1] : PackBcd(m1, sign1, len1);
                ushort[] w2 = len2 == 0 ? new ushort[1] : PackBcd(m2, sign2, len2);
                // clear a generous span first so residue never leaks
                for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                WriteWords(0x100, w1);
                WriteWords(0x200, w2);
                // Dump what the oracle actually holds for op1/op2 as seeded (raw words) - proves the layout.
                var s1h = new System.Text.StringBuilder();
                for (int i = 0; i < words1; i++) s1h.Append(((ushort)unitTestHelper.ReadRemoteMemory(0x100 + (uint)i, false, 0, true)).ToString("X4") + " ");
                var s2h = new System.Text.StringBuilder();
                for (int i = 0; i < (len2 == 0 ? 1 : (len2 + 3) / 4); i++) s2h.Append(((ushort)unitTestHelper.ReadRemoteMemory(0x200 + (uint)i, false, 0, true)).ToString("X4") + " ");
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, (ushort)Numeric.ParseIntValue(opcodeOctal));
                bool ok = unitTestHelper.StepRemoteOnly(cpu, out ushort oA, out ushort oT, out ushort oD, out ushort oSTS, out ushort oP);
                ushort[] res = ReadRemoteWords(0x100, words1);
                sb.AppendLine($"    seed op1=[{s1h.ToString().Trim()}] op2=[{s2h.ToString().Trim()}]");
                bool o = (oSTS & (1 << 5)) != 0;   // STS.O is bit 5 in the ND status serialization (ReadBits)
                var hex = new System.Text.StringBuilder();
                for (int i = 0; i < res.Length; i++) hex.Append(res[i].ToString("X4") + " ");
                sb.AppendLine($"{tag,-30} ok={ok} P {Numeric.Num2Str(address)}->{Numeric.Num2Str(oP)} (+{(ushort)(oP - address)}) " +
                              $"STS.O={(o ? 1 : 0)}  op1=[{hex.ToString().Trim()}] = {(len1 == 0 ? "(L0)" : DecodeBcd(res, len1))}  D={Numeric.Num2Str(oD)}");
            }

            // ---- controlled layout probes (clean word boundaries) ----
            Probe("C1 ADDD 1+2 L8(2w)", "0140120", "0000001", 0xC, 0x08, "0000002", 0xC, 0x08);
            Probe("C2 ADDD 1234+1 L5", "0140120", "1234", 0xC, 0x05, "0001", 0xC, 0x05);
            Probe("C3 ADDD 12345+11 L7", "0140120", "123456", 0xC, 0x07, "000011", 0xC, 0x07);

            // ---- N1..N12 (design vectors) ----
            Probe("N1 ADDD 1e17+1+1  L19", "0140120", "100000000000000001", 0xC, 0x13, "1", 0xC, 0x13);
            Probe("N2 ADDD 111..+111.. L19", "0140120", "111111111111111111", 0xC, 0x13, "111111111111111111", 0xC, 0x13);
            Probe("N3 SUBD 1e17-1     L19", "0140121", "100000000000000000", 0xC, 0x13, "1", 0xC, 0x13);
            Probe("N4 ADDD 30dig+1    L31", "0140120", "123456789012345678901234567890", 0xC, 0x1F, "1", 0xC, 0x1F);
            Probe("N5 ADDD 18x9+1 OVF  L19", "0140120", "999999999999999999", 0xC, 0x13, "1", 0xC, 0x13);
            Probe("N6 SUBD 5e17-(5e17+1)L19", "0140121", "500000000000000000", 0xC, 0x13, "500000000000000001", 0xC, 0x13);
            Probe("N7 SUBD +12-+5     L4", "0140121", "12", 0xC, 0x04, "5", 0xC, 0x04);
            Probe("N8 ADDD -999+-2 OVF L4", "0140120", "999", 0xD, 0x04, "2", 0xD, 0x04);
            Probe("N9 ADDD empty+ +5  L0/4", "0140120", "", 0xC, 0x00, "5", 0xC, 0x04);
            Probe("N10 SUBD u+5 - +5  L4", "0140121", "5", 0xC, 0x2004, "5", 0xC, 0x04);
            Probe("N11 ADDD -0 + +0   L4", "0140120", "0", 0xD, 0x04, "0", 0xC, 0x04);
            Probe("N12 ADDD 89(E)+11 OVF L4", "0140120", "89", 0xE, 0x04, "11", 0xC, 0x04);

            // ---- Ambiguity probes ----
            // (2) decimal_point alignment: op1 dp=0, op2 dp=1 (bit5). If the oracle REALIGNS by dp the result
            //     differs from a plain right-adjusted nibble add of the raw digits.
            Probe("AMB dp: 12(dp0)+5(dp1) L4", "0140120", "12", 0xC, 0x04, "5", 0xC, (ushort)(0x04 | (1 << 5)));
            // (3) rounding bit10 on op2: should have no effect for ADDD.
            Probe("AMB round: 12+5 op2 bit10", "0140120", "12", 0xC, 0x04, "5", 0xC, (ushort)(0x04 | (1 << 10)));
            // (4) illegal digit nibble (0xA in a digit position) in op1: expect error return (P+1) - watch D.
            {
                for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                WriteMemory(0x100, 0x0A2C);   // op1 digit nibble 0=0xA (illegal), digits 'A','2', sign C
                WriteMemory(0x200, 0x0005 | 0x000C << 0); WriteMemory(0x200, 0x005C);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = 0x04;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = 0x04;
                WriteMemory(address, (ushort)Numeric.ParseIntValue("0140120"));
                unitTestHelper.StepRemoteOnly(cpu, out _, out _, out ushort oD, out _, out ushort oP);
                sb.AppendLine($"AMB illegal-digit(op1 A2)      P {Numeric.Num2Str(address)}->{Numeric.Num2Str(oP)} (+{(ushort)(oP - address)}) " +
                              $"op1=[{((ushort)unitTestHelper.ReadRemoteMemory(0x100, false, 0, true)):X4}] D={Numeric.Num2Str(oD)}");
            }

            Console.WriteLine(sb.ToString());
            Assert.Pass();
        }

        // DIAGNOSTIC (Assert.Pass) - queries the REAL ND-110 RASK microcode oracle (StepRemoteOnly) for a
        // battery of SINGLE-WORD SHDE (140126) cases and PRINTS the ground truth. Resolves the four
        // SHDE ambiguities before we implement:
        //   (1) shift DIRECTION + count source: op1 dp vs op2 dp, which way is left/right;
        //   (2) ROUNDING on right shift (bit 10 of op2's D2): round-once/half-up vs truncate (discard 5 vs 4);
        //   (3) LEFT-shift overflow: error return (P+1) vs skip, and whether STS.O is touched;
        //   (4) decimal_point interaction: does SHDE realign by dp, and where does the sign come from.
        // op1 = A/D (source) at 0x100, op2 = X/T (dest) at 0x200. Result lands in op2 (0x200).
        [Test]
        public void SHDE_Probe_OracleGroundTruth()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort shde = (ushort)Numeric.ParseIntValue("0140126");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== ND-110 RASK oracle ground truth: single-word SHDE (140126) ===");
            sb.AppendLine("    op1=A/D(src)@0x100  op2=X/T(dst)@0x200 ; D2: b0-4 len, b5-9 dp, b10 round, b13 unsigned");

            // Runs ONE SHDE on the oracle only. op1 (m1/sign1, descriptor d) at 0x100, op2 (m2/sign2,
            // descriptor t) at 0x200. Prints the resulting op2 field word, P delta (skip=+2 / error=+1),
            // STS.O, and A/D/T/X.
            void Probe(string tag, string m1, int sign1, ushort d, string m2, int sign2, ushort t)
            {
                int len1 = d & 0x1F, len2 = t & 0x1F;
                ushort[] w1 = len1 == 0 ? new ushort[1] : PackBcd(m1, sign1, len1);
                ushort[] w2 = len2 == 0 ? new ushort[1] : PackBcd(m2, sign2, len2);
                for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                WriteWords(0x100, w1);
                WriteWords(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, shde);
                bool ok = unitTestHelper.StepRemoteOnly(cpu, out ushort oA, out ushort oT, out ushort oD, out ushort oX, out ushort oSTS, out ushort oP);
                ushort res = (ushort)unitTestHelper.ReadRemoteMemory(0x200, false, 0, true);
                bool o = (oSTS & (1 << 5)) != 0;
                sb.AppendLine($"{tag,-34} ok={ok} P+{(ushort)(oP - address)} STS.O={(o ? 1 : 0)} " +
                              $"op2=[{res:X4}]={(len2 == 0 ? "(L0)" : DecodeBcd(new ushort[] { res, 0 }, len2))} " +
                              $"A={Numeric.Num2Str(oA)} D={Numeric.Num2Str(oD)} T={Numeric.Num2Str(oT)} X={Numeric.Num2Str(oX)}");
            }

            // (1) DIRECTION + count: op1="123" fixed, sweep op1.dp x op2.dp. op2 seeded "000".
            sb.AppendLine("-- direction/count (op1=+123) --");
            Probe("dp op1=0 op2=0", "123", 0xC, 0x04, "000", 0xC, 0x04);
            Probe("dp op1=0 op2=1", "123", 0xC, 0x04, "000", 0xC, (ushort)(0x04 | (1 << 5)));
            Probe("dp op1=0 op2=2", "123", 0xC, 0x04, "000", 0xC, (ushort)(0x04 | (2 << 5)));
            Probe("dp op1=1 op2=0", "123", 0xC, (ushort)(0x04 | (1 << 5)), "000", 0xC, 0x04);
            Probe("dp op1=2 op2=0", "123", 0xC, (ushort)(0x04 | (2 << 5)), "000", 0xC, 0x04);

            // (2) ROUNDING on right shift: right shift by 1, op2 round bit set vs clear, discard 5 vs 4.
            // Assume (confirm from block 1) that op1.dp>op2.dp OR op2.dp>op1.dp gives right shift; probe both
            // rounding states for a discarded 5 and a discarded 4.
            sb.AppendLine("-- rounding (right shift by 1) --");
            Probe("rnd off 125 op1dp1", "125", 0xC, (ushort)(0x04 | (1 << 5)), "000", 0xC, 0x04);
            Probe("rnd ON  125 op1dp1", "125", 0xC, (ushort)(0x04 | (1 << 5)), "000", 0xC, (ushort)(0x04 | (1 << 10)));
            Probe("rnd off 124 op1dp1", "124", 0xC, (ushort)(0x04 | (1 << 5)), "000", 0xC, 0x04);
            Probe("rnd ON  124 op1dp1", "124", 0xC, (ushort)(0x04 | (1 << 5)), "000", 0xC, (ushort)(0x04 | (1 << 10)));
            // opposite direction too (op2.dp>op1.dp)
            Probe("rnd ON  125 op2dp1", "125", 0xC, 0x04, "000", 0xC, (ushort)(0x04 | (1 << 5) | (1 << 10)));
            // round-once vs per-digit discriminator: 149 >> 2. round-ONCE keys off the most-significant
            // discarded digit ('4' -> no round) = 001; PER-DIGIT would round the '9' first = 002.
            Probe("rnd ON  149 >>2 (once=001)", "149", 0xC, (ushort)(0x04 | (2 << 5)), "000", 0xC, (ushort)(0x04 | (1 << 10)));
            Probe("rnd ON  155 >>2 (=>002)", "155", 0xC, (ushort)(0x04 | (2 << 5)), "000", 0xC, (ushort)(0x04 | (1 << 10)));
            Probe("rnd ON  150 >>1 (5=>+1)", "150", 0xC, (ushort)(0x04 | (1 << 5)), "000", 0xC, (ushort)(0x04 | (1 << 10)));

            // (5) field-length mismatch (still single word): does op2's shorter/longer field truncate/extend?
            sb.AppendLine("-- length mismatch (shift 0) --");
            Probe("op1 L4 123 -> op2 L3", "123", 0xC, 0x04, "00", 0xC, 0x03);
            Probe("op1 L3 12  -> op2 L4", "12", 0xC, 0x03, "000", 0xC, 0x04);

            // (3) LEFT-shift overflow: op1="123" shift left 1 pushes high '1' out. error vs skip, STS.O?
            sb.AppendLine("-- left-shift overflow --");
            Probe("lshift 123 lose1 op1dp0op2dp1", "123", 0xC, 0x04, "000", 0xC, (ushort)(0x04 | (1 << 5)));
            Probe("lshift 023 nolose op1dp0op2dp1", "023", 0xC, 0x04, "000", 0xC, (ushort)(0x04 | (1 << 5)));
            Probe("lshift 123 lose op1dp0op2dp2", "123", 0xC, 0x04, "000", 0xC, (ushort)(0x04 | (2 << 5)));

            // (4) sign propagation: op1 negative, and op2 unsigned (bit13).
            sb.AppendLine("-- sign --");
            Probe("neg -123 dp eq", "123", 0xD, 0x04, "000", 0xC, 0x04);
            Probe("op2 unsigned bit13", "123", 0xC, 0x04, "000", 0xC, (ushort)(0x04 | (1 << 13)));
            Probe("op1 unsigned F -> op2", "123", 0xF, 0x04, "000", 0xC, 0x04);

            Console.WriteLine(sb.ToString());
            Assert.Pass();
        }

        // Phase 3 BCD (part 9) - SINGLE-WORD SHDE (140126) vectors, ORACLE-VALIDATED via SyncStepRemoteCpu
        // (local impl must match the RASK microcode on registers AND the memory-access subsequence). All are
        // L=4 (one word) so they are NOT affected by the running oracle's multi-word word-store bug. op1 = A/D
        // (source), op2 = X/T (destination, gets the shifted result). Expected op2 values are the ORACLE
        // ground truth captured by SHDE_Probe_OracleGroundTruth. D2: b0-4 len, b5-9 dp, b10 round, b13 unsigned.
        [Test]
        public void SHDE_SingleWordVectors_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds op1=(A=0x100,D=d), op2=(X=0x200,T=t) as single BCD words, runs SHDE, requires local==oracle,
            // and returns the resulting op2 word (0x200) and the P delta (skip=+2, error=+1).
            (ushort op2Word, ushort pDelta) Run(ushort w1, ushort d, ushort w2, ushort t)
            {
                WriteMemory(0x100, w1);
                WriteMemory(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, (ushort)Numeric.ParseIntValue("0140126"));
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, "SHDE: local decimal engine matches oracle (regs + memory)");
                return ((ushort)unitTestHelper.ReadRemoteMemory(0x200, false, 0, true),
                        (ushort)(regs.currentRegisters.P - address));
            }

            // Descriptor helper: field length 4, decimal point dp, optional rounding / unsigned bits.
            ushort D2(int dp, bool round = false, bool unsignedBit = false)
                => (ushort)(0x04 | (dp << 5) | (round ? (1 << 10) : 0) | (unsignedBit ? (1 << 13) : 0));

            // -- RIGHT shift + rounding (op1.dp > op2.dp) --
            // S1 125 >>1, round OFF: discard '5' truncated -> +012, P+2.
            var s1 = Run(0x125C, D2(1), 0x000C, D2(0));
            Assert.That(s1.op2Word, Is.EqualTo((ushort)0x012C), "S1 125>>1 no-round -> +012");
            Assert.That(s1.pDelta, Is.EqualTo((ushort)2), "S1 clean -> P+2");
            // S2 125 >>1, round ON: discard '5' (>=5) rounds up -> +013, P+2.
            Assert.That(Run(0x125C, D2(1), 0x000C, D2(0, round: true)).op2Word, Is.EqualTo((ushort)0x013C), "S2 125>>1 round -> +013");
            // S3 124 >>1, round ON: discard '4' (<5) no round -> +012, P+2.
            Assert.That(Run(0x124C, D2(1), 0x000C, D2(0, round: true)).op2Word, Is.EqualTo((ushort)0x012C), "S3 124>>1 round -> +012");
            // S4 149 >>2, round ON: round-ONCE keys off the most-significant discarded digit '4' (<5) -> +001
            // (a per-digit rounder would wrongly give +002).
            Assert.That(Run(0x149C, D2(2), 0x000C, D2(0, round: true)).op2Word, Is.EqualTo((ushort)0x001C), "S4 149>>2 round-once -> +001");
            // S5 155 >>2, round ON: most-significant discarded '5' (>=5) -> +002.
            Assert.That(Run(0x155C, D2(2), 0x000C, D2(0, round: true)).op2Word, Is.EqualTo((ushort)0x002C), "S5 155>>2 round -> +002");

            // -- LEFT shift (op1.dp < op2.dp) --
            // S6 in-field left shift, only a leading ZERO lost: 023 <<1 -> +230, NO error, P+2.
            var s6 = Run(0x023C, D2(0), 0x000C, D2(1));
            Assert.That(s6.op2Word, Is.EqualTo((ushort)0x230C), "S6 023<<1 -> +230 (no significant loss)");
            Assert.That(s6.pDelta, Is.EqualTo((ushort)2), "S6 no loss -> P+2");
            // S7 left shift loses the NON-ZERO high digit: 123 <<1 -> +230 stored, error return P+1, STS.O clear.
            var s7 = Run(0x123C, D2(0), 0x000C, D2(1));
            Assert.That(s7.op2Word, Is.EqualTo((ushort)0x230C), "S7 123<<1 -> low digits +230 stored");
            Assert.That(s7.pDelta, Is.EqualTo((ushort)1), "S7 significant loss -> P+1 (error return)");
            Assert.That(regs.currentRegisters.STS.O, Is.False, "S7 STS.O left clear on decimal overflow");
            // S8 left shift by 2 loses '12': 123 <<2 -> +300, P+1.
            var s8 = Run(0x123C, D2(0), 0x000C, D2(2));
            Assert.That(s8.op2Word, Is.EqualTo((ushort)0x300C), "S8 123<<2 -> +300");
            Assert.That(s8.pDelta, Is.EqualTo((ushort)1), "S8 significant loss -> P+1");

            // -- ZERO shift (equal dp) --
            var s9 = Run(0x123C, D2(0), 0x000C, D2(0));
            Assert.That(s9.op2Word, Is.EqualTo((ushort)0x123C), "S9 zero shift -> +123 copied");
            Assert.That(s9.pDelta, Is.EqualTo((ushort)2), "S9 clean -> P+2");

            // -- SIGN handling --
            // S10 negative field: op1 -123 -> op2 -123 (0xD sign propagates).
            Assert.That(Run(0x123D, D2(0), 0x000C, D2(0)).op2Word, Is.EqualTo((ushort)0x123D), "S10 -123 -> op2 -123");
            // S11 op2 unsigned (D2 bit13): +123 -> unsigned sign nibble 0xF.
            Assert.That(Run(0x123C, D2(0), 0x000C, D2(0, unsignedBit: true)).op2Word, Is.EqualTo((ushort)0x123F), "S11 op2 unsigned -> 0xF");
            // S12 op1 unsigned (0xF) with a SIGNED op2 -> converted to + (0xC).
            Assert.That(Run(0x123F, D2(0), 0x000C, D2(0)).op2Word, Is.EqualTo((ushort)0x123C), "S12 op1 0xF -> op2 +");
            Assert.Pass();
        }

        // Phase 3 BCD (part 9) - MULTI-WORD SHDE vectors (fields spanning >= 2 words), LOCKED to the
        // TEXTBOOK-CORRECT decimal result and run LOCAL-ONLY (machine.Run), NOT SyncStepRemoteCpu.
        //
        // WHY local-only: the RASK oracle SERVER on port 9000 is the OLD pre-fix ND110Compile build with the
        // LCOUNT word-store bug (see BCD_MultiWordVectors_LocalTextbook / UPACK headers) that corrupts EVERY
        // multi-word BCD store. So multi-word SHDE cannot be oracle-validated against the running server yet;
        // the SINGLE-word SHDE path IS oracle-validated (SHDE_SingleWordVectors_MatchMicrocode), exercising the
        // identical nibble shift/round/overflow core - the multi-word cases only feed more words through the
        // same loop. The buggy oracle output is captured for the record by SHDE_MultiWord_Probe_OracleGroundTruth.
        // Expected values are built with PackBcd so the big-endian right-adjusted layout is derived, not typed.
        //
        // FIXED-ORACLE CONFIRMATION (2026-07-19): a FIXED ND110Compile build (commit f303e002) was built and
        // run on a SPARE gRPC port next to the untouched pre-fix port-9000 server, and M1..M5 were probed
        // against it. All five M-vectors are WORD-ALIGNED (op2 field L=8 = exactly 2 words), so the fix
        // FULLY repairs them: the pre-fix oracle returned duplicated words (M1 [456C 456C], M2 [457C 457C],
        // M5 [345D 345D]) but the FIXED oracle returns EXACTLY the textbook values - M1 [0123 456C]=+0123456,
        // M2 [0123 457C]=+0123457, M3 [1234 560C]=+1234560, M4 [2345 670C]=+2345670 (P+1), M5 [0012 345D]=
        // -0012345. So M1..M5 are now microcode-oracle-CONFIRMED (kept local-only only because the running
        // port-9000 server is still the pre-fix build; unlike multi-word ADDD/SUBD, SHDE here uses no
        // odd-length fields, so there is no residual non-word-aligned oracle bug to worry about).
        [Test]
        public void SHDE_MultiWordVectors_LocalTextbook()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds op1 (0x100) / op2 (0x200), runs SHDE LOCALLY, returns op2's field words + P delta.
            (ushort[] words, ushort pDelta) RunLocal(string m1, int sg1, ushort d, string m2, int sg2, ushort t)
            {
                int len1 = d & 0x1F, len2 = t & 0x1F;
                int words2 = (len2 + 3) / 4;
                ushort[] w1 = PackBcd(m1, sg1, len1);
                ushort[] w2 = PackBcd(m2, sg2, len2);
                for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                WriteWords(0x100, w1);
                WriteWords(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, (ushort)Numeric.ParseIntValue("0140126"));
                machine.Run(address, 1, IsStepping: true);
                ushort[] res = new ushort[words2];
                for (int i = 0; i < words2; i++) res[i] = (ushort)cpu.ReadPhysicalMemory(0x200 + (uint)i);
                return (res, (ushort)(regs.currentRegisters.P - address));
            }

            void Check(string tag, string m1, int sg1, ushort d, string m2, int sg2, ushort t,
                       string expDigits, int expSign, ushort expPdelta)
            {
                int len2 = t & 0x1F;
                ushort[] exp = PackBcd(expDigits, expSign, len2);
                var (res, pd) = RunLocal(m1, sg1, d, m2, sg2, t);
                Assert.That(res.Length, Is.EqualTo(exp.Length), $"{tag}: word count");
                for (int i = 0; i < exp.Length; i++)
                    Assert.That(res[i], Is.EqualTo(exp[i]), $"{tag}: word{i} = {exp[i]:X4} (got {res[i]:X4}) [{DecodeBcd(res, len2)}]");
                Assert.That(pd, Is.EqualTo(expPdelta), $"{tag}: P delta");
                Assert.That(regs.currentRegisters.STS.O, Is.False, $"{tag}: STS.O left clear");
            }

            // op2 D2 helper: L=8 (7 digits + sign, 2 words), dp, optional round.
            ushort T8(int dp, bool round = false) => (ushort)(0x08 | (dp << 5) | (round ? (1 << 10) : 0));

            // M1 right shift by 1, no round: 1234567 >>1 -> 0123456, P+2.
            Check("M1", "1234567", 0xC, T8(1), "0000000", 0xC, T8(0), "123456", 0xC, 2);
            // M2 right shift by 1, round ON: discard '7' (>=5) -> 0123457, P+2.
            Check("M2", "1234567", 0xC, T8(1), "0000000", 0xC, T8(0, round: true), "123457", 0xC, 2);
            // M3 left shift by 1, only a leading ZERO lost: 0123456 <<1 -> 1234560, P+2.
            Check("M3", "0123456", 0xC, T8(0), "0000000", 0xC, T8(1), "1234560", 0xC, 2);
            // M4 left shift by 1 loses the NON-ZERO high digit '1': 1234567 <<1 -> 2345670 stored, P+1.
            Check("M4", "1234567", 0xC, T8(0), "0000000", 0xC, T8(1), "2345670", 0xC, 1);
            // M5 negative multi-word, right shift by 2: -1234567 >>2 -> -0012345, P+2.
            Check("M5", "1234567", 0xD, T8(2), "0000000", 0xC, T8(0), "0012345", 0xD, 2);
            Assert.Pass();
        }

        // DIAGNOSTIC (Assert.Pass) - queries the REAL (pre-fix, BUGGY) ND-110 RASK oracle for the MULTI-WORD
        // SHDE cases and PRINTS its output FOR THE RECORD. The running port-9000 server still has the LCOUNT
        // word-store bug that corrupts multi-word BCD stores, so this output is NOT ground truth and is NOT
        // asserted - it exists so the buggy values are captured next to the textbook-locked
        // SHDE_MultiWordVectors_LocalTextbook, exactly as BCD_MultiWord_Probe_OracleGroundTruth does for ADDD/SUBD.
        [Test]
        public void SHDE_MultiWord_Probe_OracleGroundTruth()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort shde = (ushort)Numeric.ParseIntValue("0140126");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== ND-110 RASK oracle (PRE-FIX, BUGGY multi-word store) SHDE - FOR THE RECORD ===");

            void Probe(string tag, string m1, int sign1, ushort d, string m2, int sign2, ushort t)
            {
                int len1 = d & 0x1F, len2 = t & 0x1F;
                int words2 = (len2 + 3) / 4;
                ushort[] w1 = PackBcd(m1, sign1, len1);
                ushort[] w2 = PackBcd(m2, sign2, len2);
                for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                WriteWords(0x100, w1);
                WriteWords(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, shde);
                bool ok = unitTestHelper.StepRemoteOnly(cpu, out _, out _, out _, out ushort oSTS, out ushort oP);
                ushort[] res = ReadRemoteWords(0x200, words2);
                bool o = (oSTS & (1 << 5)) != 0;
                var hex = new System.Text.StringBuilder();
                for (int i = 0; i < res.Length; i++) hex.Append(res[i].ToString("X4") + " ");
                sb.AppendLine($"{tag,-24} ok={ok} P+{(ushort)(oP - address)} STS.O={(o ? 1 : 0)} " +
                              $"op2=[{hex.ToString().Trim()}] = {DecodeBcd(res, len2)}");
            }

            ushort T8(int dp, bool round = false) => (ushort)(0x08 | (dp << 5) | (round ? (1 << 10) : 0));
            Probe("M1 1234567 >>1", "1234567", 0xC, T8(1), "0000000", 0xC, T8(0));
            Probe("M2 1234567 >>1 round", "1234567", 0xC, T8(1), "0000000", 0xC, T8(0, round: true));
            Probe("M3 0123456 <<1", "0123456", 0xC, T8(0), "0000000", 0xC, T8(1));
            Probe("M4 1234567 <<1 ovf", "1234567", 0xC, T8(0), "0000000", 0xC, T8(1));
            Probe("M5 -1234567 >>2", "1234567", 0xD, T8(2), "0000000", 0xC, T8(0));

            Console.WriteLine(sb.ToString());
            Assert.Pass();
        }

        // Phase 3 BCD (part 8) - SINGLE-WORD ADDD/SUBD vectors N7..N12, ORACLE-VALIDATED via
        // SyncStepRemoteCpu (local impl must match the RASK microcode on registers AND the memory-access
        // subsequence). These are all L<=4 (one word), so they are NOT affected by the running oracle's
        // multi-word word-store bug (see BCD_MultiWordVectors_LocalTextbook). Expected values are the
        // ORACLE ground truth captured by BCD_MultiWord_Probe_OracleGroundTruth (design values corrected
        // where the oracle disagreed - see per-line notes).
        [Test]
        public void BCD_SingleWordVectors_MatchMicrocode()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds op1=(A=0x100,D=d), op2=(X=0x200,T=t), single BCD word each, runs `opcode`, requires
            // local==oracle, and returns the resulting op1 word and the P delta.
            (ushort op1Word, ushort pDelta) Run(string opcodeOctal, ushort w1, ushort d, ushort w2, ushort t)
            {
                WriteMemory(0x100, w1);
                WriteMemory(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, (ushort)Numeric.ParseIntValue(opcodeOctal));
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"{opcodeOctal}: local decimal engine matches oracle (regs + memory)");
                return ((ushort)unitTestHelper.ReadRemoteMemory(0x100, false, 0, true),
                        (ushort)(regs.currentRegisters.P - address));
            }

            // N7 SUBD +12 - +5 = +7 -> 0x007C, P+2.
            var n7 = Run("0140121", 0x012C, 0x0004, 0x005C, 0x0004);
            Assert.That(n7.op1Word, Is.EqualTo((ushort)0x007C), "N7 SUBD +12-+5 = +7");
            Assert.That(n7.pDelta, Is.EqualTo((ushort)2), "N7 clean -> P+2");

            // N8 ADDD -999 + -2 = -1001 overflows the 3-digit field -> truncated low digits -001 = 0x001D,
            // STS.O clear, P+1 (error return).
            var n8 = Run("0140120", 0x999D, 0x0004, 0x002D, 0x0004);
            Assert.That(n8.op1Word, Is.EqualTo((ushort)0x001D), "N8 ADDD -999+-2 overflow -> low digits -001");
            Assert.That(n8.pDelta, Is.EqualTo((ushort)1), "N8 overflow -> P+1 (no skip)");
            Assert.That(regs.currentRegisters.STS.O, Is.False, "N8 STS.O left clear on overflow");

            // N9 ADDD empty(L=0) op1 + +5: op1 has no field to store into -> the microcode's FIROP
            // "first operand empty" path takes the ERROR return (P+1) and leaves op1 unchanged.
            // (Oracle CORRECTED the design's expected 0x005C/P+2: op1 stays 0x0000, P+1.)
            WriteMemory(0x100, 0x0000);
            var n9 = Run("0140120", 0x0000, 0x0000, 0x005C, 0x0004);
            Assert.That(n9.op1Word, Is.EqualTo((ushort)0x0000), "N9 empty op1 unchanged");
            Assert.That(n9.pDelta, Is.EqualTo((ushort)1), "N9 empty op1 -> error return P+1");

            // N10 SUBD unsigned +5 (op1 D2 bit13, D=0x2004) - +5 = 0 -> unsigned sign nibble 0xF = 0x000F, P+2.
            var n10 = Run("0140121", 0x005C, 0x2004, 0x005C, 0x0004);
            Assert.That(n10.op1Word, Is.EqualTo((ushort)0x000F), "N10 SUBD unsigned +5-+5 = unsigned 0");
            Assert.That(n10.pDelta, Is.EqualTo((ushort)2), "N10 clean -> P+2");

            // N11 ADDD -0 + +0 = 0; a zero result keeps op1's ORIGINAL sign (op1 was -0) -> 0x000D, P+2.
            var n11 = Run("0140120", 0x000D, 0x0004, 0x000C, 0x0004);
            Assert.That(n11.op1Word, Is.EqualTo((ushort)0x000D), "N11 ADDD -0++0 = -0 (op1 sign)");
            Assert.That(n11.pDelta, Is.EqualTo((ushort)2), "N11 clean -> P+2");

            // N12 ADDD 89 (input sign 0xE = +) + 11 = 100. 100 has 3 digits and the field holds 3 digits,
            // so it FITS (NO overflow) -> 0x100C, P+2. (Oracle CORRECTED the design's "overflow low 2
            // digits 0x000C/P+1": 3 digits fit a 3-digit field.)
            var n12 = Run("0140120", 0x089E, 0x0004, 0x011C, 0x0004);
            Assert.That(n12.op1Word, Is.EqualTo((ushort)0x100C), "N12 ADDD 89(E)+11 = +100 (fits, no overflow)");
            Assert.That(n12.pDelta, Is.EqualTo((ushort)2), "N12 fits -> P+2 (NOT an overflow)");
            Assert.Pass();
        }

        // Phase 3 BCD (part 8) - MULTI-WORD ADDD/SUBD vectors N1..N6 (the >15-digit cases the old
        // host-double engine could NOT represent). These are LOCKED to the TEXTBOOK-CORRECT decimal
        // result and run LOCAL-ONLY (machine.Run), NOT SyncStepRemoteCpu.
        //
        // WHY local-only: the RASK microcode-oracle SERVER currently running on port 9000 is the OLD
        // pre-fix ND110Compile build, which has the SAME LCOUNT word-store bug documented in the UPACK
        // header above (CS 012465: a bare SCOND-armed F=0 fails to suppress the count, so a multi-word
        // field store processes/duplicates one extra word). For ADDD/SUBD this corrupts EVERY field that
        // spans >= 2 words: probed directly (BCD_MultiWord_Probe_OracleGroundTruth), the buggy oracle
        // computes 1+2 in an L=8 (2-word) field as [003C 003C] instead of the correct [0000 003C] (word0
        // duplicated), and even mangles the last word once the sign nibble gets pulled into the arithmetic
        // loop (e.g. N1 -> ...003 with sign 0xE instead of ...002 with sign 0xC). The bug is FIXED in
        // ND110Compile (commit f303e002de...) but that build is not yet redeployed to port 9000, so
        // multi-word ADDD/SUBD cannot be oracle-validated against the running server yet. The SINGLE-word
        // path IS oracle-validated (BCD_SingleWordVectors_MatchMicrocode + the existing V1..V13/overflow
        // vectors), which exercises the identical nibble add/sub core; the multi-word cases only add
        // more words to the same loop, so local-vs-textbook + single-word-vs-oracle together pin the
        // arithmetic. Once the fixed oracle is redeployed these can switch to SyncStepRemoteCpu.
        //
        // BYTE-ALIGN RESOLUTION (2026-07-19): the earlier "the fixed oracle is STILL buggy for odd-length
        // fields" conclusion was WRONG - it was an artefact of feeding NIBBLE-GRANULAR (malformed) operands
        // to a BYTE-ALIGNING machine. A definitive live-oracle probe (ND110==ND120, byte-for-byte, 100%
        // confidence) proved ND packed decimal is BYTE-ALIGNED: a field of L nibbles (incl. sign) occupies
        // M = roundUpToEven(L) nibbles, the SIGN nibble at index M-1, magnitude digits right-adjusted in
        // nibbles 0..M-2 with a leading-ZERO pad for odd L. When FED WELL-FORMED byte-aligned operands the
        // oracle returns clean canonical results (ADDD 12+5=17: L=3 -> 0x017C, L=5 -> 0x0001,0x7C00,
        // L=7 -> 0x0000,0x017C - sign 0xC at nibble M-1). The earlier garbage (invalid 0xE sign, e.g.
        // L=5 -> 0x8C00) was the oracle correctly processing a MALFORMED seed whose sign was placed at the
        // nibble-granular idx L-1 instead of the byte-aligned M-1.
        //
        // The engine now BYTE-ALIGNS every packed field (Instructions.DecimalInstructions.cs ->
        // DecimalOperand.ByteAlignedNibbles: M=roundUpToEven(L), sign at M-1), and PackBcd/DecodeBcd above
        // lay out the SEED and EXPECTED values byte-aligned to match. For canonical EVEN-nibble fields
        // (C1 L8, all L4 vectors) M==L, so those are byte-for-byte unchanged. The odd-length headliners
        // (C2 L5, C3 L7, N1..N6 at L19/L31) are now well-formed byte-aligned and carry the >15-/30-digit
        // coverage that was the point. Their exact byte-aligned layout for the smallest cases is separately
        // pinned to the oracle probe evidence by BCD_ByteAligned_OddField_OracleEvidence below.
        //
        // These remain LOCAL-ONLY (machine.Run): the RASK oracle SERVER on port 9000 is still the OLD
        // pre-fix ND110Compile build (LCOUNT multi-word word-store bug per the UPACK header), so multi-word
        // fields cannot be SyncStepRemoteCpu-validated against the running server until the fixed build
        // (commit f303e002) is redeployed there. The identical nibble add/sub core IS oracle-validated on
        // the single-word path (BCD_SingleWordVectors_MatchMicrocode + V1..V13/overflow); the multi-word
        // cases only feed more words through the same loop.
        //
        // Textbook/byte-aligned expected values are built with PackBcd so the big-endian right-adjusted
        // byte-aligned layout is derived, not hand-typed.
        [Test]
        public void BCD_MultiWordVectors_LocalTextbook()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds op1 (0x100) / op2 (0x200), runs the opcode LOCALLY, and returns op1's field words plus
            // the P delta. Reads back from LOCAL physical memory (cpu.ReadPhysicalMemory).
            (ushort[] words, ushort pDelta) RunLocal(string opcodeOctal, string m1, int sg1, ushort d, string m2, int sg2, ushort t)
            {
                int len1 = d & 0x1F, len2 = t & 0x1F;
                int words1 = (len1 + 3) / 4;
                ushort[] w1 = PackBcd(m1, sg1, len1);
                ushort[] w2 = PackBcd(m2, sg2, len2);
                for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                WriteWords(0x100, w1);
                WriteWords(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, (ushort)Numeric.ParseIntValue(opcodeOctal));
                machine.Run(address, 1, IsStepping: true);
                ushort[] res = new ushort[words1];
                for (int i = 0; i < words1; i++) res[i] = (ushort)cpu.ReadPhysicalMemory(0x100 + (uint)i);
                return (res, (ushort)(regs.currentRegisters.P - address));
            }

            void Check(string tag, string opcodeOctal, string m1, int sg1, ushort d, string m2, int sg2, ushort t,
                       string expDigits, int expSign, ushort expPdelta)
            {
                int len1 = d & 0x1F;
                ushort[] exp = PackBcd(expDigits, expSign, len1);
                var (res, pd) = RunLocal(opcodeOctal, m1, sg1, d, m2, sg2, t);
                Assert.That(res.Length, Is.EqualTo(exp.Length), $"{tag}: word count");
                for (int i = 0; i < exp.Length; i++)
                    Assert.That(res[i], Is.EqualTo(exp[i]), $"{tag}: word{i} = {exp[i]:X4} (got {res[i]:X4}) [{DecodeBcd(res, len1)}]");
                Assert.That(pd, Is.EqualTo(expPdelta), $"{tag}: P delta");
                Assert.That(regs.currentRegisters.STS.O, Is.False, $"{tag}: STS.O left clear");
            }

            // N1 ADDD 100000000000000001 + 1 = 100000000000000002 (the headline >15-digit case), P+2.
            Check("N1", "0140120", "100000000000000001", 0xC, 0x13, "1", 0xC, 0x13, "100000000000000002", 0xC, 2);
            // N2 ADDD 111111111111111111 + 111111111111111111 = 222222222222222222, P+2.
            Check("N2", "0140120", "111111111111111111", 0xC, 0x13, "111111111111111111", 0xC, 0x13, "222222222222222222", 0xC, 2);
            // N3 SUBD 100000000000000000 - 1 = 099999999999999999 (long borrow chain), P+2.
            Check("N3", "0140121", "100000000000000000", 0xC, 0x13, "1", 0xC, 0x13, "099999999999999999", 0xC, 2);
            // N4 ADDD 30-digit + 1 (L=31, 8 words) = ...891, P+2.
            Check("N4", "0140120", "123456789012345678901234567890", 0xC, 0x1F, "1", 0xC, 0x1F, "123456789012345678901234567891", 0xC, 2);
            // N5 ADDD 999999999999999999 + 1 = 1e18 overflows the 18-digit field -> truncated low 18 digits
            // (all zero), STS.O clear, P+1 (error return).
            Check("N5", "0140120", "999999999999999999", 0xC, 0x13, "1", 0xC, 0x13, "000000000000000000", 0xC, 1);
            // N6 SUBD 500000000000000000 - 500000000000000001 = -1; op2 larger -> result takes op2's sign
            // (negative) = 000000000000000001 (-), P+2.
            Check("N6", "0140121", "500000000000000000", 0xC, 0x13, "500000000000000001", 0xC, 0x13, "000000000000000001", 0xD, 2);

            // Extra clean word-boundary sanity (C1..C3), textbook, local-only.
            Check("C1", "0140120", "0000001", 0xC, 0x08, "0000002", 0xC, 0x08, "0000003", 0xC, 2);
            Check("C2", "0140120", "1234", 0xC, 0x05, "0001", 0xC, 0x05, "1235", 0xC, 2);
            Check("C3", "0140120", "123456", 0xC, 0x07, "000011", 0xC, 0x07, "123467", 0xC, 2);
            Assert.Pass();
        }

        // Phase 3 BCD (part 12) - MULTI-WORD and DECIMAL-POINT COMD vectors, LOCAL-ONLY textbook.
        //
        // These are precisely the cases the OLD host-double CompareDecimal got WRONG. It compared
        // theRealValue (= integer magnitude / 10^decimal_point in a 64-bit double, only ~15-16 significant
        // decimal digits), so two 18-/30-digit operands that agree in their top 15 digits but differ lower
        // down both rounded to the SAME double and compared EQUAL (A=0). CompareDecimal was ported to an EXACT
        // integer nibble compare, aligned on the decimal point (the same nibble helpers ADDD/SUBD use, and a
        // mirror of the nd100x C reference bcd_compare) - these vectors lock that fix in. Result maps to A:
        // 1 = op1>op2, 0 = equal, 0xFFFF = op1<op2; COMD never modifies op1 and always takes the skip (P+2).
        //
        // LOCAL-ONLY for the same reason as BCD_MultiWordVectors_LocalTextbook: the running port-9000 oracle
        // is still the pre-fix LCOUNT build that mangles >=2-word fields. The SINGLE-word COMD path is already
        // oracle-validated by V11..V13 in BCD_ClearVectors_MatchMicrocode. Expected answers are textbook.
        [Test]
        public void BCD_MultiWord_Comd_LocalTextbook()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds op1(=A/D) and op2(=X/T) as byte-aligned BCD fields, runs COMD (140122) LOCALLY, and returns
            // the resulting A register plus the P delta. d/t carry field length in bits 4-0 and (optionally) the
            // decimal_point in bits 9-5, so PackBcd is fed the masked length while the CPU sees the full descriptor.
            (ushort A, ushort pDelta) RunComd(string m1, int sg1, ushort d, string m2, int sg2, ushort t)
            {
                for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                WriteWords(0x100, PackBcd(m1, sg1, d & 0x1F));
                WriteWords(0x200, PackBcd(m2, sg2, t & 0x1F));
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = d;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = t;
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, (ushort)Numeric.ParseIntValue("0140122"));
                machine.Run(address, 1, IsStepping: true);
                return (regs.currentRegisters.A, (ushort)(regs.currentRegisters.P - address));
            }

            void Check(string tag, string m1, int sg1, ushort d, string m2, int sg2, ushort t, ushort expA)
            {
                var (a, pd) = RunComd(m1, sg1, d, m2, sg2, t);
                Assert.That(a, Is.EqualTo(expA), $"{tag}: A = {expA:X4} (got {a:X4})");
                Assert.That(pd, Is.EqualTo((ushort)2), $"{tag}: COMD clean compare -> P+2");
            }

            // K1 - THE HEADLINE: 18 digits differing only in the LAST digit. Old double path: both round to
            // 1.0e17 and compare EQUAL (A=0, WRONG). Exact integer compare: op1 > op2 -> A=1. L=19 (0x13).
            Check("K1", "100000000000000001", 0xC, 0x13, "100000000000000000", 0xC, 0x13, (ushort)0x0001);
            // K2 - reverse of K1: op1 < op2 -> A=0xFFFF.
            Check("K2", "100000000000000000", 0xC, 0x13, "100000000000000001", 0xC, 0x13, (ushort)0xFFFF);
            // K3 - 30-digit operands equal to the last digit -> A=0 (L=31, 0x1F, 8 words).
            Check("K3", "123456789012345678901234567890", 0xC, 0x1F, "123456789012345678901234567890", 0xC, 0x1F, (ushort)0x0000);
            // K4 - 30-digit differing only in the LAST digit -> op1 < op2 -> A=0xFFFF (top 15 digits identical).
            Check("K4", "123456789012345678901234567890", 0xC, 0x1F, "123456789012345678901234567891", 0xC, 0x1F, (ushort)0xFFFF);
            // K5 - SIGN dominates magnitude: a large NEGATIVE (-1e18-ish) is < a small POSITIVE -> A=0xFFFF.
            Check("K5", "999999999999999999", 0xD, 0x13, "1", 0xC, 0x13, (ushort)0xFFFF);
            // K6 - BOTH NEGATIVE: the LARGER magnitude is the SMALLER value, so -1e17 < -1 -> A=0xFFFF.
            Check("K6", "100000000000000000", 0xD, 0x13, "1", 0xD, 0x13, (ushort)0xFFFF);
            // K7 - DECIMAL-POINT alignment: op1 = 12.3 (dp=1) vs op2 = 1.23 (dp=2), SAME digit string "123"
            // at different scales; 12.3 > 1.23 -> A=1. dp lives in D2 bits 9-5, so d/t = len | (dp<<5).
            Check("K7", "123", 0xC, (ushort)(0x04 | (1 << 5)), "123", 0xC, (ushort)(0x04 | (2 << 5)), (ushort)0x0001);
            // K8 - DECIMAL-POINT equality across different field lengths: 12.3 (dp1, L4) == 12.30 (dp2, L5).
            Check("K8", "123", 0xC, (ushort)(0x04 | (1 << 5)), "1230", 0xC, (ushort)(0x05 | (2 << 5)), (ushort)0x0000);
            Assert.Pass();
        }

        // Phase 3 BCD (part 10) - BYTE-ALIGNMENT ground-truth lock for ODD-nibble packed fields.
        //
        // Pins RetroCore's byte-aligned engine to the EXACT raw memory words the live ND110==ND120 microcode
        // oracle produced when probed with WELL-FORMED byte-aligned operands (definitive probe, byte-for-byte,
        // 100% confidence). The workload is the same trivial ADDD everywhere - 12 + 5 = 17 - so the ONLY thing
        // under test is the FIELD LAYOUT for an odd descriptor length L:
        //     L=3 (odd, M=4): op1 word0 = 0x017C                 (magnitude 017, sign 0xC at nibble idx 3=M-1)
        //     L=5 (odd, M=6): op1        = 0x0001, 0x7C00        (sign 0xC at nibble idx 5=M-1)
        //     L=7 (odd, M=8): op1        = 0x0000, 0x017C        (sign 0xC at nibble idx 7=M-1)
        // These hex words are literally the oracle-probe evidence (NOT derived by PackBcd) so a regression in
        // the byte-align rule (M=roundUpToEven(L), sign at M-1, MSD zero-pad) is caught against real hardware.
        // Seeds are laid out byte-aligned by PackBcd; feeding the OLD nibble-granular layout (sign at L-1)
        // would corrupt the run (e.g. L=5 -> 0x8C00), which is exactly the malformed-input artefact that had
        // earlier been mistaken for an oracle bug. Run LOCAL-ONLY (single word L=3 is also cross-checkable on
        // the running pre-fix port-9000 oracle, which already byte-rounds; L=5/7 span 2 words so they wait on
        // the fixed-oracle redeploy - but the raw words asserted here ARE the fixed-oracle ground truth).
        [Test]
        public void BCD_ByteAligned_OddField_OracleEvidence()
        {
            ushort address = (ushort)Numeric.ParseIntValue("0600");

            // Seeds op1(=A/D)=12 and op2(=X/T)=5 as byte-aligned BCD fields of length L, runs ADDD locally,
            // and returns op1's field words (the byte-aligned +17 result).
            ushort[] RunAddd(int L)
            {
                int words = (L + 3) / 4;
                ushort[] w1 = PackBcd("12", 0xC, L);
                ushort[] w2 = PackBcd("5", 0xC, L);
                for (uint i = 0; i < 8; i++) { WriteMemory(0x100 + i, 0); WriteMemory(0x200 + i, 0); }
                WriteWords(0x100, w1);
                WriteWords(0x200, w2);
                regs.currentRegisters.P = address;
                regs.currentRegisters.A = 0x100; regs.currentRegisters.D = (ushort)L;
                regs.currentRegisters.X = 0x200; regs.currentRegisters.T = (ushort)L;
                regs.currentRegisters.STS.O = false;
                WriteMemory(address, (ushort)Numeric.ParseIntValue("0140120"));
                machine.Run(address, 1, IsStepping: true);
                ushort[] res = new ushort[words];
                for (int i = 0; i < words; i++) res[i] = (ushort)cpu.ReadPhysicalMemory(0x100 + (uint)i);
                return res;
            }

            // L=3 (odd) -> single word 0x017C ; skip (P+2) since 17 fits the 2-digit field.
            var r3 = RunAddd(3);
            Assert.That(r3.Length, Is.EqualTo(1), "L3 spans 1 word");
            Assert.That(r3[0], Is.EqualTo((ushort)0x017C), "L3 byte-aligned +17 = 0x017C (oracle evidence)");
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)(address + 2)), "L3 fits -> P+2");

            // L=5 (odd) -> 0x0001, 0x7C00.
            var r5 = RunAddd(5);
            Assert.That(r5.Length, Is.EqualTo(2), "L5 spans 2 words");
            Assert.That(r5[0], Is.EqualTo((ushort)0x0001), "L5 word0 = 0x0001 (oracle evidence)");
            Assert.That(r5[1], Is.EqualTo((ushort)0x7C00), "L5 word1 = 0x7C00 (sign 0xC at nibble idx5=M-1)");
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)(address + 2)), "L5 fits -> P+2");

            // L=7 (odd) -> 0x0000, 0x017C.
            var r7 = RunAddd(7);
            Assert.That(r7.Length, Is.EqualTo(2), "L7 spans 2 words");
            Assert.That(r7[0], Is.EqualTo((ushort)0x0000), "L7 word0 = 0x0000 (oracle evidence)");
            Assert.That(r7[1], Is.EqualTo((ushort)0x017C), "L7 word1 = 0x017C (sign 0xC at nibble idx7=M-1)");
            Assert.That(regs.currentRegisters.P, Is.EqualTo((ushort)(address + 2)), "L7 fits -> P+2");
            Assert.Pass();
        }

        // Validates INSPL (140502) against the RASK microcode oracle: insert a page's core-map entry at the
        // head of an EMPTY segment page list (first-page path). All accesses are physical in STBNK/CMBUK
        // banks (=0 here), so this is seedable low-mem. SyncStepRemoteCpu compares local impl vs oracle.
        [Test]
        public void INSPL_InsertFirstPage_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();
            ZeroOracleGlobals();
            regs.STBNK = 0; regs.STSRT = 0; regs.CMBUK = 0;

            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort inspl = (ushort)Numeric.ParseIntValue("0140502");
            WriteMemory(0x47, 0);   // segment head at B+7 (B=0x40) = empty

            regs.currentRegisters.P = address;
            regs.currentRegisters.B = 0x40;   // segment descriptor base
            regs.currentRegisters.X = 0x80;   // page core-map entry base
            regs.currentRegisters.T = 0x53;   // tag word
            regs.currentRegisters.A = 0; regs.currentRegisters.D = 0;
            WriteMemory(address, inspl);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True,
                "INSPL first-page: local impl matches the RASK oracle (registers + memory accesses)");
            // segIndex = (0x40-0)>>1 = 0x20; marker = 0x20|3 = 0x23.
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x47, false, 0, true), Is.EqualTo((ushort)0x80), "head := X");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x80, false, 0, true), Is.EqualTo((ushort)0), "X.next := 0 (was empty)");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x81, false, 0, true), Is.EqualTo((ushort)0x23), "X.prev := segIndex|3");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x83, false, 0, true), Is.EqualTo((ushort)0x53), "X.tag := T");
            Assert.Pass();
        }

        // Validates REMPL (140503) against the RASK oracle: remove the sole (tail) page inserted by the
        // INSPL scenario, which empties the list. Physical accesses in STBNK/CMBUK (=0).
        [Test]
        public void REMPL_RemoveTailPage_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();
            ZeroOracleGlobals();
            regs.STBNK = 0; regs.STSRT = 0; regs.CMBUK = 0;

            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort rempl = (ushort)Numeric.ParseIntValue("0140503");
            // State as INSPL leaves it: head[0x47]=0x80, X.next[0x80]=0, X.prev[0x81]=0x23 (marker, tail).
            WriteMemory(0x47, 0x80);
            WriteMemory(0x80, 0x0000);
            WriteMemory(0x81, 0x0023);

            regs.currentRegisters.P = address;
            regs.currentRegisters.X = 0x80;
            regs.currentRegisters.A = 0; regs.currentRegisters.D = 0;
            WriteMemory(address, rempl);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True,
                "REMPL tail-page: local impl matches the RASK oracle (registers + memory accesses)");
            // tail path: head slot (STSRT + 2*0x23)|7 = 0x46|7 = 0x47 -> successor (0). Then X links zeroed.
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x47, false, 0, true), Is.EqualTo((ushort)0), "segment head := successor (0)");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x80, false, 0, true), Is.EqualTo((ushort)0), "X.next := 0");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x81, false, 0, true), Is.EqualTo((ushort)0), "X.prev := 0");
            Assert.Pass();
        }

        // The tests below were added 2026-10-28 after measuring the micro code coverage of the whole
        // fixture with `ndmicrodebug --cover` (NDMicroCpu): 27 of the ND-110 group's 266 micro words had
        // never executed. Each test here is named for the micro words it reaches (RASK listing addresses).
        // Two words stay uncovered by name: 004117 and 004601, the COND,IRQ exits of CLPT1/CLEPU and CLPK3
        // that re-run the instruction when an interrupt is pending - the harness cannot raise one mid-step.

        // WGLOB (140500) writes STBNK:=T, STSRT:=A, CMBUK:=D (WGB1 004442-004446); RGLOB (140501) reads them
        // back into T, A, D (RGB1 004447-004453). RGLOB had no test at all; the round trip compares the
        // registers RGLOB delivers on both sides. The globals are then zeroed again so the long-running
        // oracle does not hand leftover banks to the next test.
        [Test]
        public void WGLOB_RGLOB_RoundTrip_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();
            ZeroOracleGlobals();
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort wglob = (ushort)Numeric.ParseIntValue("0140500");
            ushort rglob = (ushort)Numeric.ParseIntValue("0140501");

            regs.currentRegisters.P = address;
            regs.currentRegisters.T = 0x0005;   // STBNK
            regs.currentRegisters.A = 0x0040;   // STSRT (divisible by 8)
            regs.currentRegisters.D = 0x0003;   // CMBUK
            WriteMemory(address, wglob);
            SyncRegs();
            Assert.That(SyncStepRemoteCpu(), Is.True, "WGLOB: registers match the micro code oracle");

            // Wipe T/A/D so RGLOB has to deliver the stored values, not the ones still in the registers.
            regs.currentRegisters.T = 0; regs.currentRegisters.A = 0; regs.currentRegisters.D = 0;
            WriteMemory((ushort)(address + 1), rglob);
            SyncRegs();
            Assert.That(SyncStepRemoteCpu(), Is.True, "RGLOB: T/A/D delivered match the micro code oracle");
            Assert.That(regs.currentRegisters.T, Is.EqualTo((ushort)0x0005), "RGLOB T = STBNK");
            Assert.That(regs.currentRegisters.A, Is.EqualTo((ushort)0x0040), "RGLOB A = STSRT");
            Assert.That(regs.currentRegisters.D, Is.EqualTo((ushort)0x0003), "RGLOB D = CMBUK");

            regs.STBNK = 0; regs.STSRT = 0; regs.CMBUK = 0;
            ZeroOracleGlobals();
            Assert.Pass();
        }

        // LBIT (140510) / SBIT (140512): the VIRTUAL bit load/store through the alternative page table
        // (LBT1 004636-004640, SBT1 004645-004650, shared LBT2/SBT2). SBIT had never executed; LBIT only in
        // the oracle-only probe. Paging off, so APT is the identity and the bit array sits at physical 0700.
        // Local RetroCore and the oracle are compared on registers, STS (K) and the memory trace.
        [Test]
        public void LBIT_SBIT_Virtual_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort lbit = (ushort)Numeric.ParseIntValue("0140510");
            ushort sbit = (ushort)Numeric.ParseIntValue("0140512");
            ushort arrayStart = (ushort)Numeric.ParseIntValue("0700");
            const ushort w0 = 0x5A5A;
            int[] bits = { 0, 1, 7, 8, 15, 16, 17, 31 };   // bit index >= 16 reaches the next word

            for (int i = 0; i < bits.Length; i++)
            {
                WriteMemory(arrayStart, w0);
                WriteMemory((ushort)(arrayStart + 1), (ushort)(w0 ^ 0xFFFF));
                regs.currentRegisters.P = address;
                regs.currentRegisters.X = arrayStart;
                regs.currentRegisters.A = (ushort)bits[i];
                regs.currentRegisters.STS.K = false;
                WriteMemory(address, lbit);
                SyncRegs();
                Assert.That(SyncStepRemoteCpu(), Is.True, $"LBIT bit {bits[i]}: K and trace match the oracle");
            }

            for (int i = 0; i < bits.Length; i++)
            {
                for (int k = 0; k < 2; k++)
                {
                    WriteMemory(arrayStart, w0);
                    WriteMemory((ushort)(arrayStart + 1), (ushort)(w0 ^ 0xFFFF));
                    regs.currentRegisters.P = address;
                    regs.currentRegisters.X = arrayStart;
                    regs.currentRegisters.A = (ushort)bits[i];
                    regs.currentRegisters.STS.K = (k == 1);
                    WriteMemory(address, sbit);
                    SyncRegs();
                    Assert.That(SyncStepRemoteCpu(), Is.True, $"SBIT bit {bits[i]} K={k}: trace matches the oracle");
                    Assert.That(ComparePhysicalMemory(arrayStart), Is.True, $"SBIT bit {bits[i]} K={k}: word 0 equal on both sides");
                    Assert.That(ComparePhysicalMemory((uint)(arrayStart + 1)), Is.True, $"SBIT bit {bits[i]} K={k}: word 1 equal on both sides");
                }
            }
            Assert.Pass();
        }

        // INSPL into a NON-EMPTY list: the "normal page" path 004466-004472 (the new page inherits the old
        // head's back link and the old head's prev := X). Only the empty-list path had executed before.
        [Test]
        public void INSPL_InsertIntoNonEmptyList_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();
            ZeroOracleGlobals();
            regs.STBNK = 0; regs.STSRT = 0; regs.CMBUK = 0;
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort inspl = (ushort)Numeric.ParseIntValue("0140502");

            // Existing list: head[B+7] -> page 0x90 (next 0, prev = marker 0x23, tag 0x11).
            WriteMemory(0x47, 0x90);
            WriteMemory(0x90, 0x0000);
            WriteMemory(0x91, 0x0023);
            WriteMemory(0x93, 0x0011);
            // The page to insert, 0x80, starts blank.
            WriteMemory(0x80, 0); WriteMemory(0x81, 0); WriteMemory(0x83, 0);

            regs.currentRegisters.P = address;
            regs.currentRegisters.B = 0x40;
            regs.currentRegisters.X = 0x80;
            regs.currentRegisters.T = 0x55;
            regs.currentRegisters.A = 0; regs.currentRegisters.D = 0;
            WriteMemory(address, inspl);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True, "INSPL non-empty: local impl matches the oracle (registers + memory accesses)");
            uint[] touched = { 0x47, 0x80, 0x81, 0x83, 0x90, 0x91, 0x93 };
            for (int i = 0; i < touched.Length; i++)
                Assert.That(ComparePhysicalMemory(touched[i]), Is.True, $"INSPL non-empty: word {Numeric.Num2Str(touched[i])} equal on both sides");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x47, false, 0, true), Is.EqualTo((ushort)0x80), "head := X");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x80, false, 0, true), Is.EqualTo((ushort)0x90), "X.next := old head");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x91, false, 0, true), Is.EqualTo((ushort)0x80), "old head.prev := X");
            Assert.Pass();
        }

        // REMPL on a two-page list, both the first page (marker back link, successor present: 004514-004523
        // with the REMP3 inherit) and the second page (back link is a page pointer: 004512-004513, the
        // "normal page" words that had never executed).
        [Test]
        public void REMPL_RemoveFirstAndMiddlePage_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();
            ZeroOracleGlobals();
            regs.STBNK = 0; regs.STSRT = 0; regs.CMBUK = 0;
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort rempl = (ushort)Numeric.ParseIntValue("0140503");
            uint[] touched = { 0x47, 0x80, 0x81, 0x90, 0x91 };

            // List: head[0x47] -> 0x80 -> 0x90. 0x80.prev = marker 0x23, 0x90.prev = 0x80.
            void SeedList()
            {
                WriteMemory(0x47, 0x80);
                WriteMemory(0x80, 0x0090); WriteMemory(0x81, 0x0023);
                WriteMemory(0x90, 0x0000); WriteMemory(0x91, 0x0080);
            }

            // Case 1: remove the SECOND page (0x90): predecessor.next := successor (0).
            SeedList();
            regs.currentRegisters.P = address;
            regs.currentRegisters.X = 0x90;
            regs.currentRegisters.A = 0; regs.currentRegisters.D = 0;
            WriteMemory(address, rempl);
            SyncRegs();
            Assert.That(SyncStepRemoteCpu(), Is.True, "REMPL second page: local impl matches the oracle");
            for (int i = 0; i < touched.Length; i++)
                Assert.That(ComparePhysicalMemory(touched[i]), Is.True, $"REMPL second page: word {Numeric.Num2Str(touched[i])} equal on both sides");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x80, false, 0, true), Is.EqualTo((ushort)0), "0x80.next := 0");

            // Case 2: remove the FIRST page (0x80) while a successor exists: head := 0x90, 0x90.prev := marker.
            SeedList();
            regs.currentRegisters.P = address;
            regs.currentRegisters.X = 0x80;
            WriteMemory(address, rempl);
            SyncRegs();
            Assert.That(SyncStepRemoteCpu(), Is.True, "REMPL first page with successor: local impl matches the oracle");
            for (int i = 0; i < touched.Length; i++)
                Assert.That(ComparePhysicalMemory(touched[i]), Is.True, $"REMPL first page: word {Numeric.Num2Str(touched[i])} equal on both sides");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x47, false, 0, true), Is.EqualTo((ushort)0x90), "head := successor");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x91, false, 0, true), Is.EqualTo((ushort)0x23), "successor.prev := marker");

            // Case 3: a MIDDLE page with both neighbours (0x80 -> 0x90 -> 0xA0, remove 0x90): the only
            // way to reach the inherit on the normal path, 004522-004523 (successor.prev := predecessor).
            WriteMemory(0x47, 0x80);
            WriteMemory(0x80, 0x0090); WriteMemory(0x81, 0x0023);
            WriteMemory(0x90, 0x00A0); WriteMemory(0x91, 0x0080);
            WriteMemory(0xA0, 0x0000); WriteMemory(0xA1, 0x0090);
            regs.currentRegisters.P = address;
            regs.currentRegisters.X = 0x90;
            WriteMemory(address, rempl);
            SyncRegs();
            Assert.That(SyncStepRemoteCpu(), Is.True, "REMPL middle page: local impl matches the oracle");
            uint[] touched3 = { 0x47, 0x80, 0x81, 0x90, 0x91, 0xA0, 0xA1 };
            for (int i = 0; i < touched3.Length; i++)
                Assert.That(ComparePhysicalMemory(touched3[i]), Is.True, $"REMPL middle page: word {Numeric.Num2Str(touched3[i])} equal on both sides");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x80, false, 0, true), Is.EqualTo((ushort)0xA0), "predecessor.next := successor");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0xA1, false, 0, true), Is.EqualTo((ushort)0x80), "successor.prev := predecessor");
            Assert.Pass();
        }

        // CLPT in SAVE mode (bit 15 of A clear): 004547-004553. A two-node chain: node 1 has a non-zero
        // page-table entry (saved to [X+2], then cleared), node 2 a zero entry (neither saved nor cleared,
        // the 004552 jump). This pins the open question in CpuND100's CLPT ("is a saved entry also
        // cleared?") against the micro code, with A = 0 as SINTRAN uses it.
        [Test]
        public void CLPT_SaveMode_TwoNodeChain_MatchesMicrocode()
        {
            ReconfigureToNd110Cx();
            ZeroOracleGlobals();
            regs.STBNK = 0; regs.STSRT = 0; regs.CMBUK = 0;
            ushort address = (ushort)Numeric.ParseIntValue("0600");
            ushort clpt = (ushort)Numeric.ParseIntValue("0140505");

            // Node 1 at 0x40 -> node 2 at 0x50 -> end.
            WriteMemory(0x40, 0x0050); WriteMemory(0x42, 0); WriteMemory(0x43, 0x0001);
            WriteMemory(0x50, 0x0000); WriteMemory(0x52, 0); WriteMemory(0x53, 0x0002);
            ushort B1 = (ushort)(((0x0001 | 0xFC00) << 1) & 0xFFFF);
            ushort B2 = (ushort)(((0x0002 | 0xFC00) << 1) & 0xFFFF);
            WriteMemory(B1, 0x1234);   // non-zero entry: saved and cleared
            WriteMemory(B2, 0x0000);   // zero entry: left alone

            regs.currentRegisters.P = address;
            regs.currentRegisters.X = 0x40;
            regs.currentRegisters.A = 0;       // save mode
            regs.currentRegisters.D = 0;
            WriteMemory(address, clpt);
            SyncRegs();

            Assert.That(SyncStepRemoteCpu(), Is.True, "CLPT save mode: local impl matches the oracle (registers + memory accesses)");
            uint[] touched = { 0x40, 0x42, 0x43, 0x50, 0x52, 0x53, B1, B2 };
            for (int i = 0; i < touched.Length; i++)
                Assert.That(ComparePhysicalMemory(touched[i]), Is.True, $"CLPT save mode: word {Numeric.Num2Str(touched[i])} equal on both sides");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x42, false, 0, true), Is.EqualTo((ushort)0x1234), "node 1: entry saved to [X+2]");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(B1, false, 0, true), Is.EqualTo((ushort)0), "node 1: entry cleared after the save (micro code 004553 -> CLPK4)");
            Assert.That((ushort)unitTestHelper.ReadRemoteMemory(0x52, false, 0, true), Is.EqualTo((ushort)0), "node 2: zero entry not saved");
            Assert.Pass();
        }

        #endregion Probe

        #region ADD and SUB

        [Test]
        public void TestAdd()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);


                foreach (ushort a_val in test_values)
                {

                    foreach (ushort m_val in test_values)
                    {
                        Console.WriteLine($"Testing ADD with A={a_val} and Carry={carryval}");

                        ushort expected_res = (ushort)(a_val + m_val);

                        regs.currentRegisters.STS.C = carryval;
                        regs.currentRegisters.A = a_val;
                        WriteMemory(address + 1, m_val);


                        TestOpCode(address, (ushort)Numeric.ParseIntValue("060001"), "ADD", "ADD *1");

                        Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after ADD operation");

                    }
                }
            }
            Assert.Pass();
        }



        [Test]
        public void TestSUB()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);


                foreach (ushort a_val in test_values)
                {

                    foreach (ushort m_val in test_values)
                    {
                        Console.WriteLine($"Testing SUB with A={a_val:X4} MEM={m_val:X4} and Carry={carryval}");

                        ushort expected_res = (ushort)(a_val - m_val);

                        regs.currentRegisters.A = a_val;
                        WriteMemory(address + 1, m_val);

                        regs.currentRegisters.STS.C = carryval;

                        TestOpCode(address, (ushort)Numeric.ParseIntValue("064001"), "SUB", "SUB *1");

                        Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after SUB operation");
                        //Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(true), "STS.C Value after SUB operation");
                    }
                }
            }
            Assert.Pass();
        }
        #endregion ADD and SUB


        #region Store Instructions

        [Test]
        public void TestSTZ()
        {
            uint address = (uint)Numeric.ParseIntValue("0700");

            WriteMemory(address + 2, test_value, CpuND100.PageTable.StandardPageTable, 0, false);
            ushort memval = (ushort)cpu.ReadVirtualMemory(address + 2, CpuND100.PageTable.StandardPageTable);
            Assert.That(memval, Is.Not.EqualTo(0), "Memory addresss should not be cleared yet");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0000002"), "STZ", "STZ *2");

            memval = (ushort)cpu.ReadVirtualMemory(address + 2, CpuND100.PageTable.StandardPageTable);

            CompareVirtualMemory(address + 2);

            Assert.That(memval, Is.EqualTo(0), "Memory addresss cleared");



            Assert.Pass();
        }


        [Test]
        public void TestSTA()
        {

            uint address = (uint)Numeric.ParseIntValue("0700");
            ClearMemoryAround(address, 10);


            // Store A to Memory

            // Execute: store "value" to the memory address where the Opode is.
            regs.currentRegisters.A = test_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0004000"), "STA", "STA *0");

            ushort memval = (ushort)cpu.ReadVirtualMemory(address, CpuND100.PageTable.StandardPageTable);
            Assert.That(memval, Is.EqualTo(regs.currentRegisters.A));

            CompareVirtualMemory(address, CpuND100.PageTable.StandardPageTable);

            Assert.Pass();
        }


        #endregion Store Instructions


        #region LOAD instructions
        [Test]
        public void TestLDA()
        {


            // Load A from Memory
            ushort value = (ushort)Numeric.ParseIntValue("0044000");

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = 0xBEEF; // set som random value to A register

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0044000"), "LDA", "LDA *0");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(value));

            Assert.Pass();
        }

        [Test]
        public void TestLDA_NegativeDisplacement()
        {
            // Load A from Memory            

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);
            regs.currentRegisters.B = (ushort)address;

            WriteMemory((uint)regs.currentRegisters.B - 119, (ushort)(test_value + 1), CpuND100.PageTable.StandardPageTable); // c120 = o170
            WriteMemory((uint)regs.currentRegisters.B - 120, test_value, CpuND100.PageTable.StandardPageTable); // c120 = o170
            WriteMemory((uint)regs.currentRegisters.B - 121, (ushort)(test_value + 2), CpuND100.PageTable.StandardPageTable); // c120 = o170

            regs.currentRegisters.A = 0xFF; // Set some random value in A

            TestOpCode(address, (ushort)Numeric.ParseIntValue("044610"), "LDA", "LDA -170,B");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value));

            Assert.Pass();
        }
        #endregion LOAD instructions

        #region Test Adressing modes

        [Test]
        public void Test_P_Relative()
        {
            // Page 19 in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // P relative adressing

            uint address = (uint)Numeric.ParseIntValue("0600");


            ushort memval = 0x00;

            // Store contents of A registry to Memory location two words ahead of this instruction
            // Effective Address = (P) + displacement (adresssingmode = 0)
            // STA *2

            regs.currentRegisters.A = test_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0004002"), "STA", "STA *2");
            Assert.That(Numeric.ParseIntValue("0602"), Is.EqualTo(regs.fetched.EffectiveAddress), "Calculated effective address");

            memval = (ushort)cpu.ReadVirtualMemory(address + 2, CpuND100.PageTable.StandardPageTable);
            Assert.That(memval, Is.EqualTo(test_value), "Value stored to memory");

            CompareVirtualMemory(address + 2, CpuND100.PageTable.StandardPageTable);




            Assert.Pass();
        }



        [Test]
        public void Test_B_Relative()
        {
            // Page 20 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // B relative adressing
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;

            // Load contents of a memory location into A register. The effective address location is the contents of the B register minis the displacement value (4)


            regs.currentRegisters.A = 0xBEEF; // set som random value to A register            
            regs.currentRegisters.B = Numeric.ParseShortValue("10035");
            WriteMemory((uint)regs.currentRegisters.B - 4, test_value, CpuND100.PageTable.StandardPageTable);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0044774"), "LDA", "LDA -4,B");




            Assert.That(Numeric.ParseIntValue("10031"), Is.EqualTo(regs.fetched.EffectiveAddress), "Calculated effective address");



            Assert.That(test_value, Is.EqualTo(regs.currentRegisters.A), "Memory value loaded to A");

            memval = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.B - 4), CpuND100.PageTable.StandardPageTable);
            Assert.That(regs.currentRegisters.A, Is.EqualTo(memval), "Virtual Memory valuey");



            Assert.Pass();
        }


        [Test]
        public void Test_P_Indirect()
        {
            // Page 21 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // P Indirect adressing
            uint address = (uint)Numeric.ParseIntValue("0400");
            ushort memory_address = (ushort)Numeric.ParseIntValue("016003");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;

            regs.currentRegisters.A = 0xBEEF; // Set som random value to A
            regs.currentRegisters.B = Numeric.ParseShortValue("10035");

            WriteMemory(memory_address, test_value, CpuND100.PageTable.StandardPageTable);
            WriteMemory(address + 2, memory_address, CpuND100.PageTable.StandardPageTable);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0045002"), "LDA", "LDA I *2");



            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(memory_address), "Calculated effective address");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "Memory value loaded to A");


            Assert.Pass();
        }



        [Test]
        public void Test_B_Indirect()
        {
            // Page 22 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // B Indirect adressing

            uint address = (uint)Numeric.ParseIntValue("0600");

            uint subr_address_pointer = (ushort)Numeric.ParseIntValue("0400");
            ushort subr_address = (ushort)Numeric.ParseIntValue("020000");


            ushort memval = 0x00;

            regs.currentRegisters.B = (ushort)subr_address_pointer;

            WriteMemory(subr_address_pointer + 3, subr_address, CpuND100.PageTable.StandardPageTable);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("135403"), "JPL", "JPL I 3,B");



            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(subr_address), "Calculated effective address");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(subr_address), "New Program Counter (P) after JPL");


            Assert.Pass();
        }



        [Test]
        public void Test_X_Relative()
        {
            // Page 23 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // X relative adressing

            // Store contents of X register in the memory location two words ahead of this instruction

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;
            regs.currentRegisters.X = (ushort)Numeric.ParseIntValue("0604");
            regs.currentRegisters.A = test_value;

            WriteMemory((uint)regs.currentRegisters.X + 2, 0xBEEF, CpuND100.PageTable.StandardPageTable); // store random value to memory where we later store A 
            TestOpCode(address, (ushort)Numeric.ParseIntValue("006002"), "STA", "STA 2,X");


            Assert.That(regs.currentRegisters.X + 2, Is.EqualTo(regs.fetched.EffectiveAddress), "Calculated effective address");

            memval = (ushort)cpu.ReadVirtualMemory((uint)regs.currentRegisters.X + 2, CpuND100.PageTable.StandardPageTable);
            Assert.That(memval, Is.EqualTo(test_value), "Value stored to Virtual Memory");



            Assert.Pass();
        }


        [Test]
        public void Test_B_IndexedAdressing()
        {
            // Page 24 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // B indexed addressing

            // Load the contents of the memory location into A register.
            // The effective address is the contents of the B register and X register added together, plus the displacement (here =1)

            uint address = (uint)Numeric.ParseIntValue("0600");
            uint ea = (ushort)Numeric.ParseIntValue("0311");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;
            regs.currentRegisters.A = 0xBEEF; // set som random value to A register
            regs.currentRegisters.B = (ushort)Numeric.ParseIntValue("0304");
            regs.currentRegisters.X = 4;

            WriteMemory(ea, test_value, CpuND100.PageTable.StandardPageTable); // store  value to memory where we later LOAD A from
            TestOpCode(address, (ushort)Numeric.ParseIntValue("046401"), "LDA", "LDA 1,B ,X");


            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(ea), "Calculated effective address");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "Value stored to Virtual Memory");



            Assert.Pass();
        }



        [Test]
        public void Test_P_IndirectIndexedAdressing()
        {
            // Page 25 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // P indirect indexed addressing

            // Load the contents of the memory location into A register.
            // The effective address is the contents of the B register and X register added together, plus the displacement (here =1)

            uint address = (ushort)Numeric.ParseIntValue("0506");
            ushort reference_address = (ushort)Numeric.ParseIntValue("010001");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;
            regs.currentRegisters.A = 0xBEEF; // set som random value to A register
            regs.currentRegisters.B = 0xBEEF;
            regs.currentRegisters.X = 1;

            WriteMemory(address + 1, (ushort)reference_address, CpuND100.PageTable.StandardPageTable); // store pointer to mem
            WriteMemory((uint)(reference_address + 1), test_value, CpuND100.PageTable.StandardPageTable); // store  value to memory where we later LOAD A from
            TestOpCode(address, (ushort)Numeric.ParseIntValue("047001"), "LDA", "LDA ,X I *1");


            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(reference_address + 1), "Calculated effective address");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "Value stored to Virtual Memory");



            Assert.Pass();
        }



        [Test]
        public void Test_B_IndirectIndexedAdressing()
        {
            // Page 26 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // P indirect indexed addressing

            // Load the contents of the memory location into A register.
            // The effective address is the contents of the B register and X register added together, plus the displacement (here =1)

            uint address = (uint)Numeric.ParseIntValue("0500");
            ushort reference_address = (ushort)Numeric.ParseIntValue("010001");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;
            regs.currentRegisters.A = 0xBEEF; // set som random value to A register
            regs.currentRegisters.B = (ushort)Numeric.ParseIntValue("0506");
            regs.currentRegisters.X = 1;

            WriteMemory((uint)regs.currentRegisters.B + 1, (ushort)reference_address, CpuND100.PageTable.StandardPageTable); // store pointer to mem
            WriteMemory((uint)(reference_address + 1), test_value, CpuND100.PageTable.StandardPageTable); // store  value to memory where we later LOAD A from
            TestOpCode(address, (ushort)Numeric.ParseIntValue("047401"), "LDA", "LDA ,X I ,B *1");



            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(reference_address + 1), "Calculated effective address");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "Value stored to Virtual Memory");



            Assert.Pass();
        }

        #endregion Test Adressing modes

        #region Shift Instructions

        [Test]
        public void Shift_SHA_SHR_3()
        {

            //ShiftExample1

            // Page 3-35 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
            // Right shift A 3 positions


            uint address = (uint)Numeric.ParseIntValue("0600");

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort a_val in test_values)
                {

                    Console.WriteLine($"Testing SHA SHR 3 with A={a_val:X4} and Carry={carryval}");

                    ushort expected_value = (ushort)(a_val >> 3);

                    regs.currentRegisters.A = a_val;

                    regs.currentRegisters.STS.M = false;

                    regs.currentRegisters.STS.C = carryval;

                    TestOpCode(address, (ushort)Numeric.ParseIntValue("0154575"), "SHA", "SHA SHR 3");

                    //Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "Value after shift operation");

                    //ND110 HW: first = 010000
                }
            }

            Assert.Pass();
        }


        [Test]
        public void Shift_SHT_ROT_6()
        {

            // ShiftExample2
            // Page 3-35 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
            // Rotate T register 6 places to the left


            uint address = (uint)Numeric.ParseIntValue("0600");
            ushort bits = 6;

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort t_val in test_values)
                {

                    Console.WriteLine($"Testing SHT ROT 6 with T={t_val:X4} and Carry={carryval}");

                    ushort expected_value = (ushort)(t_val << bits | t_val >> 16 - bits);

                    regs.currentRegisters.T = t_val;

                    regs.currentRegisters.STS.C = carryval;

                    TestOpCode(address, (ushort)Numeric.ParseIntValue("0155006"), "SHT", "SHT ROT 6");


                    Assert.That(regs.currentRegisters.T, Is.EqualTo(expected_value), "Value after rotate operation");
                }

                //ND110 HW: first = 010100 
            }

            Assert.Pass();
        }


        [Test]
        public void Shift_SHT_ROT_20_Test_M_Flag()
        {

            // ShiftExample 3 - one specific sample that failed with setting register M

            // Page 3-35 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr

            // Shift the connected A and D registers 16 positions to the left. Rotate shift is specified which,
            // in this case, will cause the contents of the A and D registers to be exchanged.
            // The same effect may be obtained by means of a SWAP SA DD instruction (the SWAP is faster).




            uint address = (uint)Numeric.ParseIntValue("0600");
            ushort bits = 16;


            bool carryval = false;
            ushort a_val = 0xEDEE; // 166756
            ushort d_val = 0x0003;

            //ushort a_val = 0x0003;
            //ushort d_val = 0xEDEE;



            Console.WriteLine($"Testing SHT ROT 20 with A={a_val:X4} D={d_val:X4} and Carry={carryval}");

            ushort expected_value = (ushort)(d_val << bits | d_val >> 16 - bits);

            regs.currentRegisters.A = a_val;
            regs.currentRegisters.D = d_val;

            regs.currentRegisters.STS.C = false;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0155620"), "SAD", "SAD ROT 20");

            Console.WriteLine($"STS = {regs.currentRegisters.STS.ReadBits()}");
            Console.WriteLine($"M flag = {regs.currentRegisters.STS.M}");


            Assert.That(regs.currentRegisters.A, Is.EqualTo(d_val), "Value in A after rotate operation");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(a_val), "Value in D after rotate operation");



            Assert.Pass();
        }

        [Test]
        public void Shift_SHT_ROT_20_Loop()
        {

            // ShiftExample3 - loop with different values

            // Page 3-35 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr

            // Shift the connected A and D registers 16 positions to the left. Rotate shift is specified which,
            // in this case, will cause the contents of the A and D registers to be exchanged.
            // The same effect may be obtained by means of a SWAP SA DD instruction (the SWAP is faster).




            uint address = (uint)Numeric.ParseIntValue("0600");
            ushort bits = 16;


            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort a_val in test_values)
                {

                    foreach (ushort d_val in test_values)
                    {

                        Console.WriteLine($"Testing SHT ROT 20 with A={a_val:X4} D={d_val:X4} and Carry={carryval}");

                        ushort expected_value = (ushort)(d_val << bits | d_val >> 16 - bits);

                        regs.currentRegisters.A = a_val;
                        regs.currentRegisters.D = d_val;

                        regs.currentRegisters.STS.C = carryval;

                        TestOpCode(address, (ushort)Numeric.ParseIntValue("0155620"), "SAD", "SAD ROT 20");

                        Assert.That(regs.currentRegisters.A, Is.EqualTo(d_val), "Value in A after rotate operation");
                        Assert.That(regs.currentRegisters.D, Is.EqualTo(a_val), "Value in D after rotate operation");

                    }
                }
            }
            Assert.Pass();
        }

        [Test]
        public void Shift_SHD_ZIN_SHR_2()
        {

            // ShiftExample4
            // Page 3-35 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
            // Shift the D register two places to the right. Feed zeros into the left end during the shifting. Bits 15 and 14 in the D register will become zero.


            uint address = (uint)Numeric.ParseIntValue("0600");
            ushort bits = 2;

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);


                foreach (ushort d_val in test_values)
                {
                    Console.WriteLine($"Testing SHD ZIN SHR 2 with D={d_val:X4} and Carry={carryval}");

                    ushort expected_value = (ushort)(d_val >> bits & 0xFFFF);

                    regs.currentRegisters.D = d_val;
                    regs.currentRegisters.STS.C = carryval;

                    //regs.currentRegisters.STS.M = true; // Need to creeate at test for LIN input                

                    TestOpCode(address, (ushort)Numeric.ParseIntValue("0156376"), "SHD", "SHD ZIN SHR 2");


                    Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_value), "Value after rotate operation");

                }
            }
            Assert.Pass();
        }


        [Test]
        public void Shift_SHD_LIN_SHR()
        {

            // Shift the D register two places to the right. Feed value of M indicator eros into the left end during the shifting. Bits 15 and 14 in the D register will become "M".


            uint address = (uint)Numeric.ParseIntValue("0600");
            ushort bits = 2; //1,2 or 3
            ushort expected_value = 0;

            for (int m = 0; m <= 1; m++)
            {
                bool mval = (m != 0);

                for (int c = 0; c <= 1; c++)
                {
                    bool carryval = (c != 0);

                    foreach (ushort d_val in test_values)
                    {
                        Console.WriteLine("-----------------");
                        Console.WriteLine($"Testing SHD LIN SHR {bits} with D={d_val:X4} and M={mval} Carry={carryval}");

                        bool mloop = mval;
                        expected_value = d_val;
                        for (int x = 0; x < bits; x++)
                        {
                            if (mloop)
                            {
                                mloop = (expected_value & 0x01) != 0;
                                expected_value = (ushort)(expected_value >> 1 | 0x8000);
                            }
                            else
                            {
                                mloop = (expected_value & 0x01) != 0;
                                expected_value = (ushort)(expected_value >> 1);
                            }
                        }

                        regs.currentRegisters.STS.C = false;
                        regs.currentRegisters.STS.M = mval; // Will set bit 15 and 14 to 1 during the shift
                        regs.currentRegisters.D = d_val;

                        switch (bits)
                        {
                            case 3:
                                TestOpCode(address, (ushort)Numeric.ParseIntValue("157375"), "SHD", "SHD LIN SHR 3");
                                break;
                            case 2:
                                TestOpCode(address, (ushort)Numeric.ParseIntValue("0157376"), "SHD", "SHD LIN SHR 2");
                                break;
                            case 1:
                                TestOpCode(address, (ushort)Numeric.ParseIntValue("0157377"), "SHD", "SHD LIN SHR 1");
                                break;
                        }
                        Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_value), "Value after rotate operation");
                    }
                }
            }
            Assert.Pass();
            /*
             ND110 HW
            ---------------

            SHD LIN SHR 1
            START = 01

            M=0
            1000_0000_0000_0000
            M=1
            140000
            1100_0000_0000_0000



            ---------------
            START
            1110_1101_1110_1110


            SHD LIN SHR 2

            START=1011_1011_0111_1011

            M=0 
            0011_1011_0111_1011 (35573)

            M=1
            0111_1011_0111_1011 (75573)




            ---------------
            SHD LIN SHR 3
            START = 01
            0000_0000_0000_0001

            M=0 
            0100_0000_0000_0000 (40000)

            M=1
            0110_0000_0000_0000 (60000)

             */
        }


        #endregion Shift Instructions

        #region Register Operation Instruction (ROP)



        [Test]
        public void ROP_ND110_RADD_RINC()
        {
            // ND-06-029.1 EN, Page 48

            // RADD AD1 <dr> is equivalent to RINC <dr>, increment <dr> register by one
            // RADD AD1 DX
            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort x_val in test_values)
                {

                    Console.WriteLine($"Testing with X = {x_val:X4}, Carry = {carryval}");

                    uint address = (uint)Numeric.ParseIntValue("0600");

                    regs.currentRegisters.X = x_val;
                    regs.currentRegisters.STS.C = carryval;
                    ushort expected_result = (ushort)(regs.currentRegisters.X + 1);
                    TestOpCode(address, (ushort)Numeric.ParseIntValue("146407"), "RADD", "RINC DX"); // WAS "RADD AD1 DX"

                    Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");
                }
            }
            Assert.Pass();
        }



        [Test]
        public void ROP_ND110_RADD_RDCR()
        {
            // ND-06-029.1 EN, Page 48

            // RADD CM1 <dr> is equivalent to RDCR <dr>, decrement <dr> register by one
            // RADD AD1 DX
            uint address = (uint)Numeric.ParseIntValue("0600");

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);
                foreach (ushort x_val in test_values)
                {

                    Console.WriteLine($"Testing with X = {x_val:X4}, Carry = {carryval}");

                    regs.currentRegisters.STS.C = carryval;
                    regs.currentRegisters.X = x_val;
                    ushort expected_result = (ushort)(regs.currentRegisters.X - 1);
                    TestOpCode(address, (ushort)Numeric.ParseIntValue("0146207"), "RADD", "RDCR DX"); // WAS "RADD CM1 DX"

                    Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");
                }
            }
            Assert.Pass();
        }

        [Test]
        public void ROP_ND110_RADD_RCLR()
        {
            // ND-06-029.1 EN, Page 48

            // RADD CLD 0 (Copy 0) <dr> is equivalent to RCLR <dr>, Register clear
            // RADD CLD DX


            uint address = (uint)Numeric.ParseIntValue("0600");


            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort x_val in test_values)
                {

                    Console.WriteLine($"Testing with X = {x_val:X4}, Carry = {carryval}");

                    regs.currentRegisters.STS.C = carryval;
                    regs.currentRegisters.X = x_val;

                    ushort expected_result = 0;
                    TestOpCode(address, (ushort)Numeric.ParseIntValue("146107"), "RADD", "RCLR DX");

                    Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");
                }
            }

            Assert.Pass();
        }

        [Test]
        public void ROP_ND110_RADD_CM1_CLD_AD1_SX_DB()
        {
            // ND-06-029.1 EN, Page 48

            // RADD CM1 CLD AD1 SX DB

            // (also = COPY CLD AD1 or RSUB CM1)            


            uint address = (uint)Numeric.ParseIntValue("0600");


            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort x_val in test_values)
                {

                    foreach (ushort b_val in test_values)
                    {

                        Console.WriteLine($"Testing with X = {x_val:X4}, B = {b_val:X4}, Carry = {carryval}");

                        regs.currentRegisters.STS.C = carryval;
                        regs.currentRegisters.X = x_val;
                        regs.currentRegisters.B = b_val;
                        ushort expected_result = (ushort)-regs.currentRegisters.X;

                        TestOpCode(address, (ushort)Numeric.ParseIntValue("146773"), "RADD", "COPY AD1 CM1 SX DB");

                        Assert.That(regs.currentRegisters.B, Is.EqualTo(expected_result), "Value after RADD operation");
                    }
                }
            }

            Assert.Pass();
        }


        [Test]
        public void ROP_ND110_RAND_SL_DX()
        {
            // ND-06-029.1 EN, Page 49

            // RAND SL DX

            // AND the contens of the L and X registers. Store the result in X register


            uint address = (uint)Numeric.ParseIntValue("0600");

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort x_val in test_values)
                {

                    foreach (ushort l_val in test_values)
                    {

                        Console.WriteLine($"Testing with X = {x_val:X4}, L = {l_val:X4}, Carry = {carryval}");

                        regs.currentRegisters.STS.C = carryval;
                        regs.currentRegisters.X = x_val;
                        regs.currentRegisters.L = l_val;

                        ushort expected_result = (ushort)(regs.currentRegisters.X & regs.currentRegisters.L);


                        TestOpCode(address, (ushort)Numeric.ParseIntValue("144447"), "RAND", "RAND SL DX");


                        Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");
                    }
                }
            }


            Assert.Pass();
        }

        [Test]
        public void ROP_ND110_RAND_CM1_ST_DB()
        {
            // ND-06-029.1 EN, Page 49

            // RAND CM1 ST DB

            // AND the contens of the T and B registers, taking the 1's complement of the <sr> as the source operand


            uint address = (uint)Numeric.ParseIntValue("0600");


            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort b_val in test_values)
                {

                    foreach (ushort t_val in test_values)
                    {

                        Console.WriteLine($"Testing with B= {b_val:X4}, L = {t_val:X4}, Carry = {carryval}");

                        regs.currentRegisters.STS.C = carryval;

                        regs.currentRegisters.B = b_val;
                        regs.currentRegisters.T = t_val;


                        ushort ones = (ushort)~regs.currentRegisters.T;
                        ushort expected_result = (ushort)(ones & regs.currentRegisters.L);


                        TestOpCode(address, (ushort)Numeric.ParseIntValue("144663"), "RAND", "RAND CM1 ST DB");


                        Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");
                    }
                }
            }

            Assert.Pass();
        }


        //TestOpCode(address, (ushort)Numeric.ParseIntValue("146107"), "RADD", "RADD CLD DX"); 
        [Test]
        public void ROP_Example1()
        {

            // Add the contents of the A and X registers with the result in the X register:
            // RADD SA DX


            uint address = (uint)Numeric.ParseIntValue("0600");


            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort a_val in test_values)
                {

                    foreach (ushort x_val in test_values)
                    {

                        Console.WriteLine($"Testing with A= {a_val:X4}, X = {x_val:X4}, Carry = {carryval}");

                        regs.currentRegisters.STS.C = carryval;

                        regs.currentRegisters.A = a_val;
                        regs.currentRegisters.X = x_val;

                        ushort expected_result = (ushort)(regs.currentRegisters.A + regs.currentRegisters.X & 0xFFFF);

                        TestOpCode(address, (ushort)Numeric.ParseIntValue("0146057"), "RADD", "RADD SA DX");

                        Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");
                    }
                }
            }

            Assert.Pass();
        }



        [Test]
        public void ROP_Example2()
        {

            // Complement (two’s complement) the A register:
            // COPY CM2 SA DA
            // CM2 => CM1 AD1  // Two’s complement


            uint address = (uint)Numeric.ParseIntValue("0600");

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort a_val in test_values)
                {

                    Console.WriteLine($"Testing with A= {a_val:X4},  Carry = {carryval}");

                    regs.currentRegisters.STS.C = carryval;
                    regs.currentRegisters.A = a_val;

                    //TestOpCode(address, (ushort)Numeric.ParseIntValue("0146755"), "RADD", "RADD CM1 CLD SA DA"); <= This is the correct decoding according to page 3-41 in the ND-100 user manual

                    TestOpCode(address, (ushort)Numeric.ParseIntValue("0146755"), "RADD", "COPY AD1 CM1 SA DA"); // COPY instruction is an RADD, and the dissasembler has fixed it

                }
            }

            Assert.Pass();
        }

        [Test]
        public void ROP_Example3()
        {

            // Subract the contents of the T register from the contents of the B register, with the result in the B register:
            // RSUB ST DB

            // NOTE: RADD AD1 CM1 is equal to RSUB

            uint address = (uint)Numeric.ParseIntValue("0600");


            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort b_val in test_values)
                {

                    foreach (ushort t_val in test_values)
                    {

                        Console.WriteLine($"Testing with B {b_val:X4}, T = {t_val:X4}, Carry = {carryval}");

                        regs.currentRegisters.STS.C = carryval;

                        regs.currentRegisters.B = b_val;
                        regs.currentRegisters.T = t_val;

                        ushort expected_result = (ushort)(regs.currentRegisters.B - regs.currentRegisters.T);
                        TestOpCode(address, (ushort)Numeric.ParseIntValue("0146663"), "RADD", "RSUB ST DB"); // RSUB instruction is an RADD, and the dissasembler has fixed it

                        Assert.That(regs.currentRegisters.B, Is.EqualTo(expected_result), "Value after RSUB operation");


                        //// Test going negative
                        //regs.currentRegisters.STS.C = false;
                        //regs.currentRegisters.B = 1;
                        //regs.currentRegisters.T = 0x400;

                        //expected_result = (ushort)(regs.currentRegisters.B - regs.currentRegisters.T);
                        //TestOpCode(address, (ushort)Numeric.ParseIntValue("0146663"), "RADD", "RSUB ST DB"); // RSUB instruction is an RADD, and the dissasembler has fixed it

                        //Assert.That(regs.currentRegisters.B, Is.EqualTo(expected_result), "Value after RSUB operation");
                        ////Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(true), "STS.C Value after RSUB operation"); // Todo: Research what Carry is expected to be

                    }
                }
            }
            Assert.Pass();
        }

        [Test]
        public void ROP_Example4()
        {

            // Increment the X register by one:

            // RINC DX

            // NOTE: RINC = RADD AD1 => Registerincrement


            uint address = (uint)Numeric.ParseIntValue("0600");


            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort x_val in test_values)
                {
                    Console.WriteLine($"Testing with X = {x_val:X4}, Carry = {carryval}");
                    regs.currentRegisters.STS.C = carryval;

                    regs.currentRegisters.X = x_val;

                    TestOpCode(address, (ushort)Numeric.ParseIntValue("0146407"), "RADD", "RINC DX"); //  RINC = RADD AD1

                    Assert.That(regs.currentRegisters.X, Is.EqualTo((ushort)(x_val + 1)), "Value after RADD operation");
                }
            }
            Assert.Pass();
        }

        [Test]
        public void ROP_Example5()
        {

            // Decrement the L register by one. (One’s complement of zero equals —1 in two’s complement.):

            // RDCR DL

            // NOTE: RDCR = RADD CM1 <= Register decrement


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.L = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146204"), "RADD", "RDCR DL"); //  WAS "RADD CM1 DL"

            Assert.That(regs.currentRegisters.L, Is.EqualTo(1234 - 1), "Value after RDCR operation");

            Assert.Pass();
        }

        [Test]
        public void ROP_Example6()
        {

            //Clear the T register:
            // RCLR DT

            // NOTE: RCLR = COPY O Dn <=Register clear


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.T = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146106"), "RADD", "RCLR DT");

            Assert.That(regs.currentRegisters.T, Is.EqualTo(0), "Value after RCLR operation");

            Assert.Pass();
        }



        [Test]
        public void ROP_Example7()
        {

            // Set the X register equal to one:
            // COPY AD1 DX



            uint address = (uint)Numeric.ParseIntValue("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146507"), "RADD", "COPY AD1 DX");

            Assert.That(regs.currentRegisters.X, Is.EqualTo(1), "Value after COPY operation");

            Assert.Pass();
        }

        [Test]
        public void ROP_Example8()
        {

            // Set the B register equal to minus one:
            // RCLR CM1 DB
            // 

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.B = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146303"), "RADD", "COPY CM1 DB");

            Assert.That((short)regs.currentRegisters.B, Is.EqualTo(-1), "Value after RCLR operation");

            Assert.Pass();
        }


        [Test]
        public void ROP_Example9()
        {

            // Copy the contents of the X register into the T register:
            // COPY SX DT
            // 


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.X = 0xDEAD;
            regs.currentRegisters.T = 0xBEEF;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146176"), "RADD", "COPY SX DT");

            Assert.That(regs.currentRegisters.X, Is.EqualTo(0xDEAD), "X Value after COPY operation");
            Assert.That(regs.currentRegisters.T, Is.EqualTo(regs.currentRegisters.X), "T Value after COPY operation");

            Assert.Pass();
        }

        [Test]
        public void ROP_Example10()
        {

            // Exchange the contents of the A and D registers:
            //
            // SWAP SA DD

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.D = 0xBEEF;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("144051"), "SWAP", "SWAP SA DD");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xBEEF), "A Value after COPY operation");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(0xDEAD), "D Value after COPY operation");

            Assert.Pass();
        }


        [Test]
        public void ROP_Example11()
        {

            // Form logical AND between the contents of the L and X registers with the resuit in the X register:
            //
            // RAND SL DX

            uint address = (uint)Numeric.ParseIntValue("0600");

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort l_val in test_values)
                {

                    foreach (ushort x_val in test_values)
                    {

                        Console.WriteLine($"Testing with L= {l_val:X4}, X = {x_val:X4}, Carry = {carryval}");

                        regs.currentRegisters.STS.C = carryval;

                        regs.currentRegisters.L = l_val;
                        regs.currentRegisters.X = x_val;

                        TestOpCode(address, (ushort)Numeric.ParseIntValue("144447"), "RAND", "RAND SL DX");


                        Assert.That(regs.currentRegisters.L, Is.EqualTo(l_val), "L Value after RAND operation"); // Should not change
                        Assert.That(regs.currentRegisters.X, Is.EqualTo(l_val & x_val), "A Value after RAND operation");
                    }
                }
            }
            Assert.Pass();
        }


        [Test]
        public void ROP_Example12()
        {

            // Copy the contents of the A register into the X register and clear the A register (the CLD code causes a destination register of zero to be swapped):
            //
            // SWAP CLD SA DX

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.X = 0xBEEF;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("144157"), "SWAP", "SWAP CLD SA DX");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(0), "A Value after SWAP operation");
            Assert.That(regs.currentRegisters.X, Is.EqualTo(0xDEAD), "X Value after SWAP operation");

            Assert.Pass();
        }


        [Test]
        public void ROP_Example13()
        {

            // Form the two’s complement of the 32 bit double word in A and D:
            //
            // COPY CM2 SD DD    (opcode 146711)
            // COPY CM1 ADC SA DA (opcode 147355)

            // NOTE: CM2 = CM1 AD1 <= Two’s complement



            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort a_val in test_values)
                {

                    foreach (ushort d_val in test_values)
                    {

                        Console.WriteLine($"Testing with A= {a_val:X4}, D = {d_val:X4}, Carry = {carryval}");


                        uint address = (uint)Numeric.ParseIntValue("0600");

                        regs.currentRegisters.STS.C = carryval;
                        regs.currentRegisters.A = a_val;
                        regs.currentRegisters.D = d_val;

                        TestOpCode(address, (ushort)Numeric.ParseIntValue("146711"), "RADD", "COPY AD1 CM1 SD DD");

                        regs.currentRegisters.STS.C = carryval;
                        regs.currentRegisters.A = a_val;
                        regs.currentRegisters.D = d_val;

                        TestOpCode(address + 1, (ushort)Numeric.ParseIntValue("147355"), "RADD", "COPY ADC CM1 SA DA");


                        //Assert.That(regs.currentRegisters.A, Is.EqualTo(???), "A Value after COPY operation"); 
                        //Assert.That(regs.currentRegisters.X, Is.EqualTo(???), "D Value after COPY operation");


                    }
                }
            }

            Assert.Pass();
        }

        [Test]
        public void ROP_Example14()
        {

            // Add together the two double word length numbers N1 and N2 with the result in the A and D registers:
            //
            // LDD N1
            // SWAP SA DD
            // ADD N2 + 1
            // SWAP SA DD
            // RADD ADC DA
            // ADD N2

            // 023500
            // 144051
            // 057501
            // 144051
            // 147005
            // 057500


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.D = 0xBEEF;

            // TestOpCode(address, (ushort)Numeric.ParseIntValue("023500"), "LDD", "LDD N1"); // TODO: Find out why the opcode for "LDD N1" is now a "STD"
            TestOpCode(address + 1, (ushort)Numeric.ParseIntValue("144051"), "SWAP", "SWAP SA DD");
            //TestOpCode(address + 2, (ushort)Numeric.ParseIntValue("057502"), "ADD", "ADD ND+2"); // // TODO: Find out why the opcode for "ADD ND+2" is now a "LDX"
            TestOpCode(address + 3, (ushort)Numeric.ParseIntValue("144051"), "SWAP", "SWAP SA DD");
            TestOpCode(address + 4, (ushort)Numeric.ParseIntValue("147005"), "RADD", "RADD ADC DA");
            //TestOpCode(address + 5, (ushort)Numeric.ParseIntValue("057500"), "ADD", "ADD N2"); // TODO: Find out why the opcode for "ADD N2" is now "LDX"...


            //Assert.That(regs.currentRegisters.A, Is.EqualTo(???), "A Value after COPY operation"); 
            //Assert.That(regs.currentRegisters.X, Is.EqualTo(???), "D Value after COPY operation");

            Assert.Pass();
        }


        [Test]
        public void ROP_RADD_FOUR_TEST_RSUB()
        {

            // FOUR-TEST -
            //
            // STS registers =  ptkzqoCm 
            //
            // 001657     146665                      RSUB ST DA                     [EA:001657 ][A:177777  D:000000  T:000377  L:000000  X:002264  B:000021 ]
            // 001660     131513                      JAF 113                        [EA:001773 ][A:177400  D:000000  T:000377  L:000000  X:002264  B:000021 ]
            // A SHOULD BE 0, not 177400 (or 0xFF00)


            uint address = (uint)Numeric.ParseIntValue("0600");


            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort a_val in test_values)
                {

                    foreach (ushort t_val in test_values)
                    {

                        Console.WriteLine($"Testing with A= {a_val:X4}, T = {t_val:X4}, Carry = {carryval}");

                        regs.currentRegisters.STS.C = carryval;
                        regs.currentRegisters.A = a_val;
                        regs.currentRegisters.T = t_val;


                        ushort expected_result = (ushort)(a_val - t_val);

                        //ushort expected_result = (ushort)Numeric.ParseIntValue("177400");   // = 0; TODO: Research on a REAL ND-100. The code in the FOUR-TEST must be buggy as JAF jumps if A contains anything. At this point it should be 0. Very oddd
                        //regs.currentRegisters.STS.C = true;
                        //regs.currentRegisters.A = (ushort)Numeric.ParseIntValue("177777");
                        //regs.currentRegisters.D = (ushort)Numeric.ParseIntValue("000000");
                        //regs.currentRegisters.T = (ushort)Numeric.ParseIntValue("000377");
                        //regs.currentRegisters.X = (ushort)Numeric.ParseIntValue("002264");
                        //regs.currentRegisters.X = (ushort)Numeric.ParseIntValue("000021");

                        TestOpCode(address, (ushort)Numeric.ParseIntValue("146665"), "RADD", "RSUB ST DA");

                        Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_result), "Value after 'RSUB ST DA' operation");
                    }
                }
            }

            Assert.Pass();
        }

        [Test]
        public void ROP_Test_COPY()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            //TestOpCode(address, (ushort)Numeric.ParseIntValue("0146755"), "RADD", "RADD CM1 CLD SA DA"); <= This is the correct decoding according to page 3-41 in the ND-100 user manual
            TestOpCode(address, (ushort)Numeric.ParseIntValue("146155"), "RADD", "COPY SA DA"); // EXIT instruction is an RADD, and the dissasembler has fixed it

            Assert.Pass();
        }



        [Test]
        public void ROP_Test_SUB()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("146655"), "RADD", "RSUB SA DA"); // RADD AD1 CM1 is equal to RSUB

            Assert.Pass();
        }

        [Test]
        public void ROP_Test_EXIT()
        {

            // Exit is really COPY SL DP



            uint address = (uint)Numeric.ParseIntValue("0600");

            //TestOpCode(address, (ushort)Numeric.ParseIntValue("0146755"), "RADD", "RADD CM1 CLD SA DA"); <= This is the correct decoding according to page 3-41 in the ND-100 user manual

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146142"), "RADD", "EXIT"); // EXIT instruction is an RADD, and the dissasembler has fixed it

            Assert.Pass();
        }
        #endregion Register Operation Instruction (ROP)


        #region Register Operation Instruction (ROP) - EXTENDED
        [Test]
        public void ROP_Test_RMPY()
        {
            /// The <sr> and <dr> fields are used to specify the two operands to be mutiplied (represented as two’s complement integers), the codes are the same as for ROP.
            /// The result is a 32 bit signed integer which will be placed in the A and D registers with the 16 most significant bits in the A register and the 16 least significant bits in the D register.
            // HW 
            //  | A     |      X | => |    A |       D | Carry | 
            //  ------------------------------------------------
            //  | 1     |      1 |    | 0000 |     001 | 
            //  | 010   |    002 |    | 0000 |    0020 | 
            //  | 177   |   177  |    | 0000 |   37401 | 
            //  | 17777 |   177  |    | 0001 |  175601 | 
            //  | 17777 | 17777  |    | 1777 |  140001 | 

            // RMPY SA DX (Register Multiply)
            uint address = (uint)Numeric.ParseIntValue("0600");

            //regs.currentRegisters.A = 0x1FFF;
            //regs.currentRegisters.X = 0x7F;

            regs.currentRegisters.A = 2;
            regs.currentRegisters.X = 2;

            double dresult = ((long)(((short)regs.currentRegisters.A) * ((short)regs.currentRegisters.X))); // bit 15 is sign!

            TestOpCode(address, (ushort)Numeric.ParseIntValue("141257"), "RMPY", "RMPY SA DX");


            ulong result = (ulong)dresult & mask_32bit;


            ushort expected_A = (ushort)((result >> 16) & 0xFFF_FFFF);
            ushort expected_D = (ushort)(result & 0xFFF_FFFF);

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_A), "A Value after RMPY operation");  // MSB
            Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_D), "D Value after RMPY operation");  // LSB

            Assert.Pass();
        }


        /*

        ND-06029-1EN page 52 (PDF page 65)

         Before division:        After division:
        
        |    AD  | <sr>|        |    A   |   D   |  Z  |
        +--------+-----+        +--------+-------+-----+
        |     22 | 4   |        |   5    |    2  |  0  |   
        |    -22 | 4   |        |  -5    |   -2  |  0  |
        | 378452 | -16 |        | -23653 |    4  |  0  |
        |  32767 |  1  |        |  32767 |    0  |  0  |
        |  32768 |  1  |        |  -     |    -  |  1  |  <= Ingen andre flag blir satt??
        |  65535 |  2  |        | 32762  |    1  |  0  |

        Divide by zero givw Z=1, A and D unchanged
        If division causes overflow, the error flag (Z) is set

        */
        [Test]
        public void ROP_Test_RDIV()
        {

            // RDIV SB (141630)

            short sA = 0;
            short sD = 0;
            short sB = 0;

            #region AD = 22, SR = 4 => A=5,D=2, Z=0

            uint address = (uint)Numeric.ParseIntValue("0600");

            setAD(22);

            regs.currentRegisters.B = 4;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(5), "A Value after RDIV operation");  // A <= Quotient            
            Assert.That(sD, Is.EqualTo(2), "D Value after RDIV operation");  // D <= Remainder 

            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion AD = 22, SR = 4 => A=5,D=2, Z=0

            #region AD = -22, SR = 4 => A=-5,D=-2, Z=0

            address = (ushort)Numeric.ParseIntValue("0600");

            setAD(-22);

            regs.currentRegisters.B = 4;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(-5), "A Value after RDIV operation");  // MSB
            Assert.That(sD, Is.EqualTo(-2), "D Value after RDIV operation");  // LSB
            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion AD = -22, SR = 4 => A=-5,D=-2, Z=0

            #region AD = 378452, SR = -16 => A=-23653,D=4, Z=0

            address = (ushort)Numeric.ParseIntValue("0600");

            setAD(378452);

            sB = -16;
            regs.currentRegisters.B = (ushort)sB;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(-23653), "A Value after RDIV operation");  // MSB
            Assert.That(sD, Is.EqualTo(4), "D Value after RDIV operation");  // LSB
            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion

            #region AD = 32767, SR = 1 => A=32767,D=0, Z=0

            address = (ushort)Numeric.ParseIntValue("0600");

            setAD(32767);

            sB = 1;
            regs.currentRegisters.B = (ushort)sB;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(32767), "A Value after RDIV operation");  // MSB
            Assert.That(sD, Is.EqualTo(0), "D Value after RDIV operation");  // LSB
            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion

            #region AD = 32768, SR = 1 => A=32767,D=0, Z=0

            address = (ushort)Numeric.ParseIntValue("0600");

            setAD(32768);

            sB = 1;
            regs.currentRegisters.B = (ushort)sB;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");

            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(true), "STS.Z Value after RDIV operation");

            #endregion

            /////////////////////////////////////            
            /// Clear Z
            regs.currentRegisters.STS.Z = false;
            /////////////////////////////////////

            #region AD = 65535, SR = 2 => A=32767,D=0, Z=0

            address = (ushort)Numeric.ParseIntValue("0600");

            setAD(65535);

            sB = 2;
            regs.currentRegisters.B = (ushort)sB;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(32767), "A Value after RDIV operation");  // MSB
            Assert.That(sD, Is.EqualTo(1), "D Value after RDIV operation");  // LSB
            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion
            Assert.Pass();
        }

        void setAD(int AD)
        {
            regs.currentRegisters.A = (ushort)((AD >> 16) & 0xFFFF);
            regs.currentRegisters.D = (ushort)(AD & 0xFFFF);
        }

        [Test]
        public void ROP_Test_EXR()
        {

            // EXR SB (140630)



            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.B = 0; //STZ // find a cool opcode

            TestOpCode(address, (ushort)Numeric.ParseIntValue("140630"), "EXR", "EXR SB");

            //Assert.That(regs.currentRegisters.??, Is.EqualTo(??), "A Value after RMPY operation");  

            Assert.Pass();
        }


        [Test]
        public void ROP_Test_MIX3()
        {

            // Multiply index by 3
            //
            // The X register is set equal to the contents of the A register minus one multiplied by three,
            // MIX3



            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = 5;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("143200"), "MIX3", "MIX3");

            //Assert.That(regs.currentRegisters.X, Is.EqualTo((regs.currentRegisters.A-1)*3), "X Value after MIX3 operation");  

            Assert.Pass();
        }

        #endregion Register Operation Instruction (ROP) - EXTENDED

        #region SKIP instructions


        // Comparing a register with zero

        [Test]
        public void SKP_Test_DL_UEQ_O()
        {

            // Test SKIP instruction

            // SKP IF DL UEQ 0 <= Skip if L != 0

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.L = 1;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("142004"), "SKP", "SKP IF DL UEQ 0");

            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 2), "PC Value after SKP operation (should be +2 from original P)");

            Assert.Pass();
        }


        [Test]
        public void SKP_Test_DL_UEQ_O_loop()
        {

            // Test SKIP instruction

            // SKP IF DL UEQ 0 <= Skip if L != 0

            uint address = (uint)Numeric.ParseIntValue("0600");


            foreach (ushort l_val in test_values)
            {
                regs.currentRegisters.L = l_val;
                TestOpCode(address, (ushort)Numeric.ParseIntValue("142004"), "SKP", "SKP IF DL UEQ 0");
                // Assertions are done by comparing with ND-110 microcode cpu
            }

            Assert.Pass();
        }


        [Test]
        public void SKP_Test_DX_GEQ_SB()
        {

            // Test SKIP instruction

            // SKP IF DX GEQ SB <= Skip if X >=B 

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 15;
            regs.currentRegisters.B = 10;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("140437"), "SKP", "SKP IF DX GEQ SB");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 2), "PC Value after SKP operation (should be +2 from original P)");


            ///////////////////////////////////
            // NEGATIVE TEST
            ///////////////////////////////////            

            regs.currentRegisters.X = 5;
            regs.currentRegisters.B = 10;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("140437"), "SKP", "SKP IF DX GEQ SB");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after SKP operation (should be +1 from original P)");



            Assert.Pass();
        }

        [Test]
        public void SKP_Test_DX_GEQ_SB_loop()
        {

            // Test SKIP instruction

            // SKP IF DX GEQ SB <= Skip if X >=B 

            uint address = (uint)Numeric.ParseIntValue("0600");


            foreach (ushort x_val in test_values)
            {

                foreach (ushort b_val in test_values)
                {

                    regs.currentRegisters.X = x_val;
                    regs.currentRegisters.B = b_val;

                    TestOpCode(address, (ushort)Numeric.ParseIntValue("140437"), "SKP", "SKP IF DX GEQ SB");

                    // Assertions are done by comparing with ND-110 microcode cpu
                }
            }

            Assert.Pass();
        }



        // Comparing the arithmetic value of the contents of two registers:

        [Test]
        public void SKP_Test_DX_GRE_SB()
        {

            // Test SKIP instruction
            // SKP IF DX GRE SB <= Skip if X register >= B (*denotes overflow is taken care of)

            regs.currentRegisters.X = 2;
            regs.currentRegisters.B = 1;

            uint address = (uint)Numeric.ParseIntValue("0600");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("141037"), "SKP", "SKP IF DX GRE SB");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 2), "PC Value after SKP operation (should be +2 from original P)");

            Assert.Pass();
        }

        [Test]
        public void SKP_Test_DX_GRE_SB_loop()
        {

            // Test SKIP instruction
            // SKP IF DX GRE SB <= Skip if X register >= B (*denotes overflow is taken care of)

            uint address = (uint)Numeric.ParseIntValue("0600");


            foreach (ushort x_val in test_values)
            {

                foreach (ushort b_val in test_values)
                {

                    regs.currentRegisters.X = x_val;
                    regs.currentRegisters.B = b_val;

                    TestOpCode(address, (ushort)Numeric.ParseIntValue("141037"), "SKP", "SKP IF DX GRE SB");

                    // Assertions are done by comparing with ND-110 microcode cpu
                }
            }

            Assert.Pass();
        }


        // Comparing two magnitude numbers:
        // The magnitude tests are especially useful when comparing the relationship between memory addresses which are represented as magnitude numbers in a computer with more than 32K memory.

        [Test]
        public void SKP_Test_DL_MGRE_ST()
        {

            // Test SKIP instruction (Magnitude greater or equal to)
            // SKP IF DL MGRE ST  <= Skip if L register >= T register 


            uint address = (uint)Numeric.ParseIntValue("0600");


            regs.currentRegisters.L = 3; //2 which is equal to T also works
            regs.currentRegisters.T = 2;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("141464"), "SKP", "SKP IF DL MGRE ST");

            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 2), "PC Value after SKP operation (should be +2 from original P)");

            Assert.Pass();
        }



        [Test]
        public void SKP_Test_DL_MGRE_ST_loop()
        {

            // Test SKIP instruction
            // SKP IF DX GRE SB <= Skip if X register >= B (*denotes overflow is taken care of)

            uint address = (uint)Numeric.ParseIntValue("0600");


            foreach (ushort l_val in test_values)
            {

                foreach (ushort t_val in test_values)
                {

                    regs.currentRegisters.L = l_val;
                    regs.currentRegisters.T = t_val;

                    TestOpCode(address, (ushort)Numeric.ParseIntValue("141464"), "SKP", "SKP IF DL MGRE ST");

                    // Assertions are done by comparing with ND-110 microcode cpu
                }
            }

            Assert.Pass();
        }

        #endregion


        #region Argument Instructions
        [Test]
        public void Argument_Test_SAA()
        {

            // Test Argument instruction

            // Set argument to A register

            // 
            // The contents of the A register will be 177 640 after the execution of this instruction.
            // Bits 8-15 becomes one because of the sign extension:
            //
            // SAA -140 (170640)
            //
            // In an add argument instruction the carry and overflow indicators are set according to the same rules as apply for the ADD instruction.



            uint address = (uint)Numeric.ParseIntValue("0600");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("170640"), "SAA", "SAA -140");

            short short_A = (short)regs.currentRegisters.A;
            ushort ushortA = 0xFFA0;
            short expected_A = (short)ushortA;
            Assert.That(short_A, Is.EqualTo(expected_A), "A Value after Argument operation");   // 0xFFA0 = o177 640

            Assert.Pass();
        }

        [Test]
        public void Argument_Test_AAA()
        {

            // Test Argument instruction

            // Add argument to A register
            // AAA 5 (172405)


            uint address = (uint)Numeric.ParseIntValue("0600");

            #region Fixed arguments

            regs.currentRegisters.A = 1234;
            short result = 1234 + 5;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("172405"), "AAA", "AAA 5");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(result), "A Value after Argument operation");


            regs.currentRegisters.A = 3456;
            result = (short)(regs.currentRegisters.A - 5);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("172773"), "AAA", "AAA -5");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(result), "A Value after Argument operation");



            regs.currentRegisters.A = 7654;
            result = (short)(regs.currentRegisters.A - 120); //120d = 170o
            TestOpCode(address, (ushort)Numeric.ParseIntValue("172610"), "AAA", "AAA -170");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(result), "A Value after Argument operation");



            regs.currentRegisters.A = 0;
            result = (short)(regs.currentRegisters.A - 120); //120d = 170o            

            TestOpCode(address, (ushort)Numeric.ParseIntValue("172610"), "AAA", "AAA -170");


            Assert.That((short)regs.currentRegisters.A, Is.EqualTo(result), "A Value after Argument operation");
            #endregion Fixed arguments


            ushort j = 32767;
            for (ushort i = 0; i < 256; i++)
            {
                ushort opcode = (ushort)Numeric.ParseIntValue("172400"); // AAA

                opcode = (ushort)(opcode | (ushort)i);



                regs.currentRegisters.A = j;


                result = (short)(j + (sbyte)i);


                // Execute
                TestOpCode(address, opcode, "AAA", null);

                // Validate
                short short_A = (short)regs.currentRegisters.A;
                Assert.That(short_A, Is.EqualTo(result), $"A Value after Argument operation, I={i}");

            }


            Assert.Pass();
        }


        [Test]
        public void Argument_Test_SAX()
        {

            // Test Argument instruction

            // Set argument to X register
            // SAX 123 (171523)


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.X = 0xDEAD;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("171523"), "SAX", "SAX 123");
            Assert.That(regs.currentRegisters.X, Is.EqualTo(0x53), "X Value after Argument operation");    // ox53 == oct 123

            Assert.Pass();
        }


        [Test]
        public void Argument_Test_AAX()
        {

            // Test Argument instruction

            // Add argument to X register
            // AAX -25 (173753)


            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("173753"), "AAX", "AAX -25");
            Assert.That(regs.currentRegisters.X, Is.EqualTo(1213), "X Value after Argument operation");   // 1213 = 1234 -o25

            Assert.Pass();
        }

        [Test]
        public void Argument_Test_SAT()
        {

            // Test Argument instruction

            // Set argument to T register
            // SAT -25 (171353)


            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("171127"), "SAT", "SAT 127");

            Assert.That(regs.currentRegisters.T, Is.EqualTo(0x57), "T Value after Argument operation");   // oct 127 = 0x57

            Assert.Pass();
        }

        [Test]
        public void Argument_Test_AAT()
        {

            // Test Argument instruction

            // Add argument to T register
            // AAT 120 (173120)


            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.T = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("173120"), "AAT", "AAT 120"); // d80


            Assert.That(regs.currentRegisters.T, Is.EqualTo(1234 + 80), "T Value after Argument operation");

            Assert.Pass();
        }


        [Test]
        public void Argument_Test_SAB()
        {

            // Test Argument instruction

            // Set argument to B register
            // SAB 121 (170121)


            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.B = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("170121"), "SAB", "SAB 121"); // d81            

            Assert.That(regs.currentRegisters.B, Is.EqualTo(81), "B Value after Argument operation");

            Assert.Pass();
        }


        [Test]
        public void Argument_Test_SAB_neg_26()
        {

            // Test Argument instruction

            // Set argument to B register
            // SAB 121 (170121)


            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.B = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("170352"), "SAB", "SAB -26");


            ushort expected = (ushort)Numeric.ParseIntValue("177752");

            short expected_B = (short)expected;
            short short_B = (short)regs.currentRegisters.B;
            Assert.That(short_B, Is.EqualTo(expected_B), "B Value after Argument operation");

            Assert.Pass();
        }


        [Test]
        public void Argument_Test_AAB()
        {

            // Test Argument instruction

            // Add argument to B register
            // AAB 120 (172120)


            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.B = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("172120"), "AAB", "AAB 120"); // d80


            Assert.That(regs.currentRegisters.B, Is.EqualTo(1234 + 80), "B Value after Argument operation");

            Assert.Pass();
        }
        #endregion Argument Instructions

        #region BOP Instructions
        // Test Operation Instructions


        // BIT SKIP INSTRUCTIONS
        // Four sub-instructions are available to test the setting of the specified bit.

        [Test]
        public void BOP_Test_BSKP_AllStatusRegisters()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            // Test dissasm of all STATUS REGISTER values (dr=0), no testing of actual functionality
            // TODO: Add logic

            TestOpCode(address, (ushort)Numeric.ParseIntValue("175000"), "BSKP ZRO", "BSKP ZRO SSPTM");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175010"), "BSKP ZRO", "BSKP ZRO SSTG");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175020"), "BSKP ZRO", "BSKP ZRO SSK");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175030"), "BSKP ZRO", "BSKP ZRO SSZ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175040"), "BSKP ZRO", "BSKP ZRO SSQ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175050"), "BSKP ZRO", "BSKP ZRO SSO");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175060"), "BSKP ZRO", "BSKP ZRO SSC");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175070"), "BSKP ZRO", "BSKP ZRO SSM");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("175200"), "BSKP ONE", "BSKP ONE SSPTM");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175210"), "BSKP ONE", "BSKP ONE SSTG");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175220"), "BSKP ONE", "BSKP ONE SSK");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175230"), "BSKP ONE", "BSKP ONE SSZ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175240"), "BSKP ONE", "BSKP ONE SSQ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175250"), "BSKP ONE", "BSKP ONE SSO");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175260"), "BSKP ONE", "BSKP ONE SSC");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175270"), "BSKP ONE", "BSKP ONE SSM");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("175400"), "BSKP BCM", "BSKP BCM SSPTM");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175410"), "BSKP BCM", "BSKP BCM SSTG");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175420"), "BSKP BCM", "BSKP BCM SSK");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175430"), "BSKP BCM", "BSKP BCM SSZ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175440"), "BSKP BCM", "BSKP BCM SSQ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175450"), "BSKP BCM", "BSKP BCM SSO");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175460"), "BSKP BCM", "BSKP BCM SSC");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175470"), "BSKP BCM", "BSKP BCM SSM");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("175600"), "BSKP BAC", "BSKP BAC SSPTM");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175610"), "BSKP BAC", "BSKP BAC SSTG");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175620"), "BSKP BAC", "BSKP BAC SSK");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175630"), "BSKP BAC", "BSKP BAC SSZ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175640"), "BSKP BAC", "BSKP BAC SSQ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175650"), "BSKP BAC", "BSKP BAC SSO");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175660"), "BSKP BAC", "BSKP BAC SSC");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175670"), "BSKP BAC", "BSKP BAC SSM");

            Assert.Pass();
        }


        [Test]
        public void BOP_Test_BSKP_ZERO()
        {

            // Skip next instruction if the carry indicator is clear.
            // BSKP ZRO SSC (175060)


            uint address = (uint)Numeric.ParseIntValue("0600");

            // This one will NOT SKIP
            regs.currentRegisters.STS.C = true;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175060"), "BSKP ZRO", "BSKP ZRO SSC");


            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "P Value after Argument operation 1");


            // This one will SKIP
            regs.currentRegisters.STS.C = false;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175060"), "BSKP ZRO", "BSKP ZRO SSC");



            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 2), "P Value after Argument operation 2");

            Assert.Pass();
        }

        [Test]
        public void BOP_Test_BSKP_ONE()
        {

            // Skip next instruction if the carry indicator is set.
            // BSKP ONE SSC (175260)

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.STS.C = false;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175260"), "BSKP ONE", "BSKP ONE SSC");


            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "P Value after BOP operation");

            Assert.Pass();
        }


        [Test]
        public void BOP_Test_Example3()
        {
            // Page 3-55, chapter 3.2.2.6.3
            // Complement the sign bit in the T register (complement a floating point number).
            // BSET BCM 170 DT

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            foreach (ushort t_val in test_values)
            {
                Console.WriteLine($"Testing with T={t_val:X4}");
                regs.currentRegisters.T = t_val;
                ushort expected = 0;

                if ((regs.currentRegisters.T & 1 << 15) != 0)
                {
                    expected = ((ushort)(regs.currentRegisters.T & ~0x8000));
                }
                else
                {
                    expected = ((ushort)(regs.currentRegisters.T | 0x8000));
                }

                TestOpCode(address, (ushort)Numeric.ParseIntValue("174576"), "BSET BCM", "BSET BCM 170 DT");

                Assert.That(regs.currentRegisters.T, Is.EqualTo(expected), "T Value after BOP operation");
            }

            Assert.Pass();
        }

        [Test]
        public void BOP_Test_Example4()
        {
            // Page 3-55, chapter 3.2.2.6.3
            // Set bit 6 in the X register to one.
            // BSET ONE 60 DX

            uint address = (uint)Numeric.ParseIntValue("0600");

            foreach (ushort x_val in test_values)
            {
                regs.currentRegisters.X = x_val;
                ushort expected = (ushort)(regs.currentRegisters.X | 1 << 6);

                TestOpCode(address, (ushort)Numeric.ParseIntValue("174267"), "BSET ONE", "BSET ONE 60 DX");

                Assert.That(regs.currentRegisters.X, Is.EqualTo(expected), "X Value after BOP operation");
            }
            Assert.Pass();
        }


        [Test]
        public void BOP_Test_Example5()
        {
            // Page 3-55, chapter 3.2.2.6.3
            // Copy A register bit 14 into X register bit 13.

            // BLDA 160 DA % K <- A bit 14
            // BSET BAC 150 DX % X bit 13 <— K

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = 1 << 14;
            regs.currentRegisters.X = 0;
            regs.currentRegisters.STS.K = false;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("176765"), "BLDA", "BLDA 160 DA");


            Assert.That(regs.currentRegisters.STS.K, Is.EqualTo((regs.currentRegisters.A & 1 << 14) != 0), "STS.K Value after BOP operation 1");

            TestOpCode(address + 1, (ushort)Numeric.ParseIntValue("174757"), "BSET BAC", "BSET BAC 150 DX");


            Assert.That(regs.currentRegisters.X, Is.EqualTo(1 << 13), "X Value after BOP operation 2");

            Assert.Pass();
        }

        #endregion BOP Instructions

        #region System Control Instruction
        [Test]
        public void System_Monitor_Call()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            // Test different Monitor "number" values
            // no testing of actual functionality


            TestOpCode(address, (ushort)Numeric.ParseIntValue("153010"), "MON", "MON 10");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153127"), "MON", "MON 127");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153377"), "MON", "MON 377");


            Assert.Pass();
        }

        #endregion System Control Instruction


        #region Register Block Instructions

        [Test]
        public void RegisterBlockInstruction_SRB()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            // Let the contents of the X register be 042562, then the instruction
            // SRB 140
            // stores the contents of the register block on program level 12 into the memory addresses 042562, 042563, ..., 042571.


            ushort save_addr = (ushort)Numeric.ParseIntValue("042562"); ;
            regs.currentRegisters.X = save_addr;


            //regs.generalRegisters[12].X = 0xBEEF;
            //regs.generalRegisters[12].B = 0xDEAD;

            regs.currentRegisters.A = 1;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153542"), "IRW", "IRW 140 DP"); // Write 1 to P


            regs.currentRegisters.A = 2;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153547"), "IRW", "IRW 140 DX"); // Write 2 to X

            regs.currentRegisters.A = 3;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153546"), "IRW", "IRW 140 DT"); // Write 3 to T


            regs.currentRegisters.A = 4;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153545"), "IRW", "IRW 140 DA"); // Write 4 to A


            regs.currentRegisters.A = 5;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153541"), "IRW", "IRW 140 DD"); // Write 5 to D


            regs.currentRegisters.A = 6;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153544"), "IRW", "IRW 140 DL"); // Write 6 to L

            //// sts =7

            regs.currentRegisters.A = 8;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153543"), "IRW", "IRW 140 DB"); // Write 8 to B


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152542"), "SRB", "SRB 140");

            var x = cpu.ReadVirtualMemory((uint)save_addr + 1, CpuND100.PageTable.AlternativePageTable);
            Assert.That(x, Is.EqualTo(regs.generalRegisters[12].X), "saved X Value after SRB operation");
            Assert.That(ComparePhysicalMemory((uint)save_addr + 1), Is.True, "X value in mem");

            var b = cpu.ReadVirtualMemory((uint)save_addr + 7, CpuND100.PageTable.AlternativePageTable);
            Assert.That(b, Is.EqualTo(regs.generalRegisters[12].B), "saved B Value after SRB operation");
            Assert.That(ComparePhysicalMemory((uint)save_addr + 7), Is.True, "B value in mem");

            Assert.Pass();
        }

        [Test]
        public void RegisterBlockInstruction_LRB_12()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            // Let the contents of the X register be 042562, then the instruction
            // LRB 140
            // loads the contents to the register block from program level 12 into the memory addresses 042562, 042563, ..., 042571.


            ushort save_addr = (ushort)Numeric.ParseIntValue("042562"); ;

            regs.currentRegisters.X = save_addr;
            ushort x = 0xBEAF;
            ushort b = 0xDEED;

            WriteMemory((uint)(save_addr + 1), x, CpuND100.PageTable.StandardPageTable);
            WriteMemory((uint)(save_addr + 7), b, CpuND100.PageTable.StandardPageTable);

            regs.generalRegisters[12].X = 0;
            regs.generalRegisters[12].B = 0;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152740"), "LRB", "LRB 140");


            Assert.That(regs.generalRegisters[12].X, Is.EqualTo(x), "register X Value after LBR operation");
            Assert.That(regs.generalRegisters[12].B, Is.EqualTo(b), "register B Value after LBR operation");

            Assert.Pass();
        }


        [Test]
        public void RegisterBlockInstruction_LRB_0()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            // Let the contents of the X register be 042562, then the instruction
            //      LRB 0
            // loads the register block of program level ZERO (the level field of 152600 is 0) from the
            // memory addresses 042562, 042563, ..., 042571.
            //
            // FIXED 2026-07-20 (was a TEST bug, not a CPU bug): the two asserts below used to read
            // regs.generalRegisters[12] - copy-pasted from RegisterBlockInstruction_LRB_12 - while the
            // opcode executed here is LRB 0. Level 12's block is of course untouched by an LRB 0, so the
            // test demanded 0xBEAF from a register that had to stay 0. The RASK microcode oracle agrees
            // with RetroCore on this instruction (TestOpCode's SyncStepRemoteCpu compares registers AND
            // the memory trace and passes); only the assertion target was wrong.
            //
            // The fixture runs at PIL 0, so level 0 IS the current level. Two consequences, both per the
            // manual (ND-06.014 §3.3.2, "If the current program level is specified, the P register is not
            // affected"): P is NOT loaded from 042562, and generalRegisters[0] is the very same block as
            // currentRegisters (Registers.cs:1221 maps currentRegisters = generalRegisters[0] at reset).

            ushort save_addr = (ushort)Numeric.ParseIntValue("042562"); ;

            regs.currentRegisters.X = save_addr;
            ushort x = 0xBEAF;
            ushort b = 0xDEED;

            WriteMemory((uint)(save_addr + 1), x, CpuND100.PageTable.StandardPageTable);
            WriteMemory((uint)(save_addr + 7), b, CpuND100.PageTable.StandardPageTable);

            // NOTE: only B is pre-cleared. X must NOT be, because at PIL 0 generalRegisters[0].X IS
            // currentRegisters.X - the address the instruction loads FROM.
            regs.generalRegisters[0].B = 0;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152600"), "LRB", "LRB 0");


            Assert.That(regs.generalRegisters[0].X, Is.EqualTo(x), "register X Value after LBR operation");
            Assert.That(regs.generalRegisters[0].B, Is.EqualTo(b), "register B Value after LBR operation");

            Assert.Pass();
        }


        #endregion Register Block Instructions

        #region Inter-Level Register Instructions

        [Test]
        public void RegisterInstruction_IRR()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            // The instruction
            //
            //      IRR 160 DP
            //
            // will copy the contents of the program counter on program level 14 into the A register on the current program level.

            regs.generalRegisters[14].P = 0xFAD; // set dummy data

            regs.currentRegisters.A = 0xDEAD;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153562"), "IRW", "IRW 160 DP");
            Assert.That(regs.generalRegisters[14].P, Is.EqualTo(0xDEAD), "P level 14  Value after IRW operation");


            regs.currentRegisters.A = 0x00;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("153762"), "IRR", "IRR 160 DP");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xDEAD), "A Value after IRR operation");

            Assert.Pass();
        }

        [Test]
        public void RegisterInstruction_IRR_30_DT()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            // The instruction
            //
            //      IRR 30 DT
            //
            // will copy the contents of the T register on level 3 into the A register on the current program level.



            regs.generalRegisters[3].T = 0xFAD;

            regs.currentRegisters.A = 0xDEAD;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153436"), "IRW", "IRW 30 DT");

            regs.currentRegisters.A = 0x00;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("153636"), "IRR", "IRR 30 DT");


            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xDEAD), "A Value after IRR operation");

            Assert.Pass();
        }


        [Test]
        public void RegisterInstruction_IRR_10_DP()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            // The instruction
            //
            //      IRR 10 DP
            //
            // will copy the contents of the program counter (P) on program level 1 into the A register on the current program level.


            regs.generalRegisters[1].P = 0xFAD;

            regs.currentRegisters.A = 0xDEAD;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153412"), "IRW", "IRW 10 DP");

            regs.currentRegisters.A = 0x00;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153612"), "IRR", "IRR 10 DP");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xDEAD), "A Value after IRR operation");

            Assert.Pass();
        }



        [Test]
        public void RegisterInstruction_IRW()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");

            // The instruction
            //
            //      IRW 110
            //
            // will copy the bits 0-7 of the A register on the current program level into the status register on program level 9.


            regs.currentRegisters.A = 0x7f58;
            regs.generalRegisters[9].STS.WriteBits(0); // clear STS bits on level 9            


            TestOpCode(address, (ushort)Numeric.ParseIntValue("153510"), "IRW", "IRW 110");
            byte sts = regs.generalRegisters[9].STS.ReadBits();

            Assert.That(sts, Is.EqualTo(0x58), "STS value (on level 9) after IRW operation");

            Assert.Pass();
        }

        #endregion Inter-Level Register Instructions

        #region Physical Memory Read/write

        [Test]
        public void PhysicalMemory_LDATX_2()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");

            //// Write the Effective Address (0x500) to memory 0x1_1111;
            //regs.currentRegisters.T = 0x500;
            //regs.currentRegisters.A = 0x1;
            //regs.currentRegisters.D = 0x1111;

            //TestOpCode(address, (ushort)Numeric.ParseIntValue("150417"), "DEPO", "DEPO");




            uint phy = 0x1_1111 + 2;
            WriteMemory(phy, test_value); // Write test data to memory            
            Assert.That(ComparePhysicalMemory(phy), Is.True);

            regs.currentRegisters.T = 01; // Segment
            regs.currentRegisters.X = 0x1111; //  offset

            TestOpCode(address, (ushort)Numeric.ParseIntValue("143320"), "LDATX", "LDATX 2");


            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A = test value");

            Assert.Pass();
        }


        [Test]
        public void PhysicalMemory_LDXTX_3()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.X = 0xDAF; // Random value

            uint phy = 0x1_1111 + 3;
            WriteMemory(phy, test_value); // Write test data to memory
            Assert.That(ComparePhysicalMemory(phy), Is.True);


            regs.currentRegisters.T = 01; // Segment
            regs.currentRegisters.X = 0x1111; //  offset

            TestOpCode(address, (ushort)Numeric.ParseIntValue("143331"), "LDXTX", "LDXTX 3");


            Assert.That(regs.currentRegisters.X, Is.EqualTo(test_value), "X = test value");

            Assert.Pass();

        }

        [Test]
        public void PhysicalMemory_LDDTX_4()
        {
            // Load double word

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = 0xDAF; // Random value
            regs.currentRegisters.D = 0xDAF; // Random value

            uint phy = 0x1_1111 + 4;
            WriteMemory(phy, test_value); // Write test data to memory
            WriteMemory(phy + 1, 0xDEAD); // Write test data to memory

            Assert.That(ComparePhysicalMemory(phy, test_value), Is.True);
            Assert.That(ComparePhysicalMemory(phy + 1, 0xDEAD), Is.True);



            regs.currentRegisters.T = 01; // Segment
            regs.currentRegisters.X = 0x1111; //  offset

            TestOpCode(address, (ushort)Numeric.ParseIntValue("143342"), "LDDTX", "LDDTX 4");


            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A = test value");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(0xDEAD), "D = test value");

            Assert.Pass();
        }

        [Test]
        public void PhysicalMemory_LDBTX_2()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.B = 0xDAF; // Random value

            uint phy = 0x1_1111 + 2;

            foreach (ushort test_val in test_values)
            {
                ushort memval = test_val;


                WriteMemory(phy, memval); // address to be used for memory read. times 2. Then Ored with 0177000
                Assert.That(ComparePhysicalMemory(phy), Is.True);


                memval = (ushort)(memval << 1);


                ushort expected = (ushort)(memval | 0xFE00);


                regs.currentRegisters.T = 01; // Segment
                regs.currentRegisters.X = 0x1111; //  offset

                TestOpCode(address, (ushort)Numeric.ParseIntValue("143323"), "LDBTX", "LDBTX 2");


                Assert.That(regs.currentRegisters.B, Is.EqualTo(expected), "B = test value");
            }

            Assert.Pass();
        }



        [Test]
        public void PhysicalMemory_STATX_2()
        {
            // STORE A REGISTER


            uint address = (uint)Numeric.ParseIntValue("0600");

            foreach (ushort test_val in test_values)
            {

                regs.currentRegisters.A = test_val;


                uint phy = 0x1_1111 + 2;
                WriteMemory(phy, 0x123); // Write test data to memory            

                Assert.That(ComparePhysicalMemory(phy, 0x123), Is.True);



                regs.currentRegisters.T = 01; // Segment
                regs.currentRegisters.X = 0x1111; //  offset

                TestOpCode(address, (ushort)Numeric.ParseIntValue("143324"), "STATX", "STATX 2");

                Assert.That(ComparePhysicalMemory(phy, test_val), Is.True);
            }

            Assert.Pass();
        }



        [Test]
        public void PhysicalMemory_STZTX_2()
        {
            // STORE A REGISTER


            uint address = (uint)Numeric.ParseIntValue("0600");


            regs.currentRegisters.A = 0xDEAD;


            uint phy = 0x1_1111 + 2;
            WriteMemory(phy, 0x123); // Write test data to memory            

            ushort memval = (ushort)cpu.ReadPhysicalMemory(phy); // Read test data from memory            
            Assert.That(memval, Is.Not.EqualTo(0), "memval should be NOT zero");

            Assert.That(ComparePhysicalMemory(phy), Is.True);



            regs.currentRegisters.T = 01; // Segment
            regs.currentRegisters.X = 0x1111; //  offset

            TestOpCode(address, (ushort)Numeric.ParseIntValue("143325"), "STZTX", "STZTX 2");


            Assert.That(ComparePhysicalMemory(phy), Is.True);

            memval = (ushort)cpu.ReadPhysicalMemory(phy); // Read test data from memory            

            Assert.That(memval, Is.EqualTo(0), "memval should be zero");

            Assert.That(ComparePhysicalMemory(phy), Is.True);

            Assert.Pass();
        }



        [Test]
        public void PhysicalMemory_STDTX_2()
        {
            // Load double word

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = test_value; // Random value
            regs.currentRegisters.D = 0xDEAD; // Random value

            uint phy = 0x1_1111 + 2;
            WriteMemory(phy, 0xDAF); // Write dummy data to memory
            WriteMemory(phy + 1, 0xDAF); // Write dummy data to memory

            Assert.That(ComparePhysicalMemory(phy), Is.True);
            Assert.That(ComparePhysicalMemory(phy + 1), Is.True);



            regs.currentRegisters.T = 01; // Segment
            regs.currentRegisters.X = 0x1111; //  offset

            TestOpCode(address, (ushort)Numeric.ParseIntValue("143326"), "STDTX", "STDTX 2");



            Assert.That(ComparePhysicalMemory(phy, test_value), Is.True);
            Assert.That(ComparePhysicalMemory(phy + 1, 0xDEAD), Is.True);


            Assert.Pass();
        }





        #endregion Physical Memory Read/write

        #region Accumulator TransferInstructions
        [Test]
        public void TRA_TestALL()
        {
            // TRA transfer to A register
            //
            // FIXED 2026-07-20 (was a TEST bug, not a CPU bug): every P assertion in this test used to
            // read `Is.EqualTo(address)` with the message "PC Value after Execute (it shouldnt change)".
            // TRA is an ordinary one-word instruction - it has no skip return and no P manipulation, so
            // P MUST come out as address+1. In the RASK microcode the whole 1500XX family enters at TRA1
            // (CS 000647-000652, ND-110-RASK.LISTING.TXT:1965-1974) and every vectored TRA routine ends
            // in CONT / TRAX (CS 000651, :1968-1970), i.e. a normal instruction termination - nothing
            // rewinds P. The live oracle agrees: TestOpCode's SyncStepRemoteCpu compares P local vs
            // remote and passes with BOTH at 0601 for a TRA at 0600. So the expectation was simply
            // wrong; the assertions now demand address+1.


            ushort expected_res = 0;
            uint address = (uint)Numeric.ParseIntValue("0600");

            // PANS
            regs.currentRegisters.A = 0xDEAD;
            regs.PANS = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150000"), "TRA", "TRA PANS");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PANS operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            // STS (combination of bits)
            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.STS.WriteBits(0xF5);
            regs.IONI = false;
            regs.PONI = false;
            regs.SEXI = false;
            regs.N100 = true;
            regs.PIL = 15;

            int expected_value = 0xF5 | 1 << 12 | 0xF << 8;
            //regs.STS = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150001"), "TRA", "TRA STS");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "A Value after TRA STS operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");


            // OPR
            regs.currentRegisters.A = 0xDEAD;
            regs.OPR = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150002"), "TRA", "TRA OPR");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA OPR operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            // PGS
            regs.currentRegisters.A = 0xDEAD;
            regs.PGS = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150003"), "TRA", "TRA PGS");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PGS operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            // PVL
            regs.currentRegisters.A = 0xDEAD;
            regs.PVL = 15;
            // IRR bit mask explained in "ND-06026-1-EN ND-110 Functional Description.pdf" 
            // MAC "IRR 170 DP" => 153772
            expected_value = regs.PVL << 3 | Numeric.ParseIntValue("153772"); // IRR (PVL) DP  =>  IRR 17 DP  // 153772  


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150004"), "TRA", "TRA PVL");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "A Value after TRA PVL operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            // IIC  - IIC is calculated. 
            // TODO: Put in a test that works
            //regs.currentRegisters.A = 0xDEAD;
            //regs.IIC = test_value;
            //TestOpCode(address, (ushort)Numeric.ParseIntValue("150005"), "TRA", "TRA IIC");

            //Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA IIC operation");


            // PID
            regs.currentRegisters.A = 0xDEAD;
            regs.PID = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150006"), "TRA", "TRA PID");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PID operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            // PIE
            regs.currentRegisters.A = 0xDEAD;
            regs.PIE = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150007"), "TRA", "TRA PIE");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PIE operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            // CSR
            regs.currentRegisters.A = 0xDEAD;
            regs.CSR = test_value;
            expected_res = 1 << 2 | 1 << 3; // Always report Cache Status = disabled | Cache Cleared
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150010"), "TRA", "TRA CSR");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after TRA CSR operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            //ACTL
            regs.currentRegisters.A = 0xDEAD;
            //regs.ACTL = test_value; cannot set ACTL, its a function of PIL (1<<PIL)
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150011"), "TRA", "TRA ACTL");  // ACTIVE LEVEL ??

            Assert.That(regs.currentRegisters.A, Is.EqualTo(1 << regs.PIL), "A Value after TRA ACTL operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");


            // ALD
            regs.currentRegisters.A = 0xDEAD;
            regs.ALD = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150012"), "TRA", "TRA ALD");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA ALD operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            // PES
            regs.currentRegisters.A = 0xDEAD;
            regs.ClearPES();
            regs.SetPES(test_value);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150013"), "TRA", "TRA PES");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PES operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");


            //PGC
            expected_res = 0b10_01_1111_0_11; // pt=2, apt=1,level=15,mms1,ring=3
            regs.currentRegisters.A = 0xDEAD;
            regs.PCR[11] = expected_res;
            regs.currentRegisters.A = 11 << 3;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150014"), "TRA", "TRA PGC"); // PAGING CONTROL

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after TRA PGC operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            //PEA
            regs.currentRegisters.A = 0xDEAD;
            regs.ClearPEA();
            regs.SetPEA(test_value);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150015"), "TRA", "TRA PEA");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PEA operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            regs.SetPEA(test_value);
            regs.SetPEA(0xDEAD); // Try to Update, value should be locked
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150015"), "TRA", "TRA PEA");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PEA operation (#2)");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute (TRA advances P by one)");

            //CS - ND 110 - not supported
            //regs.currentRegisters.A = 0xDEAD;
            //regs.CS = test_value;
            //TestOpCode(address, (ushort)Numeric.ParseIntValue("150016"), "TRA", "TRA CS"); // Control store

            //Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA CS operation");


            Assert.Pass();
        }

        [Test]
        public void TRR_TestALL()
        {


            // TRR Transfer from A register
            ushort expected_res = 0;
            uint address = (uint)Numeric.ParseIntValue("0600");

            // TRR Transfer from A register

            regs.currentRegisters.A = test_value;
            regs.LMP = 0xDEAD;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150102"), "TRR", "TRR LMP");


            Assert.That(regs.LMP, Is.EqualTo(test_value), "LMP Value after TRR LMP operation");

            // TRR Transfer from A register
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150003"), "TRA", "TRA PGS"); // =PSR (ND100 Documentation says "PSR=Paging Status Register", ND110 says "PGS=Paging Status")




            // TRR Transfer from A register to PCR (on the given level). This has been tested in SIII
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150103"), "TRR", "TRR PCR");


            // TRR PANC
            regs.currentRegisters.A = test_value;
            regs.PANC = 0xDEAD;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150100"), "TRR", "TRR PANC");

            Assert.That(regs.PANC, Is.EqualTo(test_value), "A Value after TRR PANC operation");

            Assert.Pass();
        }



        [Test]
        public void MaskedClearAndSet_TestALL()
        {
            // MCL Masked clear 
            // MST Masked set

            ushort expected_res = 0;
            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = 0x3A12;
            regs.PIE = 0xA123;
            expected_res = (ushort)(regs.PIE & (ushort)~regs.currentRegisters.A);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150207"), "MCL", "MCL PIE");

            Assert.That(regs.PIE, Is.EqualTo(expected_res), "PIE Value after MCL operation");

            Assert.Pass();

        }


        [Test]
        public void AccumulatorTransferInstructions_Example1()
        {
            // From page 118 in ND110 Instruction Set

            // Clear the carry flag (bit 6) in the Status (STS) register


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = (ushort)Numeric.ParseIntValue("0100");
            regs.currentRegisters.STS.C = true;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150201"), "MCL", "MCL STS");


            Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(false), "STS.C Value after MCL operation");

            Assert.Pass();
        }


        [Test]
        public void AccumulatorTransferInstructions_Example2()
        {
            // From page 118 in ND110 Instruction Set

            // Set bits 5 and 6 in the priority enable register PIE


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = (ushort)Numeric.ParseIntValue("0140");
            regs.PIE = 0;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150307"), "MST", "MST PIE");


            Assert.That(regs.PIE, Is.EqualTo(0b01100000), "PIE Value after MST operation");

            Assert.Pass();
        }

        [Test]
        public void AccumulatorTransferInstructions_Example3()
        {
            // From page 119 in ND110 Instruction Set

            // Copy the contents of the automatic load descriptor into the A register


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = 123; // random value in A
            regs.ALD = 0xA370;  // TODO: Maybe find a way to set ALD remote ?

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150012"), "TRA", "TRA ALD");


            Assert.That(regs.ALD, Is.EqualTo(0xA370), "A Value after TRA operation");

            Assert.Pass();
        }

        [Test]
        public void AccumulatorTransferInstructions_Example4()
        {
            // From page 119 in ND110 Instruction Set

            // Transfer the A register contents into the priority interrupt detect register (PID)


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = test_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150106"), "TRR", "TRR PID");


            Assert.That(regs.PID, Is.EqualTo(test_value), "PID Value after TRR operation");

            Assert.Pass();
        }

        #endregion Accumulator TransferInstructions

        #region Physical Memory Control Instructions


        [Test]
        public void MEM_Test_DEPO_EXAM()
        {
            // Deposit - Store the contents in the T register in the physical address memory location pointed to by the A and D register


            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.T = test_value;

            regs.currentRegisters.A = 0x1;
            regs.currentRegisters.D = 0x1111;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150417"), "DEPO", "DEPO");


            // EXAM - Load the contents into the T register from the physical address memory location pointed to by the A and D register


            regs.currentRegisters.T = 0;

            regs.currentRegisters.A = 0x1;
            regs.currentRegisters.D = 0x1111;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150416"), "EXAM", "EXAM");

            Assert.That(regs.currentRegisters.T, Is.EqualTo(test_value), "T Value after EXAM operation");

            Assert.Pass();
        }


        [Test]
        public void MEM_Test_LWCS()
        {
            // LWCS


            uint address = (uint)Numeric.ParseIntValue("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("143500"), "LWCS", "LWCS");

            //Assert.That(regs.currentRegisters.regs.T  , Is.EqualTo(test_value), "T Value after EXAM operation");  

            Assert.Pass();
        }

        #endregion Physical Memory Control Instructions


        #region Decimal Instructions
        public void DecimalInstructions_Test_All_OpCodes()
        {

            // Test the code dissasemble, not the functionaliet

            uint address = (uint)Numeric.ParseIntValue("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140120"), "ADDD", "ADDD");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140121"), "SUBD", "SUBD");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140122"), "COMD", "COMD");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140124"), "PACK", "PACK");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140125"), "UPACK", "UPACK");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140126"), "SHDE", "SHDE");

            //Assert.That(regs.currentRegisters.regs.T  , Is.EqualTo(test_value), "T Value after EXAM operation");  

            Assert.Pass();
        }
        #endregion Decimal Instructions

        #region Stack Handling Instructions

        // Stack Handling Instructions 3.4.2
        // INSTRUCTIONS IN THE « COMMERCIAL EXTENDED» (CE) OPTION 3.4 (Maybe delay to later!)

        public void StackHandling_Test_All_OpCodes()
        {

            // Test the code dissasemble, not the functionaliet

            uint address = (uint)Numeric.ParseIntValue("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140134"), "INIT", "INIT");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140135"), "ENTR", "ENTR");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140136"), "LEAVE", "LEAVE");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140137"), "ELEAV", "ELEAV");

            //Assert.That(regs.currentRegisters.regs.T  , Is.EqualTo(test_value), "T Value after EXAM operation");  

            Assert.Pass();
        }

        #endregion Stack Handling Instructions - CE option

        #region Sequencing instructions
        [Test]
        public void JAP()
        {
            uint address = (ushort)Numeric.ParseIntValue("051006");
            uint expected_address = address + 2;


            #region Jump
            // JAP - Jump if A register is positive or zero, A bit 15 = 0.

            regs.currentRegisters.A = 0x123;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("130002"), "JAP", "JAP 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAP #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // JAP - Jump if A register is positive or zero, A bit 15 = 0.

            regs.currentRegisters.A = 0xFFFE;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("130002"), "JAP", "JAP 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAP #1");

            #endregion NoJump

            Assert.Pass();
        }

        [Test]
        public void JAN()
        {
            uint address = (ushort)Numeric.ParseIntValue("051006");
            uint expected_address = address + 2;


            #region Jump
            // Jump if A register is negative, A bit 15 = 1.
            regs.currentRegisters.A = 0xFFFE;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("130402"), "JAN", "JAN 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAN #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // Jump if A register is negative, A bit 15 = 1.
            regs.currentRegisters.A = 123;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("130402"), "JAN", "JAN 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAN #2");
            #endregion NoJump

            Assert.Pass();
        }


        [Test]
        public void JAZ()
        {
            uint address = (ushort)Numeric.ParseIntValue("051006");
            uint expected_address = address + 2;


            #region Jump
            // Jump if A register is zero.
            regs.currentRegisters.A = 0;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("131002"), "JAZ", "JAZ 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAZ #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;

            // Jump if A register is zero.
            regs.currentRegisters.A = 123;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("131002"), "JAZ", "JAZ 2");


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAZ #2");
            #endregion NoJump

            Assert.Pass();
        }

        [Test]
        public void JAF()
        {
            uint address = (ushort)Numeric.ParseIntValue("051006");
            uint expected_address = address + 2;


            #region Jump
            // Jump if A register is filled (not zero).

            regs.currentRegisters.A = 123;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("131402"), "JAF", "JAF 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAF #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // Jump if A register is filled (not zero).

            regs.currentRegisters.A = 0;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("131402"), "JAF", "JAF 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAF #2");
            #endregion NoJump

            Assert.Pass();
        }

        [Test]
        public void JXN()
        {
            uint address = (ushort)Numeric.ParseIntValue("051006");
            uint expected_address = address + 2;


            #region Jump
            // JXN - Jump if X register is negative. X bit 15 = 1.


            regs.currentRegisters.X = 0xFFFE; // Negative number, expect jump
            TestOpCode(address, (ushort)Numeric.ParseIntValue("133402"), "JXN", "JXN 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAF #1");
            #endregion Jump


            #region NoJump

            expected_address = address + 1;
            // JXN - Jump if X register is negative. X bit 15 = 1.
            regs.currentRegisters.X = 0x77; // Positive number, no jump
            TestOpCode(address, (ushort)Numeric.ParseIntValue("133402"), "JXN", "JXN 2");


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAF #2");
            #endregion NoJump

            Assert.Pass();
        }



        [Test]
        public void JXZ()
        {
            uint address = (ushort)Numeric.ParseIntValue("051006");
            uint expected_address = address + 2;


            #region Jump
            // JXZ - Jump if X register is zero.
            regs.currentRegisters.X = 0;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("133002"), "JXZ", "JXZ 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JXZ #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // JXZ - Jump if X register is zero.

            regs.currentRegisters.X = 0x77; // Positive number, no jump
            TestOpCode(address, (ushort)Numeric.ParseIntValue("133002"), "JXZ", "JXZ 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JXZ #2");
            #endregion NoJump

            Assert.Pass();
        }


        [Test]
        public void JPC()
        {
            uint address = (ushort)Numeric.ParseIntValue("051006");
            uint expected_address = address + 2;


            #region Jump
            // JPC - Count and jump if X register is positive or zero.

            regs.currentRegisters.X = 0;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132002"), "JPC", "JPC 2");
            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #1");
            #endregion Jump

            #region Jump, after counting from -1 to 0
            // JPC - Count and jump if X register is positive or zero.

            regs.currentRegisters.X = 0xFFFF; // -1 , 
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132002"), "JPC", "JPC 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // JPC - Count and jump if X register is positive or zero.

            regs.currentRegisters.X = 0xFFFE; // huge negative, no jump
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132002"), "JPC", "JPC 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #2");
            #endregion NoJump

            Assert.Pass();
        }

        [Test]
        public void JNC()
        {
            uint address = (ushort)Numeric.ParseIntValue("051006");
            uint expected_address = address + 2;


            #region Jump
            // JPC - Count and jump if X register is positive or zero.
            // 
            regs.currentRegisters.X = 0xFFFA;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132402"), "JNC", "JNC 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #1");
            #endregion Jump

            #region Jump, after counting from +1 from 32767
            // JPC - Count and jump if X register is positive or zero.


            regs.currentRegisters.X = 32767;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132402"), "JNC", "JNC 2");
            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #1");

            #endregion Jump


            #region NoJump
            expected_address = address + 1;


            // JPC - Count and jump if X register is positive or zero.
            regs.currentRegisters.X = 0; // 
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132402"), "JNC", "JNC 2");

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #2");
            #endregion NoJump

            Assert.Pass();
        }

        #endregion Sequencing instructions

        #region Arithmetical and Logical Instructions

        /*
            All of FPP instructions are in the Floating Point test suite
            FAD Floating Point Add
            FSB Floating Point Subtract
            FMU Floating Point Multiply
            FDV Floating Point Divide -
            NLZ Convert Integer to Floating Point
            DNZ Convert Floating Point to Integer
        */

        [Test]
        public void TestAllArithmeticalAndLogicalInstructions()
        {
            //  Just test opcode and dissasm, not executing and testing output
            uint address = (uint)Numeric.ParseIntValue("0600");

            WriteMemory(address - 64, 0x1234); //-64d = -0100 (oct)
            regs.currentRegisters.A = 0x2346;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("060300"), "ADD", "ADD *-100");
            Console.WriteLine($"A is {regs.currentRegisters.A:X4}");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("064300"), "SUB", "SUB *-100");
            Console.WriteLine($"A is {regs.currentRegisters.A:X4}");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("070300"), "AND", "AND *-100");
            Console.WriteLine($"A is {regs.currentRegisters.A:X4}");


            WriteMemory(address + 5, 0x8000);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("074005"), "ORA", "ORA *5");
            Console.WriteLine($"A is {regs.currentRegisters.A:X4}");

            WriteMemory(address + 1, 27);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("120001"), "MPY", "MPY *1");  //TODO: MPY fails in ND-110..
            Console.WriteLine($"A is {regs.currentRegisters.A:X4}");

        }



        [Test]
        public void ADD_test()
        {

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value + value);

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = initial_value;

            WriteMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("060001"), "ADD", "ADD *1");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after ADD operation");

            Assert.Pass();
        }


        [Test]
        public void SUB_test()
        {

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value - value);

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.STS.C = false;
            regs.currentRegisters.A = initial_value;

            WriteMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("064001"), "SUB", "SUB *1");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after SUB operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute"); // Skip if error ??
            Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(true), "STS.C Value after SUB operation");
            Assert.Pass();
        }

        [Test]
        public void SUB_test_loop()
        {
            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);

                foreach (ushort initial_value in test_values)
                {

                    foreach (ushort value in test_values)
                    {
                        ushort expected_res = (ushort)(initial_value - value);

                        uint address = (uint)Numeric.ParseIntValue("0600");

                        regs.currentRegisters.STS.C = carryval;
                        regs.currentRegisters.A = initial_value;

                        WriteMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);

                        TestOpCode(address, (ushort)Numeric.ParseIntValue("064001"), "SUB", "SUB *1");


                        Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after SUB operation");
                        //Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(true), "STS.C Value after SUB operation");
                        Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute");
                    }
                }
            }
            Assert.Pass();
        }



        [Test]
        public void AND_test()
        {

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value & value);

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = initial_value;

            WriteMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("070001"), "AND", "AND *1");


            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after AND operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after Execute");

            Assert.Pass();
        }

        [Test]
        public void ORA_test()
        {

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value | value);

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.A = initial_value;

            WriteMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("074001"), "ORA", "ORA *1");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after OR operation");

            Assert.Pass();
        }

        [Test]
        public void MPY_test()
        {
            // Multiply

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value * value);

            uint address = (uint)Numeric.ParseIntValue("0600");

            regs.currentRegisters.STS.Q = false;
            regs.currentRegisters.STS.O = false;
            regs.currentRegisters.A = initial_value;


            // This will overflow!!
            WriteMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("120001"), "MPY", "MPY *1");


            Assert.That(regs.currentRegisters.STS.Q, Is.EqualTo(true), "STS.Q Value after MPY operation");
            Assert.That(regs.currentRegisters.STS.O, Is.EqualTo(true), "STS.Q Value after MPY operation");


            //Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after MPY operation");

            Assert.Pass();
        }


        #endregion Arithmetical and Logical Instructions

        /*-------------------------------- */

        #region TestOpCode helper

        private void ClearMemoryAround(uint address, int v)
        {
            // helper function to make code easier to move from ND100 test script. No NOTING
        }

        internal void TestOpCode(uint address, ushort opcode, string opcodeName, string dissasm = "")
        {
            regs.currentRegisters.P = (ushort)address;
            WriteMemory(address, opcode);

            // Check Instruction decoding
            var di = cpu.FetchInstruction(address);
            regs.fetchedInstructionRef = di;

            Assert.That(di, Is.Not.Null);
            Assert.That(di.Instruction, Is.Not.Null);

            Assert.That(di.OpCode, Is.EqualTo(opcode));
            Assert.That(di.Instruction.OpCodeName, Is.EqualTo(opcodeName));

            // Check dissasembler
            var diss = cpu.Disassemble(address, address + 1);
            Assert.That(diss.Count, Is.EqualTo(1));

            if (!string.IsNullOrEmpty(dissasm))
            {
                // Dissasembled line
                var line = diss[address];
                var dpart = line.Substring(43).Trim();

                Assert.That(dissasm, Is.EqualTo(dpart));
            }


            SyncRegs(); // Sync locla registers to remote ND110
            bool remoteStepOk = SyncStepRemoteCpu();
            Assert.That(remoteStepOk, Is.True, "Remote stepping of ND-110 cpu");
        }

        #endregion TestOpCode helper

        #region Helper code to talk with remote ND-110 emulator

        void SyncRegs()
        {
            unitTestHelper.SyncRegsToRemote(cpu);
        }

        // Reconfigures the fixture machine to ND-110/CX so the hasND110Group (1405xx) instructions
        // (CLPT/INSPL/REMPL/CNREK/ENPT/REPT) dispatch LOCALLY; ApplyCpuConfig rebuilds the CPU/memory,
        // so the cached cpu/regs/mem must be refreshed. The RASK oracle runs the microcode regardless of
        // variant. Call at the START of a 1405xx validation test (the fixture default is ND100CX).
        void ReconfigureToNd110Cx()
        {
            Assert.That(machine.SetCpuConfigValue("cpu", "ND110CX"), Is.True, "set cpu=ND110CX");
            Assert.That(machine.ApplyCpuConfig(), Is.True, "apply ND110CX config");
            cpu = (CpuND100)machine.cpu;
            regs = (Registers)cpu.CpuRegisters;
            mem = machine.mem;
            unitTestHelper.ClearRemoteMemory();
        }

        // Zeroes the ORACLE's global bank registers (STBNK/STSRT/CMBUK) via WGLOB (140500: STBNK:=T,
        // STSRT:=A, CMBUK:=D). (Note: 140501 is RGLOB, which READS the globals - using it here was a no-op.)
        // These globals are NOT in the gRPC sync model and persist on the long-running oracle across tests,
        // so an instruction that reads them (INSPL/REMPL/CLPT/...) would otherwise use leftover banks. The
        // local side is already 0 after ReconfigureToNd110Cx (fresh CPU). Run oracle-only (StepRemoteOnly).
        void ZeroOracleGlobals()
        {
            ushort wglob = (ushort)Numeric.ParseIntValue("0140500");
            ushort addr = (ushort)Numeric.ParseIntValue("0600");
            regs.currentRegisters.P = addr; regs.currentRegisters.T = 0; regs.currentRegisters.A = 0; regs.currentRegisters.D = 0;
            WriteMemory(addr, wglob);
            SyncRegs();
            unitTestHelper.StepRemoteOnly(cpu, out _, out _, out _, out _, out _);
        }

        bool SyncStepRemoteCpu()
        {
            return unitTestHelper.SyncStepCpu(machine, regs.currentRegisters.P, 1);
        }

        bool WriteMemory(uint address, ushort value, CpuND100.PageTable pt_type = CpuND100.PageTable.StandardPageTable, ushort pt = 0, bool isPhysicalMemory = true)
        {
            if (isPhysicalMemory)
            {
                cpu.WritePhysicalMemory(address, value);
            }
            else

            {
                cpu.WriteVirtualMemory(address, value, pt_type);
            }

            bool apt = (pt_type == CpuND100.PageTable.AlternativePageTable);


            return unitTestHelper.WriteRemoteMemory(address, value, apt, pt, isPhysicalMemory);
        }


        bool CompareVirtualMemory(uint address, CpuND100.PageTable pt_type = CpuND100.PageTable.StandardPageTable, ushort pt = 0)
        {
            int localval = cpu.ReadVirtualMemory(address, pt_type);
            int remoteVal = unitTestHelper.ReadRemoteMemory(address, pt_type == CpuND100.PageTable.AlternativePageTable, 0, false);

            if ((localval < 0) || (remoteVal < 0)) return false;

            return (localval == remoteVal);

        }


        bool ComparePhysicalMemory(uint address, int val = -1)
        {
            int localval = cpu.ReadPhysicalMemory(address);
            int remoteVal = unitTestHelper.ReadRemoteMemory(address, false, 0, true);

            if ((localval < 0) || (remoteVal < 0)) return false;

            if (val >= 0)
            {
                if (localval != (ushort)val) return false;
                if (remoteVal != (ushort)val) return false;
            }

            return (localval == remoteVal);

        }


        #endregion


    }
}
#endif
