//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.MC6809;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Cassette;

namespace RetroCore.Machines.Dragon.Cassette
{
    /// <summary>
    /// What the Dragon 32 and the Dragon 64 share to use <see cref="CasRomQuickLoader"/>: the tape routines of a BASIC
    /// ROM, and the hand-over of the MC6809 registers.
    /// </summary>
    internal static class DragonQuickLoad
    {
        /// <summary>
        /// Finds the tape routines of a BASIC ROM. A ROM file whose routines are not the known ones gets a line in the
        /// log; a slot with no file is already in the ROM report.
        /// </summary>
        /// <param name="report">
        /// The ROM report of the machine.
        /// </param>
        /// <param name="slot">
        /// The slot of the ROM (<c>system</c>, <c>ic17</c> or <c>ic18</c>).
        /// </param>
        /// <param name="rom">
        /// The 16 KB of the ROM.
        /// </param>
        /// <param name="romBase">
        /// The CPU address the ROM is mapped at.
        /// </param>
        /// <returns>
        /// The routines, or null when quick load cannot be used with this ROM.
        /// </returns>
        public static CasRomRoutines? Routines(RomSlotResult[] report, string slot, byte[] rom, int romBase)
        {
            CasRomRoutines? routines = CasRomRoutines.ForDragonBasic(rom, romBase);
            if (routines != null)
            {
                return routines;
            }

            for (int i = 0; i < report.Length; i++)
            {
                if (report[i].IsSatisfied && string.Equals(report[i].Slot, slot, System.StringComparison.OrdinalIgnoreCase))
                {
                    CasRomQuickLoader.LogUnknownRom("Dragon BASIC ROM '" + slot + "'");
                }
            }

            return null;
        }

        /// <summary>
        /// Lets the quick loader do the ROM tape routine the CPU stands at, in place of one instruction.
        /// </summary>
        /// <remarks>
        /// Not while a device holds the CPU's HALT line: the CPU runs nothing then.
        /// </remarks>
        /// <param name="cpu">
        /// The machine's CPU.
        /// </param>
        /// <param name="loader">
        /// The machine's quick loader.
        /// </param>
        /// <returns>
        /// True when the loader did the routine and the registers are as it left them; false when the CPU must run
        /// its instruction.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Step(CpuMC6809 cpu, CasRomQuickLoader loader)
        {
            if (cpu.HaltLine)
            {
                return false;
            }

            MC6809Registers regs = cpu.Registers;
            CasRomCpu state;
            state.PC = (ushort)regs.PC;
            state.S = regs.S;
            state.X = regs.X;
            state.A = regs.A;
            state.B = regs.B;
            state.DP = regs.DP;
            state.CC = regs.CalculateFlagsToByte();
            if (!loader.TryRun(ref state))
            {
                return false;
            }

            regs.PC = state.PC;
            regs.S = state.S;
            regs.X = state.X;
            regs.A = state.A;
            regs.B = state.B;
            regs.SetFlagsFromByte(state.CC);
            return true;
        }
    }
}
