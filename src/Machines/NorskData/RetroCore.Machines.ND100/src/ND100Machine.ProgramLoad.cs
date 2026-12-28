//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.ND100
{
    // Written new for the move from the old repository (docs/ND-LEGACY-TO-NUGET-PORT-PLAN.md,
    // section 7.11a, row A1).
    //
    // The old debugger's "launch" with a program file loaded a file of a type it did not know
    // straight into memory: byte for byte from address 0, and the program counter set to 0
    // (MachineBaseDAP.LoadRawBinary with GetDefaultLoadAddress = 0, MachineBase.WriteMemory).
    // Here the debugger hands a launch's program file to the machine through IProgramLoadable,
    // and this is the ND-100's side of it.
    //
    // The old code also had a table of file endings that it attached as a device and booted
    // from. That table held Commodore file types (.d64, .t64, .prg, .crt) and is not brought
    // along; which ND file types a launch should know is question 45 in ND-MOVE-QUESTIONS.md.
    public partial class ND100Machine : IProgramLoadable
    {
        /// <summary>
        /// No file ending is named, so the host does not take a file dropped on the window for
        /// an ND-100 program: a file loaded this way is raw memory content, which no ending
        /// tells. The debugger's launch names its file itself.
        /// </summary>
        public string[] ProgramFileExtensions => Array.Empty<string>();

        /// <summary>
        /// Writes the bytes into memory from address 0, in the order they come (byte N of the
        /// file is byte N of physical memory, so two bytes make one 16-bit word), and sets the
        /// program counter to 0.
        /// </summary>
        /// <param name="data">The memory content.</param>
        /// <param name="autoRun">Not used: the ND-100 is started and stopped by whoever asked for the load.</param>
        /// <returns>False for no bytes at all, otherwise true.</returns>
        public bool LoadProgram(byte[] data, bool autoRun)
        {
            int length = data.Length;
            if (length <= 0) return false;

            for (uint i = 0; i < length; i++)
            {
                Bus.WriteMemory(i, data[i]);
            }

            NDcpu.CpuRegisters.PC = 0;
            return true;
        }
    }
}
