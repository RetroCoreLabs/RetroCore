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
    /// Per-invocation environment passed to command handlers. Carries the
    /// active host, an output sink, an arbitrary state bag, and a service
    /// provider so handlers never reach into global singletons.
    /// </summary>
    /// <remarks>
    /// Implementations are supplied by the host application. The runtime never
    /// constructs an <see cref="ICommandContext"/> itself — it consumes what
    /// the host passes into the dispatcher.
    /// </remarks>
    public interface ICommandContext
    {
        /// <summary>
        /// The active host the commands target: machine, session, document,
        /// project — whatever the consumer models. May be <see langword="null"/>
        /// when no host is attached; modules that require a host predicate this
        /// via <see cref="CommandModuleAttribute.RequireContextType"/>.
        /// </summary>
        object? Host { get; }

        /// <summary>
        /// Where structured command output goes — text, tables, trees,
        /// progress. Never <see langword="null"/>; use a no-op sink for silent
        /// scenarios.
        /// </summary>
        ICommandOutputSink Output { get; }

        /// <summary>
        /// Free-form key/value bag for host-specific scratch state. Handlers
        /// may read and write; keys are consumer-defined. The registry reads
        /// capability tokens listed by
        /// <see cref="CommandModuleAttribute.RequireCapabilities"/> from here.
        /// </summary>
        IDictionary<string, object?> State { get; }

        /// <summary>
        /// DI container (or minimal shim) the host exposes to handlers. May be
        /// a trivial <see cref="IServiceProvider"/> that resolves nothing; the
        /// runtime does not require any specific services.
        /// </summary>
        IServiceProvider Services { get; }

        /// <summary>
        /// <see langword="true"/> when the current call is already running on
        /// the host's designated machine/background thread. Used by the
        /// dispatcher to decide whether to marshal via
        /// <see cref="InvokeOnMachineThread"/>.
        /// </summary>
        bool IsOnMachineThread { get; }

        /// <summary>
        /// Raised when <see cref="Host"/> changes. The registry subscribes and
        /// re-evaluates module activation predicates.
        /// </summary>
        event ContextChanged? HostChanged;

        /// <summary>
        /// Marshal <paramref name="action"/> onto the host's machine/background
        /// thread and block until it completes. Implementations that have no
        /// distinguished thread may simply invoke inline.
        /// </summary>
        /// <param name="action">The action to run on the machine thread.</param>
        void InvokeOnMachineThread(MachineThreadAction action);
    }
}
