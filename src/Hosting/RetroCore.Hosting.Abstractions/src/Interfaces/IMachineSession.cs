//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Owns exactly one machine instance at a time. Mediates attach, detach,
    /// and atomic switch transitions so observers (menu builders, REPL prompts,
    /// DAP bridges) see one transition per user action rather than two separate
    /// detach+attach events.
    ///
    /// <para>
    /// Detach performs an orderly shutdown: pause CPU clock, flush peripherals,
    /// notify the DAP server via <c>terminated</c> event (listener stays open
    /// by default), deactivate machine-scoped command modules, release the
    /// instance. The assembly stays loaded — reloading is a
    /// <see cref="IMachineCatalogue.Rescan"/> concern.
    /// </para>
    ///
    /// <para>
    /// The runtime type of <see cref="Current"/> is
    /// <c>RetroCore.Machines.Base.MachineBase</c>. The
    /// abstraction layer returns <see cref="object"/> to avoid pulling
    /// <c>Machines.Base</c> as a dependency; consumers that need typed access
    /// cast once at their point of use.
    /// </para>
    ///
    /// <para>
    /// All methods are synchronous. Machine lifecycle is naturally sync —
    /// there's a lock around the swap, a factory call, and an event fire;
    /// nothing to await.
    /// </para>
    /// </summary>
    public interface IMachineSession
    {
        /// <summary>
        /// The currently attached machine instance, or <see langword="null"/>
        /// when no machine is attached. Runtime type: <c>MachineBase</c> or
        /// derived.
        /// </summary>
        object? Current { get; }

        /// <summary>
        /// The catalogue entry associated with <see cref="Current"/>, or
        /// <see langword="null"/> when no machine is attached or the machine
        /// was attached via direct DLL path (bypassing the catalogue).
        /// </summary>
        MachineCatalogueEntry? CurrentEntry { get; }

        /// <summary><see langword="true"/> when a machine is attached.</summary>
        bool IsAttached { get; }

        /// <summary>
        /// Attaches the machine identified by the supplied catalogue entry.
        /// Loads the assembly if not yet loaded, instantiates the machine
        /// type, runs <c>IConfigurableMachine.ConfigureFromArgs</c> when
        /// applicable, and fires <see cref="OnAttached"/>. Throws
        /// <see cref="System.InvalidOperationException"/> when a machine is
        /// already attached — call <see cref="Detach"/> or
        /// <see cref="Switch"/> first.
        /// </summary>
        /// <param name="entry">The catalogue entry to attach.</param>
        void Attach(MachineCatalogueEntry entry);

        /// <summary>
        /// Performs an orderly shutdown of the currently attached machine.
        /// No-op when nothing is attached. Fires <see cref="OnDetached"/>
        /// after the shutdown completes.
        /// </summary>
        void Detach();

        /// <summary>
        /// Atomically detaches the current machine and attaches the one
        /// identified by <paramref name="entry"/>. Observers see exactly one
        /// transition — both <see cref="OnDetached"/> (for the old machine)
        /// and <see cref="OnAttached"/> (for the new one) fire under an
        /// internal lock so no command can observe a <see langword="null"/>
        /// <see cref="Current"/> mid-swap.
        /// </summary>
        /// <param name="entry">The catalogue entry to attach after the current machine detaches.</param>
        void Switch(MachineCatalogueEntry entry);

        /// <summary>Raised after a successful attach (including the attach half of a switch).</summary>
        event MachineAttached? OnAttached;

        /// <summary>Raised after a successful detach (including the detach half of a switch).</summary>
        event MachineDetached? OnDetached;
    }
}
