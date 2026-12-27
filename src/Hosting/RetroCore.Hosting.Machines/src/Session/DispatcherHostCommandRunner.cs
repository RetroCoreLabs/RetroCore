//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Commands.Mcp;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Hosting.Machines.Session
{
    /// <summary>
    /// The host side of <see cref="IHostCommandMachine"/>, the same for both hosts: runs a command
    /// line a guest asked for through the host's own command dispatcher and gives back what the
    /// command printed. <see cref="Connect"/> gives every attached machine that wants one a runner
    /// and takes it away again when the machine is detached.
    /// </summary>
    /// <remarks>
    /// <para><b>Threading.</b> The guest's instruction calls <see cref="Run"/> on the machine
    /// thread and waits for the answer (the S/370's DIAGNOSE 8 puts it in the guest's buffer
    /// before the instruction ends). The command runs right there, through the host's own
    /// context, which knows that thread: retrocore-cli has no machine-thread probe, so every
    /// caller counts as the machine thread; the window app's probe asks whether the caller holds
    /// the engine's machine lock, and its emulation thread holds that lock across the CPU slice.
    /// So a command that needs the machine thread runs inline, and nothing is handed to another
    /// thread that might be waiting for this one.</para>
    /// <para><b>What must not be on a guest's allow-list.</b> The command runs inside the guest's
    /// instruction. A command that stops, powers off or replaces the attached machine
    /// (<c>machine.stop</c>, <c>machine.poweroff</c>, <c>machine.start</c>, ...) would do that to
    /// the very machine that is in the middle of the instruction. That has not been tried; the
    /// allow-list (OFF and empty by default) is what keeps such commands out.</para>
    /// <para>The output is captured the way the MCP bridge captures it (tables and trees as plain
    /// lines), so it never reaches the host's own console.</para>
    /// </remarks>
    public sealed class DispatcherHostCommandRunner : IHostCommandRunner
    {
        /// <summary>The host's dispatcher.</summary>
        private readonly ICommandDispatcher _dispatcher;

        /// <summary>The host's command context (machine thread, services, attached machine).</summary>
        private readonly ICommandContext _context;

        /// <summary>Initializes a new instance of the <see cref="DispatcherHostCommandRunner"/> class.</summary>
        /// <param name="dispatcher">The host's dispatcher.</param>
        /// <param name="context">The host's command context.</param>
        public DispatcherHostCommandRunner(ICommandDispatcher dispatcher, ICommandContext context)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        /// <summary>
        /// Give every machine the session attaches that implements <see cref="IHostCommandMachine"/>
        /// a runner on <paramref name="dispatcher"/>, and take it away when the machine is detached.
        /// Called once by the shared bootstrap, so both hosts get it.
        /// </summary>
        /// <param name="session">The host's machine session.</param>
        /// <param name="dispatcher">The host's dispatcher.</param>
        /// <param name="context">The host's command context.</param>
        public static void Connect(IMachineSession session, ICommandDispatcher dispatcher, ICommandContext context)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            DispatcherHostCommandRunner runner = new DispatcherHostCommandRunner(dispatcher, context);
            session.OnAttached += (machine, _) =>
            {
                if (machine is IHostCommandMachine wants) wants.HostCommandRunner = runner;
            };
            session.OnDetached += (machine, _) =>
            {
                if (machine is IHostCommandMachine wants && ReferenceEquals(wants.HostCommandRunner, runner))
                {
                    wants.HostCommandRunner = null;
                }
            };
        }

        /// <inheritdoc/>
        public string Run(string commandLine)
        {
            TryRun(commandLine, out string answer);
            return answer;
        }

        /// <summary>
        /// Runs a command line as <see cref="Run"/> does, and tells whether it went well: a window's
        /// button needs that to show an error as one.
        /// </summary>
        /// <param name="commandLine">The command line.</param>
        /// <param name="answer">What the command printed, or why it failed.</param>
        /// <returns>False when it failed or printed an error.</returns>
        public bool TryRun(string commandLine, out string answer)
        {
            CapturingOutputSink sink = new CapturingOutputSink();
            ICommandResult result;
            try
            {
                result = _dispatcher.InvokeText(commandLine ?? string.Empty, new CaptureContext(_context, sink));
            }
            catch (Exception ex)
            {
                // The guest gets the failure as its answer; the instruction must still end.
                string printed = sink.ToString();
                answer = printed + (printed.Length > 0 ? "\n" : string.Empty) + "error: " + ex.Message;
                return false;
            }

            string text = sink.ToString();
            if (!result.Success && !string.IsNullOrEmpty(result.ErrorMessage) && text.IndexOf(result.ErrorMessage, StringComparison.Ordinal) < 0)
            {
                text = text.Length == 0 ? result.ErrorMessage! : text + "\n" + result.ErrorMessage;
            }

            answer = text;
            return result.Success && !sink.HadError;
        }

        /// <summary>
        /// The host's context with the output sent to a capture instead of the host's console.
        /// Everything else (attached machine, state, services, machine-thread probe and hand-over)
        /// is the host's own.
        /// </summary>
        private sealed class CaptureContext : ICommandContext
        {
            /// <summary>The host's context.</summary>
            private readonly ICommandContext _inner;

            /// <summary>Where the output goes.</summary>
            private readonly ICommandOutputSink _output;

            /// <inheritdoc/>
            public event ContextChanged? HostChanged
            {
                add { _inner.HostChanged += value; }
                remove { _inner.HostChanged -= value; }
            }

            /// <summary>Initializes a new instance of the <see cref="CaptureContext"/> class.</summary>
            /// <param name="inner">The host's context.</param>
            /// <param name="output">Where the output goes.</param>
            public CaptureContext(ICommandContext inner, ICommandOutputSink output)
            {
                _inner = inner;
                _output = output;
            }

            /// <inheritdoc/>
            public object? Host => _inner.Host;

            /// <inheritdoc/>
            public ICommandOutputSink Output => _output;

            /// <inheritdoc/>
            public IDictionary<string, object?> State => _inner.State;

            /// <inheritdoc/>
            public IServiceProvider Services => _inner.Services;

            /// <inheritdoc/>
            public bool IsOnMachineThread => _inner.IsOnMachineThread;

            /// <inheritdoc/>
            public void InvokeOnMachineThread(MachineThreadAction action) => _inner.InvokeOnMachineThread(action);
        }
    }
}
