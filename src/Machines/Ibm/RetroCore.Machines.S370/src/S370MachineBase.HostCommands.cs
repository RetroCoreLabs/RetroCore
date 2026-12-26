//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.CPU.S370;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The shared "guest runs a host command" connection (<see cref="IHostCommandMachine"/>):
    /// the host's runner becomes the CPU's DIAGNOSE 8 handler (<see cref="HostCommands"/>).
    /// </summary>
    public abstract partial class S370MachineBase : IHostCommandMachine
    {
        /// <summary>The runner the host attached, or null.</summary>
        private IHostCommandRunner? _hostCommandRunner;

        /// <summary>
        /// Gets or sets the host's command runner. Setting it points the CPU's DIAGNOSE 8 at it
        /// (null: an allowed command answers that no host command handler is attached). The CPU
        /// still checks every command against its allow-list (<c>diagnose8-command</c>) first.
        /// </summary>
        public IHostCommandRunner? HostCommandRunner
        {
            get => _hostCommandRunner;
            set
            {
                _hostCommandRunner = value;
                HostCommands = value == null ? null : new RunnerCommands(value);
            }
        }

        /// <summary>Hands a DIAGNOSE 8 command line to the host's runner.</summary>
        private sealed class RunnerCommands : IS370HostCommands
        {
            /// <summary>The host's runner.</summary>
            private readonly IHostCommandRunner _runner;

            /// <summary>Initializes a new instance of the <see cref="RunnerCommands"/> class.</summary>
            /// <param name="runner">The host's runner.</param>
            public RunnerCommands(IHostCommandRunner runner)
            {
                _runner = runner;
            }

            /// <inheritdoc/>
            public string Run(string commandLine) => _runner.Run(commandLine) ?? string.Empty;
        }
    }
}
