//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting;

namespace RetroCore.Hosting.Machines.Engine
{
    /// <summary>
    /// What a program hands <see cref="EngineHost"/>: where output goes, how it asks questions,
    /// what it draws on, and the services only it has.
    /// </summary>
    public sealed class EngineHostOptions
    {
        /// <summary>
        /// Gets where command output and errors go. Required.
        /// </summary>
        /// <value>
        /// The program's output sink.
        /// </value>
        public ICommandOutputSink OutputSink { get; init; } = null!;

        /// <summary>
        /// Gets how a command asks the user a question. Required.
        /// </summary>
        /// <value>
        /// The program's prompter.
        /// </value>
        public ICommandPrompter Prompter { get; init; } = null!;

        /// <summary>
        /// Gets the help menu of the program, or null when <c>help</c> always answers in text.
        /// </summary>
        /// <value>
        /// The menu; <see cref="EngineHost"/> gives it the commands.
        /// </value>
        public Console.TypedHelp? Help { get; init; }

        /// <summary>
        /// Gets the surface the program shows the machine on, or null for none.
        /// </summary>
        /// <value>
        /// The display surface; null means the no-window surface.
        /// </value>
        public IDisplaySurface? DisplaySurface { get; init; }

        /// <summary>
        /// Gets the file each machine's main console is copied to from the moment it is made, or null.
        /// </summary>
        /// <value>
        /// The value of <c>--console-log</c>.
        /// </value>
        public string? ConsoleLogFile { get; init; }

        /// <summary>
        /// Gets the bridge from the emulator log to the program's output, or null.
        /// </summary>
        /// <value>
        /// The log bridge.
        /// </value>
        public ILogBridge? LogBridge { get; init; }

        /// <summary>
        /// Gets what the exit command calls, or null.
        /// </summary>
        /// <value>
        /// The program's exit request.
        /// </value>
        public CoreCommandModule.ExitRequestedHandler? ExitRequested { get; init; }

        /// <summary>
        /// Gets the services only this program has (its overlay, clipboard, host controls, ...).
        /// </summary>
        /// <value>
        /// The program's own services; the host adds the engine's to these.
        /// </value>
        public IReadOnlyList<object>? ExtraServices { get; init; }

        /// <summary>
        /// Gets what the engine asks to learn whether the program is in text-input mode, or null.
        /// </summary>
        /// <value>
        /// The input-mode question.
        /// </value>
        public EmulationEngine.TextInputModeQuery? TextInputModeSource { get; init; }
    }
}
