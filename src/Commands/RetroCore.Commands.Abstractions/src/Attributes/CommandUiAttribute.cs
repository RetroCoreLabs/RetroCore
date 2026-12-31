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
    /// Overrides the auto-generated form that a graphical Cli host would build
    /// from <see cref="IParameterDescriptor"/> metadata. Applied to a command
    /// handler method; references a type implementing
    /// <see cref="ICommandFormView"/>.
    ///
    /// <para>Use this when the parameter metadata alone can't drive a good UX —
    /// e.g. a mount dialog with disk-image metadata preview, a breakpoint
    /// editor with source-map navigation, or a memory-dump form with a
    /// live-updating pane.</para>
    ///
    /// <para>Console and SDL3 hosts ignore the attribute and fall back to the
    /// text-form (prompter) path. Avalonia and future GUI hosts honor it by
    /// instantiating <see cref="ViewType"/> and calling
    /// <see cref="ICommandFormView.Show"/>.</para>
    ///
    /// <para>The referenced type needs to implement
    /// <see cref="ICommandFormView"/> and be loadable at runtime. Callers do
    /// not need to reference the UI package at compile time — reflection wires
    /// things up.</para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class CommandUiAttribute : Attribute
    {
        /// <summary>Concrete control type that implements <see cref="ICommandFormView"/>.</summary>
        public Type ViewType { get; }

        /// <summary>Constructs the attribute.</summary>
        /// <param name="viewType">A type implementing <see cref="ICommandFormView"/>.</param>
        public CommandUiAttribute(Type viewType)
        {
            ViewType = viewType ?? throw new ArgumentNullException(nameof(viewType));
        }
    }
}
