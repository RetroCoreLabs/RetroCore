//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// INDEPENDENT, MANUAL-DERIVED hard-assert coverage for the ND-5000 integer SHIFT family
    /// (shl = logical shift, sha = arithmetic shift, shr = ROTATE). Part of the no-blind-spots
    /// coverage audit (COVERAGE-AUDIT-PLAN-2026-07-29.md).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists / the blind spot it closes.</b> Every golden vector in the
    /// SHIFT corpus (SHIFT_shl.json / SHIFT_sha.json / SHIFT_shr.json) was GENERATED from the
    /// functional <c>CpuND500</c>, so <c>JsonVectorSweepTests</c> is blind by construction to any bug
    /// shared by both cores. WORSE, the SHIFT corpus is exceptionally thin: all 324 cases per file use
    /// the <b>single</b> shift count <c>$1</c> (left-by-one) with a b.0 memory operand. That means the
    /// corpus NEVER exercises: shift-by-0 (identity), any right shift (negative count), SHA sign
    /// extension, SHR rotation, IOV (abs(count) &gt;= width), the Z=1 result, or the S=1 result. These
    /// tests pin all of those to values derived by hand from the ND-500 Reference Manual (§10.24 SHL,
    /// §10.25 SHA, §10.26 SHR), the real B30/A30 microcode trace, and nd500x
    /// <c>docs/instruction-reference/SHIFT.md</c> + <c>src/cpu/instructions/SHIFT/*.c</c> - NOT by
    /// running either core. They hard-assert the GROUND-TRUTH microword engine (memory result via
    /// <c>r.MicroMem</c>, flags via <c>r.Micro</c>); the functional value is surfaced only in the
    /// failure message for triage.</para>
    ///
    /// <para><b>Instruction shape (from the corpus encoding, values only invented).</b> Each SHIFT is
    /// two operands: operand[0] = the value, read-modify-WRITE, in memory as <c>b.0</c> (specifier
    /// byte <c>0x40</c>, base register B seeded to 8192); operand[1] = a signed-byte shift count as a
    /// SHORT CONSTANT (specifier byte 0x00-0x3F, SIGN-EXTENDED per ND-500 Ref Manual Table 13:
    /// 0x00-0x1F = 0..31, 0x20-0x3F = -32..-1 - CpuND500.Fetch.cs:621-629, "nd500x and the ND-5000
    /// microword agree"). The result is written BACK to the memory operand, so the tests assert
    /// memory, not a register.</para>
    ///
    /// <para><b>Direction convention (microcode + manual authoritative).</b> POSITIVE count = LEFT
    /// shift/rotate; NEGATIVE count = RIGHT shift/rotate. Microcode: positive -&gt; _PSC branch
    /// (Q,Q*LOG / Q,Q*ROT), negative -&gt; _NSC branch (Q,Q/LOG / Q,Q/ARI / Q,Q/ROT). nd500x SHIFT.md
    /// cores SHL_C_1 003260 / SHA_C_1 003277 / SHR_C_1 003316.</para>
    ///
    /// <para><b>FLAG FINDING - the task premise "C = last bit shifted out" is WRONG for ND-500.</b>
    /// The manual lists ONLY Z and S for SHL/SHA/SHR; by Reference-Manual rule 4040 ("data status bits
    /// not mentioned are always cleared") K, C, O are CLEARED unconditionally. The microcode write cell
    /// is <c>ALU,A</c> (pass-through) whose carry/overflow are 0, then <c>ST,SAVA</c> saves them. So C
    /// is NEVER the shifted-out bit; C == 0 regardless of whether a 1 or a 0 was shifted/rotated out.
    /// The "both polarities" cases below drive the shifted-out bit = 1 AND = 0 and assert C STAYS 0 in
    /// both - proving the ND-500 does not behave like a generic carry-collecting shifter. (Authority
    /// rule: real B30 microcode + manual win. nd500x Shl.c/Sha.c/Shr.c agree: only Z,S set, C/O/K
    /// cleared.)</para>
    ///
    /// <para>Status-bit layout (nd5000-microcode skill / NDIX trap.h): Z=bit5, C=bit6, S=bit7, O=bit9;
    /// <see cref="MacroOracleState"/> normalises each to 0/1.</para>
    /// </remarks>
    [TestFixture]
    public class ShiftManualCoverageTests
    {
        private const uint B = 8192;   // base register / b.0 memory-operand address

        // ---- shared harness helpers -------------------------------------------------------------

        /// <summary>
        /// Run one SHIFT: seed the width-wide <paramref name="value"/> into memory at the b.0 operand
        /// address B, execute <paramref name="code"/> (opcode + 0x40 b.0 operand + short-constant count
        /// byte) one macro instruction on both engines, and read the result back from memory at B.
        /// </summary>
        private static MacroInstructionOracle.Result RunShift(byte[] code, uint value, byte width)
        {
            MacroOracleState seed = new MacroOracleState();
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(B, width, value) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(B, width, 0) };
            return MacroInstructionOracle.RunBoth(code, seed, B, memSeed, memCheck);
        }

        /// <summary>
        /// SHIFT run that HARD-FAILS (red) when the microword engine throws on an undecoded/unsupported
        /// path (used for the IOV cases, whose microcode path is less travelled). A coverage gap is a
        /// REAL defect that must stay visible as a failing test - never a skip. (Ronny: failed tests are
        /// not to be given open/skipped.)
        /// </summary>
        private static MacroInstructionOracle.Result RunShiftGuarded(byte[] code, uint value, byte width, string gap)
        {
            try
            {
                return RunShift(code, value, width);
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.Fail($"{gap}: {ex.Message}");
                throw;   // unreachable (Assert.Fail throws) - satisfies the compiler
            }
        }

        /// <summary>Hard-assert the width-wide memory result and the four main status bits.</summary>
        private static void AssertShift(MacroInstructionOracle.Result r, uint mem,
            int z, int s, int c, int o, string what)
        {
            Assert.That(r.MicroMem[0], Is.EqualTo(mem), $"{what}: mem (func={r.FunctionalMem[0]:X8})");
            Assert.That(r.Micro.Zro, Is.EqualTo(z), $"{what}: Z (func={r.Functional.Zro})");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), $"{what}: S (func={r.Functional.Sgn})");
            Assert.That(r.Micro.Cry, Is.EqualTo(c), $"{what}: C (func={r.Functional.Cry})");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), $"{what}: O (func={r.Functional.Ovfl})");
        }

        // Short-constant shift-count encodings (specifier byte, sign-extended per Table 13):
        //   $0=0x00 $1=0x01 $2=0x02 $4=0x04 $7=0x07 $8=0x08 $15=0x0F $16=0x10 $31=0x1F
        //   $-1=0x3F $-2=0x3E $-8=0x38 $-15=0x31 $-16=0x30 $-31=0x21 $-32=0x20

        // =========================================================================================
        // SHL - Logical shift.  BY=0xFCA8, H=0xFCA9, W=0xFCAA  (manual §10.24, 176250B-176252B)
        //   positive = shift LEFT zero-fill ; negative = shift RIGHT zero-fill ; Z,S only; C,O,K=0.
        //   IOV when abs(count) >= width (destination unchanged, manual 6.5.3.1).
        // =========================================================================================

        [Test]
        public void ShlWord_LeftRightZeroFillFlags()
        {
            byte w = 4;
            // count 0 = identity (loop counter zero -> no Q pass). all flags clear.
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x00 }, 0x00000005, w), 0x00000005, 0, 0, 0, 0, "W SHL 5<<0 (identity)");
            // left by 4.
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x04 }, 0x00000001, w), 0x00000010, 0, 0, 0, 0, "W SHL 1<<4");
            // MSB=1 shifted OUT to give 0: Z=1; shifted-out bit was 1 but C STAYS 0 (rule 4040).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x01 }, 0x80000000, w), 0x00000000, 1, 0, 0, 0, "W SHL 0x80000000<<1 (zero, out=1,C=0)");
            // sign becomes set; shifted-out bit was 0.
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x01 }, 0x40000000, w), 0x80000000, 0, 1, 0, 0, "W SHL 0x40000000<<1 (S=1)");
            // right (negative count) logical, LSB out = 0.
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x3F }, 0x00000010, w), 0x00000008, 0, 0, 0, 0, "W SHL 0x10>>1 (logical right)");
            // right logical, LSB shifted OUT was 1 -> C STAYS 0 (other polarity of the out-bit).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x3F }, 0x80000001, w), 0x40000000, 0, 0, 0, 0, "W SHL 0x80000001>>1 (out=1,C=0,zero-fill)");
            // right by 31 logical.
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x21 }, 0xFFFFFFFF, w), 0x00000001, 0, 0, 0, 0, "W SHL 0xFFFFFFFF>>31 (logical)");
            // right to zero (Z polarity).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x3F }, 0x00000001, w), 0x00000000, 1, 0, 0, 0, "W SHL 1>>1 (zero)");
            // max VALID left shift (31): whole value shifts out -> 0 (this is NOT IOV; 31 < width).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x1F }, 0x00000002, w), 0x00000000, 1, 0, 0, 0, "W SHL 2<<31 (all-out zero, valid)");
            // max valid left shift setting the sign bit.
            AssertShift(RunShift(new byte[] { 0xFC, 0xAA, 0x40, 0x1F }, 0x00000001, w), 0x80000000, 0, 1, 0, 0, "W SHL 1<<31 (S=1)");
        }

        [Test]
        public void ShlByteHalf_BoundaryFlags()
        {
            // BY (width 8).
            AssertShift(RunShift(new byte[] { 0xFC, 0xA8, 0x40, 0x01 }, 0x01, 1), 0x02, 0, 0, 0, 0, "BY SHL 1<<1");
            AssertShift(RunShift(new byte[] { 0xFC, 0xA8, 0x40, 0x01 }, 0xFF, 1), 0xFE, 0, 1, 0, 0, "BY SHL 0xFF<<1 (out=1,C=0,S=1)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xA8, 0x40, 0x01 }, 0x40, 1), 0x80, 0, 1, 0, 0, "BY SHL 0x40<<1 (S=1)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xA8, 0x40, 0x01 }, 0x80, 1), 0x00, 1, 0, 0, 0, "BY SHL 0x80<<1 (zero, out=1,C=0)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xA8, 0x40, 0x3F }, 0x10, 1), 0x08, 0, 0, 0, 0, "BY SHL 0x10>>1");
            AssertShift(RunShift(new byte[] { 0xFC, 0xA8, 0x40, 0x3F }, 0x03, 1), 0x01, 0, 0, 0, 0, "BY SHL 0x03>>1 (out=1,C=0)");

            // H (width 16).
            AssertShift(RunShift(new byte[] { 0xFC, 0xA9, 0x40, 0x01 }, 0x0001, 2), 0x0002, 0, 0, 0, 0, "H SHL 1<<1");
            AssertShift(RunShift(new byte[] { 0xFC, 0xA9, 0x40, 0x01 }, 0x8000, 2), 0x0000, 1, 0, 0, 0, "H SHL 0x8000<<1 (zero, out=1,C=0)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xA9, 0x40, 0x01 }, 0x4000, 2), 0x8000, 0, 1, 0, 0, "H SHL 0x4000<<1 (S=1)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xA9, 0x40, 0x38 }, 0x0100, 2), 0x0001, 0, 0, 0, 0, "H SHL 0x0100>>8 (logical)");
        }

        // IOV: abs(count) >= width raises Illegal Operand Value; per manual 6.5.3.1 (and nd500x Shl.c)
        // the DESTINATION IS NOT CHANGED. We assert the memory operand is left intact. Guarded because
        // the IOV microcode path is less travelled than the normal loop.
        [Test]
        public void Shl_IllegalOperandValue_DestinationUnchanged()
        {
            const string gapBy = "BY SHL count $8 >= width 8 (IOV) - dest must be unchanged (manual 6.5.3.1)";
            MacroInstructionOracle.Result rBy = RunShiftGuarded(new byte[] { 0xFC, 0xA8, 0x40, 0x08 }, 0xAA, 1, gapBy);
            Assert.That(rBy.MicroMem[0], Is.EqualTo(0xAAu),
                $"BY SHL IOV: destination must be unchanged per manual 6.5.3.1 (func={rBy.FunctionalMem[0]:X8})");

            const string gapW = "W SHL count $-32 (abs 32 >= width 32) IOV - dest must be unchanged";
            MacroInstructionOracle.Result rW = RunShiftGuarded(new byte[] { 0xFC, 0xAA, 0x40, 0x20 }, 0x12345678, 4, gapW);
            Assert.That(rW.MicroMem[0], Is.EqualTo(0x12345678u),
                $"W SHL IOV: destination must be unchanged per manual 6.5.3.1 (func={rW.FunctionalMem[0]:X8})");
        }

        // =========================================================================================
        // SHA - Arithmetic shift.  BY=0xFCAB, H=0xFCAC, W=0xFCAD  (manual §10.25, 176253B-176255B)
        //   positive = LEFT (== logical left, zero-fill) ; negative = arithmetic RIGHT (SIGN EXTEND).
        //   Z,S only; C,O,K=0.  Core SHA_C_1 003277; right = Q,Q/ARI 003311 (replicates sign).
        // =========================================================================================

        [Test]
        public void ShaWord_SignPreserveAndFill()
        {
            byte w = 4;
            AssertShift(RunShift(new byte[] { 0xFC, 0xAD, 0x40, 0x00 }, 0x00000005, w), 0x00000005, 0, 0, 0, 0, "W SHA 5<<0 (identity)");
            // LEFT is identical to logical left: -4 << 1 = -8.
            AssertShift(RunShift(new byte[] { 0xFC, 0xAD, 0x40, 0x01 }, 0xFFFFFFFC, w), 0xFFFFFFF8, 0, 1, 0, 0, "W SHA -4<<1 (S=1)");
            // RIGHT sign-extends a NEGATIVE value: -16 >> 1 = -8 (sign preserved).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAD, 0x40, 0x3F }, 0xFFFFFFF0, w), 0xFFFFFFF8, 0, 1, 0, 0, "W SHA -16>>1 (sign preserve)");
            // RIGHT on a POSITIVE value zero-fills the top: 16 >> 1 = 8.
            AssertShift(RunShift(new byte[] { 0xFC, 0xAD, 0x40, 0x3F }, 0x00000010, w), 0x00000008, 0, 0, 0, 0, "W SHA 16>>1 (positive)");
            // FULL sign FILL: INT_MIN >> 31 (arithmetic) = -1 (all ones).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAD, 0x40, 0x21 }, 0x80000000, w), 0xFFFFFFFF, 0, 1, 0, 0, "W SHA INT_MIN>>31 (sign fill -> -1)");
            // -1 >> 1 arithmetic stays -1 (sign preservation, non-zero).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAD, 0x40, 0x3F }, 0xFFFFFFFF, w), 0xFFFFFFFF, 0, 1, 0, 0, "W SHA -1>>1 (stays -1)");
            // positive value right-shifted to zero (Z polarity).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAD, 0x40, 0x3F }, 0x00000001, w), 0x00000000, 1, 0, 0, 0, "W SHA 1>>1 (zero)");
        }

        [Test]
        public void ShaByteHalf_SignFill()
        {
            // BY (width 8).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAB, 0x40, 0x3F }, 0x80, 1), 0xC0, 0, 1, 0, 0, "BY SHA 0x80>>1 (sign fill -> 0xC0)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xAB, 0x40, 0x3E }, 0xF0, 1), 0xFC, 0, 1, 0, 0, "BY SHA -16>>2 (sign fill -> 0xFC)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xAB, 0x40, 0x07 }, 0x01, 1), 0x80, 0, 1, 0, 0, "BY SHA 1<<7 (max valid, S=1)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xAB, 0x40, 0x02 }, 0x40, 1), 0x00, 1, 0, 0, 0, "BY SHA 0x40<<2 (zero)");

            // H (width 16).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAC, 0x40, 0x31 }, 0x8000, 2), 0xFFFF, 0, 1, 0, 0, "H SHA INT_MIN>>15 (sign fill -> 0xFFFF)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xAC, 0x40, 0x0F }, 0x0001, 2), 0x8000, 0, 1, 0, 0, "H SHA 1<<15 (S=1)");
        }

        // =========================================================================================
        // SHR - Rotational shift (ROTATE, not logical right).  BY=0xFCAE, H=0xFCAF, W=0xFCB0
        //   (manual §10.26, 176256B-176260B)
        //   positive = rotate LEFT (Q,Q*ROT 003334) ; negative = rotate RIGHT (Q,Q/ROT 003330).
        //   Bits wrap around (none lost). Z,S only; C,O,K=0.
        //   NOTE (documented divergence, nd500x SHIFT.md): the microcode + Reference Manual §10.26 both
        //   say positive = LEFT; the older nd500x Shr.c header once claimed positive = RIGHT
        //   "empirically vs nd500-as". We assert the MICROCODE/MANUAL direction (positive = rotate LEFT)
        //   against the ground-truth microword engine. If the microword diverges this test is a REAL
        //   finding (stays RED until adjudicated) - never skipped.
        // =========================================================================================

        [Test]
        public void ShrWord_RotateLeftRightWrap()
        {
            byte w = 4;
            AssertShift(RunShift(new byte[] { 0xFC, 0xB0, 0x40, 0x00 }, 0x00000001, w), 0x00000001, 0, 0, 0, 0, "W SHR 1 rot 0 (identity)");
            // rotate LEFT by 1: MSB wraps to LSB. 0x80000000 -> 0x00000001 (distinguishes L from R).
            AssertShift(RunShift(new byte[] { 0xFC, 0xB0, 0x40, 0x01 }, 0x80000000, w), 0x00000001, 0, 0, 0, 0, "W SHR 0x80000000 rotL1 (MSB wraps)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xB0, 0x40, 0x01 }, 0x00000001, w), 0x00000002, 0, 0, 0, 0, "W SHR 1 rotL1");
            AssertShift(RunShift(new byte[] { 0xFC, 0xB0, 0x40, 0x01 }, 0x40000000, w), 0x80000000, 0, 1, 0, 0, "W SHR 0x40000000 rotL1 (S=1)");
            // rotate RIGHT by 1 (negative count): LSB wraps to MSB.
            AssertShift(RunShift(new byte[] { 0xFC, 0xB0, 0x40, 0x3F }, 0x00000001, w), 0x80000000, 0, 1, 0, 0, "W SHR 1 rotR1 (LSB wraps, S=1)");
            AssertShift(RunShift(new byte[] { 0xFC, 0xB0, 0x40, 0x3F }, 0x80000000, w), 0x40000000, 0, 0, 0, 0, "W SHR 0x80000000 rotR1");
            // all-ones rotates to all-ones; the bit wrapped out is 1 but C STAYS 0.
            AssertShift(RunShift(new byte[] { 0xFC, 0xB0, 0x40, 0x01 }, 0xFFFFFFFF, w), 0xFFFFFFFF, 0, 1, 0, 0, "W SHR 0xFFFFFFFF rotL1 (out=1,C=0)");
            // only zero rotates to zero (Z polarity).
            AssertShift(RunShift(new byte[] { 0xFC, 0xB0, 0x40, 0x01 }, 0x00000000, w), 0x00000000, 1, 0, 0, 0, "W SHR 0 rotL1 (zero)");
        }

        [Test]
        public void ShrByteHalf_RotateWrap()
        {
            // BY (width 8): rotate LEFT 0x81 by 1 = 0x03 (bit7 -> bit0).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAE, 0x40, 0x01 }, 0x81, 1), 0x03, 0, 0, 0, 0, "BY SHR 0x81 rotL1");
            // rotate RIGHT 0x01 by 1 = 0x80 (bit0 -> bit7).
            AssertShift(RunShift(new byte[] { 0xFC, 0xAE, 0x40, 0x3F }, 0x01, 1), 0x80, 0, 1, 0, 0, "BY SHR 0x01 rotR1 (S=1)");

            // H (width 16): rotate LEFT 0x8000 by 1 = 0x0001; rotate RIGHT 0x0001 by 1 = 0x8000.
            AssertShift(RunShift(new byte[] { 0xFC, 0xAF, 0x40, 0x01 }, 0x8000, 2), 0x0001, 0, 0, 0, 0, "H SHR 0x8000 rotL1");
            AssertShift(RunShift(new byte[] { 0xFC, 0xAF, 0x40, 0x3F }, 0x0001, 2), 0x8000, 0, 1, 0, 0, "H SHR 0x0001 rotR1 (S=1)");
        }
    }
}
