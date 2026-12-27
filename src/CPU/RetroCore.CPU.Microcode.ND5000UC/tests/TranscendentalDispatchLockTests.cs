//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Blind-spot LOCK for the ND-5000 float transcendental family (Phase-1 classification,
    /// 2026-07-29). The JSON sweep only tells us these instructions DIVERGE; it never proves
    /// WHY. A per-microword trace of <c>F1 SQRT</c> (Sweep_TraceOneVector) settled the question:
    ///
    ///   * SQRT dispatches to CS entry 0o1477 (=831 decimal) and executes a REAL bit-by-bit
    ///     square-root refinement loop at CS 0o20411-0o20417 (SC5 converges
    ///     0x400000 -> 0x600000 -> 0x700000 -> ... -> 0x748D2Fh). It is NOT an immediate G,OOPS
    ///     and NOT a trap to a SINTRAN/software math routine.
    ///
    /// CONCLUSION: the ~216 transcendental sweep diverges are a GENUINE microword native-float
    /// codec bring-up (the codec currently returns the result with Sign forced set - "sqrt
    /// returns negative" - and a mantissa close-but-not-equal to the functional native-float
    /// golden). They are therefore NOT "expected-faithful" the way packed-BCD Z/S is; they are
    /// real work. This fixture pins that classification so a future dispatch-map regeneration
    /// cannot silently turn any transcendental into an unmapped ILLEG or a no-op without a
    /// loud test failure.
    ///
    /// The entry addresses below are the labe-backed [V] values in DispatchMapB30.g.cs. ALL
    /// TWELVE transcendental mnemonics carry a real dispatch entry - SQRT, SIN, ASIN, COS, ACOS,
    /// TAN, ATAN, ATAN2, EXP, ALOG, ALOG2, ALOG10 (each F and D). NOTE the reconstructed map
    /// labels the single-arg trig entries with truncated symbols SI1/ASI1/TA1/ATA1 (= SIN/ASIN/
    /// TAN/ATAN) - there is NO unmapped transcendental gap, every one runs microcode.
    /// </summary>
    [TestFixture]
    public class TranscendentalDispatchLockTests
    {
        private const int NoopEntry = 130;   // octal 000202 - a lone G,OOPS word (the "no real work" sentinel)
        private const uint Program = 0x5000;

        // opcode (F1 / D1 form) -> expected CS entry. F and D land on adjacent entries because the
        // dispatch splits the datatype into a separate microprogram (F=single, D=double).
        // The F2/F3/F4 and D2/D3/D4 siblings are opcode+1..+3 mapping to the SAME entry (verified
        // in DispatchMapB30.g.cs) - locking the F1/D1 anchor is enough to catch a dropped family.
        private static readonly (string Name, int F1Opcode, int F1Entry, int D1Opcode, int D1Entry)[] Mapped =
        {
            ("SQRT",   64724, 831, 64728, 833),
            ("SIN",    65368, 748, 65412, 750),   // labelled SI1  in the reconstructed map
            ("ASIN",   65372, 752, 65416, 754),   // labelled ASI1
            ("COS",    65376, 756, 65420, 758),
            ("ACOS",   65380, 760, 65424, 762),
            ("TAN",    65384, 764, 65428, 766),   // labelled TA1
            ("ATAN",   65388, 768, 65432, 771),   // labelled ATA1
            ("ATAN2",  65392, 776, 65436, 779),
            ("EXP",    65396, 783, 65440, 785),
            ("ALOG",   65400, 787, 65444, 789),
            ("ALOG2",  65404, 791, 65448, 793),
            ("ALOG10", 65408, 795, 65452, 797),
        };

        /// <summary>
        /// Every mapped transcendental must resolve to its exact labe-backed CS entry - never -1
        /// (ILLEG) and never the NOOP entry. A dispatch-map regen that renumbers or drops a
        /// transcendental family fails here instead of silently shipping a no-op.
        /// </summary>
        [Test]
        public void AllMappedTranscendentals_DispatchToTheirRealCsEntry()
        {
            Assert.Multiple(() =>
            {
                foreach ((string name, int f1, int fEntry, int d1, int dEntry) in Mapped)
                {
                    for (int slot = 0; slot < 4; slot++)
                    {
                        Assert.That(DispatchMapB30.Lookup(f1 + slot), Is.EqualTo(fEntry),
                            $"F{slot + 1} {name} (opcode {f1 + slot}) must dispatch to CS entry {fEntry}");
                        Assert.That(DispatchMapB30.Lookup(d1 + slot), Is.EqualTo(dEntry),
                            $"D{slot + 1} {name} (opcode {d1 + slot}) must dispatch to CS entry {dEntry}");
                        // A real microprogram, not the NOOP/G,OOPS sentinel.
                        Assert.That(fEntry, Is.Not.EqualTo(NoopEntry), $"{name} F entry must be real microcode");
                        Assert.That(dEntry, Is.Not.EqualTo(NoopEntry), $"{name} D entry must be real microcode");
                    }
                }
            });
        }

        /// <summary>
        /// Cross-check that the single-argument trig family (SIN/ASIN/TAN/ATAN), whose F1 opcodes
        /// are taken straight from the FLOAT_MATH_{sin,asin,tan,atan}.json corpus byte streams
        /// (0xFF58/0xFF5C/0xFF68/0xFF6C), resolves to REAL microcode - NOT ILLEG (-1) and NOT the
        /// NOOP sentinel. This guards the easily-missed fact that these entries carry TRUNCATED
        /// labels (SI1/ASI1/TA1/ATA1) in the reconstructed map, so a naive "grep for SIN" search
        /// would wrongly conclude they are unimplemented. They are implemented.
        /// </summary>
        [Test]
        public void SingleArgTrig_CorpusOpcodes_ResolveToRealMicrocode()
        {
            (string Name, int Op)[] corpusF1 =
            {
                ("SIN",  65368), // 0xFF58 - FLOAT_MATH_sin.json
                ("ASIN", 65372), // 0xFF5C - FLOAT_MATH_asin.json
                ("TAN",  65384), // 0xFF68 - FLOAT_MATH_tan.json
                ("ATAN", 65388), // 0xFF6C - FLOAT_MATH_atan.json
            };
            Assert.Multiple(() =>
            {
                foreach ((string name, int op) in corpusF1)
                {
                    int entry = DispatchMapB30.Lookup(op);
                    Assert.That(entry, Is.Not.EqualTo(-1), $"F1 {name} (opcode {op}) must be mapped, not ILLEG");
                    Assert.That(entry, Is.Not.EqualTo(NoopEntry), $"F1 {name} must be real microcode, not NOOP");
                }
            });
        }

        /// <summary>
        /// Execution proof that <c>F1 SQRT</c> runs REAL microcode rather than a stub: sqrt of a
        /// non-zero positive float operand advances P past the instruction and writes a NON-ZERO
        /// result into A1 (the float X-bank slot Wrf[4]). This invariant holds BOTH under today's
        /// buggy native-float codec (which returns a wrong, sign-set value) AND after the codec is
        /// fixed (sqrt of a positive value is non-zero) - so it will not need editing when the codec
        /// lands. It deliberately does NOT assert the exact result bits (that is the open codec work,
        /// tracked by the JSON sweep). Operand bytes are the corpus "F1 sqrt $1065353216" stream:
        /// FC D4 (F1 SQRT) CF (constant mode) 3F 80 00 00 (0x3F800000 big-endian).
        /// </summary>
        [Test]
        public void SqrtF1_ExecutesRealMicrocode_WritesNonZeroResult()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.Regs.P = Program;
            cpu.State.Mpc = NoopEntry;

            // FC D4 CF 3F 80 00 00 = F1 SQRT $0x3F800000, then NOOP (0x03) as the terminator.
            byte[] code = { 0xFC, 0xD4, 0xCF, 0x3F, 0x80, 0x00, 0x00, 0x03 };
            for (uint i = 0; i < code.Length; i++) cpu.Memory.Write(Program + i, 1, code[i]);

            cpu.Regs.Wrf[4] = 0; // A1 result slot pre-cleared so a write is observable.

            // Run one macro instruction to completion (the SQRT convergence loop is ~70+ microwords).
            cpu.StepOneMacroInstruction(); // prime: the NoopEntry prologue only fetches the first instr
            cpu.StepOneMacroInstruction(); // execute F1 SQRT

            Assert.Multiple(() =>
            {
                Assert.That(cpu.Regs.P, Is.GreaterThan(Program),
                    "P must advance past F1 SQRT - proves it executed and did not ILLEG/hang");
                Assert.That(cpu.Regs.Wrf[4], Is.Not.EqualTo(0u),
                    "sqrt of a non-zero positive float must write a non-zero result into A1 " +
                    "(proves the real convergence microcode ran, not a no-op stub)");
            });
        }

        // Single-argument F1 transcendentals: (name, 2-byte big-endian opcode). ATAN2 is excluded -
        // it is a TWO-operand instruction with a different operand-stream length. Opcodes are the F1
        // forms verified against DispatchMapB30.g.cs and the FLOAT_MATH corpus byte streams.
        private static readonly (string Name, byte Hi, byte Lo)[] SingleArgTranscendentals =
        {
            ("SQRT",   0xFC, 0xD4),
            ("SIN",    0xFF, 0x58),
            ("ASIN",   0xFF, 0x5C),
            ("COS",    0xFF, 0x60),
            ("ACOS",   0xFF, 0x64),
            ("TAN",    0xFF, 0x68),
            ("ATAN",   0xFF, 0x6C),
            ("EXP",    0xFF, 0x74),
            ("ALOG",   0xFF, 0x78),
            ("ALOG2",  0xFF, 0x7C),
            ("ALOG10", 0xFF, 0x80),
        };

        /// <summary>
        /// End-to-end execution proof for EVERY single-argument transcendental (not just SQRT):
        /// each F1 opcode with a constant float operand must dispatch, run its microprogram to the
        /// instruction boundary, and advance P past the full 7-byte instruction (2-byte opcode +
        /// CF-mode 4-byte constant) - proving the microcode actually runs rather than trapping
        /// ILLEG on the opcode or hanging. This is the invariant that survives the pending
        /// native-float codec fix; it deliberately asserts NOTHING about the (currently wrong)
        /// result value. Closes the blind spot where only SQRT had an execution test.
        /// </summary>
        [Test]
        [TestCaseSource(nameof(SingleArgTranscendentals))]
        public void EverySingleArgTranscendental_RunsToInstructionBoundary((string Name, byte Hi, byte Lo) op)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.Regs.P = Program;
            cpu.State.Mpc = NoopEntry;

            // <opcode-hi> <opcode-lo> CF 3F 80 00 00 = Fn OP $0x3F800000, then NOOP (0x03).
            byte[] code = { op.Hi, op.Lo, 0xCF, 0x3F, 0x80, 0x00, 0x00, 0x03 };
            for (uint i = 0; i < code.Length; i++) cpu.Memory.Write(Program + i, 1, code[i]);

            cpu.StepOneMacroInstruction(); // prime the NoopEntry prologue
            cpu.StepOneMacroInstruction(); // execute Fn OP

            // 2-byte opcode + 5-byte constant operand = 7 bytes consumed; the terminating G,OOPS
            // then also fetches the following NOOP opcode (the documented "G,OOPS fetches N+1"
            // boundary), so P lands at Program+8. Asserting >= Program+7 proves the full instruction
            // was consumed regardless of that trailing fetch.
            Assert.That(cpu.Regs.P, Is.GreaterThanOrEqualTo(Program + 7u),
                $"F1 {op.Name} must run to the instruction boundary (its full 7 bytes consumed) - " +
                "proves the microprogram executed, did not ILLEG on the opcode, and did not hang");
        }

        /// <summary>
        /// BLIND-SPOT COVERAGE (2026-07-29): ATAN2 and BICONV carry real B30 dispatch entries
        /// (776 and 850) yet their goldens live ONLY in TestData/JsonTests/FloatMath/, NOT in the
        /// swept Comprehensive/ dir - so the three-core JSON sweep never exercises them (the same
        /// class of gap the sweep code flags for HCONV). Until they are added to the Comprehensive
        /// corpus, this test is their only guard: it proves both dispatch to real microcode and run
        /// their microprogram to the instruction boundary. Operand streams are the FloatMath corpus
        /// first-case bytes (register-mode operands 0xD0/0xD1). NOTE the OTHER eight converters
        /// (byconv/byconr/dconv/fconr/fconv/hconr/wconr/wconv) resolve to -1 (unmapped) - a suspected
        /// dispatch-map reconstruction gap tracked in project_nd5000_validation_roadmap, deliberately
        /// NOT locked here because "unmapped" is likely the bug, not the intended state.
        /// </summary>
        [Test]
        public void MappedButUnswept_Atan2AndBiconv_DispatchAndExecute()
        {
            // (name, opcode-hi, opcode-lo, expected entry, operand bytes) - 2-byte opcode then the
            // register-mode operand selectors from the corpus. ATAN2 is 2-arg (a1,a2), BICONV 1-arg.
            (string Name, byte Hi, byte Lo, int Entry, byte[] Operands)[] cases =
            {
                ("ATAN2",  0xFF, 0x70, 776, new byte[] { 0xD0, 0xD1 }),
                // 0xFD58 is `F BICONV`: source F, target BI -> FCONVBI @001561 = 881 (the LABE names
                // are <source>CONV<target>). It was locked at 850 = BICONVF (BI -> F) while the whole
                // convert grid was dispatched backwards; the direction was corrected 2026-09-08 when
                // the swapper's `h wconv $1000224124,r2` read a WORD and answered 2067B (ND5000UC
                // run652). IntConvertDispatchDirectionTests pins all 30 opcodes against the LABE.
                ("BICONV", 0xFD, 0x58, 881, new byte[] { 0xD0, 0xD1 }),
            };

            Assert.Multiple(() =>
            {
                foreach ((string name, byte hi, byte lo, int entry, byte[] operands) in cases)
                {
                    int op = (hi << 8) | lo;
                    Assert.That(DispatchMapB30.Lookup(op), Is.EqualTo(entry),
                        $"{name} (opcode {op}) must dispatch to real CS entry {entry}");

                    CpuND5000UC cpu = new CpuND5000UC();
                    cpu.Cs.LoadImage(Path.Combine(
                        TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
                    cpu.Memory = new ArrayMicroMemory(256 * 1024);
                    cpu.Regs.P = Program;
                    cpu.State.Mpc = NoopEntry;
                    cpu.Regs.Wrf[4] = 0x40400000; // A1 = a nonzero float operand
                    cpu.Regs.Wrf[5] = 0x40400000; // A2 = second operand for ATAN2

                    uint len = 2u + (uint)operands.Length; // opcode + operand selectors
                    cpu.Memory.Write(Program, 1, hi);
                    cpu.Memory.Write(Program + 1, 1, lo);
                    for (uint i = 0; i < operands.Length; i++)
                        cpu.Memory.Write(Program + 2 + i, 1, operands[i]);
                    cpu.Memory.Write(Program + len, 1, 0x03); // NOOP terminator

                    cpu.StepOneMacroInstruction(); // prime
                    cpu.StepOneMacroInstruction(); // execute

                    Assert.That(cpu.Regs.P, Is.GreaterThanOrEqualTo(Program + len),
                        $"{name} must run to the instruction boundary (its {len} bytes consumed) - " +
                        "proves the microprogram executed rather than ILLEG/hang");
                }
            });
        }
    }
}
