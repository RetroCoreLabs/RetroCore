//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

using RetroCore.CPU.SPARC;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// A small loop at address 0 of a Sun whose caches are on, and the check that the CPU sees what
    /// the debugger writes into an instruction and into data the caches already hold.
    /// </summary>
    /// <remarks>
    /// The machine's own test puts <see cref="Words"/> into memory, maps the first page for the
    /// supervisor (read, write, execute, cacheable) and turns the caches on; the CPU stands at 0.
    /// Encodings: SPARC Version 8 manual, appendix B.
    /// </remarks>
    public static class SunCachedLoop
    {
        /// <summary>
        /// The data address of the loop, far enough from the code for a cache line of its own.
        /// </summary>
        private const uint Data = 0x400;
        private const int LoopStart = 2;
        private const int LoopWords = 5;

        /// <summary>
        /// The program, from address 0.
        /// </summary>
        public static readonly uint[] Words =
        {
            0x8210_2000u | Data,   // mov  0x400, %g1
            0x8810_2077u,          // mov  0x77, %g4
            0xC820_6000u,          // st   %g4, [%g1]: from the second time on it hits the line
            0xC400_6004u,          // ld   [%g1 + 4], %g2
            0x8610_2111u,          // mov  0x111, %g3
            0x10BF_FFFDu,          // ba   to the st
            0x0100_0000u,          // nop
        };

        /// <summary>
        /// Runs the loop, writes with the debugger, and runs it on.
        /// </summary>
        /// <param name="machine">
        /// The machine, ready to run at address 0.
        /// </param>
        /// <param name="cpu">
        /// Its CPU.
        /// </param>
        /// <param name="watched">
        /// A data breakpoint is set: the debugger then stands in the CPU's way to memory.
        /// </param>
        public static void SeesDebuggerWrites(MachineBase machine, SPARCCpu cpu, bool watched)
        {
            if (watched) cpu.WatchLogicalAccesses((_, _, _, _, _, _) => { });
            machine.Run(LoopStart + (3 * LoopWords));
            Assert.That(cpu.ReadIntegerRegister(2), Is.EqualTo(0u), "the loop runs: the data before the write");
            Assert.That(cpu.ReadIntegerRegister(3), Is.EqualTo(0x111u), "the instruction before the write");
            Assert.That(cpu.ReadByteForDebugger(Data + 3), Is.EqualTo(0x77), "the debugger sees what the program stored");
            Assert.That(new SPARCDisassembler(cpu).DisassembleSingleInstruction(Data), Does.Contain("77"), "and so does the disassembly");

            cpu.WriteByteForDebugger(Data + 5, 0xAB);
            cpu.WriteByteForDebugger((4 * 4) + 3, 0x99);   // the low byte of the constant of mov 0x111
            Assert.That(cpu.ReadByteForDebugger(Data + 5), Is.EqualTo(0xAB), "memory has the new byte");
            machine.Run(2 * LoopWords);

            Assert.That(cpu.ReadIntegerRegister(2), Is.EqualTo(0x00AB_0000u), "a load of the changed data");
            Assert.That(cpu.ReadIntegerRegister(3), Is.EqualTo(0x199u), "the changed instruction");
        }
    }
}
