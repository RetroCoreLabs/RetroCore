//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100
{
    // Members the old machine base class had, which the copied ND code and the copied ND tests
    // still call by these names. Tests may not be edited, so the names stay. Each member is here
    // only because something calls it; the count beside it was taken on 2026-12-27.
    public partial class ND100Machine
    {
        /// <summary>The machine's bus, under the old base class's name. Tests: 13 uses; this class: 17.</summary>
        public RetroCore.SystemBus.SystemBus? systemBus => mem?.Bus;

        /// <summary>The machine's CPU, under the old base class's name. Tests: 24 uses.</summary>
        public CpuBase? cpu => Cpu;

        /// <summary>Where the machine runs: console, window, web page or test. ND code: 12 uses; tests: 138.</summary>
        public MachineEnvironment Environment { get; set; } = MachineEnvironment.Console;

        /// <summary>
        /// The terminal and data lines of the machine (TCP, serial, console). The old base class
        /// owned this object; here the ND-100 machine does. ND code: 53 uses; tests: 38.
        /// </summary>
        public ConnectionManager ConnectionManager { get; } = new ConnectionManager();

        /// <summary>Text for the host's window title. This class: 3 uses.</summary>
        public string WindowTitle = "RetroMachine";

        /// <summary>Why the last attach of a disk or tape file failed, or null. This class: 6 uses; tests: 22.</summary>
        public string? LastAttachError { get; protected set; }

        /// <summary>Why the last card could not be added (<see cref="CreateAndRegisterDevice"/>), or null.</summary>
        public string? LastAddError { get; private set; }

        /// <summary>
        /// One card or controller in the machine, for a list of the hardware. Copied word for word
        /// from the old machine base class. This class: 4 uses; tests: 12.
        /// </summary>
        public class MachineHardwareDevice
        {
            public int Index;
            public string Name = "";
            public string Address = "";
            public int IrqLevel;
            public string IdentCode = "";
            public string TypeName = "";
        }
    }
}
