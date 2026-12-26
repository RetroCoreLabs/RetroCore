//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Abstractions.Models
{
    /// <summary>
    /// Default immutable implementation of <see cref="ICommandResult"/> with
    /// factory helpers for the common outcomes.
    /// </summary>
    public sealed class CommandResult : ICommandResult
    {
        private static readonly CommandResult s_ok = new CommandResult(true, 0, null, null, null, CommandResultKind.Success);

        /// <summary>Construct a result directly. Prefer the static factory helpers.</summary>
        public CommandResult(
            bool success,
            int exitCode,
            string? errorMessage,
            Exception? exception,
            object? returnValue,
            CommandResultKind kind)
        {
            Success = success;
            ExitCode = exitCode;
            ErrorMessage = errorMessage;
            Exception = exception;
            ReturnValue = returnValue;
            Kind = kind;
        }

        /// <inheritdoc/>
        public bool Success { get; }

        /// <inheritdoc/>
        public int ExitCode { get; }

        /// <inheritdoc/>
        public string? ErrorMessage { get; }

        /// <inheritdoc/>
        public Exception? Exception { get; }

        /// <inheritdoc/>
        public object? ReturnValue { get; }

        /// <inheritdoc/>
        public CommandResultKind Kind { get; }

        /// <summary>Shared success singleton with no return value.</summary>
        public static CommandResult Ok() => s_ok;

        /// <summary>Success with a return value.</summary>
        /// <param name="returnValue">Optional structured value for callers/scripts to inspect.</param>
        public static CommandResult Ok(object? returnValue)
            => new CommandResult(true, 0, null, null, returnValue, CommandResultKind.Success);

        /// <summary>Handler ran but reported an error.</summary>
        /// <param name="message">Human-readable error message.</param>
        /// <param name="exitCode">Non-zero exit code; defaults to <c>1</c>.</param>
        public static CommandResult Error(string message, int exitCode = 1)
            => new CommandResult(false, exitCode, message, null, null, CommandResultKind.Error);

        /// <summary>Handler threw an unhandled exception.</summary>
        /// <param name="exception">The captured exception.</param>
        public static CommandResult FromException(Exception exception)
        {
            if (exception == null) throw new ArgumentNullException(nameof(exception));
            return new CommandResult(false, 1, exception.Message, exception, null, CommandResultKind.Exception);
        }

        /// <summary>Command path did not resolve.</summary>
        /// <param name="commandPath">The path the caller requested.</param>
        public static CommandResult NotFound(string commandPath)
            => new CommandResult(false, 127, "Unknown command: " + commandPath, null, null, CommandResultKind.NotFound);

        /// <summary>Command exists but its module is inactive in the current context.</summary>
        /// <param name="commandPath">The requested path.</param>
        /// <param name="reason">Human-readable reason (e.g. &quot;Requires ND500 context&quot;).</param>
        public static CommandResult Inactive(string commandPath, string reason)
            => new CommandResult(false, 126, commandPath + ": " + reason, null, null, CommandResultKind.Inactive);

        /// <summary>Parsing or binding failed before the handler ran.</summary>
        /// <param name="message">Diagnostic explaining what was malformed.</param>
        public static CommandResult BadInvocation(string message)
            => new CommandResult(false, 2, message, null, null, CommandResultKind.BadInvocation);

        /// <summary>Invocation was cancelled by the user or a token.</summary>
        public static CommandResult Cancelled()
            => new CommandResult(false, 130, "Cancelled", null, null, CommandResultKind.Cancelled);
    }
}
