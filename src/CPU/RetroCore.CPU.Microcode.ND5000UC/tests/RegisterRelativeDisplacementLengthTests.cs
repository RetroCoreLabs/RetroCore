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
    /// A store through a register-relative byte-displacement operand (`Wn =: Rm.(disp:B)`,
    /// specifiers 0xF4-0xF7) consumes exactly its three bytes, for every register pair, on both
    /// engines.
    /// </summary>
    /// <remarks>
    /// B31 cause 5 (ND5000UC BUGS.md, 2026-09-27): in CPU-STAT's heap helper the microword CPU
    /// retired <c>23 F6 6C  w4 =: r3.(0x6C)</c> at 0x08004156 with NPC = 0x0800415A - four bytes -
    /// so the <c>ret</c> at 0x08004159 was skipped and the trap handler's <c>entt</c> at 0x0800415A
    /// ran outside any trap (state trace armed at the getb boundary, second pass). The same shape
    /// <c>20 F5 6C  w1 =: r2.(0x6C)</c> at 0x08004134 consumed three. The register-form control
    /// (`Wn =: Rm`) gives the fixed prefetch offset the microword P carries.
    /// </remarks>
    [TestFixture]
    public class RegisterRelativeDisplacementLengthTests
    {
        private const uint Base = 0x2000;

        [TestCase(0x20, 0xF5, TestName = "w1_store_r2_disp_length")]
        [TestCase(0x23, 0xF6, TestName = "w4_store_r3_disp_length")]
        [TestCase(0x23, 0xF5, TestName = "w4_store_r2_disp_length")]
        [TestCase(0x20, 0xF6, TestName = "w1_store_r3_disp_length")]
        [TestCase(0x0F, 0xF4, TestName = "w4_load_r1_disp_length")]
        [TestCase(0x23, 0xF7, TestName = "w4_store_r4_disp_length")]
        public void ByteDisplacementStore_ConsumesThreeBytes(int opcode, int specifier)
        {
            MacroOracleState seed = new MacroOracleState { B = Base };
            seed.X[0] = 0x3000; seed.X[1] = 0x3100; seed.X[2] = 0x3200; seed.X[3] = 0x3300;   // r1..r4 point at RAM

            byte[] regForm = { (byte)opcode, 0xD0 };                       // Wn =: r1 (2 bytes) - the control
            MacroInstructionOracle.Result control = MacroInstructionOracle.RunBoth(regForm, seed, Base, (MacroInstructionOracle.MemCell[]?)null, null);
            long offset = (long)control.Micro.P - control.Functional.P;

            byte[] dispForm = { (byte)opcode, (byte)specifier, 0x6C };    // Wn =: Rm.(0x6C) (3 bytes)
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(dispForm, seed, Base, (MacroInstructionOracle.MemCell[]?)null, null);

            TestContext.Out.WriteLine($"0x{opcode:X2} 0x{specifier:X2}: control func P={control.Functional.P:X8} micro P={control.Micro.P:X8} (offset {offset}); disp form func P={r.Functional.P:X8} micro P={r.Micro.P:X8}");
            Assert.That((long)r.Micro.P - r.Functional.P, Is.EqualTo(offset),
                $"the byte-displacement form must advance P by its 3 bytes like the functional engine; micro=0x{r.Micro.P:X8} func=0x{r.Functional.P:X8}");
        }
    }
}
