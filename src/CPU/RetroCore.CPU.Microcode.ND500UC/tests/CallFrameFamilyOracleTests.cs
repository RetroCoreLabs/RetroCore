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
    /// Milestone 8 - the CALL/frame instruction cluster through the REAL
    /// CONT-STORE-10611 microcode, differentially oracled against the functional
    /// CpuND500: CALL (000317B) / CALLG (000320B) / ENTS (000324B) / RET
    /// (000332B) / RETK (000333B) / IFKRET (000340B), plus COMP2 (000030B) with
    /// the new two-operand prefetch delivery.
    /// </summary>
    /// <remarks>
    /// <para><b>The carved stack frame</b> (ENTS body 002415B-002454B, matching
    /// ND-05.009.4 section 13.10 word for word): newB = mem32[oldB+8] (the old
    /// frame's SP cell, read at 002417B via <c>DP := B+8; MEM,RD1; MV,DTODP</c>);
    /// then mem32[newB+0] := oldB (PREVB, the 002366B subroutine), mem32[newB+8]
    /// := newB+demand (SP, 002426B), mem32[newB+16] := argument count (N,
    /// 002433B/002434B), argument EAs at newB+20+4k (the FADC loop 002435B-
    /// 002443B through EA2), mem32[newB+4] := return address (RETA, 002454B
    /// no-args / 002447B args - the args variant computes the slot as
    /// DP1(=4 pushed by the last AB,DPARG) + B at 002445B), B := newB, L :=
    /// return address, AM#37 := -1 (the CALL interlock release). Stack overflow
    /// = newSP &gt;= AM#7 (TOS home, 002421B). The AUX cell (newB+12) is NEVER
    /// written - see the probe below.</para>
    /// <para><b>Return address</b>: the byte after the LAST argument operand of
    /// the CALL - captured into L at 002345B (no-args, P advanced past the
    /// argument count by the PCONT pair 000317B/002341B) or written from P at
    /// 002447B after the argument walk consumed the argument specifiers.</para>
    /// </remarks>
    [TestFixture]
    public sealed class CallFrameFamilyOracleTests
    {
        private const uint Program = OracleRunner.Program;      // 0x5000
        private const uint Target = 0x5100;                     // subroutine entry (ENTS)
        private const uint OldB = 0x6000;                       // caller frame base
        private const uint NewB = 0x7000;                       // callee frame base (old frame's SP)
        private const uint Tos = 0xF000;                        // stack limit (AM#7 / regs.TOS)

        /// <summary>Assembles a CALL/ENTS/RET round-trip program: the CALL at
        /// <see cref="Program"/>, the callee (ENTS demand / W1 := 7 / RET) at
        /// <see cref="Target"/>, and `W2 := 5` after the CALL.</summary>
        private static byte[] RoundTripProgram(byte[] callArgs, byte argCount, out int callLength)
        {
            // CALL <target:4> <argcount short-const> <args...>
            int callLen = 1 + 4 + 1 + callArgs.Length;
            callLength = callLen;
            byte[] code = new byte[(int)(Target - Program) + 8];
            int i = 0;
            code[i++] = 0xC3;                               // CALL (303B)
            code[i++] = (byte)(Target >> 24);
            code[i++] = (byte)(Target >> 16);
            code[i++] = (byte)(Target >> 8);
            code[i++] = (byte)(Target & 0xFF);
            code[i++] = argCount;                           // short constant 0-31
            for (int a = 0; a < callArgs.Length; a++)
            {
                code[i++] = callArgs[a];
            }
            // fall-through after the CALL returns: W2 := 5
            code[i++] = 0x0D;                               // W2 :=
            code[i++] = 0x05;                               // short constant 5
            // pad with NOOPs up to the target
            while (i < Target - Program)
            {
                code[i++] = 0x03;
            }
            // callee: ENTS 24 / W1 := 7 / RET
            code[i++] = 0xB8;                               // ENTS (270B)
            code[i++] = 0x18;                               // stack demand 24 (short constant)
            code[i++] = 0x0C;                               // W1 :=
            code[i++] = 0x07;
            code[i++] = 0x80;                               // RET (200B)
            return code;
        }

        private static OracleState Seed()
        {
            return new OracleState { B = OldB, Tos = Tos };
        }

        private static OracleRunner.MemCell[] FrameSeed()
        {
            // The old frame's SP cell points at the new frame base.
            return new[] { new OracleRunner.MemCell(OldB + 8, 4, NewB) };
        }

        /// <summary>
        /// CALL (no arguments) -&gt; ENTS -&gt; callee body -&gt; RET -&gt; caller
        /// continues. The frame is compared WORD BY WORD against the functional
        /// CpuND500 (which itself implements the ND-05.009.4 13.10 layout), and
        /// the round trip must leave B/L/P and the work registers identical.
        /// Functional run = 5 instructions (CALL, ENTS, W1:=7, RET, W2:=5);
        /// microword completions = 4 (a CALL never executes its own PRF,EOP -
        /// 002347B dispatches the ENTS with PRF,PCONT).
        /// </summary>
        [Test]
        public void Oracle_CallEntsRet_RoundTrip_NoArgs()
        {
            byte[] code = RoundTripProgram(Array.Empty<byte>(), 0, out _);
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(NewB + 0, 4, 0),       // PREVB
                new OracleRunner.MemCell(NewB + 4, 4, 0),       // RETA
                new OracleRunner.MemCell(NewB + 8, 4, 0),       // SP
                new OracleRunner.MemCell(NewB + 12, 4, 0),      // AUX (0 on both sides here - unseeded memory)
                new OracleRunner.MemCell(NewB + 16, 4, 0),      // N
            };
            var tally = new OracleRunner.Tally("call/ents/ret no-args");
            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), FrameSeed(), check,
                functionalInstructions: 5, microCompletions: 4);
            tally.Count("roundtrip0", r);
            tally.AssertAndPrint();

            // Belt and braces: the frame bytes against the MANUAL's layout, not
            // just against the functional twin (ND-05.009.4 13.10).
            Assert.That(r.Micro, Is.Not.Null);
            OracleRunner.RunMicroOnly(code, Seed(), FrameSeed(), check, out uint[] vals, microCompletions: 4);
            uint reta = Program + 6;                            // after CALL(1+4) + argcount(1)
            Assert.That(vals[0], Is.EqualTo(OldB), "PREVB @ newB+0");
            Assert.That(vals[1], Is.EqualTo(reta), "RETA @ newB+4");
            Assert.That(vals[2], Is.EqualTo(NewB + 24), "SP @ newB+8 = newB + stack demand");
            Assert.That(vals[4], Is.EqualTo(0u), "N @ newB+16");
        }

        /// <summary>
        /// CALL with 1, 2 and 3 arguments: the ENTS argument walk (PRF,FADC loop
        /// 002440B/002455B/002441B + the last-argument PRF,PCONT 002442B) must
        /// leave every argument's effective address at newB+20+4k and the RETA
        /// (written by the args-path 002447B from the post-walk P) after the
        /// LAST argument specifier. Argument modes: absolute (0xC4), local :B
        /// (0xC1 d) and local short (0x40+d) - the EAs differ per mode.
        /// </summary>
        [Test]
        public void Oracle_CallEntsRet_RoundTrip_WithArgs()
        {
            var tally = new OracleRunner.Tally("call/ents/ret args");

            // 1 argument: absolute 0x8000.
            byte[] args1 = { 0xC4, 0x00, 0x00, 0x80, 0x00 };
            // 2 arguments: absolute 0x8000 + local :B (B + 0x30).
            byte[] args2 = { 0xC4, 0x00, 0x00, 0x80, 0x00, 0xC1, 0x30 };
            // 3 arguments: + local short (B + 5*4).
            byte[] args3 = { 0xC4, 0x00, 0x00, 0x80, 0x00, 0xC1, 0x30, 0x45 };
            byte[][] argSets = { args1, args2, args3 };

            for (int n = 1; n <= 3; n++)
            {
                byte[] argBytes = argSets[n - 1];
                byte[] code = RoundTripProgram(argBytes, (byte)n, out int callLen);
                OracleRunner.MemCell[] check = new OracleRunner.MemCell[5 + n];
                check[0] = new OracleRunner.MemCell(NewB + 0, 4, 0);        // PREVB
                check[1] = new OracleRunner.MemCell(NewB + 4, 4, 0);        // RETA
                check[2] = new OracleRunner.MemCell(NewB + 8, 4, 0);        // SP
                check[3] = new OracleRunner.MemCell(NewB + 12, 4, 0);       // AUX
                check[4] = new OracleRunner.MemCell(NewB + 16, 4, 0);       // N
                for (int k = 0; k < n; k++)
                {
                    check[5 + k] = new OracleRunner.MemCell(NewB + 20 + (uint)k * 4, 4, 0);
                }
                OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), FrameSeed(), check,
                    functionalInstructions: 5, microCompletions: 4);
                tally.Count($"args{n}", r);

                // Manual-layout cross-check of the argument EAs and RETA.
                if (r.Outcome == OracleRunner.Outcome.Match)
                {
                    OracleRunner.RunMicroOnly(code, Seed(), FrameSeed(), check, out uint[] vals, microCompletions: 4);
                    Assert.That(vals[1], Is.EqualTo(Program + (uint)callLen), $"args{n}: RETA = after the last argument");
                    Assert.That(vals[4], Is.EqualTo((uint)n), $"args{n}: N");
                    Assert.That(vals[5], Is.EqualTo(0x8000u), $"args{n}: arg1 EA (absolute)");
                    if (n >= 2)
                    {
                        Assert.That(vals[6], Is.EqualTo(OldB + 0x30), $"args{n}: arg2 EA (local :B)");
                    }
                    if (n >= 3)
                    {
                        Assert.That(vals[7], Is.EqualTo(OldB + 5 * 4), $"args{n}: arg3 EA (local short)");
                    }
                }
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// SIX arguments, the linkage loader's exact CALL shape (2026-09-02).
        /// The loader's CALL at PSEG 0xB001D34D is <c>c3 b0 01 dd 6f 06 5b 4e 4a
        /// 4b 4c 4d</c> = CALL to an ENTS with SIX short-local :B argument
        /// operands; on the microword lane it ran the target ENTS TWICE for the
        /// one call (B pushed a second frame), where the functional lane ran it
        /// once - the first divergence of the whole loader run, found by the
        /// windowed-trace hunt. This reproduces that exact argument count and
        /// operand form in isolation.
        /// <para>RESULT (2026-09-02): it MATCHES - so the six-argument count and
        /// short-local operand form ALONE do NOT trigger the double frame. The
        /// loader's trigger is context-dependent: the CALL is made from inside
        /// an already-entered frame (a prior ENTS at 0xB001D319), with tightly
        /// packed frames (B 0x2748/0x27BC/0x2820, ~0x74 apart) and the loader's
        /// own SP/TOS. This test stays as a NARROWING negative: the plain 6-arg
        /// CALL/ENTS is correct; the next step is a nested-call reproduction.</para>
        /// </summary>
        [Test]
        public void Oracle_CallEnts_SixArgs_LoaderShape()
        {
            var tally = new OracleRunner.Tally("call/ents/ret 6 args (loader shape)");

            // The loader's six argument operands, verbatim: short-local :B forms
            // 0x5b/0x4e/0x4a/0x4b/0x4c/0x4d (each B + (code-0x40)*4).
            byte[] args6 = { 0x5B, 0x4E, 0x4A, 0x4B, 0x4C, 0x4D };
            byte[] code = RoundTripProgram(args6, 6, out int callLen);

            OracleRunner.MemCell[] check = new OracleRunner.MemCell[5 + 6];
            check[0] = new OracleRunner.MemCell(NewB + 0, 4, 0);        // PREVB
            check[1] = new OracleRunner.MemCell(NewB + 4, 4, 0);        // RETA
            check[2] = new OracleRunner.MemCell(NewB + 8, 4, 0);        // SP
            check[3] = new OracleRunner.MemCell(NewB + 12, 4, 0);       // AUX
            check[4] = new OracleRunner.MemCell(NewB + 16, 4, 0);       // N
            for (int k = 0; k < 6; k++)
            {
                check[5 + k] = new OracleRunner.MemCell(NewB + 20 + (uint)k * 4, 4, 0);
            }

            OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), FrameSeed(), check,
                functionalInstructions: 5, microCompletions: 4);
            if (r.Micro != null)
            {
                TestContext.Out.WriteLine($"6-arg CALL/ENTS: B(micro)=0x{r.Micro.B:X8} (one frame = 0x{NewB:X8}); {r.Outcome} {r.Diff}");
            }
            tally.Count("6 args", r);
            tally.AssertAndPrint();
        }

        /// <summary>
        /// CALLG (265B -&gt; 000320B): the subroutine address is a GENERAL operand
        /// (register-mode and :W-constant forms here) - same body as CALL through
        /// 002342B. Round trip with one argument.
        /// </summary>
        [Test]
        public void Oracle_Callg_RoundTrip()
        {
            var tally = new OracleRunner.Tally("callg");

            // Register-mode target: W3 holds the subroutine address.
            {
                byte[] code = new byte[(int)(Target - Program) + 8];
                int i = 0;
                code[i++] = 0xB5;                       // CALLG (265B)
                code[i++] = 0xD2;                       // register operand W3
                code[i++] = 0x01;                       // argcount = 1 (short constant)
                code[i++] = 0xC4;                       // arg1: absolute 0x8000
                code[i++] = 0x00;
                code[i++] = 0x00;
                code[i++] = 0x80;
                code[i++] = 0x00;
                int callLen = i;
                code[i++] = 0x0D;                       // W2 := 5
                code[i++] = 0x05;
                while (i < Target - Program)
                {
                    code[i++] = 0x03;
                }
                code[i++] = 0xB8;                       // ENTS 24
                code[i++] = 0x18;
                code[i++] = 0x0C;                       // W1 := 7
                code[i++] = 0x07;
                code[i++] = 0x80;                       // RET

                OracleState seed = Seed();
                seed.X[2] = Target;                     // W3 = target
                OracleRunner.MemCell[] check =
                {
                    new OracleRunner.MemCell(NewB + 0, 4, 0),
                    new OracleRunner.MemCell(NewB + 4, 4, 0),
                    new OracleRunner.MemCell(NewB + 16, 4, 0),
                    new OracleRunner.MemCell(NewB + 20, 4, 0),
                };
                OracleRunner.Result r = OracleRunner.RunBoth(code, seed, FrameSeed(), check,
                    functionalInstructions: 5, microCompletions: 4);
                tally.Count("callg-reg", r);
                if (r.Outcome == OracleRunner.Outcome.Match)
                {
                    OracleRunner.RunMicroOnly(code, seed, FrameSeed(), check, out uint[] vals, microCompletions: 4);
                    Assert.That(vals[1], Is.EqualTo(Program + (uint)callLen), "CALLG RETA = after the last argument");
                }
            }

            // :W-constant target.
            {
                byte[] code = new byte[(int)(Target - Program) + 8];
                int i = 0;
                code[i++] = 0xB5;                       // CALLG
                code[i++] = 0xCF;                       // :W constant
                code[i++] = (byte)(Target >> 24);
                code[i++] = (byte)(Target >> 16);
                code[i++] = (byte)(Target >> 8);
                code[i++] = (byte)(Target & 0xFF);
                code[i++] = 0x00;                       // argcount = 0
                code[i++] = 0x0D;                       // W2 := 5
                code[i++] = 0x05;
                while (i < Target - Program)
                {
                    code[i++] = 0x03;
                }
                code[i++] = 0xB8;                       // ENTS 24
                code[i++] = 0x18;
                code[i++] = 0x0C;                       // W1 := 7
                code[i++] = 0x07;
                code[i++] = 0x80;                       // RET
                OracleRunner.Result r = OracleRunner.RunBoth(code, Seed(), FrameSeed(), null,
                    functionalInstructions: 5, microCompletions: 4);
                tally.Count("callg-constW", r);
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// CALLG WITH A MEMORY-OPERAND TARGET AND ZERO ARGUMENTS - the exact
        /// shape SINTRAN's swapper uses (PSEG 0x142F: <c>b5 48 00</c> = CALLG
        /// through the local cell B.8, argument count 0), and the shape that
        /// exposed a one-byte-short return address in the boot: the swapper's
        /// RET came back to 0x08001431, the address OF the count operand,
        /// instead of 0x08001432, the byte AFTER it, and executed the count
        /// byte as an opcode.
        /// <para>The rule is the manual's: RET resumes at the byte following
        /// the CALL and its arguments (ND-05.009.4 13.7/13.11 - the fixture's
        /// own remarks say "the byte after the LAST argument operand"). With no
        /// arguments that is the byte after the count operand. Asserted
        /// directly on the RETA frame cell so a shared functional/microword
        /// mistake cannot hide behind an agreeing oracle.</para>
        /// </summary>
        [Test]
        public void Oracle_Callg_MemoryTarget_ZeroArgs_RetaIsAfterTheCountOperand()
        {
            byte[] code = new byte[(int)(Target - Program) + 8];
            int i = 0;
            code[i++] = 0xB5;                       // CALLG (265B)
            code[i++] = 0x48;                       // local short: ea = B + 8*4 = OldB+32
            code[i++] = 0x00;                       // argument count = 0 (short constant)
            int callLen = i;                        // = 3, so RETA must be Program+3
            code[i++] = 0x0D;                       // W2 := 5 (the return point)
            code[i++] = 0x05;
            while (i < Target - Program)
            {
                code[i++] = 0x03;
            }
            code[i++] = 0xB8;                       // ENTS 24
            code[i++] = 0x18;
            code[i++] = 0x0C;                       // W1 := 7
            code[i++] = 0x07;
            code[i++] = 0x80;                       // RET

            OracleRunner.MemCell[] seedCells =
            {
                new OracleRunner.MemCell(OldB + 8, 4, NewB),        // the old frame's SP cell
                new OracleRunner.MemCell(OldB + 32, 4, Target),     // the CALLG target pointer
            };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(NewB + 0, 4, 0),           // PREVB
                new OracleRunner.MemCell(NewB + 4, 4, 0),           // RETA
            };

            OracleState seed = Seed();
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, seedCells, check,
                functionalInstructions: 5, microCompletions: 4);
            var tally = new OracleRunner.Tally("callg-mem-0args");
            tally.Count("callg B.8, 0 args", r);

            // The REGISTER-target twin of the same zero-argument shape, to tell
            // "CALLG with no arguments is broken" apart from "a memory-operand
            // target is broken".
            byte[] rcode = (byte[])code.Clone();
            rcode[1] = 0xD2;                        // register operand W3 instead of B.8
            OracleState rseed = Seed();
            rseed.X[2] = Target;
            tally.Count("callg W3, 0 args", OracleRunner.RunBoth(rcode, rseed, FrameSeed(), check,
                functionalInstructions: 5, microCompletions: 4));

            tally.AssertAndPrint();

            OracleRunner.RunMicroOnly(code, Seed(), seedCells, check, out uint[] vals, microCompletions: 4);
            Assert.That(vals[1], Is.EqualTo(Program + (uint)callLen),
                "RETA must be the byte AFTER the argument-count operand, not the count operand's own address "
                + "(the swapper returned one byte short and executed the count byte as an opcode)");
        }

        /// <summary>
        /// RET (200B) and RETK (201B) against a staged frame: P/L := RETA,
        /// B := PREVB, K := 0 (RET, the entry word's K,ZRO) / K := 1 (RETK's
        /// K,ONE) - both K seed polarities, data-status flags surviving.
        /// </summary>
        [Test]
        public void Oracle_Ret_Retk()
        {
            var tally = new OracleRunner.Tally("ret/retk");
            OracleRunner.MemCell[] frame =
            {
                new OracleRunner.MemCell(OldB + 0, 4, 0x4800),      // PREVB
                new OracleRunner.MemCell(OldB + 4, 4, 0x5300),      // RETA
            };
            byte[][] codes = { new byte[] { 0x80 }, new byte[] { 0x81 } };
            string[] names = { "ret", "retk" };
            for (int op = 0; op < 2; op++)
            {
                for (int k = 0; k <= 1; k++)
                {
                    OracleState seed = new OracleState { B = OldB, K = k, Cry = 1, Sgn = 1 };
                    OracleRunner.Result r = OracleRunner.RunBoth(codes[op], seed, frame, null);
                    tally.Count($"{names[op]} K={k}", r);
                }
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// IFKRET (235B -&gt; 000340B), both polarities: K set -&gt; return through
        /// the RET tail (002540B true-arm joins 002542B) with K REMAINING SET
        /// (no K,ZRO anywhere on the path - the functional Ifkret's documented
        /// fix); K clear -&gt; fall through to the next instruction (002540B's
        /// false arm: JMP 000266B with the CEOPT-armed not-taken advance).
        /// The swapper's hottest return (349 uses - survey section 3).
        /// </summary>
        [Test]
        public void Oracle_Ifkret_BothPolarities()
        {
            var tally = new OracleRunner.Tally("ifkret");
            OracleRunner.MemCell[] frame =
            {
                new OracleRunner.MemCell(OldB + 0, 4, 0x4800),      // PREVB
                new OracleRunner.MemCell(OldB + 4, 4, 0x5300),      // RETA
            };
            byte[] code = { 0x9D };
            for (int k = 0; k <= 1; k++)
            {
                for (int z = 0; z <= 1; z++)
                {
                    OracleState seed = new OracleState { B = OldB, K = k, Zro = z, Ovfl = 1 };
                    OracleRunner.Result r = OracleRunner.RunBoth(code, seed, frame, null);
                    tally.Count($"ifkret K={k} Z={z}", r);
                }
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// COMP2 (10.10, status only - the swapper's 297 uses): first operand to
        /// scratch AM#20 (entry 000030B, PRF,PCONT steps the ORB cursor), second
        /// operand compared by 001130B with the ST,SAVAC compare-status save.
        /// Register, memory and constant operand combinations across BY/H/W.
        /// </summary>
        [Test]
        public void Oracle_Comp2()
        {
            var tally = new OracleRunner.Tally("comp2");
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(OldB + 8, 4, 0x00001234),
                new OracleRunner.MemCell(OldB + 12, 4, 0x80000001),
            };

            // W COMP2 (056B): reg vs reg, reg vs mem, mem vs const, signed edges.
            (uint a, uint b)[] pairs =
            {
                (5, 5), (5, 9), (9, 5),
                (0x80000000, 1), (1, 0x80000000), (0xFFFFFFFF, 0),
            };
            for (int i = 0; i < pairs.Length; i++)
            {
                OracleState seed = new OracleState { B = OldB };
                seed.X[0] = pairs[i].a;
                seed.X[1] = pairs[i].b;
                byte[] code = { 0x2E, 0xD0, 0xD1 };             // W COMP2 W1, W2
                tally.Count($"W reg/reg {i}", OracleRunner.RunBoth(code, seed, mem, null));
            }
            {
                OracleState seed = new OracleState { B = OldB };
                seed.X[0] = 0x1234;
                byte[] code = { 0x2E, 0xD0, 0x42 };             // W COMP2 W1, B.2 (local short = B+8)
                tally.Count("W reg/mem", OracleRunner.RunBoth(code, seed, mem, null));
            }
            {
                OracleState seed = new OracleState { B = OldB };
                byte[] code = { 0x2E, 0x43, 0xCD, 0x77 };       // W COMP2 B.3(=0x80000001), 0x77:B
                tally.Count("W mem/const", OracleRunner.RunBoth(code, seed, mem, null));
            }
            // BY COMP2 (055B) and H COMP2 (176026B) - width-masked compares.
            {
                OracleState seed = new OracleState { B = OldB };
                seed.X[0] = 0x180;                              // BY sees 0x80
                seed.X[1] = 0x27F;                              // BY sees 0x7F
                byte[] code = { 0x2D, 0xD0, 0xD1 };             // BY COMP2 W1, W2
                tally.Count("BY reg/reg", OracleRunner.RunBoth(code, seed, mem, null));
            }
            {
                OracleState seed = new OracleState { B = OldB };
                seed.X[0] = 0x18000;                            // H sees 0x8000
                seed.X[1] = 0x27FFF;                            // H sees 0x7FFF
                byte[] code = { 0xFC, 0x16, 0xD0, 0xD1 };       // H COMP2 W1, W2
                tally.Count("H reg/reg", OracleRunner.RunBoth(code, seed, mem, null));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The AUX cell (newB+12): the REAL microcode's ENTS body never writes it
        /// (carved word by word - 002415B-002454B contain no newB+12 store), so a
        /// pre-existing value SURVIVES. The functional Ents.cs writes AUX := 0
        /// ("initialize to 0 - standard practice", an embellishment beyond the
        /// 13.10 operation list). Microcode is the authority - this micro-only
        /// pin keeps the engine honest, and the oracle round-trip tests above
        /// deliberately run AUX-unseeded (both sides then agree on 0).
        /// KNOWN FUNCTIONAL-CPU DISCREPANCY, documented not fixed from here.
        /// </summary>
        [Test]
        public void Ents_LeavesAuxUntouched_MicroOnly_KnownFunctionalCpuDiscrepancy()
        {
            byte[] code = RoundTripProgram(Array.Empty<byte>(), 0, out _);
            OracleRunner.MemCell[] seedMem =
            {
                new OracleRunner.MemCell(OldB + 8, 4, NewB),
                new OracleRunner.MemCell(NewB + 12, 4, 0xDEADBEEF),     // pre-existing AUX content
            };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(NewB + 12, 4, 0),
                new OracleRunner.MemCell(NewB + 0, 4, 0),
            };
            OracleRunner.RunMicroOnly(code, Seed(), seedMem, check, out uint[] vals, microCompletions: 4);
            Assert.That(vals[0], Is.EqualTo(0xDEADBEEFu),
                "the real ENTS microcode must leave the AUX cell untouched (the functional CPU zeroes it - documented discrepancy)");
            Assert.That(vals[1], Is.EqualTo(OldB), "PREVB still written around it");
        }

        /// <summary>
        /// KNOWN FUNCTIONAL-CPU DISCREPANCY (adjudicated 2026-08-11, milestone 8;
        /// also gated in the golden-vector sweep - CALL_ret/CALL_retk at exactly
        /// 1 diverge each): RET with PREVB == 0 and the STU trap DISABLED
        /// (TE bit 34B clear). The functional Ret.cs ABORTS the return
        /// (TrapStackUnderflow -&gt; ST bit 34B, PC advances past the RET). The
        /// REAL microcode's carved arm (002543B true -&gt; 002554B -&gt;
        /// 012615B-012622B: domain regs equal, TE bit clear -&gt; S1 |= bit 34B,
        /// POPRET -&gt; 002555B-002557B) sets the SAME status bit but then
        /// COMPLETES the return: B := PREVB (0), L := RETA, execution resumes AT
        /// RETA. Microcode is the authority; this probe asserts the divergence
        /// and goes red the day the functional CPU is aligned - then flip the
        /// sweep gate and this test.
        /// </summary>
        [Test]
        public void Ret_UnderflowDisabled_KnownFunctionalCpuDiscrepancy_Probe()
        {
            // B = 0x4000 with a zeroed frame: PREVB = RETA = 0.
            OracleState seed = new OracleState { B = 0x4000 };
            OracleRunner.MemCell[] frame =
            {
                new OracleRunner.MemCell(0x4000, 4, 0),
                new OracleRunner.MemCell(0x4004, 4, 0),
            };
            OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0x80 }, seed, frame, null);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Diverge),
                "expected the adjudicated underflow divergence - if this MATCHES, the functional CPU was aligned: retire this probe and the sweep gate");
            Assert.That(r.Diff, Does.Contain("P="), $"the divergence must be the resume point: {r.Diff}");
            // The microword side's own semantics, pinned hard: return COMPLETED.
            Assert.That(r.Micro!.P, Is.EqualTo(0u), "microcode resumes AT RETA (0)");
            Assert.That(r.Micro.B, Is.EqualTo(0u), "B := PREVB (0)");
            Assert.That(r.Micro.L, Is.EqualTo(0u), "L := RETA (0)");
            // Both sides agree on the STU status bit (S1 bit 34B = bit 28) - the
            // OracleState does not carry it, so read it off the micro run only
            // via the sweep vector (final st bit 28 matches there).
        }
    }
}
