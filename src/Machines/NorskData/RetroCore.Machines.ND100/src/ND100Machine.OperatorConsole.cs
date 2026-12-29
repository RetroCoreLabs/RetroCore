//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100
{
    // The operator console of the ND-100 machine, the way this repository does consoles: the
    // machine hands out a port and the host attaches a screen or a line to it. The two methods
    // at the end carry the names of the old machine base class, which wrote to a screen of its
    // own; the machine's code calls them as before (2 and 1 places).
    public partial class ND100Machine : IConsoleHost, INdOperatorKeyboard
    {
        private Nd100OperatorConsole? _operatorConsole;
        private IMachineConsole[]? _consolePorts;

        /// <summary>The operator console port (terminal 1 of the machine, or the terminal chosen as the active one).</summary>
        public Nd100OperatorConsole OperatorConsole
        {
            get
            {
                if (_operatorConsole == null) _operatorConsole = new Nd100OperatorConsole(this);
                return _operatorConsole;
            }
        }

        /// <inheritdoc/>
        public IMachineConsole PrimaryConsole => OperatorConsole;

        /// <inheritdoc/>
        public IReadOnlyList<IMachineConsole> Consoles
        {
            get
            {
                if (_consolePorts == null) _consolePorts = new IMachineConsole[] { OperatorConsole };
                return _consolePorts;
            }
        }

        /// <summary>
        /// Text received from HOST. Display on terminal.
        /// </summary>
        /// <param name="text"></param>
        /// <returns></returns>
        public bool AddTerminalText(string text)
        {
            Nd100OperatorConsole console = OperatorConsole;
            if (!console.HasListener) return false;

            for (int i = 0; i < text.Length; i++) console.Emit(text[i]);
            return true;
        }

        /// <summary>
        /// Text received from HOST. Display on terminal.
        /// </summary>
        /// <param name="t"></param>
        /// <returns></returns>
        public bool AddConsoleChar(char t)
        {
            return OperatorConsole.Emit(t);
        }
    }
}
