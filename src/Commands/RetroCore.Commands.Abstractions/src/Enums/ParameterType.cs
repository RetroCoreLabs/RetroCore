//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Semantic kind of a command argument or option, used by the runtime to
    /// pick a default completion source and by UI adapters to pick a form
    /// control (file picker, numeric spinner, combo box, etc.).
    /// </summary>
    /// <remarks>
    /// The CLR parameter type on the handler method is the ground truth for
    /// conversion. <see cref="ParameterType"/> is purely semantic — it lets a
    /// plain <c>string</c> parameter advertise that it expects a file path
    /// without being typed as <see cref="System.IO.FileInfo"/>.
    /// </remarks>
    public enum ParameterType
    {
        /// <summary>Plain string with no special completion.</summary>
        String,

        /// <summary>32-bit signed integer; parser accepts hex/dec/oct literals.</summary>
        Int,

        /// <summary>64-bit signed integer; parser accepts hex/dec/oct literals.</summary>
        Long,

        /// <summary>Double-precision floating point.</summary>
        Double,

        /// <summary>Boolean flag. For options, treated as a flag (no value required).</summary>
        Bool,

        /// <summary>Named enumeration value. Runtime auto-derives the choices from the CLR enum type.</summary>
        Enum,

        /// <summary>Path to an existing file. Tab completion lists files.</summary>
        File,

        /// <summary>Path to an existing directory. Tab completion lists directories.</summary>
        Directory,

        /// <summary>Integer interpreted as a hex address (base 16); completion may offer symbol names.</summary>
        HexAddress,

        /// <summary>Integer interpreted as a decimal address (base 10).</summary>
        DecAddress,

        /// <summary>Integer interpreted as an octal address (base 8).</summary>
        OctAddress,

        /// <summary>
        /// Value resolved from <see cref="ICommandContext"/> by a registered
        /// context-value resolver (e.g. &quot;current controller id&quot;,
        /// &quot;active breakpoint&quot;). Completion consults the resolver.
        /// </summary>
        ContextValue,

        /// <summary>
        /// Domain-specific type with a caller-registered completion provider
        /// and binder. Used when none of the built-in types fit.
        /// </summary>
        Custom,
    }
}
