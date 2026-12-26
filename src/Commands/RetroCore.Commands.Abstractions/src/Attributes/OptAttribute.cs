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
    /// Marks a method parameter as a named command option (flag). Options are
    /// specified by name on the command line (<c>--readonly</c>,
    /// <c>--timeout 30</c>) and rendered as named checkboxes or input controls
    /// by UI adapters.
    /// </summary>
    /// <remarks>
    /// Boolean options without an explicit value are treated as flags
    /// (<c>--readonly</c> sets <c>true</c>). Non-boolean options require a
    /// value supplied as <c>--name value</c> or <c>--name=value</c>.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
    public sealed class OptAttribute : Attribute
    {
        /// <summary>
        /// Option name without leading dashes (for example <c>readonly</c>).
        /// Defaults to the C# parameter name when unset.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Optional short aliases, each typically a single character rendered
        /// with a leading dash (for example <c>r</c> for <c>-r</c>).
        /// </summary>
        public string[] Aliases { get; set; } = Array.Empty<string>();

        /// <summary>Short description shown in help and form tooltips.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Semantic type used to pick a completion source and form control.
        /// Defaults to <see cref="ParameterType.String"/>; boolean options
        /// default to <see cref="ParameterType.Bool"/> via the CLR parameter
        /// type.
        /// </summary>
        public ParameterType Type { get; set; } = ParameterType.String;

        /// <summary>
        /// When <see langword="true"/>, the option must be supplied — the
        /// invocation fails if it is missing. Defaults to <see langword="false"/>.
        /// </summary>
        public bool Required { get; set; }

        /// <summary>
        /// Optional default value passed to the handler when the caller omits
        /// the option.
        /// </summary>
        public object? DefaultValue { get; set; }

        /// <summary>
        /// Optional completion-provider key registered with the runtime.
        /// </summary>
        public string? CompletionKey { get; set; }
    }
}
