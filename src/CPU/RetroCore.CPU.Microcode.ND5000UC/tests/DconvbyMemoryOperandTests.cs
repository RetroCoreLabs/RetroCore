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
    /// `d byconv b.0x1C,r1` (0xFD 0x5E, DCONVBY @0o2733) with a B-relative memory operand:
    /// both engines agree and the microword engine does not fault.
    /// </summary>
    /// <remarks>
    /// B31 cause 4 (ND5000UC BUGS.md, 2026-09-27): with cause 3 fixed, CPU-STAT on the ND-5000
    /// microword lane got past its trap handler and stopped at P=0x080040D7 inside
    /// <c>FD 5E 47 D0  d byconv b.0x1C,r1</c> (0x080040D4) with
    /// <c>MICROWORD-FAULT@0o2733 IndexOutOfRangeException</c> thrown from ArrayMicroMemory.Read
    /// under ExecuteBody - a data read at a physical address outside RAM. The seed is the live
    /// frame: B=0x1BC (the heap-init routine's frame), r1 = 0x40000 (the size word), the double
    /// at b.0x1C = 1.0 (the `d add2 b.0x1C,$1.0` just before it).
    /// </remarks>
    [TestFixture]
    public class DconvbyMemoryOperandTests
    {
        [Test]
        public void Dconvby_BRelativeDoubleOperand_MatchesFunctional_NoFault()
        {
            byte[] op = { 0xFD, 0x5E, 0x47, 0xD0 };
            MacroOracleState seed = new MacroOracleState { B = 0x1BC };
            seed.X[0] = 0x00040000;
            ulong one = Aap.DoubleFromDouble(1.0, out _, out _);
            var mem = new[]
            {
                new MacroInstructionOracle.MemCell(0x1BCu + 0x1Cu, 4, (uint)(one >> 32)),
                new MacroInstructionOracle.MemCell(0x1BCu + 0x20u, 4, (uint)one),
            };
            var check = new[]
            {
                new MacroInstructionOracle.MemCell(0x1BCu + 0x1Cu, 4, 0),
                new MacroInstructionOracle.MemCell(0x1BCu + 0x20u, 4, 0),
            };

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, seed, seed.B, mem, check);
            TestContext.Out.WriteLine($"func X1={r.Functional.X[0]:X8} D1={r.Functional.A[0]:X8}:{r.Functional.E[0]:X8} P={r.Functional.P:X8} | micro X1={r.Micro.X[0]:X8} D1={r.Micro.A[0]:X8}:{r.Micro.E[0]:X8} P={r.Micro.P:X8} | mem micro={r.MicroMem[0]:X8}:{r.MicroMem[1]:X8} | diff: {r.DiffWithP}");
            Assert.That(r.Match, Is.True, r.Diff);
        }
    }
}
