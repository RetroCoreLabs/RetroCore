//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100
{
    // Written new for the move from the old repository.
    //
    // The cards read their I/O port numbers from tables written in octal text ("300" for the
    // console terminal), with the number base the program shows numbers in at that moment
    // (Numeric.currentNumericPresentation). The machine in the old repository set that base to
    // octal in the first line of its constructor and built its memory and cards after it.
    //
    // In this repository the machine base is given the bus when it is made, so the memory (it
    // builds the bus and the cards) is made in the constructor chain, before the constructor
    // body. The base is therefore set here, right before the memory is made. Without it the
    // first ND-100 built in a program that shows numbers in hex (the start value) had its
    // console on port 0x300 instead of 300 octal. (The terminal card reads its table once, the
    // first time a terminal card is made in the program, so that first time decides for all.)
    public partial class ND100Machine
    {
        private static ND100Memory BuildFirstMemory(MachineEnvironment env)
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal; // Set default numeric to Octal
            return new ND100Memory(StartMemSize, StartCpuType, env);
        }
    }
}
