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
    /// Marks a class as a command module. The runtime discovers modules via
    /// reflection and registers every <see cref="CommandAttribute"/>-marked
    /// method on the class as an executable command.
    /// </summary>
    /// <remarks>
    /// Modules can declare activation conditions so their commands are visible
    /// only when the host's current <see cref="ICommandContext"/> satisfies the
    /// condition. Inactive modules disappear from help, tab completion, and
    /// dispatch resolution.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class CommandModuleAttribute : Attribute
    {
        /// <summary>
        /// Human-readable module name, shown in help and UI menus. Defaults to
        /// the class name minus any <c>CommandModule</c> suffix when unset.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Short description of the module, shown in help category listings.
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Optional category used by help and UI grouping. Modules may share
        /// categories; <see cref="CommandAttribute.Category"/> on individual
        /// commands overrides this value when set.
        /// </summary>
        public string? Category { get; set; }

        /// <summary>
        /// Optional CLR type the <see cref="ICommandContext.Host"/> must be
        /// assignable to for the module to be active. For example, a module
        /// that only makes sense on a specific machine type sets this to that
        /// machine's interface.
        /// </summary>
        public Type? RequireContextType { get; set; }

        /// <summary>
        /// Optional capability tokens the host must publish (via
        /// <see cref="ICommandContext.State"/> or a custom resolver) for the
        /// module to activate. All listed capabilities must be present.
        /// </summary>
        public string[] RequireCapabilities { get; set; } = Array.Empty<string>();
    }
}
