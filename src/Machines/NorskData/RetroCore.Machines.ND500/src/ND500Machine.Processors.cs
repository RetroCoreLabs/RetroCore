//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.CPU.Base;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND500;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.ND500
{
    // The machine's one processor, for the nd500.* commands.
    public partial class ND500Machine : INd500ProcessorHost
    {
        /// <summary>Makes the machine as the host programs do, by its name and without arguments.</summary>
        public ND500Machine() : this(MachineEnvironment.Console)
        {
        }

        /// <inheritdoc/>
        public bool ProcessorsBelongToGuestSystem => false;

        /// <inheritdoc/>
        public CpuND500? FindNd500Processor(int number) => number == 1 ? cpu500 : null;

        /// <summary>
        /// Makes the machine ready to run after a command put a program in and set the program
        /// counter: the machine stands halted until there is a program.
        /// </summary>
        /// <remarks>
        /// The last part of <see cref="LoadDOMFile"/>. The old commands did not need it, because the
        /// old run method cleared a halt every time it was entered; the one here does not.
        /// </remarks>
        public void ProgramIsLoaded()
        {
            _domLoaded = true;
            cpu500.SetStopMode(cpu500.StopMode & ~StopMode.HALT);
            if (RunState == MachineRunState.Halted) EnterStopped();
        }
    }
}
