//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>What a <c>ui.debugger.*</c> command does with the debugger window.</summary>
    public enum DebuggerWindowAction
    {
        /// <summary>Opens it, or brings it to the front.</summary>
        Open,

        /// <summary>Closes it.</summary>
        Close,

        /// <summary>Brings a panel to the front.</summary>
        Panel,

        /// <summary>Changes the layout of the panels.</summary>
        Layout,

        /// <summary>Continues, breaks or steps.</summary>
        Run,

        /// <summary>Connects to a debugger in another program.</summary>
        Connect,

        /// <summary>Goes back to the machine of this program.</summary>
        Attach,

        /// <summary>Starts a program file in the machine.</summary>
        Launch,

        /// <summary>Loads a program file and stands still.</summary>
        LaunchStopped,

        /// <summary>Leaves the machine.</summary>
        Disconnect,

        /// <summary>Keeps the last instructions, or stops doing so.</summary>
        Trace,

        /// <summary>Adds a line to the Watch panel.</summary>
        Watch,

        /// <summary>Takes a line out of the Watch panel.</summary>
        Unwatch,

        /// <summary>Works out an expression in the Console panel.</summary>
        Evaluate,

        /// <summary>Shows memory from an address.</summary>
        Memory,

        /// <summary>Starts or stops reading the machine's console.</summary>
        Terminal,

        /// <summary>Types a line at the machine's console.</summary>
        Type,
    }
}
