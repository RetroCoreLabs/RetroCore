//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION
using System;
using System.Threading;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Machines.Base;
using RetroCore.Machines.ND500.Shell;

namespace RetroCore.Machines.ND500
{
    // The SINTRAN command line of the stand-alone ND-500, on a thread of its own. The shell steps the
    // processor itself while a program runs, so the machine's run method leaves the processor alone
    // for as long as the session lasts. (RunShellSession in ND500Machine.cs, copied, holds up its
    // caller until the session ends; a host program would stand still.)
    public partial class ND500Machine
    {
        private readonly object _shellLock = new object();
        private Thread? _shellThread;
        private Nd500TelnetTerminal? _shellLine;
        private Nd500ConsolePortTerminal? _shellConsole;

        // Set on the machine's thread before the session's thread starts, cleared by that thread
        // when it is done with the processor.
        private volatile bool _shellHasProcessor;

        /// <summary>Whether a SINTRAN command line that was started with <see cref="StartShellSession"/> is on.</summary>
        public bool ShellSessionRunning => _shellHasProcessor;

        /// <summary>The TCP port of the session, or 0 when it is on the machine's console.</summary>
        public int ShellSessionPort { get; private set; }

        /// <summary>
        /// Starts a SINTRAN command line and returns. Called on the machine's thread.
        /// </summary>
        /// <param name="port">TCP port for a telnet client; 0 for the machine's own console port.</param>
        /// <param name="reason">Why it was not started; empty when it was.</param>
        /// <returns>True when it was started.</returns>
        public bool StartShellSession(int port, out string reason)
        {
            lock (_shellLock)
            {
                if (_shellHasProcessor || ShellSessionActive)
                {
                    reason = "A SINTRAN command line is on already";
                    return false;
                }

                if (_sintranConsole == null || cpu500.SintranEmulation == null)
                {
                    reason = "The machine has no emulated SINTRAN";
                    return false;
                }

                _shellLine = null;
                _shellConsole = null;
                if (port > 0)
                {
                    Nd500TelnetTerminal line = new Nd500TelnetTerminal();
                    if (!line.Start(port))
                    {
                        reason = "Port " + port + " cannot be opened. The log has the reason";
                        return false;
                    }

                    _shellLine = line;
                }
                else
                {
                    _shellConsole = new Nd500ConsolePortTerminal(_sintranConsole);
                }

                ShellSessionPort = port;
                _shellHasProcessor = true;

                // The host does not give a halted machine what is typed at its console.
                if (RunState == MachineRunState.Halted) EnterStopped();
                _shellThread = new Thread(RunShell) { IsBackground = true, Name = "ND-500 SINTRAN command line" };
                _shellThread.Start();
                reason = string.Empty;
                return true;
            }
        }

        private void RunShell()
        {
            Nd500TelnetTerminal? line = _shellLine;
            Nd500ConsolePortTerminal? console = _shellConsole;
            try
            {
                if (line != null) Nd500TelnetShellHost.Serve(cpu500, SintranRoot, line);
                else if (console != null) new Nd500MachineShell(console, SintranRoot, cpu500).Run();
            }
            catch (Exception ex)
            {
                // Nobody is above this thread: what is not caught here ends the whole host program.
                // The session is over; the reason is in the log.
                Logger.Log("ND-500: the SINTRAN command line stopped on an error: " + ex, Logger.LogLevel.Error);
            }
            finally
            {
                if (cpu500.SintranEmulation != null) cpu500.SintranEmulation.ConsoleIO = _sintranConsole;

                // The program of the session is over. The one that was loaded before it is not
                // there to go on with: it lost its registers.
                _domLoaded = false;
                cpu500.SetStopMode(cpu500.StopMode | StopMode.HALT);
                _shellHasProcessor = false;
            }
        }

        /// <summary>Ends a session that <see cref="StartShellSession"/> started, and waits for its thread.</summary>
        public void StopShellSession()
        {
            Thread? thread = _shellThread;
            if (thread == null) return;
            _shellLine?.Stop();
            _shellConsole?.Stop();

            // A program that runs is stopped too. The shell clears a halt when it starts a program,
            // so the halt is given until the thread is gone.
            while (!thread.Join(20)) cpu500.SetStopMode(cpu500.StopMode | StopMode.HALT);
            _shellThread = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Also the SINTRAN command line, the files the emulated SINTRAN has open on the host (its
        /// scratch file 64 is open from the start) and the machine's terminal lines.
        /// </remarks>
        public override void ReleaseHostResources()
        {
            StopShellSession();
            cpu500.SintranEmulation?.OpenFileTable.CloseAllForExit();
            ConnectionManager.CloseAll();
            base.ReleaseHostResources();
        }
    }
}
#endif
