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
    /// Marks a method on a <see cref="CommandModuleAttribute"/>-annotated class
    /// as an invocable command. The runtime builds an
    /// <see cref="ICommandDescriptor"/> from the method signature: parameters
    /// marked <see cref="ArgAttribute"/> become positional arguments, those
    /// marked <see cref="OptAttribute"/> become named options, and an
    /// <see cref="ICommandContext"/> parameter is auto-injected by the
    /// dispatcher.
    /// </summary>
    /// <remarks>
    /// Command paths use dotted notation (for example <c>mount.list</c>,
    /// <c>device.add</c>). The text parser accepts both <c>mount list</c> and
    /// <c>mount.list</c> at the prompt; UI adapters format dotted paths for
    /// menu hierarchies.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class CommandAttribute : Attribute
    {
        /// <summary>
        /// Dotted command path (for example <c>mount.list</c>). Must be unique
        /// across all active modules.
        /// </summary>
        public string Name { get; }

        /// <summary>Short description shown in command lists and help.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Optional category override. Falls back to the owning module's
        /// category when unset.
        /// </summary>
        public string? Category { get; set; }

        /// <summary>
        /// Optional alternative names the dispatcher resolves to this command.
        /// </summary>
        public string[] Aliases { get; set; } = Array.Empty<string>();

        /// <summary>
        /// Optional long-form help rendered by interactive help browsers. Plain
        /// text; UI adapters format as needed.
        /// </summary>
        public string? DetailedHelp { get; set; }

        /// <summary>
        /// When <see langword="true"/>, the command is omitted from help output
        /// and UI menu walks but remains invocable by its exact path. Used for
        /// internal / diagnostic commands that should not clutter the surface.
        /// </summary>
        public bool Hidden { get; set; }

        /// <summary>
        /// When <see langword="true"/>, the dispatcher marshals the invocation
        /// onto the host's designated machine/background thread via
        /// <see cref="ICommandContext.InvokeOnMachineThread"/>. Set this for
        /// handlers that touch emulator state directly.
        /// </summary>
        public bool RequiresMachineThread { get; set; }

        /// <summary>
        /// Construct a command attribute with the given dotted path.
        /// </summary>
        /// <param name="name">Dotted command path (e.g. <c>mount.list</c>).</param>
        public CommandAttribute(string name)
        {
            Name = name;
        }
    }
}
