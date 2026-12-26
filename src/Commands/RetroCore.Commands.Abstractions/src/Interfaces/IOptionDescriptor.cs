//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Describes one named option (flag) of a command. Options can be
    /// supplied in any order, with short or long names, and boolean options
    /// may be used as bare flags.
    /// </summary>
    public interface IOptionDescriptor
    {
        /// <summary>Long name (without leading dashes).</summary>
        string Name { get; }

        /// <summary>Short aliases (each typically a single character).</summary>
        IReadOnlyList<string> Aliases { get; }

        /// <summary>Short description shown in help and form tooltips.</summary>
        string Description { get; }

        /// <summary>Semantic type picking completion source and form control.</summary>
        ParameterType Type { get; }

        /// <summary>CLR type of the handler parameter (used by the binder).</summary>
        Type ClrType { get; }

        /// <summary><see langword="true"/> when the option must be supplied.</summary>
        bool Required { get; }

        /// <summary>
        /// <see langword="true"/> when the option is a bare boolean flag and
        /// no value is expected on the command line.
        /// </summary>
        bool IsFlag { get; }

        /// <summary>Default value when the option is omitted.</summary>
        object? DefaultValue { get; }

        /// <summary>Optional completion provider returning candidates for the option value.</summary>
        CompletionProvider? Completions { get; }

        /// <summary>Optional validator run after type conversion.</summary>
        ParameterValidator? Validator { get; }
    }
}
