// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Exhaustive condition code tests: all 16 conditions x all 16 NZVC flag patterns = 256 cases.
/// Truth table verified against SPARC v8 Architecture Manual Table F-7.
/// </summary>
[TestFixture]
public class ConditionCodeExhaustiveTests
{
    private CpuState _state;

    [SetUp]
    public void SetUp()
    {
        _state = default;
        _state.Version = 7;
        _state.NWindows = 7;
    }

    // Truth table: for each NZVC pattern (4 bits = 16 values), the expected result
    // for each of the 16 conditions. Indexed as expectedICC[nzvc][cond].
    // Generated from SPARC v8 spec Table F-7 condition definitions.
    private static readonly bool[,] ExpectedICC = ComputeTruthTable();

    private static bool[,] ComputeTruthTable()
    {
        bool[,] table = new bool[16, 16];
        for (int nzvc = 0; nzvc < 16; nzvc++)
        {
            int n = (nzvc >> 3) & 1;
            int z = (nzvc >> 2) & 1;
            int v = (nzvc >> 1) & 1;
            int c = nzvc & 1;

            table[nzvc, 0] = false;                                    // BN: Never
            table[nzvc, 1] = z != 0;                                   // BE: Z
            table[nzvc, 2] = z != 0 || (n ^ v) != 0;                  // BLE: Z | (N^V)
            table[nzvc, 3] = (n ^ v) != 0;                            // BL: N^V
            table[nzvc, 4] = c != 0 || z != 0;                        // BLEU: C | Z
            table[nzvc, 5] = c != 0;                                   // BCS: C
            table[nzvc, 6] = n != 0;                                   // BNEG: N
            table[nzvc, 7] = v != 0;                                   // BVS: V
            table[nzvc, 8] = true;                                     // BA: Always
            table[nzvc, 9] = z == 0;                                   // BNE: ~Z
            table[nzvc, 10] = z == 0 && (n ^ v) == 0;                 // BG: ~(Z | (N^V))
            table[nzvc, 11] = (n ^ v) == 0;                           // BGE: ~(N^V)
            table[nzvc, 12] = c == 0 && z == 0;                       // BGU: ~(C | Z)
            table[nzvc, 13] = c == 0;                                  // BCC: ~C
            table[nzvc, 14] = n == 0;                                  // BPOS: ~N
            table[nzvc, 15] = v == 0;                                  // BVC: ~V
        }
        return table;
    }

    private static readonly string[] CondNames =
    {
        "BN", "BE", "BLE", "BL", "BLEU", "BCS", "BNEG", "BVS",
        "BA", "BNE", "BG", "BGE", "BGU", "BCC", "BPOS", "BVC"
    };

    /// <summary>
    /// Test all 256 combinations of 16 conditions x 16 NZVC flag patterns.
    /// </summary>
    [Test]
    public void EvaluateICC_Full256TruthTable()
    {
        int failures = 0;
        for (int nzvc = 0; nzvc < 16; nzvc++)
        {
            _state.ICC_N = (nzvc >> 3) & 1;
            _state.ICC_Z = (nzvc >> 2) & 1;
            _state.ICC_V = (nzvc >> 1) & 1;
            _state.ICC_C = nzvc & 1;

            for (int cond = 0; cond < 16; cond++)
            {
                bool expected = ExpectedICC[nzvc, cond];
                bool actual = ConditionCodes.EvaluateICC(ref _state, cond);

                if (actual != expected)
                {
                    failures++;
                    Assert.Fail($"ICC mismatch: NZVC={nzvc:X1} ({_state.ICC_N}{_state.ICC_Z}{_state.ICC_V}{_state.ICC_C}) " +
                        $"cond={CondNames[cond]}: expected={expected}, got={actual}");
                }
            }
        }

        Assert.That(failures, Is.EqualTo(0), $"ICC truth table: {failures}/256 failures");
    }

    /// <summary>
    /// Test all 64 combinations of 4 FCC values x 16 FP conditions.
    /// FCC: 0=EQ, 1=LT, 2=GT, 3=UN
    /// </summary>
    [Test]
    public void EvaluateFCC_Full64TruthTable()
    {
        // FP branch conditions truth table per SPARC v8 spec Table F-8
        // Row = fcc (0=EQ, 1=LT, 2=GT, 3=UN)
        // Col = condition (0=FBN, 1=FBNE, 2=FBLG, 3=FBUL, 4=FBL, 5=FBUG, 6=FBG, 7=FBU,
        //                  8=FBA, 9=FBE, 10=FBUE, 11=FBGE, 12=FBUGE, 13=FBLE, 14=FBULE, 15=FBO)
        //
        // Conditions decoded: FBNE=LT|GT|UN, FBLG=LT|GT, FBUL=UN|LT, FBL=LT, FBUG=UN|GT, FBG=GT, FBU=UN
        //   FBE=EQ, FBUE=UN|EQ, FBGE=EQ|GT, FBUGE=UN|EQ|GT, FBLE=EQ|LT, FBULE=UN|EQ|LT, FBO=EQ|LT|GT
        bool[,] expected = {
            //       N     NE    LG    UL    L     UG    G     U     A     E     UE    GE    UGE   LE    ULE   O
            // fcc=0 (EQ)
            { false, false, false, false, false, false, false, false,
              true,  true,  true,  true,  true,  true,  true,  true },
            // fcc=1 (LT): NE=T, LG=T, UL=T, L=T, UG=F, G=F, U=F, E=F, UE=F, GE=F, UGE=F, LE=T, ULE=T, O=T
            { false, true,  true,  true,  true,  false, false, false,
              true,  false, false, false, false, true,  true,  true },
            // fcc=2 (GT): NE=T, LG=T, UL=F, L=F, UG=T, G=T, U=F, E=F, UE=F, GE=T, UGE=T, LE=F, ULE=F, O=T
            { false, true,  true,  false, false, true,  true,  false,
              true,  false, false, true,  true,  false, false, true },
            // fcc=3 (UN): NE=T, LG=F, UL=T, L=F, UG=T, G=F, U=T, E=F, UE=T, GE=F, UGE=T, LE=F, ULE=T, O=F
            { false, true,  false, true,  false, true,  false, true,
              true,  false, true,  false, true,  false, true,  false },
        };

        int failures = 0;
        for (int fcc = 0; fcc < 4; fcc++)
        {
            _state.FSR = (uint)(fcc << 10); // Set FCC field

            for (int cond = 0; cond < 16; cond++)
            {
                bool exp = expected[fcc, cond];
                bool act = ConditionCodes.EvaluateFCC(ref _state, cond);

                if (act != exp)
                {
                    failures++;
                    Assert.Fail($"FCC mismatch: fcc={fcc} cond={cond}: expected={exp}, got={act}");
                }
            }
        }

        Assert.That(failures, Is.EqualTo(0), $"FCC truth table: {failures}/64 failures");
    }

    /// <summary>
    /// Verify SetICCAdd produces correct flags for boundary values.
    /// </summary>
    [Test]
    [TestCase(0u, 0u, 0u, 0, 1, 0, 0, TestName = "Add_0_0")]
    [TestCase(1u, 1u, 2u, 0, 0, 0, 0, TestName = "Add_1_1")]
    [TestCase(0x7FFFFFFFu, 1u, 0x80000000u, 1, 0, 1, 0, TestName = "Add_MaxPos_1_Overflow")]
    [TestCase(0xFFFFFFFFu, 1u, 0u, 0, 1, 0, 1, TestName = "Add_MaxUns_1_Carry")]
    [TestCase(0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFEu, 1, 0, 0, 1, TestName = "Add_MaxUns_MaxUns")]
    [TestCase(0x80000000u, 0x80000000u, 0u, 0, 1, 1, 1, TestName = "Add_MinNeg_MinNeg_OverflowCarry")]
    [TestCase(0x80000000u, 0x7FFFFFFFu, 0xFFFFFFFFu, 1, 0, 0, 0, TestName = "Add_MinNeg_MaxPos")]
    public void SetICCAdd_BoundaryValues(uint s1, uint s2, uint res, int eN, int eZ, int eV, int eC)
    {
        ConditionCodes.SetICCAdd(ref _state, s1, s2, res);
        Assert.That(_state.ICC_N, Is.EqualTo(eN), "N flag");
        Assert.That(_state.ICC_Z, Is.EqualTo(eZ), "Z flag");
        Assert.That(_state.ICC_V, Is.EqualTo(eV), "V flag");
        Assert.That(_state.ICC_C, Is.EqualTo(eC), "C flag");
    }

    [Test]
    [TestCase(0u, 0u, 0u, 0, 1, 0, 0, TestName = "Sub_0_0")]
    [TestCase(5u, 3u, 2u, 0, 0, 0, 0, TestName = "Sub_5_3")]
    [TestCase(0u, 1u, 0xFFFFFFFFu, 1, 0, 0, 1, TestName = "Sub_0_1_Borrow")]
    [TestCase(0x80000000u, 1u, 0x7FFFFFFFu, 0, 0, 1, 0, TestName = "Sub_MinNeg_1_Overflow")]
    [TestCase(0x7FFFFFFFu, 0xFFFFFFFFu, 0x80000000u, 1, 0, 1, 1, TestName = "Sub_MaxPos_Neg1_Overflow")]
    [TestCase(100u, 100u, 0u, 0, 1, 0, 0, TestName = "Sub_Equal")]
    public void SetICCSub_BoundaryValues(uint s1, uint s2, uint res, int eN, int eZ, int eV, int eC)
    {
        ConditionCodes.SetICCSub(ref _state, s1, s2, res);
        Assert.That(_state.ICC_N, Is.EqualTo(eN), "N flag");
        Assert.That(_state.ICC_Z, Is.EqualTo(eZ), "Z flag");
        Assert.That(_state.ICC_V, Is.EqualTo(eV), "V flag");
        Assert.That(_state.ICC_C, Is.EqualTo(eC), "C flag");
    }

    /// <summary>
    /// v9 XCC truth table - same conditions as ICC but using CCR bits 7-4.
    /// </summary>
    [Test]
    public void EvaluateXCC_Full256TruthTable()
    {
        _state.Version = 9;

        int failures = 0;
        for (int nzvc = 0; nzvc < 16; nzvc++)
        {
            // Set XCC in CCR bits 7-4
            _state.CCR = (byte)(nzvc << 4);

            for (int cond = 0; cond < 16; cond++)
            {
                bool expected = ExpectedICC[nzvc, cond]; // Same truth table
                bool actual = ConditionCodes.EvaluateXCC(ref _state, cond);

                if (actual != expected)
                {
                    failures++;
                    Assert.Fail($"XCC mismatch: NZVC={nzvc:X1} cond={CondNames[cond]}: expected={expected}, got={actual}");
                }
            }
        }

        Assert.That(failures, Is.EqualTo(0), $"XCC truth table: {failures}/256 failures");
    }

    /// <summary>
    /// v9 register branch conditions.
    /// </summary>
    [Test]
    [TestCase(1, 0L, true, TestName = "BRZ_Zero")]
    [TestCase(1, 1L, false, TestName = "BRZ_NonZero")]
    [TestCase(1, -1L, false, TestName = "BRZ_Negative")]
    [TestCase(2, 0L, true, TestName = "BRLEZ_Zero")]
    [TestCase(2, -5L, true, TestName = "BRLEZ_Negative")]
    [TestCase(2, 5L, false, TestName = "BRLEZ_Positive")]
    [TestCase(3, -1L, true, TestName = "BRLZ_Negative")]
    [TestCase(3, 0L, false, TestName = "BRLZ_Zero")]
    [TestCase(3, 1L, false, TestName = "BRLZ_Positive")]
    [TestCase(5, 1L, true, TestName = "BRNZ_Positive")]
    [TestCase(5, -1L, true, TestName = "BRNZ_Negative")]
    [TestCase(5, 0L, false, TestName = "BRNZ_Zero")]
    [TestCase(6, 1L, true, TestName = "BRGZ_Positive")]
    [TestCase(6, 0L, false, TestName = "BRGZ_Zero")]
    [TestCase(6, -1L, false, TestName = "BRGZ_Negative")]
    [TestCase(7, 0L, true, TestName = "BRGEZ_Zero")]
    [TestCase(7, 1L, true, TestName = "BRGEZ_Positive")]
    [TestCase(7, -1L, false, TestName = "BRGEZ_Negative")]
    public void EvaluateRegCondition(int rcond, long value, bool expected)
    {
        Assert.That(ConditionCodes.EvaluateRegCondition(value, rcond), Is.EqualTo(expected));
    }
}
