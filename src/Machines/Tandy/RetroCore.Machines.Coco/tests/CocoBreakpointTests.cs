//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>A breakpoint stops the machine in front of the instruction, and its chips with it.</summary>
    [TestFixture]
    public sealed class CocoBreakpointTests
    {
        private const ushort Program = 0x2000;

        // NOP, LDA #$55, NOP, BRA back.
        private static readonly byte[] Code = { 0x12, 0x86, 0x55, 0x12, 0x20, 0xFA };

        [Test]
        public void Coco1() => Check(new Coco1Machine());

        [Test]
        public void Coco2() => Check(new Coco2Machine());

        [Test]
        public void Coco3() => Check(new Coco3Machine());

        private static void Check(CocoMachineBase machine)
        {
            for (int i = 0; i < Code.Length; i++) machine.Bus.WriteMemory((uint)(Program + i), Code[i]);
            machine.Cpu6809.Registers.PC = Program;
            BreakpointCheck.StopsStepsAndGoesOn(machine, Program + 3, Program + 4, () => machine.Cpu6809.Registers.A);
        }
    }
}
