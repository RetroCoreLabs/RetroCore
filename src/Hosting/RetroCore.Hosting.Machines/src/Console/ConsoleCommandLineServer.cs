//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Runs the host's commands for a caller on a machine's own console line
    /// (<see cref="IConsoleCommandLine"/>): the ND-100's Ctrl-E on its console's TCP port.
    /// </summary>
    /// <remarks>
    /// The commands are the ones of the program's own command line. Their answers go to the caller and to
    /// the program's screen, so whoever sits at it sees what was done. The line is served while the
    /// machine stands still; when it runs again, by a command from here or from anywhere else, the line
    /// is the machine's again.
    /// </remarks>
    public sealed class ConsoleCommandLineServer
    {
        // How often the line is looked at while it is open. The machine stands still meanwhile.
        private const int PollMilliseconds = 10;

        private const string Prompt = "> ";

        private readonly EmulationEngine _engine;
        private readonly DispatcherHostCommandRunner _commands;
        private readonly ICommandOutputSink _screen;
        private Visit? _visit;

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleCommandLineServer"/> class.
        /// </summary>
        /// <param name="engine">The engine that runs the machine; its lock is held while the line is served.</param>
        /// <param name="commands">Runs one command line and gives its answer.</param>
        /// <param name="screen">The program's own output.</param>
        public ConsoleCommandLineServer(EmulationEngine engine, DispatcherHostCommandRunner commands, ICommandOutputSink screen)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _screen = screen ?? throw new ArgumentNullException(nameof(screen));
        }

        /// <summary>
        /// Listens for the line of a machine that was attached; a machine without one is left alone.
        /// </summary>
        /// <param name="machine">The machine.</param>
        public void OnMachineAttached(MachineBase machine)
        {
            OnMachineDetached();
            if (machine is IConsoleCommandLine line) _visit = new Visit(this, machine, line);
        }

        /// <summary>
        /// Lets go of the machine that is leaving. A command on its line may be what takes it away.
        /// </summary>
        public void OnMachineDetached()
        {
            _visit?.End();
            _visit = null;
        }

        // One machine's line. Its thread is there only while the line is open.
        private sealed class Visit
        {
            private readonly ConsoleCommandLineServer _server;
            private readonly MachineBase _machine;
            private readonly IConsoleCommandLine _line;
            private bool _open;   // only under the engine's lock
            private volatile bool _ended;

            public Visit(ConsoleCommandLineServer server, MachineBase machine, IConsoleCommandLine line)
            {
                _server = server;
                _machine = machine;
                _line = line;
                line.OnCommandLineOpened += Opened;
            }

            public void End()
            {
                _ended = true;
                _line.OnCommandLineOpened -= Opened;
            }

            // On the machine's thread, inside its run, so the lock is held.
            private void Opened()
            {
                if (_open) return;
                _open = true;
                _line.WriteToCaller("\nRetroCore commands (Ctrl-E). The machine is stopped; 'cont' runs it again.\n" + Prompt);
                new Thread(Serve) { IsBackground = true, Name = "RetroCore-ConsoleCommandLine" }.Start();
            }

            private void Serve()
            {
                // The engine gives a machine that stands still no more time, until somebody runs it.
                _server._engine.Invoke(() =>
                {
                    if (!_ended && _machine.Cpu.StopMode != StopMode.NONE) _server._engine.SetAutoRun(false);
                });

                bool open = true;
                while (open)
                {
                    _server._engine.Invoke(() => open = ServeOnce());
                    if (open) Thread.Sleep(PollMilliseconds);
                }
            }

            // Under the engine's lock: the machine does not run meanwhile. False when the line is
            // the machine's again.
            private bool ServeOnce()
            {
                if (_ended) return _open = false;
                if (MachineRuns()) return Close();

                while (_line.TryReadCommand(out string? command))
                {
                    if (command == null) return Close(); // hung up; the machine stays stopped

                    if (command.Trim().Length > 0)
                    {
                        _server._screen.WriteLine("[console line] " + command);
                        _server._commands.TryRun(command, out string answer);
                        if (answer.Length > 0)
                        {
                            _server._screen.WriteLine(answer);
                            if (!_ended) _line.WriteToCaller(answer.EndsWith('\n') ? answer : answer + "\n");
                        }

                        // The command took the machine away, or made it run.
                        if (_ended) return _open = false;
                        if (MachineRuns()) return Close();
                    }

                    _line.WriteToCaller(Prompt);
                }

                return true;
            }

            private bool MachineRuns()
            {
                return _server._engine.AutoRun && _machine.Cpu.StopMode == StopMode.NONE;
            }

            private bool Close()
            {
                _line.CloseCommandLine();
                return _open = false;
            }
        }
    }
}
