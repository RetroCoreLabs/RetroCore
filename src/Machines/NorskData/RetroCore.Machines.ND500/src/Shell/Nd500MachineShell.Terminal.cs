//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// SET-TERMINAL-TYPE / GET-TERMINAL-TYPE - pick which terminal the system thinks it is driving.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The type matters because full-screen programs read it and then emit the control sequences
    /// for THAT terminal: LED picks its DDBTABLES-*.VTM entry from it. Set the wrong type and the
    /// screen is drawn with sequences the client cannot render.
    /// </para>
    /// <para>
    /// Ported from nd500x src/frontend/nd500x/nd500x_shell.c (cmd_set_term / cmd_get_term).
    /// </para>
    /// </remarks>
    public partial class Nd500MachineShell
    {
        /// <summary>
        /// Logical device for "your own terminal" - the SINTRAN convention is device 1.
        /// </summary>
        /// <remarks>
        /// The type is kept in the emulator's per-terminal state, NOT in a shell-local variable, so
        /// MON 17B MSTTY, MON 16B MGTTY and a running DOM all see the one value. A shell-local copy
        /// would drift the moment a program set its own type.
        /// </remarks>
        public const uint ShellTerminalDevice = 1;

        /// <summary>Reported when the shell cannot reach the terminal state.</summary>
        public const string MsgNoTerminalState = "NO TERMINAL STATE AVAILABLE";

        /// <summary>
        /// SET-TERMINAL-TYPE [&lt;terminal&gt;],&lt;type&gt; - set the type, or list the types.
        /// </summary>
        /// <param name="args">Tokenised command line.</param>
        /// <remarks>
        /// The manual's example is ",,53" (default terminal, type 53), so the LAST token is taken
        /// as the type and both "53" and ",,53" work. With no type - or a non-numeric one such as
        /// "?" - the available types are listed from the VTM instead.
        /// </remarks>
        private void CmdSetTerminalType(string[] args)
        {
            if (args.Length < 2)
            {
                VtmList();
                return;
            }

            string last = args[args.Length - 1];
            if (string.IsNullOrEmpty(last) || last[0] < '0' || last[0] > '9')
            {
                VtmList();
                return;
            }

            if (!int.TryParse(last, out int type))
            {
                VtmList();
                return;
            }

            if (_cpu.SintranEmulation == null)
            {
                WriteLine(MsgNoTerminalState);
                return;
            }

            // Store into the emulator's per-terminal state - the SAME place MON 17B MSTTY writes
            // and MON 16B MGTTY reads - so a running DOM that asks sees exactly what was set here.
            _cpu.SintranEmulation.TerminalStateManager.SetTerminalType(ShellTerminalDevice, type);
            int stored = _cpu.SintranEmulation.TerminalStateManager.GetTerminalType(ShellTerminalDevice);

            string name = VtmName(stored);
            if (name != null) WriteLine($"Terminal type set to {stored} ({name}).");
            else WriteLine($"Terminal type set to {stored} (not in the VTM list).");
        }

        /// <summary>GET-TERMINAL-TYPE - show the current terminal type.</summary>
        /// <param name="args">Tokenised command line; unused.</param>
        private void CmdGetTerminalType(string[] args)
        {
            if (_cpu.SintranEmulation == null)
            {
                WriteLine(MsgNoTerminalState);
                return;
            }

            int type = _cpu.SintranEmulation.TerminalStateManager.GetTerminalType(ShellTerminalDevice);
            string name = VtmName(type);

            if (name != null) WriteLine($"TERMINAL TYPE: {type} ({name})");
            else WriteLine($"TERMINAL TYPE: {type}");
        }
    }
}
