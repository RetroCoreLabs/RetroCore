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
    /// Marks a method parameter as a positional command argument. Positional
    /// arguments are bound in declaration order; UIs render them as ordered
    /// form fields.
    /// </summary>
    /// <remarks>
    /// For optional arguments, declare the parameter with a C# default value
    /// (<c>int count = 16</c>) and leave <see cref="Required"/> unset — the
    /// runtime treats any parameter with a default value as non-required.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
    public sealed class ArgAttribute : Attribute
    {
        /// <summary>
        /// Argument name as shown in help and UI forms. Defaults to the C#
        /// parameter name when unset.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Short description shown in help and form tooltips.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Semantic type used to pick a completion source and form control.
        /// Defaults to <see cref="ParameterType.String"/>; the runtime narrows
        /// this when the CLR parameter type is a recognised primitive.
        /// </summary>
        public ParameterType Type { get; set; } = ParameterType.String;

        /// <summary>
        /// When <see langword="true"/>, the argument must be supplied — the
        /// invocation fails if it is missing. Parameters with C# default values
        /// are implicitly non-required regardless of this flag.
        /// </summary>
        public bool Required { get; set; }

        /// <summary>
        /// Optional default value passed to the handler when the caller omits
        /// the argument. When set, <see cref="Required"/> is treated as
        /// <see langword="false"/>.
        /// </summary>
        public object? DefaultValue { get; set; }

        /// <summary>
        /// Optional completion-provider key registered with the runtime. When
        /// set, tab completion and UI form controls consult the keyed provider
        /// instead of the default source for this
        /// <see cref="ParameterType"/>.
        /// </summary>
        public string? CompletionKey { get; set; }

        /// <summary>
        /// When <see langword="true"/>, this parameter captures the entire remainder of the command
        /// line verbatim (spaces and quote characters included), not just the next whitespace token.
        /// Use for free-text arguments such as <c>kb.queue</c> so the user need not quote multi-word
        /// text. Should be the last positional parameter.
        /// </summary>
        public bool Rest { get; set; }
    }
}
