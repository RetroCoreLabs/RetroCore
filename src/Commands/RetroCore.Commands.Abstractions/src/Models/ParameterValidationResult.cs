//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Result of a <see cref="ValidateParameter"/> call. Lightweight
    /// value type so validation doesn't allocate per field-change.
    /// </summary>
    public readonly struct ParameterValidationResult
    {
        /// <summary>Constructs a result.</summary>
        /// <param name="isValid"><see langword="true"/> when the value passes validation.</param>
        /// <param name="errorMessage">Human-readable error shown in the form when <paramref name="isValid"/> is <see langword="false"/>. Ignored when valid.</param>
        public ParameterValidationResult(bool isValid, string? errorMessage)
        {
            IsValid = isValid;
            ErrorMessage = errorMessage;
        }

        /// <summary><see langword="true"/> when the value is acceptable.</summary>
        public bool IsValid { get; }

        /// <summary>Error message shown inline in the UI when <see cref="IsValid"/> is <see langword="false"/>.</summary>
        public string? ErrorMessage { get; }

        /// <summary>Cached success result. Avoids allocating a new instance per valid keystroke.</summary>
        public static readonly ParameterValidationResult Valid = new ParameterValidationResult(true, null);

        /// <summary>
        /// Shorthand for constructing an invalid result with a message.
        /// </summary>
        /// <param name="error">The error message shown in the form.</param>
        /// <returns>An invalid result carrying the supplied message.</returns>
        public static ParameterValidationResult Invalid(string error) => new ParameterValidationResult(false, error);
    }
}
