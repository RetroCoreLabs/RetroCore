//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Outcome of one command invocation. Returned by
    /// <see cref="ICommandDispatcher.Invoke"/>; UIs inspect this to render
    /// success, error, or captured return values.
    /// </summary>
    public interface ICommandResult
    {
        /// <summary><see langword="true"/> when the handler completed without error.</summary>
        bool Success { get; }

        /// <summary>
        /// Numeric exit code. <c>0</c> for success; non-zero codes are
        /// caller-defined. Scripts may branch on this value.
        /// </summary>
        int ExitCode { get; }

        /// <summary>Error message when <see cref="Success"/> is <see langword="false"/>.</summary>
        string? ErrorMessage { get; }

        /// <summary>
        /// Captured exception when the handler threw. <see langword="null"/>
        /// for success cases and for explicit error exits.
        /// </summary>
        Exception? Exception { get; }

        /// <summary>
        /// Optional return value. Handlers that have nothing useful to return
        /// leave this <see langword="null"/>. Scripts and callers can inspect
        /// for structured data (for example a mounted-device descriptor).
        /// </summary>
        object? ReturnValue { get; }

        /// <summary>
        /// Kind of result, used by UIs to style the presentation (success,
        /// error, inactive, cancelled).
        /// </summary>
        CommandResultKind Kind { get; }
    }

    /// <summary>
    /// Classifies a <see cref="ICommandResult"/> for UI styling and
    /// scripting-engine branching.
    /// </summary>
    public enum CommandResultKind
    {
        /// <summary>Handler ran and completed normally.</summary>
        Success,

        /// <summary>Handler ran and reported an error via its return value.</summary>
        Error,

        /// <summary>Handler threw an unhandled exception.</summary>
        Exception,

        /// <summary>Command path was not found.</summary>
        NotFound,

        /// <summary>Command exists but its module is inactive in the current context.</summary>
        Inactive,

        /// <summary>Parsing or binding failed before the handler ran.</summary>
        BadInvocation,

        /// <summary>Invocation was cancelled by user action (e.g. Ctrl-C from the REPL).</summary>
        Cancelled,
    }
}
