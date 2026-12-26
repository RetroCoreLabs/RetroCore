//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Binding
{
    /// <summary>
    /// Outcome of <see cref="CommandBinder.Bind"/>. On success, contains the
    /// argument array ready to pass to the handler's compiled invoker. On
    /// failure, contains a diagnostic message suitable for surfacing to the
    /// user.
    /// </summary>
    public sealed class BindResult
    {
        private BindResult(object?[]? args, string? error)
        {
            Arguments = args;
            Error = error;
        }

        /// <summary>Positional arguments in parameter-declaration order; <see langword="null"/> on failure.</summary>
        public object?[]? Arguments { get; }

        /// <summary>Diagnostic message on failure; <see langword="null"/> on success.</summary>
        public string? Error { get; }

        /// <summary><see langword="true"/> when binding succeeded.</summary>
        public bool Success => Error == null;

        /// <summary>Create a successful result.</summary>
        /// <param name="args">The bound argument array.</param>
        public static BindResult Ok(object?[] args) => new BindResult(args, null);

        /// <summary>Create a failed result.</summary>
        /// <param name="error">The diagnostic message.</param>
        public static BindResult Fail(string error) => new BindResult(null, error);
    }
}
