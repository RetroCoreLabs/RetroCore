//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.ND500;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// Runs the ND-500 shell over a telnet connection instead of the host console.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Mirrors the telnet branch of <c>nd500x_shell_run</c> in nd500x
    /// (<c>src/frontend/nd500x/nd500x_shell.c</c>): start the listener, announce the port, block
    /// until a client connects, then run the REPL with BOTH terminal surfaces pointed at that
    /// client.
    /// </para>
    /// <para>
    /// Routing both surfaces is the part that is easy to get wrong. The shell REPL talks to
    /// <see cref="INd500ShellTerminal"/>, but a DOM started from the shell does its own terminal I/O
    /// through MON 1B/2B/503B, which go to <c>SintranEmulation.ConsoleIO</c>. The C sets both
    /// (<c>mon_file_table_set_console(nd500x_telnet_console())</c>); if only the REPL were
    /// redirected, a program's output would still go to the server's stdout while the user sat
    /// waiting at the telnet prompt.
    /// </para>
    /// <para>
    /// Single session, as in the C: one client is served and the call returns when that session
    /// ends. The shell has no notion of concurrent users, so accepting a second client would give
    /// two terminals a shared, racing view of one CPU.
    /// </para>
    /// </remarks>
    public static class Nd500TelnetShellHost
    {
        /// <summary>The port nd500x uses when <c>--telnet</c> is given with no number.</summary>
        public const int DefaultPort = 5000;

        /// <summary>
        /// Serve one shell session over telnet.
        /// </summary>
        /// <param name="cpu">The ND-500 CPU the shell drives.</param>
        /// <param name="sintranRoot">SINTRAN file-system root the shell resolves names against.</param>
        /// <param name="port">TCP port to listen on; 0 selects <see cref="DefaultPort"/>.</param>
        /// <returns>0 when a session ran to completion, 1 when the listener could not be started.</returns>
        public static int Run(CpuND500 cpu, string sintranRoot, int port)
        {
            if (cpu == null) throw new ArgumentNullException(nameof(cpu));

            if (port <= 0) port = DefaultPort;

            Nd500TelnetTerminal terminal = new Nd500TelnetTerminal();
            if (!terminal.Start(port))
            {
                // Start already logged the bind error with its reason.
                return 1;
            }

            return Serve(cpu, sintranRoot, terminal);
        }

        /// <summary>
        /// Serve one shell session on a terminal that listens already, and stop the terminal at the
        /// end. The caller can end the session from another thread with <see cref="Nd500TelnetTerminal.Stop"/>.
        /// </summary>
        /// <param name="cpu">The ND-500 CPU the shell drives.</param>
        /// <param name="sintranRoot">SINTRAN file-system root the shell resolves names against.</param>
        /// <param name="terminal">The started terminal.</param>
        /// <returns>0 when a session ran to completion, 1 when no client came before the terminal was stopped.</returns>
        public static int Serve(CpuND500 cpu, string sintranRoot, Nd500TelnetTerminal terminal)
        {
            if (cpu == null) throw new ArgumentNullException(nameof(cpu));
            if (terminal == null) throw new ArgumentNullException(nameof(terminal));

            try
            {
                Logger.Log($"Waiting for a telnet client on port {terminal.LocalPort}...", Logger.LogLevel.Machine);
                if (!terminal.WaitForClient())
                {
                    return 1;
                }

                // Both surfaces to the same client - see the remarks above.
                cpu.SintranEmulation.ConsoleIO = terminal;

                Nd500MachineShell shell = new Nd500MachineShell(terminal, sintranRoot, cpu);
                shell.Run();
                return 0;
            }
            finally
            {
                terminal.Stop();
            }
        }
    }
}
