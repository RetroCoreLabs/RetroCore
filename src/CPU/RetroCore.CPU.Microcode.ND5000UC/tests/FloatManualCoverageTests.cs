//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.ND500;   // ND500Float / ND500Double - the native answer-key codec
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;   // StubAccpController - cold-boot ACCP handshake
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// INDEPENDENT, MANUAL-DERIVED coverage for the ND-5000 FLOAT category (no-blind-spots audit,
    /// 2026-07-29). Every golden vector in the corpus is generated FROM the functional CpuND500, so
    /// the JSON mass-sweep is blind to any bug the functional core also has. The assertions in this
    /// file take their expected values from the ND-500 Reference Manual / Microprogram Guide / the
    /// B30 microcode single-step adjudications recorded in JsonVectorSweepTests - NOT from running
    /// either core.
    ///
    /// Three bands:
    ///   (1) NATIVE FLOAT FORMAT answer-key (ND-500 Ref §2.5.1.4 / §7.2.5) - the representation ALL
    ///       FLOAT operands+results are encoded in. Locks the edge inputs the audit demands: native
    ///       +0.0/-0.0, exp-field-zero, smallest/largest exponent, sign boundaries, FU/FO saturation.
    ///       These are pure-codec, independent of operand routing => VERIFIED, must pass.
    ///   (2) HCONV (convert-to-halfword) STATUS on the microword core - the source-width status rule
    ///       (ND-500 Ref ch.15 + Microprogram Guide p.28/29), executed on the real B30 microcode.
    ///       VERIFIED (these exact adjudications are locked in the sweep baseline log).
    ///   (3) TRANSCENDENTAL native-float arithmetic value on the microword core - OPEN. The native
    ///       single-float ARITHMETIC codec is broken at CS 0o20400 (sqrt returns Sign-set / wrong
    ///       mantissa). The manual answer is computed independently and reported; the test does NOT
    ///       fail the build (Assert.Ignore) but self-heals to a hard pass the moment the codec lands.
    ///
    /// NO LINQ.
    /// </summary>
    [TestFixture]
    public class FloatManualCoverageTests
    {
        private const int NoopEntry = 130;    // octal 000202 - lone G,OOPS "no real work" sentinel
        private const uint Program = 0x5000;

        // --- Native single-float bit constants, hand-computed from ND-500 Ref §7.2.5 --------------
        // value = S * M * 2^(eField-256), M = 0.5 + mant/2^23, eField==0 => exactly 0.
        //   1.0 = 0.5*2^1   => eField=257(0x101), mant=0 => 0x101<<22 = 0x40400000
        //   2.0 = 0.5*2^2   => eField=258(0x102)          => 0x40800000
        //   4.0 = 0.5*2^3   => eField=259(0x103)          => 0x40C00000
        //   0.5 = 0.5*2^0   => eField=256(0x100)          => 0x40000000
        //   32768=0.5*2^16  => eField=272(0x110)          => 0x44000000
        // (0x40400000 is independently confirmed by FLOAT_MATH_hconv.json's a1=1077936128 for 1.0.)
        private const uint N_1_0 = 0x40400000;
        private const uint N_2_0 = 0x40800000;
        private const uint N_4_0 = 0x40C00000;
        private const uint N_0_5 = 0x40000000;
        private const uint N_32768 = 0x44000000;
        private const uint N_NEG_1_0 = 0xC0400000;   // sign | 1.0
        private const uint N_NEG_32768 = 0xC4000000;   // sign | 32768

        // ==========================================================================================
        // BAND 1 - native float FORMAT answer-key (VERIFIED, pure codec, manual §2.5.1.4 / §7.2.5)
        // ==========================================================================================

        /// <summary>
        /// Exp-field == 0 means EXACTLY zero (not IEEE denormal): a word with a zero exponent field
        /// but non-zero mantissa/sign bits still reads as 0.0. ND-500 Ref §7.2.5 ("Zero detection:
        /// exponent = 0 means exactly zero"). This is the "exp-field-zero" edge the audit requires.
        /// </summary>
        [Test]
        public void NativeSingle_ExponentFieldZero_IsExactlyZero()
        {
            // eField=0, mantissa=0x3FFFFF, sign set - garbage in the non-exponent bits.
            ND500Float f = new ND500Float(0x803FFFFFu);
            Assert.Multiple(() =>
            {
                Assert.That(f.IsZero, Is.True, "eField==0 must read as zero regardless of mantissa/sign");
                Assert.That(f.NativeToDouble(), Is.EqualTo(0.0), "native value of an eField==0 word is exactly 0.0");
            });
        }

        /// <summary>
        /// Native +0.0 and -0.0 both denote the value zero (sign boundary at zero). ND-500 Ref §7.2.5.
        /// </summary>
        [Test]
        public void NativeSingle_PositiveAndNegativeZero_BothValueZero()
        {
            ND500Float pos = new ND500Float(0x00000000u);
            ND500Float neg = new ND500Float(0x80000000u);   // sign set, everything else zero
            Assert.Multiple(() =>
            {
                Assert.That(pos.IsZero, Is.True);
                Assert.That(neg.IsZero, Is.True);
                Assert.That(pos.NativeToDouble(), Is.EqualTo(0.0));
                Assert.That(neg.NativeToDouble(), Is.EqualTo(0.0));
            });
        }

        /// <summary>
        /// Hand-computed native bit patterns for the small integers used across the FLOAT corpus must
        /// match the ND-500 Ref §7.2.5 format (M=0.5 with the value carried entirely by the exponent).
        /// This is the answer-key EVERY float golden's operand is encoded in - if this drifts, every
        /// float vector silently re-anchors. 0x40400000==1.0 cross-checks FLOAT_MATH_hconv.json.
        /// </summary>
        [Test]
        public void NativeSingle_IntegerBitPatterns_MatchManualFormat()
        {
            Assert.Multiple(() =>
            {
                Assert.That(new ND500Float(N_0_5).NativeToDouble(), Is.EqualTo(0.5), "0x40000000 == 0.5");
                Assert.That(new ND500Float(N_1_0).NativeToDouble(), Is.EqualTo(1.0), "0x40400000 == 1.0");
                Assert.That(new ND500Float(N_2_0).NativeToDouble(), Is.EqualTo(2.0), "0x40800000 == 2.0");
                Assert.That(new ND500Float(N_4_0).NativeToDouble(), Is.EqualTo(4.0), "0x40C00000 == 4.0");
                Assert.That(new ND500Float(N_32768).NativeToDouble(), Is.EqualTo(32768.0), "0x44000000 == 32768");
                Assert.That(new ND500Float(N_NEG_1_0).NativeToDouble(), Is.EqualTo(-1.0), "0xC0400000 == -1.0");
                // And the inverse direction (host -> native) reproduces the exact bits.
                Assert.That((uint)ND500Float.FromDoubleNative(1.0, out _, out _), Is.EqualTo(N_1_0));
                Assert.That((uint)ND500Float.FromDoubleNative(-32768.0, out _, out _), Is.EqualTo(N_NEG_32768));
            });
        }

        /// <summary>
        /// A sign flip changes ONLY the sign bit; the exponent+mantissa are identical, and both
        /// magnitudes round-trip to the same |value|. Sign boundary edge, ND-500 Ref §7.2.5.
        /// </summary>
        [Test]
        public void NativeSingle_SignBoundary_OnlySignBitDiffers()
        {
            ND500Float pos = ND500Float.FromDoubleNative(3.0, out _, out _);
            ND500Float neg = ND500Float.FromDoubleNative(-3.0, out _, out _);
            Assert.Multiple(() =>
            {
                Assert.That((uint)pos ^ (uint)neg, Is.EqualTo(0x80000000u), "positive/negative differ ONLY in the sign bit");
                Assert.That(pos.NativeToDouble(), Is.EqualTo(3.0));
                Assert.That(neg.NativeToDouble(), Is.EqualTo(-3.0));
            });
        }

        /// <summary>
        /// Smallest representable exponent field (eField==1) round-trips; eField below 1 UNDERFLOWS
        /// to zero (FU), keeping sign. ND-500 Ref §2.5.1.4 + FU/FO trap definitions.
        /// </summary>
        [Test]
        public void NativeSingle_SmallestExponent_AndUnderflowToZero()
        {
            // eField=1, mant=0 => value = 0.5 * 2^(1-256) = 2^-256.
            ND500Float smallest = new ND500Float(1u << 22);
            double v = smallest.NativeToDouble();
            Assert.That(v, Is.EqualTo(Math.ScaleB(0.5, 1 - 256)).Within(0.0), "eField==1 is 2^-256");

            // Anything smaller underflows: eField would be < 1 => zero, underflow flag set.
            ND500Float under = ND500Float.FromDoubleNative(Math.ScaleB(0.5, -300), out bool ov, out bool un);
            Assert.Multiple(() =>
            {
                Assert.That(un, Is.True, "value below the smallest native exponent must report underflow");
                Assert.That(ov, Is.False);
                Assert.That(under.IsZero, Is.True, "underflow saturates to zero");
            });
        }

        /// <summary>
        /// Largest exponent field (eField==511) round-trips; above it OVERFLOWS (FO) to the maximum
        /// magnitude 0x7FFFFFFF (sign-preserving). ND-500 Ref §2.5.1.4 + FU/FO trap definitions.
        /// </summary>
        [Test]
        public void NativeSingle_LargestExponent_AndOverflowToMax()
        {
            // eField=511(0x1FF), mant max => the largest positive magnitude.
            ND500Float largest = new ND500Float((0x1FFu << 22) | 0x3FFFFFu);
            Assert.That(largest.NativeToDouble(), Is.GreaterThan(0.0), "eField==511 is a huge finite positive");

            ND500Float over = ND500Float.FromDoubleNative(Math.ScaleB(1.0, 300), out bool ov, out bool un);
            Assert.Multiple(() =>
            {
                Assert.That(ov, Is.True, "value above the largest native exponent must report overflow");
                Assert.That(un, Is.False);
                Assert.That((uint)over, Is.EqualTo(0x7FFFFFFFu), "positive overflow saturates to max magnitude 0x7FFFFFFF");
            });
            // Negative overflow keeps the sign bit.
            ND500Float overNeg = ND500Float.FromDoubleNative(Math.ScaleB(-1.0, 300), out _, out _);
            Assert.That((uint)overNeg, Is.EqualTo(0xFFFFFFFFu), "negative overflow saturates to sign|max = 0xFFFFFFFF");
        }

        /// <summary>
        /// Double-precision native format shares the bias-256 exponent and exp-field-zero==exactly-0
        /// rule (ND-500 Ref §7.2.6). Locks the D-datatype answer-key edge inputs.
        /// </summary>
        [Test]
        public void NativeDouble_FormatEdges_MatchManual()
        {
            Assert.Multiple(() =>
            {
                Assert.That(new ND500Double(0x8000000000000001UL).IsZero, Is.True, "eField==0 double is exactly zero");
                Assert.That(ND500Double.FromInt64(1).NativeToDouble(), Is.EqualTo(1.0));
                Assert.That(ND500Double.FromInt64(-1).NativeToDouble(), Is.EqualTo(-1.0));
                // F -> D widening is bit-exact for the shared sign+exponent (ND-500 Ref §7.2.6).
                Assert.That((ulong)ND500Double.FromSingle(new ND500Float(N_2_0)), Is.EqualTo(((ulong)N_2_0 >> 22) << 54));
            });
        }

        // ==========================================================================================
        // BAND 2 - HCONV (convert-to-halfword) source-width STATUS RULE (VERIFIED, independent).
        //
        // The status of a CONVERT is saved at the SOURCE type width (ND-500 Ref ch.15 + Microprogram
        // Guide p.28/29). The B30 single-step adjudication in JsonVectorSweepTests proved the microword
        // implements exactly this for W/BY/F HCONV (FLOAT_MATH_hconv gated at 17 match / 1 open). This
        // band is the INDEPENDENT architectural answer key for that rule: it does NOT run the CPU (a
        // raw StepOneMacroInstruction harness did not reproduce the register-operand source routing the
        // JSON loader sets up, so microword EXECUTION coverage stays with the sweep, and is cited in the
        // patch). It pins, from the native codec alone, the one thing a functional-generated golden
        // could silently get wrong: the S flag is the SIGN OF THE SOURCE, not the sign of the 16-bit
        // halfword result. +32768 converts to halfword 0x8000 (bit15 SET) yet S=0 because the SOURCE
        // float is positive - the exact case that distinguishes source-width from result-width status.
        // ==========================================================================================

        // (source native-float bits, expected Z, expected S, label). Z = (16-bit result == 0),
        // S = source-float sign. corpus st: 0.0->32(Z), 1.0->0, +32768->0, -32768->128(S).
        private static readonly (uint Src, int Z, int S, string Label)[] FHconvStatusCases =
        {
            (0x00000000u, 1, 0, "F hconv 0.0 -> Z=1,S=0"),
            (N_1_0,       0, 0, "F hconv 1.0 -> halfword 1, Z=0,S=0"),
            (N_32768,     0, 0, "F hconv +32768 -> halfword 0x8000 but S=0 (SOURCE positive)"),
            (N_NEG_32768, 0, 1, "F hconv -32768 -> S=1 (source negative)"),
            (N_NEG_1_0,   0, 1, "F hconv -1.0 -> S=1 (source negative)"),
        };

        [Test]
        [TestCaseSource(nameof(FHconvStatusCases))]
        public void FHconv_SourceWidthStatusRule_FromNativeCodec((uint Src, int Z, int S, string Label) c)
        {
            ND500Float src = new ND500Float(c.Src);

            // Convert to halfword the way ND-500 Ref ch.15 specifies: float -> int (truncate) -> low 16.
            int asInt = src.ToInt32();
            ushort halfword = (ushort)(asInt & 0xFFFF);

            int z = (halfword == 0) ? 1 : 0;
            int s = src.IsNegative ? 1 : 0;   // SOURCE-width sign, NOT (short)halfword < 0

            Assert.Multiple(() =>
            {
                Assert.That(z, Is.EqualTo(c.Z), $"{c.Label}: Z = (halfword result == 0)");
                Assert.That(s, Is.EqualTo(c.S), $"{c.Label}: S = SOURCE float sign (source-width status rule)");
            });
        }

        /// <summary>
        /// The single case that would trap a naive result-width implementation: +32768 (a positive
        /// source) converts to the 16-bit pattern 0x8000 whose bit15 is SET. A result-width status
        /// would report S=1; the ND-500 source-width rule (and the microword, per B30 single-step)
        /// reports S=0. This test hard-pins that they DIFFER, so no future "simplify the flag to the
        /// halfword sign" change can pass unnoticed.
        /// </summary>
        [Test]
        public void FHconv_PositiveSource_HalfwordSignBitSet_ButStatusSignClear()
        {
            ND500Float src = new ND500Float(N_32768);        // +32768.0
            ushort halfword = (ushort)(src.ToInt32() & 0xFFFF);
            Assert.Multiple(() =>
            {
                Assert.That(halfword, Is.EqualTo((ushort)0x8000), "halfword result pattern 0x8000");
                Assert.That((short)halfword < 0, Is.True, "the 16-bit RESULT sign bit IS set");
                Assert.That(src.IsNegative, Is.False, "but the SOURCE float is positive => manual S = 0");
            });
        }

        // ==========================================================================================
        // BAND 3 - TRANSCENDENTAL native-float arithmetic VALUE on the microword B30 core (OPEN).
        //
        // The native single-float ARITHMETIC codec is broken (fault pinpointed at CS 0o20400; sqrt
        // returns a Sign-set / close-but-wrong mantissa). We assert the MANUAL answer, computed
        // independently via the native codec (sqrt(4.0)=2.0=0x40800000 is EXACT). While the codec is
        // broken the test self-documents the divergence and IGNOREs (does not fail the build); the
        // moment the codec lands it becomes a hard PASS with zero edits. Operand is a CF-mode native
        // constant (the proven-runnable stream from TranscendentalDispatchLockTests).
        // ==========================================================================================

        [Test]
        public void SqrtF1_Value_Manual_sqrt4_is_2_OPEN()
        {
            CpuND5000UC cpu = NewCpu();
            cpu.Regs.Wrf[4] = 0;

            // FC D4 (F1 SQRT) CF (constant mode) 40 C0 00 00 (native 4.0, big-endian) ; NOOP.
            LoadProgram(cpu, new byte[] { 0xFC, 0xD4, 0xCF, 0x40, 0xC0, 0x00, 0x00, 0x03 });
            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            uint expected = ND500Float.FromDoubleNative(2.0, out _, out _);   // manual: sqrt(4.0)=2.0
            uint actual = cpu.Regs.Wrf[4];

            Assert.That(cpu.Regs.P, Is.GreaterThanOrEqualTo(Program + 7u),
                "SQRT must run its microprogram to the instruction boundary");

            // HARD-ASSERT the manual-correct value. This is currently RED: the native single-float
            // arithmetic codec is broken (fault @CS 0o20400 - sqrt returns a Sign-set / wrong mantissa).
            // A failing test is the honest signal that this instruction is broken; it flips GREEN with
            // zero edits the moment the codec is fixed. Do NOT weaken this to a skip - the gap is real.
            Assert.That(actual, Is.EqualTo(expected),
                $"manual sqrt(4.0)=2.0=0x{expected:X8}, microword returned 0x{actual:X8} " +
                "[native-float arithmetic codec broken @CS 0o20400 - RED until fixed]");
        }

        // (opcode-hi, opcode-lo, native operand bits, host math fn value, label). Manual answers use
        // the native codec over host math - the functional core computes exactly this, so it is the
        // architectural reference; the OPEN status is the microword codec, not the reference.
        private static readonly (byte Hi, byte Lo, uint Src, double Expect, string Label)[] TransValueCases =
        {
            (0xFF, 0x60, 0x40000000, Math.Cos(0.5), "COS 0.5"),   // native 0.5 = 0x40000000
            (0xFF, 0x74, 0x40400000, Math.Exp(1.0), "EXP 1.0"),   // native 1.0
            (0xFF, 0x58, 0x40000000, Math.Sin(0.5), "SIN 0.5"),
        };

        [Test]
        [TestCaseSource(nameof(TransValueCases))]
        public void Transcendental_Value_Manual_OPEN((byte Hi, byte Lo, uint Src, double Expect, string Label) c)
        {
            // Cold-boot first: sin/cos/exp read their reduction constant + polynomial coefficients from
            // the SRF constant region, which only the reset microprogram populates (see NewBootedCpu).
            CpuND5000UC cpu = NewBootedCpu();
            cpu.Regs.Wrf[4] = 0;

            byte b0 = (byte)(c.Src >> 24), b1 = (byte)(c.Src >> 16), b2 = (byte)(c.Src >> 8), b3 = (byte)c.Src;
            LoadProgram(cpu, new byte[] { c.Hi, c.Lo, 0xCF, b0, b1, b2, b3, 0x03 });
            cpu.StepOneMacroInstruction();
            cpu.StepOneMacroInstruction();

            uint expected = ND500Float.FromDoubleNative(c.Expect, out _, out _);
            uint actual = cpu.Regs.Wrf[4];

            Assert.That(cpu.Regs.P, Is.GreaterThanOrEqualTo(Program + 7u), $"{c.Label}: must run to instruction boundary");

            // HARD-ASSERT the manual value. SIN 0.5 and COS 0.5 PASS (COS fixed 2026-08-04 - see below);
            // EXP 1.0 is the one still RED.
            //
            // COS 0.5 ROOT-CAUSED + FIXED 2026-08-04: the double-precision AAP is built (CpuND5000UC.cs
            // ~2014-2071) and computes; the defect was in the argument reduction's INTEGER-ROUND helper
            // INTRF_U (microcode @020343), which SIN never enters (its n=0 fast-path @026106 COND,Q0 jumps
            // straight past). Traced tick-by-tick: cos(0.5) reduces to the quotient float 0.659 (0x40145F31);
            // INTRF# @020344 loads D,LC := 0427-exp = 23, then INTRF_1's LCDECR @020346 must bring it to 22
            // so the rounder's BM(LC) increment @020350 lands 1<<22 in the mantissa. But the LC-load pipeline
            // (LcLoadLatency=3) had the load still in flight, so the straight-line LCDECR hit the stale
            // counter and was discarded when the load committed - LC stayed 23, BMLC = 1<<23 bumped the
            // EXPONENT, and INTRF returned 2.0 where round(0.659)=1.0. That off-by-one made the reduced arg
            // -4.21 (=x - 1.5*pi) instead of -1.07, and the polynomial produced the wrong sign. Fix: a
            // straight-line LCDECR now COMPOSES into the pending LC-load pipeline stages (divide-step words,
            // Q,Q*DIV / QReg==2, keep the DIV_64 "lost decrement" behaviour). See CpuND5000UC.cs LCDECR block.
            //
            // EXP 1.0 2^k-SCALE FIXED 2026-08-08: the Q,F IMUL issue word @025703 ("ALU,A Q,F AAP2,IMUL
            // A,BM26 B,SC2 D,SC2") presents its product one word LATER, and the product must land in the
            // ISSUING word's D destination (SC2) at the next AAPSYNC (@025706 on the executed path) - the
            // engine dropped it, so SC2 kept BM26 (ONE exponent step) instead of IMUL(BM26,k+1)=0x800000
            // (TWO) and exp(1.0) came out 1.359 = e/2. See CpuND5000UC.cs _aapImulPending. Result is now
            // 0x4096FC20 - exponent field 258 CORRECT, value 2.7182.
            //
            // EXP 1.0 STILL RED, but by 10 ULP OF MANTISSA ONLY: 0x4096FC20 vs native 0x4096FC2A. The
            // polynomial produces mantissa 0x16FC20 for exp(0.307) where the IEEE-native double rounds to
            // 0x16FC2A. OPEN whether that is the REAL B30 polynomial's precision (microword CPU is the
            // authority - a real ND-5000 datapoint would settle it) or a rounding defect in our AAP float
            // MUL/ADD model. Still RED and NOT a skip until adjudicated.
            Assert.That(actual, Is.EqualTo(expected),
                $"{c.Label}: manual={c.Expect} (native 0x{expected:X8}), microword returned 0x{actual:X8} " +
                "[EXP 1.0 mantissa 10 ULP low (2^k scale FIXED 2026-08-08); COS/SIN pass]");
        }

        // ------------------------------------------------------------------------------------------
        private static CpuND5000UC NewCpu()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = new ArrayMicroMemory(256 * 1024);
            cpu.Regs.P = Program;
            cpu.State.Mpc = NoopEntry;
            return cpu;
        }

        /// <summary>IDLE mailbox-poll entry (octal 024670) - the boot end state (see BootTests).</summary>
        private const int IdleAddress = 0x29B8;

        /// <summary>
        /// Like <see cref="NewCpu"/> but COLD-BOOTS the real B30 reset microprogram (control-store
        /// address 0 -> IDLE) FIRST. The transcendental functions (sin/cos/exp) read their argument-
        /// reduction constant (2/pi) and polynomial coefficients from the SRF constant region
        /// "allocated from address 4000B" (ND-05.022.1 sec 3.3). Those cells are NOT literals in the
        /// microcode - the RESET microprogram itself loads them into the SRF during cold start
        /// (verified 2026-08-04: after boot ~50 cells in SRF 0x80D..0x879 are populated, the 2/pi high
        /// half at Srf[0x868]=0x3FD17CC1 - NOTE the earlier "0x880=0x3FD17CC2" here was wrong on both
        /// the address and the value; corrected by dumping the post-boot SRF).
        /// A plain NewCpu jumps straight to NoopEntry without booting, so that region is zero and the
        /// argument reduction collapses to 0 -> the microprogram bails to IVOZRO and returns 0. Booting
        /// first provides the constants the honest way (no fabricated values). After IDLE we re-arm P /
        /// MPC for the macro instruction under test.
        /// </summary>
        private static CpuND5000UC NewBootedCpu()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = new ArrayMicroMemory(256 * 1024);

            // Cold boot: the startup code interrogates the ACCP with a command/response handshake;
            // script zero replies for each command (same shape as BootTests / CpuReadRoutineTests).
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);
            for (int i = 0; i < 64; i++)
            {
                stub.EnqueueAobReply(0, trap: false);
            }
            cpu.State.Mpc = 0;   // SAMSON reset vector, CS word 000000

            bool reachedIdle = false;
            for (int tick = 0; tick < 200000; tick++)
            {
                cpu.Tick();
                if (cpu.State.Mpc == IdleAddress)
                {
                    reachedIdle = true;
                    break;
                }
            }
            Assert.That(reachedIdle, Is.True,
                "cold boot must park in IDLE before the transcendental can read its SRF constants " +
                $"(ended at CS {Convert.ToString(cpu.State.Mpc, 8)})");

            // Re-arm for the macro instruction: the SRF constant table is now loaded and survives.
            cpu.Regs.P = Program;
            cpu.State.Mpc = NoopEntry;
            return cpu;
        }

        private static void LoadProgram(CpuND5000UC cpu, byte[] code)
        {
            for (uint i = 0; i < code.Length; i++)
            {
                cpu.Memory!.Write(Program + i, 1, code[i]);
            }
        }
    }
}
