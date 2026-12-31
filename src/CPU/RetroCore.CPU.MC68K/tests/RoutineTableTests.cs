//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The table a CPU calls its instructions through holds, at each level, the routine the dispatch table
    /// names for that opcode.
    /// </summary>
    [TestFixture]
    public unsafe class RoutineTableTests
    {
        /// <summary>
        /// Every one of the 65,536 opcodes leads to its handler.
        /// </summary>
        /// <param name="level">
        /// The processor.
        /// </param>
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        [TestCase(CpuLevel.M68020)]
        [TestCase(CpuLevel.M68030)]
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void EachOpcode_HoldsTheAddressOfItsHandler(CpuLevel level)
        {
            OpHandler[] handlers = DispatchTableBuilder.BuildTable(level);
            delegate*<ref CpuState, ushort, void>* routines = RoutineTable.For(level);

            Assert.That(handlers, Has.Length.EqualTo(65536));
            int wrong = 0;
            for (int i = 0; i < handlers.Length; i++)
            {
                if ((IntPtr)routines[i] != handlers[i].Method.MethodHandle.GetFunctionPointer()) wrong++;
            }
            Assert.That(wrong, Is.Zero);
        }

        /// <summary>
        /// All CPUs of a level share one table, and each level has its own.
        /// </summary>
        [Test]
        public void EachLevel_HasOneTable_ForAllItsCpus()
        {
            IntPtr first = (IntPtr)RoutineTable.For(CpuLevel.M68000);
            IntPtr again = (IntPtr)RoutineTable.For(CpuLevel.M68000);
            IntPtr otherLevel = (IntPtr)RoutineTable.For(CpuLevel.M68020);
            Assert.That(again, Is.EqualTo(first));
            Assert.That(otherLevel, Is.Not.EqualTo(first));
        }
    }
}
