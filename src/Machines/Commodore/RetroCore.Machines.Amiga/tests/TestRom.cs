//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Makes small Kickstart-sized ROMs with a program of the test's own.
    /// </summary>
    internal static class TestRom
    {
        public const uint Start = 0xF80000;
        public const uint Code = Start + 0x100;

        /// <summary>
        /// A 512 KB ROM: stack pointer, start address, and the program at <see cref="Code"/>. The rest
        /// is NOP, and all exceptions go to one RTE.
        /// </summary>
        public static byte[] With(params int[] program)
        {
            byte[] rom = new byte[0x80000];
            for (int i = 0; i < rom.Length; i += 2) Put(rom, i, 0x4E71);
            Long(rom, 0, 0x00040000);
            Long(rom, 4, Code);
            for (int i = 0; i < program.Length; i++) Put(rom, 0x100 + (i * 2), program[i]);
            return rom;
        }

        private static void Put(byte[] rom, int at, int word)
        {
            rom[at] = (byte)(word >> 8);
            rom[at + 1] = (byte)word;
        }

        private static void Long(byte[] rom, int at, uint value)
        {
            Put(rom, at, (int)(value >> 16));
            Put(rom, at + 2, (int)(value & 0xFFFF));
        }

        /// <summary>
        /// Runs until the processor has counted this many clocks.
        /// </summary>
        public static void RunClocks(AmigaMachineBase machine, long clocks)
        {
            long end = machine.Cpu.TotalCycles + clocks;
            while (machine.Cpu.TotalCycles < end)
            {
                // One instruction at a time at the end, so the run stops within one instruction.
                int instructions = end - machine.Cpu.TotalCycles > 20_000 ? 100 : 1;
                if (machine.Run(instructions) == 0) throw new InvalidOperationException("The machine stopped: " + machine.RunState);
            }
        }
    }
}
