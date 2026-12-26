//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Predicate a <see cref="ICommandModule"/> uses to decide whether it is
    /// active for the supplied context. Evaluated by the registry on every
    /// <see cref="ICommandContext.HostChanged"/> event and cached until the
    /// next change.
    /// </summary>
    /// <param name="ctx">The command context to evaluate against.</param>
    /// <returns><see langword="true"/> when the module should be visible and dispatchable.</returns>
    public delegate bool ModuleActivationPredicate(ICommandContext ctx);

    /// <summary>
    /// Returns completion candidates for a parameter in the current
    /// <paramref name="ctx"/>. Implementations should treat <paramref name="partial"/>
    /// as a case-insensitive prefix filter and return results in the order the
    /// UI should display them (most relevant first).
    /// </summary>
    /// <param name="ctx">The current command context (machine, session, etc.).</param>
    /// <param name="partial">The text the user has typed so far for this slot.</param>
    /// <returns>Completion strings; never <see langword="null"/>.</returns>
    public delegate IReadOnlyList<string> CompletionProvider(ICommandContext ctx, string partial);

    /// <summary>
    /// Raised by <see cref="ICommandContext"/> when the active host (machine,
    /// session, document) changes. The registry subscribes to this to refresh
    /// module activation.
    /// </summary>
    /// <param name="previous">The context that was active before the change, if any.</param>
    /// <param name="current">The new active context, if any.</param>
    public delegate void ContextChanged(ICommandContext? previous, ICommandContext? current);

    /// <summary>
    /// A single line of text produced by a command handler, routed through
    /// <see cref="ICommandOutputSink.WriteLine"/>. Adapters may subscribe to
    /// this via a composite sink for logging or live-update wiring.
    /// </summary>
    /// <param name="line">The emitted line (without trailing newline).</param>
    public delegate void CommandOutputLine(string line);

    /// <summary>
    /// Action marshalled onto the host's designated machine/background thread
    /// by <see cref="ICommandContext.InvokeOnMachineThread"/>. Purpose-built to
    /// avoid <c>Action</c>/<c>Func</c> per RetroCore coding standards.
    /// </summary>
    public delegate void MachineThreadAction();

    /// <summary>
    /// Validator run on a bound parameter value before the handler executes.
    /// Returns <see langword="null"/> to accept the value or an error message
    /// string to reject it. Invoked once per parameter after type conversion.
    /// </summary>
    /// <param name="value">The bound value (after type conversion).</param>
    /// <param name="ctx">The current command context.</param>
    /// <returns><see langword="null"/> when valid; otherwise a human-readable error.</returns>
    public delegate string? ParameterValidator(object? value, ICommandContext ctx);

    /// <summary>
    /// Synchronous per-field validator used by graphical form hosts to give
    /// feedback as the user types. Unlike <see cref="ParameterValidator"/>,
    /// which runs once just before dispatch, this runs on every field change
    /// (typically debounced by the host) so the UI can surface problems
    /// immediately. Implementations must be fast and side-effect free —
    /// the host calls them on the UI thread.
    /// </summary>
    /// <param name="value">The tentative value after type conversion, or <see langword="null"/> when the field is empty.</param>
    /// <param name="ctx">The current command context.</param>
    /// <returns>A <see cref="ParameterValidationResult"/> with a human-readable error when rejected.</returns>
    public delegate ParameterValidationResult ValidateParameter(object? value, ICommandContext ctx);
}
