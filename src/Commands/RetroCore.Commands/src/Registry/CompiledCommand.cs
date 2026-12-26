//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Registry
{
    /// <summary>
    /// Runtime-compiled dispatch record for one command. Bundles the
    /// descriptor, the owning module entry, and a compiled invoker so per-call
    /// cost is one delegate invocation plus one type-converted argument array.
    /// </summary>
    public sealed class CompiledCommand
    {
        /// <summary>
        /// Compiled invoker. Called with the module instance (or
        /// <see langword="null"/> for static handlers) and the pre-bound
        /// argument array; returns the handler's return value boxed to
        /// <see cref="object"/>, or <see langword="null"/> for void handlers.
        /// </summary>
        public delegate object? HandlerInvoker(object? instance, object?[] args);

        /// <summary>Construct a compiled command.</summary>
        public CompiledCommand(
            ICommandDescriptor descriptor,
            ModuleEntry module,
            HandlerInvoker invoker,
            bool expectsContext,
            bool returnsVoid,
            bool returnsCommandResult)
        {
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            Module = module ?? throw new ArgumentNullException(nameof(module));
            Invoker = invoker ?? throw new ArgumentNullException(nameof(invoker));
            ExpectsContext = expectsContext;
            ReturnsVoid = returnsVoid;
            ReturnsCommandResult = returnsCommandResult;
        }

        /// <summary>The command's public descriptor (used by help, completion, UI).</summary>
        public ICommandDescriptor Descriptor { get; }

        /// <summary>Owning module; determines activation state at invocation time.</summary>
        public ModuleEntry Module { get; }

        /// <summary>Compiled delegate invoking the handler with the bound arguments.</summary>
        public HandlerInvoker Invoker { get; }

        /// <summary><see langword="true"/> when the handler's last parameter is an <see cref="ICommandContext"/>.</summary>
        public bool ExpectsContext { get; }

        /// <summary><see langword="true"/> when the handler returns <c>void</c>.</summary>
        public bool ReturnsVoid { get; }

        /// <summary><see langword="true"/> when the handler returns <see cref="ICommandResult"/>.</summary>
        public bool ReturnsCommandResult { get; }
    }
}
