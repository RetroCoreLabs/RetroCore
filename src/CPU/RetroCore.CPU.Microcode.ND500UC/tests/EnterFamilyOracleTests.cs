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
    /// Milestone 9 - the remaining ENTER-family instructions through the REAL
    /// CONT-STORE-10611 microcode, differentially oracled against the functional
    /// CpuND500: INIT (000321B), ENTM (000322B), ENTD (000323B), ENTSN (000326B).
    /// </summary>
    /// <remarks>
    /// <para><b>Entry carve corrections</b> (vs the milestone-8 candidate notes):
    /// ENTM is entry <b>000322B</b> (body 002367B+: inline bottom-of-stack,
    /// two ORB stack-demand operands, the 002362B STO-spec check, the old-TOS
    /// save at oldSP via 002373B-002376B - ND-05.009.4 13.10's ENTM operation
    /// list word for word). 000325B - the milestone-8 "ENTM candidate" - is
    /// ENTF (its body 002427B-002432B copies oldB.SP into the new frame's SP
    /// cell = ENTF's "oldB.SP -&gt; B.SP", and it reads NO stack-demand
    /// operands). 000323B - the map doc's "loop instruction" guess - is ENTD
    /// (the entry tests the CALL ARGUMENT COUNT == 0 via A,XD,LC and the body
    /// 002412B-002414B is the interlock/ISE/release shape with no frame build).</para>
    /// <para><b>INIT body</b> (012604B-012614B): PREVB := 0 and L := 0 in one
    /// word (012610B), SP := bottom+main (012611B), TOS(AM#7) := bottom+total
    /// (012612B), B := bottom (012613B), RETA := 0 (012614B). NO interlock
    /// test, NO N write, NO argument writes - see the discrepancy probes.</para>
    /// </remarks>
    [TestFixture]
    public sealed class EnterFamilyOracleTests
    {
        private const uint Program = OracleRunner.Program;      // 0x5000
        private const uint Target = 0x5100;                     // subroutine entry
        private const uint OldB = 0x6000;                       // caller frame base
        private const uint NewFrame = 0x7000;                   // ENTM's fixed new stack bottom
        private const uint OldSp = 0x6100;                      // old frame's SP cell value
        private const uint Tos = 0xF000;                        // stack limit seed

        /// <summary>Builds `CALL Target,&lt;n&gt;,&lt;args&gt;` + `W2 := 5` fall-through, the
        /// callee bytes at <see cref="Target"/> (caller-supplied), padded with NOOPs.</summary>
        private static byte[] CallProgram(byte[] callArgs, byte argCount, byte[] callee, out int callLen)
        {
            callLen = 1 + 4 + 1 + callArgs.Length;
            byte[] code = new byte[(int)(Target - Program) + callee.Length];
            int i = 0;
            code[i++] = 0xC3;                               // CALL (303B)
            code[i++] = (byte)(Target >> 24);
            code[i++] = (byte)(Target >> 16);
            code[i++] = (byte)(Target >> 8);
            code[i++] = (byte)(Target & 0xFF);
            code[i++] = argCount;                           // short constant
            for (int a = 0; a < callArgs.Length; a++)
            {
                code[i++] = callArgs[a];
            }
            code[i++] = 0x0D;                               // W2 := 5 (fall-through after return)
            code[i++] = 0x05;
            while (i < Target - Program)
            {
                code[i++] = 0x03;                           // NOOP pad
            }
            for (int c = 0; c < callee.Length; c++)
            {
                code[i++] = callee[c];
            }
            return code;
        }

        /// <summary>ENTM NewFrame, 24, 0x100:H / W1 := 7 / RET.</summary>
        private static byte[] EntmCallee()
        {
            return new byte[]
            {
                0xDF,                                       // ENTM (337B)
                (byte)(NewFrame >> 24), (byte)(NewFrame >> 16), (byte)(NewFrame >> 8), (byte)(NewFrame & 0xFF),
                0x18,                                       // stack demand main = 24 (short constant)
                0xCE, 0x01, 0x00,                           // total stack demand = 0x100 (:H constant)
                0x0C, 0x07,                                 // W1 := 7
                0x80,                                       // RET
            };
        }

        /// <summary>
        /// INIT (334B -&gt; 000321B), standalone (its normal use - program startup,
        /// no CALL): B := bottom, TOS := bottom+total, SP cell := bottom+main,
        /// PREVB = RETA = 0, L := 0. Frame cells word by word vs the functional
        /// CpuND500 AND the ch.13.9 operation list.
        /// </summary>
        [Test]
        public void Oracle_Init_Standalone()
        {
            byte[] code =
            {
                0xDC,                                       // INIT (334B)
                (byte)(NewFrame >> 24), (byte)(NewFrame >> 16), (byte)(NewFrame >> 8), (byte)(NewFrame & 0xFF),
                0x18,                                       // main demand = 24
                0xCE, 0x01, 0x00,                           // total demand = 0x100:H
                0x0D, 0x05,                                 // W2 := 5
            };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(NewFrame + 0, 4, 0),   // PREVB
                new OracleRunner.MemCell(NewFrame + 4, 4, 0),   // RETA
                new OracleRunner.MemCell(NewFrame + 8, 4, 0),   // SP
            };
            OracleState seed = new OracleState { B = OldB, L = 0x1234, Tos = Tos };
            var tally = new OracleRunner.Tally("init");
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, null, check,
                functionalInstructions: 2, microCompletions: 2);
            tally.Count("init", r);
            tally.AssertAndPrint();

            // Manual-layout cross-check (ND-05.009.4 13.9).
            OracleRunner.RunMicroOnly(code, seed, null, check, out uint[] vals, microCompletions: 2);
            Assert.That(vals[0], Is.EqualTo(0u), "PREVB := 0 (bottom sentinel)");
            Assert.That(vals[1], Is.EqualTo(0u), "RETA := 0 (bottom sentinel)");
            Assert.That(vals[2], Is.EqualTo(NewFrame + 24), "SP := bottom + main demand");
            Assert.That(r.Micro!.B, Is.EqualTo(NewFrame), "B := bottom");
            Assert.That(r.Micro.Tos, Is.EqualTo(NewFrame + 0x100), "TOS := bottom + total demand");
            Assert.That(r.Micro.L, Is.EqualTo(0u), "L := 0");
        }

        /// <summary>
        /// REGRESSION GUARD: INIT must ALWAYS land the bottom-of-stack in B.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this test exists.</b> On 2026-08-21 the sister ND-5000
        /// microword engine was found to run INIT's microcode - decoding the operands
        /// and writing the frame header correctly - while never writing its own
        /// <c>Regs.B</c>, because INIT was missing from that engine's B-writer set.
        /// B silently stayed at whatever it already held (zero), the swapper's first
        /// ENTS based its frame at <c>[0+8]</c> (the mailbox page), every
        /// frame-relative local read back zero, and the failure surfaced far away as
        /// a bogus "SWPFATAL 13" from the page-frame resolver. It cost a long hunt
        /// through SINTRAN before the cause turned out to be one unwritten register.</para>
        /// <para><b>What makes that bug invisible to a single-case test:</b> if the
        /// seed value of B happens to equal the frame address, or the test only ever
        /// checks the frame CELLS and not the register, "B was never written" and
        /// "B was written correctly" look identical. So this walks several distinct
        /// bottom-of-stack addresses, seeds B with a different POISON value each time,
        /// and asserts B is the new bottom AND is not the poison - the two halves that
        /// together make "never written" impossible to pass.</para>
        /// <para>INIT's B write is microword <c>012613B</c> (B := bottom); see the
        /// body walk in the class remarks.</para>
        /// </remarks>
        [Test]
        public void Init_AlwaysWritesB_NeverLeavesTheSeedValue_Regression()
        {
            // Distinct bottoms, and a poison seed that never equals the bottom.
            // The oracle harness backs memory with a 64 KB ArrayMicroMemory
            // (OracleRunner: `new ArrayMicroMemory(64 * 1024)`), and INIT writes up to
            // bottom+total, so every bottom must satisfy bottom + 0x100 < 0x10000 and
            // stay clear of the program at 0x5000. Addresses outside that throw
            // IndexOutOfRange from ArrayMicroMemory.Write rather than failing an assert.
            uint[] bottoms = { 0x7000, 0x8000, 0x9500, 0xEF00 };
            uint[] poisons = { 0x0000, 0xFFFFFFFF, 0x6000, 0x0000 };

            for (int i = 0; i < bottoms.Length; i++)
            {
                uint bottom = bottoms[i];
                uint poison = poisons[i];
                byte[] code =
                {
                    0xDC,                                   // INIT (334B)
                    (byte)(bottom >> 24), (byte)(bottom >> 16), (byte)(bottom >> 8), (byte)(bottom & 0xFF),
                    0x18,                                   // main demand = 24
                    0xCE, 0x01, 0x00,                       // total demand = 0x100:H
                    0x0D, 0x05,                             // W2 := 5
                };
                OracleState seed = new OracleState { B = poison, L = 0x1234, Tos = Tos };

                // Differential: the functional CpuND500 and the microword engine must
                // agree. The ND-5000 bug was found exactly this way - one set B, the
                // other did not.
                var tally = new OracleRunner.Tally($"init-B-{i}");
                OracleRunner.Result r = OracleRunner.RunBoth(code, seed, null, null,
                    functionalInstructions: 2, microCompletions: 2);
                tally.Count($"init-B-{i}", r);
                tally.AssertAndPrint();

                Assert.That(r.Micro!.B, Is.EqualTo(bottom),
                    $"INIT must set B := bottom-of-stack 0x{bottom:X8} (microword 012613B)");
                Assert.That(r.Micro.B, Is.Not.EqualTo(poison),
                    $"INIT left B at its seed 0x{poison:X8} - the register was never written. " +
                    "This is the ND-5000 INIT defect reproducing in the classic engine.");
                Assert.That(r.Micro.Tos, Is.EqualTo(bottom + 0x100),
                    "INIT must set TOS := bottom + total demand");
                Assert.That(r.Micro.L, Is.EqualTo(0u), "INIT must clear L");
            }
        }

        /// <summary>
        /// CALL -&gt; ENTM -&gt; body -&gt; RET round trip with 0, 1 and 2 arguments:
        /// the ENTM frame at the FIXED bottom-of-stack address (not the old
        /// frame's SP), the OLD TOS saved at the old frame's SP target
        /// (mem[oldSP] := TOS, 002376B), TOS := bottom+total, and the shared
        /// argument walk landing the EAs at bottom+20+4k.
        /// </summary>
        [Test]
        public void Oracle_Entm_RoundTrip()
        {
            var tally = new OracleRunner.Tally("entm");
            byte[][] argSets =
            {
                Array.Empty<byte>(),
                new byte[] { 0xC4, 0x00, 0x00, 0x80, 0x00 },                // absolute 0x8000
                new byte[] { 0xC4, 0x00, 0x00, 0x80, 0x00, 0xC1, 0x30 },    // + local :B (B+0x30)
            };
            for (int n = 0; n <= 2; n++)
            {
                byte[] code = CallProgram(argSets[n], (byte)n, EntmCallee(), out int callLen);
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(OldB + 8, 4, OldSp),           // old frame's SP cell
                };
                OracleRunner.MemCell[] check = new OracleRunner.MemCell[6 + n];
                check[0] = new OracleRunner.MemCell(NewFrame + 0, 4, 0);    // PREVB
                check[1] = new OracleRunner.MemCell(NewFrame + 4, 4, 0);    // RETA
                check[2] = new OracleRunner.MemCell(NewFrame + 8, 4, 0);    // SP
                check[3] = new OracleRunner.MemCell(NewFrame + 16, 4, 0);   // N
                check[4] = new OracleRunner.MemCell(OldSp, 4, 0);           // old TOS saved here
                check[5] = new OracleRunner.MemCell(NewFrame + 12, 4, 0);   // AUX (unseeded - both 0)
                for (int k = 0; k < n; k++)
                {
                    check[6 + k] = new OracleRunner.MemCell(NewFrame + 20 + (uint)k * 4, 4, 0);
                }
                OracleState seed = new OracleState { B = OldB, Tos = Tos };
                OracleRunner.Result r = OracleRunner.RunBoth(code, seed, seedMem, check,
                    functionalInstructions: 5, microCompletions: 4);
                tally.Count($"entm args{n}", r);

                if (r.Outcome == OracleRunner.Outcome.Match)
                {
                    OracleRunner.RunMicroOnly(code, seed, seedMem, check, out uint[] vals, microCompletions: 4);
                    Assert.That(vals[0], Is.EqualTo(OldB), $"args{n}: PREVB = oldB");
                    Assert.That(vals[1], Is.EqualTo(Program + (uint)callLen), $"args{n}: RETA = return address");
                    Assert.That(vals[2], Is.EqualTo(NewFrame + 24), $"args{n}: SP = bottom + main demand");
                    Assert.That(vals[3], Is.EqualTo((uint)n), $"args{n}: N");
                    Assert.That(vals[4], Is.EqualTo(Tos), $"args{n}: old TOS saved at oldSP");
                    if (n >= 1)
                    {
                        Assert.That(vals[6], Is.EqualTo(0x8000u), $"args{n}: arg1 EA");
                    }
                    if (n >= 2)
                    {
                        Assert.That(vals[7], Is.EqualTo(OldB + 0x30), $"args{n}: arg2 EA");
                    }
                }
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// CALL (0 args) -&gt; ENTD -&gt; callee body: no frame is built, L holds
        /// the return address (CALL's 002345B capture), the interlock releases
        /// (002414B) and the body dispatches. The run stops INSIDE the callee
        /// (RETD is not mapped yet) - state after `W1 := 7` compared.
        /// </summary>
        [Test]
        public void Oracle_Entd_NoFrame()
        {
            byte[] callee = { 0x9C, 0x0C, 0x07 };           // ENTD / W1 := 7
            byte[] code = CallProgram(Array.Empty<byte>(), 0, callee, out int callLen);
            OracleState seed = new OracleState { B = OldB, Tos = Tos };
            var tally = new OracleRunner.Tally("entd");
            // Functional: CALL, ENTD, W1:=7 = 3; micro completions: ENTD EOPs at
            // 002414B, W1 EOPs = 2 (the CALL never EOPs).
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, null, null,
                functionalInstructions: 3, microCompletions: 2);
            tally.Count("entd", r);
            tally.AssertAndPrint();
            Assert.That(r.Micro!.L, Is.EqualTo(Program + (uint)callLen), "L = return address");
            Assert.That(r.Micro.B, Is.EqualTo(OldB), "B untouched - no frame");
            Assert.That(r.Micro.X[0], Is.EqualTo(7u), "callee body ran");
        }

        /// <summary>
        /// CALL -&gt; ENTSN -&gt; RET: the max-args clamp (002471B-002473B:
        /// LC := min(actual, max)). 3 caller arguments, max 2: N = 2 and only
        /// the first two EAs land in the frame; and the non-clamped case
        /// (2 args, max 8): N = 2. Joins the ENTS frame build at 002416B.
        /// </summary>
        [Test]
        public void Oracle_Entsn_MaxArgsClamp()
        {
            var tally = new OracleRunner.Tally("entsn");
            byte[] args3 = { 0xC4, 0x00, 0x00, 0x80, 0x00, 0xC1, 0x30, 0x45 };  // abs, local :B, local short
            byte[] args2 = { 0xC4, 0x00, 0x00, 0x80, 0x00, 0xC1, 0x30 };
            (byte[] args, byte n, byte max)[] cases =
            {
                (args3, 3, 2),          // clamped: N = 2
                (args2, 2, 8),          // not clamped: N = 2
            };
            for (int c = 0; c < cases.Length; c++)
            {
                byte[] callee =
                {
                    0xBA,               // ENTSN (272B)
                    0x18,               // stack demand = 24
                    cases[c].max,       // max args (short constant)
                    0x0C, 0x07,         // W1 := 7
                    0x80,               // RET
                };
                byte[] code = CallProgram(cases[c].args, cases[c].n, callee, out _);
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(OldB + 8, 4, NewFrame),        // old SP cell -> new frame base
                };
                OracleRunner.MemCell[] check =
                {
                    new OracleRunner.MemCell(NewFrame + 0, 4, 0),           // PREVB
                    new OracleRunner.MemCell(NewFrame + 4, 4, 0),           // RETA
                    new OracleRunner.MemCell(NewFrame + 8, 4, 0),           // SP
                    new OracleRunner.MemCell(NewFrame + 16, 4, 0),          // N (the clamp result)
                    new OracleRunner.MemCell(NewFrame + 20, 4, 0),          // arg1 EA
                    new OracleRunner.MemCell(NewFrame + 24, 4, 0),          // arg2 EA
                };
                OracleState seed = new OracleState { B = OldB, Tos = Tos };
                OracleRunner.Result r = OracleRunner.RunBoth(code, seed, seedMem, check,
                    functionalInstructions: 5, microCompletions: 4);
                tally.Count($"entsn n={cases[c].n} max={cases[c].max}", r);
                if (r.Outcome == OracleRunner.Outcome.Match)
                {
                    OracleRunner.RunMicroOnly(code, seed, seedMem, check, out uint[] vals, microCompletions: 4);
                    Assert.That(vals[3], Is.EqualTo(2u), "N = min(actual, max)");
                    Assert.That(vals[4], Is.EqualTo(0x8000u), "arg1 EA");
                    Assert.That(vals[5], Is.EqualTo(OldB + 0x30), "arg2 EA");
                }
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// CALL -&gt; ENTF -&gt; body -&gt; RET: the FIXED data-area frame (inline
        /// address only - no stack demand operands), the SP cell INHERITED from
        /// the caller (mem[area+8] := mem[oldB+8], 002431B/002432B), TOS
        /// untouched, arguments through the shared walk.
        /// </summary>
        [Test]
        public void Oracle_Entf_RoundTrip()
        {
            var tally = new OracleRunner.Tally("entf");
            byte[][] argSets =
            {
                Array.Empty<byte>(),
                new byte[] { 0xC4, 0x00, 0x00, 0x80, 0x00 },                // absolute 0x8000
            };
            for (int n = 0; n <= 1; n++)
            {
                byte[] callee = new byte[8];
                int c = 0;
                callee[c++] = 0xDD;                         // ENTF (335B)
                callee[c++] = (byte)(NewFrame >> 24);
                callee[c++] = (byte)(NewFrame >> 16);
                callee[c++] = (byte)(NewFrame >> 8);
                callee[c++] = (byte)(NewFrame & 0xFF);
                callee[c++] = 0x0C;                         // W1 := 7
                callee[c++] = 0x07;
                callee[c++] = 0x80;                         // RET
                byte[] code = CallProgram(argSets[n], (byte)n, callee, out int callLen);
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(OldB + 8, 4, OldSp),           // caller's SP cell
                };
                OracleRunner.MemCell[] check = new OracleRunner.MemCell[4 + n];
                check[0] = new OracleRunner.MemCell(NewFrame + 0, 4, 0);    // PREVB
                check[1] = new OracleRunner.MemCell(NewFrame + 4, 4, 0);    // RETA
                check[2] = new OracleRunner.MemCell(NewFrame + 8, 4, 0);    // SP (inherited)
                check[3] = new OracleRunner.MemCell(NewFrame + 16, 4, 0);   // N
                for (int k = 0; k < n; k++)
                {
                    check[4 + k] = new OracleRunner.MemCell(NewFrame + 20 + (uint)k * 4, 4, 0);
                }
                OracleState seed = new OracleState { B = OldB, Tos = Tos };
                OracleRunner.Result r = OracleRunner.RunBoth(code, seed, seedMem, check,
                    functionalInstructions: 5, microCompletions: 4);
                tally.Count($"entf args{n}", r);
                if (r.Outcome == OracleRunner.Outcome.Match)
                {
                    OracleRunner.RunMicroOnly(code, seed, seedMem, check, out uint[] vals, microCompletions: 4);
                    Assert.That(vals[0], Is.EqualTo(OldB), $"args{n}: PREVB = oldB");
                    Assert.That(vals[1], Is.EqualTo(Program + (uint)callLen), $"args{n}: RETA");
                    Assert.That(vals[2], Is.EqualTo(OldSp), $"args{n}: SP inherited from caller");
                    Assert.That(vals[3], Is.EqualTo((uint)n), $"args{n}: N");
                    Assert.That(r.Micro!.Tos, Is.EqualTo(Tos), $"args{n}: TOS untouched");
                }
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// CALL -&gt; ENTFN -&gt; RET: ENTF's fixed-area frame with the max-args
        /// clamp (002474B-002501B, joining the ENTF body at 002430B): 2 caller
        /// arguments with max 1 -&gt; N = 1.
        /// </summary>
        [Test]
        public void Oracle_Entfn_MaxArgsClamp()
        {
            byte[] args2 = { 0xC4, 0x00, 0x00, 0x80, 0x00, 0xC1, 0x30 };
            byte[] callee =
            {
                0xDE,                                       // ENTFN (336B)
                (byte)(NewFrame >> 24), (byte)(NewFrame >> 16), (byte)(NewFrame >> 8), (byte)(NewFrame & 0xFF),
                0x01,                                       // max args = 1 (short constant)
                0x0C, 0x07,                                 // W1 := 7
                0x80,                                       // RET
            };
            byte[] code = CallProgram(args2, 2, callee, out _);
            OracleRunner.MemCell[] seedMem =
            {
                new OracleRunner.MemCell(OldB + 8, 4, OldSp),
            };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(NewFrame + 0, 4, 0),               // PREVB
                new OracleRunner.MemCell(NewFrame + 8, 4, 0),               // SP (inherited)
                new OracleRunner.MemCell(NewFrame + 16, 4, 0),              // N (clamped)
                new OracleRunner.MemCell(NewFrame + 20, 4, 0),              // arg1 EA
            };
            OracleState seed = new OracleState { B = OldB, Tos = Tos };
            var tally = new OracleRunner.Tally("entfn");
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, seedMem, check,
                functionalInstructions: 5, microCompletions: 4);
            tally.Count("entfn n=2 max=1", r);
            tally.AssertAndPrint();
            OracleRunner.RunMicroOnly(code, seed, seedMem, check, out uint[] vals, microCompletions: 4);
            Assert.That(vals[2], Is.EqualTo(1u), "N = min(actual, max) = 1");
            Assert.That(vals[3], Is.EqualTo(0x8000u), "arg1 EA");
        }

        /// <summary>
        /// CALL -&gt; ENTD -&gt; body -&gt; RETD (202B -&gt; 000336B) -&gt; caller
        /// continues: the direct-subroutine round trip - RETD resumes at L
        /// (002551B clears the STU bit, PRF,START at DP := L, 002221B
        /// dispatches).
        /// </summary>
        [Test]
        public void Oracle_Entd_Retd_RoundTrip()
        {
            byte[] callee = { 0x9C, 0x0C, 0x07, 0x82 };     // ENTD / W1 := 7 / RETD
            byte[] code = CallProgram(Array.Empty<byte>(), 0, callee, out _);
            OracleState seed = new OracleState { B = OldB, Tos = Tos };
            var tally = new OracleRunner.Tally("entd/retd");
            // Functional: CALL, ENTD, W1:=7, RETD, W2:=5 = 5; micro completions:
            // ENTD + W1 + RETD + W2 = 4 (the CALL never EOPs).
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, null, null,
                functionalInstructions: 5, microCompletions: 4);
            tally.Count("entd/retd", r);
            tally.AssertAndPrint();
            Assert.That(r.Micro!.X[0], Is.EqualTo(7u), "callee body ran");
            Assert.That(r.Micro.X[1], Is.EqualTo(5u), "caller continued after RETD");
        }

        /// <summary>
        /// The N cell (bottom+16): the REAL INIT microcode (012604B-012614B)
        /// never writes it - a pre-existing value SURVIVES. The functional
        /// Init.cs writes N := PendingCallArgCount (= 0) - an embellishment
        /// beyond the ch.13.9 operation list (which lists "number of arguments
        /// -&gt; B.N" only for the CALLed entry points; INIT normally runs
        /// standalone with no call context). Microcode is the authority.
        /// KNOWN FUNCTIONAL-CPU DISCREPANCY, documented not fixed from here.
        /// </summary>
        [Test]
        public void Init_LeavesNCellUntouched_MicroOnly_KnownFunctionalCpuDiscrepancy()
        {
            byte[] code =
            {
                0xDC,
                (byte)(NewFrame >> 24), (byte)(NewFrame >> 16), (byte)(NewFrame >> 8), (byte)(NewFrame & 0xFF),
                0x18,
                0xCE, 0x01, 0x00,
            };
            OracleRunner.MemCell[] seedMem =
            {
                new OracleRunner.MemCell(NewFrame + 16, 4, 0xDEADBEEF),     // pre-existing N content
                new OracleRunner.MemCell(NewFrame + 12, 4, 0xCAFEBABE),     // pre-existing AUX content
            };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(NewFrame + 16, 4, 0),
                new OracleRunner.MemCell(NewFrame + 12, 4, 0),
                new OracleRunner.MemCell(NewFrame + 0, 4, 0),
            };
            OracleState seed = new OracleState { B = OldB, Tos = Tos };
            OracleRunner.RunMicroOnly(code, seed, seedMem, check, out uint[] vals, microCompletions: 1);
            Assert.That(vals[0], Is.EqualTo(0xDEADBEEFu),
                "the real INIT microcode must leave the N cell untouched (the functional CPU writes argc - documented discrepancy)");
            Assert.That(vals[1], Is.EqualTo(0xCAFEBABEu), "AUX untouched too");
            Assert.That(vals[2], Is.EqualTo(0u), "PREVB still written around them");
        }

        /// <summary>
        /// The AUX cell (bottom+12): the REAL ENTM microcode never writes it
        /// (carved 002367B-002402B + tails - no bottom+12 store anywhere). The
        /// functional Entm.cs writes AUX := 0 - the same embellishment the ENTS
        /// probe pinned in milestone 8. Microcode is the authority.
        /// KNOWN FUNCTIONAL-CPU DISCREPANCY, documented not fixed from here.
        /// </summary>
        [Test]
        public void Entm_LeavesAuxUntouched_MicroOnly_KnownFunctionalCpuDiscrepancy()
        {
            byte[] code = CallProgram(Array.Empty<byte>(), 0, EntmCallee(), out _);
            OracleRunner.MemCell[] seedMem =
            {
                new OracleRunner.MemCell(OldB + 8, 4, OldSp),
                new OracleRunner.MemCell(NewFrame + 12, 4, 0xDEADBEEF),     // pre-existing AUX content
            };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(NewFrame + 12, 4, 0),
                new OracleRunner.MemCell(NewFrame + 0, 4, 0),
            };
            OracleState seed = new OracleState { B = OldB, Tos = Tos };
            OracleRunner.RunMicroOnly(code, seed, seedMem, check, out uint[] vals, microCompletions: 4);
            Assert.That(vals[0], Is.EqualTo(0xDEADBEEFu),
                "the real ENTM microcode must leave the AUX cell untouched (the functional CPU zeroes it - documented discrepancy)");
            Assert.That(vals[1], Is.EqualTo(OldB), "PREVB still written around it");
        }

        /// <summary>
        /// INIT where the main program wants as much stack as the whole system or more, with the
        /// stack overflow trap not enabled. The condition is only recorded in status bit 27 and the
        /// frame is built as usual: a disabled trap has "no effect on program execution"
        /// (ND-05.009.4, chapter 6, ignorable trap conditions). In the microcode 002362B compares
        /// the two demands, 002363B clears the bit, 002364B looks at the enable bit and 002365B
        /// sets the bit and returns to the body at 012607B.
        /// The bit is "set/reset for each" INIT (6.5, STO), so an old one goes away.
        /// </summary>
        [TestCase(31, 2, true)]
        [TestCase(31, 31, true)]
        [TestCase(30, 31, false)]
        public void Init_StackOverflowTrapNotEnabled_BuildsTheFrame(int mainDemand, int totalDemand, bool overflow)
        {
            const uint Untouched = 0xDEADBEEF;
            byte[] code =
            {
                0xDC,
                (byte)(NewFrame >> 24), (byte)(NewFrame >> 16), (byte)(NewFrame >> 8), (byte)(NewFrame & 0xFF),
                (byte)mainDemand,
                (byte)totalDemand,
            };
            OracleState seed = new OracleState { L = 0x1234, B = OldB, Tos = Tos };
            OracleRunner.MemCell[] memory =
            {
                new OracleRunner.MemCell(NewFrame, 4, Untouched),
                new OracleRunner.MemCell(NewFrame + 4, 4, Untouched),
                new OracleRunner.MemCell(NewFrame + 8, 4, Untouched),
            };

            uint status = 0;
            OracleState end = OracleRunner.RunMicroOnly(code, seed, memory, memory, out uint[] frame,
                microSetup: cpu => cpu.Regs.S1 |= overflow ? 0u : (uint)S1Status.StackOverflow,
                microInspect: cpu => status = cpu.Regs.S1);

            Assert.Multiple(() =>
            {
                Assert.That(end.B, Is.EqualTo(NewFrame), "B is the bottom of the stack");
                Assert.That(end.Tos, Is.EqualTo(NewFrame + (uint)totalDemand), "TOS is bottom + total demand");
                Assert.That(end.L, Is.Zero, "L is cleared");
                Assert.That(frame[0], Is.Zero, "PREVB is cleared");
                Assert.That(frame[1], Is.Zero, "RETA is cleared");
                Assert.That(frame[2], Is.EqualTo(NewFrame + (uint)mainDemand), "SP is bottom + main demand");
                Assert.That((status & (uint)S1Status.StackOverflow) != 0, Is.EqualTo(overflow), "stack overflow bit");
            });
            OracleRunner.Result both = OracleRunner.RunBoth(code, seed, memory, memory);
            Assert.That(both.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), both.Diff);
        }
    }
}
