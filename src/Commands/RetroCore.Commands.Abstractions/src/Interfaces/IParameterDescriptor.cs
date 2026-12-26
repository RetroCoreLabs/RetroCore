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
    /// Describes one positional argument of a command. UIs read this to build
    /// form controls; the runtime reads it to bind parsed text to the
    /// handler's parameter array.
    /// </summary>
    public interface IParameterDescriptor
    {
        /// <summary>Argument name as shown in help and form labels.</summary>
        string Name { get; }

        /// <summary>Short description shown alongside the field in UIs.</summary>
        string Description { get; }

        /// <summary>Semantic type picking completion source and form control.</summary>
        ParameterType Type { get; }

        /// <summary>CLR type of the handler parameter (used by the binder).</summary>
        Type ClrType { get; }

        /// <summary>Zero-based position of this argument.</summary>
        int Position { get; }

        /// <summary>
        /// <see langword="true"/> when the argument must be supplied.
        /// Parameters with C# default values are non-required regardless.
        /// </summary>
        bool Required { get; }

        /// <summary>
        /// Default value passed to the handler when the caller omits the
        /// argument. May be <see langword="null"/>.
        /// </summary>
        object? DefaultValue { get; }

        /// <summary>
        /// Optional completion provider returning candidates for this slot.
        /// When <see langword="null"/>, the runtime falls back to the default
        /// source for <see cref="Type"/>.
        /// </summary>
        CompletionProvider? Completions { get; }

        /// <summary>
        /// Optional validator run after type conversion. Returns
        /// <see langword="null"/> to accept or an error message to reject.
        /// </summary>
        ParameterValidator? Validator { get; }

        /// <summary>
        /// Optional per-keystroke validator used by graphical form hosts for
        /// live feedback as the user types. When <see langword="null"/>, the
        /// host falls back to submit-and-show-error using
        /// <see cref="Validator"/>. Defaults to <see langword="null"/> so
        /// existing implementers stay compatible.
        /// </summary>
        ValidateParameter? LiveValidator => null;

        /// <summary>
        /// When <see langword="true"/>, this parameter captures the verbatim remainder of the
        /// command line (spaces and quotes included) rather than a single token. Defaults to
        /// <see langword="false"/> so existing implementers stay compatible.
        /// </summary>
        bool IsRest => false;
    }
}
