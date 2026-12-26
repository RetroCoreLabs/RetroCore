//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Runs one line of the host's own commands (the same commands a user types in the host's
    /// console, such as <c>machine.current</c> or <c>echo</c>) and gives back what it printed.
    /// The host makes one and hands it to a machine that implements
    /// <see cref="IHostCommandMachine"/>.
    /// </summary>
    /// <remarks>
    /// Called on the machine thread, from inside the guest instruction that asked for it, and
    /// the instruction waits for the answer. The host's command stack already runs commands on
    /// that thread: retrocore-cli runs every command on the loop that runs the CPU, and the window
    /// app's emulation thread holds the machine lock while it runs the CPU, which its command
    /// stack counts as "on the machine thread". So the command runs inline, never handed to
    /// another thread, and nothing waits on a thread that is waiting on this one.
    /// </remarks>
    public interface IHostCommandRunner
    {
        /// <summary>
        /// Run one command line and return what it printed.
        /// </summary>
        /// <param name="commandLine">The command line, as the host's console would take it.</param>
        /// <returns>The command's output, with its error message when it failed; empty when it printed nothing.</returns>
        string Run(string commandLine);
    }

    /// <summary>
    /// A machine whose guest software can ask the host to run one of the host's own commands
    /// (the S/370's DIAGNOSE 8 is the first). The host fills <see cref="HostCommandRunner"/>
    /// when it attaches the machine and clears it when it detaches it; with none set the machine
    /// answers the guest that no host command handler is attached.
    /// </summary>
    /// <remarks>
    /// <para>Which commands a guest may run is the machine's own business (the S/370 keeps an
    /// allow-list, OFF and empty by default); the host does not check it again.</para>
    /// <para>Added 2026-12-02 so the hosts connect their command stack to any such machine the
    /// same way, without code for one machine in the hosts.</para>
    /// </remarks>
    public interface IHostCommandMachine
    {
        /// <summary>
        /// Gets or sets where the machine sends a host command its guest asked for;
        /// <see langword="null"/> when no host has attached one.
        /// </summary>
        IHostCommandRunner? HostCommandRunner { get; set; }
    }
}
