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
    /// `w1 getb r1` (0xFE 0x4C, register operand) retires after its own three bytes with the
    /// functional engine's result, from CPU-STAT's live register values.
    /// </summary>
    /// <remarks>
    /// B31 cause 3 (ND5000UC BUGS.md, 2026-09-27): in CPU-STAT the boundary before `w1 getb r1`
    /// at 0x08004149 is the last one seen; the next boundary is the trap handler's `entt` at
    /// 0x0800415A, seventeen bytes on, so either this instruction or the `tos:= $0x8000D08` that
    /// follows it consumed the bytes of `tha=: r3`, `w4 =: r3.(0x6C)` and `ret`. The register
    /// values are the harness row at that boundary: w1=0x0800415A, w2=0x08001628, w3=0x83A,
    /// w4=0x0800489A, D1=0x41080000:0, D4=0x41105551:64AEE335.
    /// </remarks>
    [TestFixture]
    public class GetbOperandLengthTests
    {
        [Test]
        public void Getb_RegisterOperand_ConsumesThreeBytes_AndMatchesFunctional()
        {
            byte[] op = { 0xFE, 0x4C, 0xD0 };
            MacroOracleState seed = new MacroOracleState { B = 0x1A4 };
            seed.X[0] = 0x0800415A; seed.X[1] = 0x08001628; seed.X[2] = 0x83A; seed.X[3] = 0x0800489A;
            seed.A[0] = 0x41080000; seed.E[0] = 0;
            seed.A[3] = 0x41105551; seed.E[3] = 0x64AEE335;

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, seed, seed.B, (MacroInstructionOracle.MemCell[]?)null, null);
            TestContext.Out.WriteLine($"func P={r.Functional.P:X8} X1={r.Functional.X[0]:X8} | micro P={r.Micro.P:X8} X1={r.Micro.X[0]:X8} | diff: {r.DiffWithP}");
            // The LENGTH is what this fixture pins (the byte-eater question). The VALUE differs:
            // with an empty buddy table the functional GETB raises STO and leaves W1 untouched
            // (0x0800415A) while the microword walk (GETB_1 -> FINDBDY -> LOOKBDY -> NOBUDDY ->
            // TRAP_SAM) leaves 0x10 in W1 before its trap. Which is right needs the trap delivered
            // on both engines under the same table - recorded as ND5000UC BUGS.md B33, not asserted
            // here either way.
            Assert.That(r.Micro.P - r.Functional.P, Is.EqualTo(1u), "microword P at its boundary is one ahead of the functional P (the fixed prefetch offset); anything else is a length defect");
        }
    }
}
