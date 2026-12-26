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
    /// Entry point for all command execution. UIs (console, Terminal.Gui,
    /// Avalonia, Blazor) and the script interpreter call through this
    /// interface; they never touch handlers directly.
    /// </summary>
    /// <remarks>
    /// The dispatcher is supplied by the runtime package
    /// <c>RetroCore.Commands</c>. UI adapters depend only on this
    /// interface, so swapping or stubbing the runtime is trivial.
    /// </remarks>
    public interface ICommandDispatcher
    {
        /// <summary>
        /// Invoke a structured command. Used by UI adapters that build the
        /// invocation from form values rather than parsed text, and by the
        /// text path after parsing.
        /// </summary>
        /// <param name="invocation">The structured invocation to run.</param>
        /// <param name="ctx">The context to pass to the handler.</param>
        ICommandResult Invoke(ICommandInvocation invocation, ICommandContext ctx);

        /// <summary>
        /// Parse and invoke a single command line. Convenience entry point for
        /// REPLs and scripts.
        /// </summary>
        /// <param name="line">The raw command line (no trailing newline).</param>
        /// <param name="ctx">The context to pass to the handler.</param>
        ICommandResult InvokeText(string line, ICommandContext ctx);

        /// <summary>
        /// Return completion candidates for the text at <paramref name="caret"/>.
        /// UIs call this from their line editor's tab-completion callback.
        /// </summary>
        /// <param name="line">Full input line so far.</param>
        /// <param name="caret">Caret position (0 = before first char).</param>
        /// <param name="ctx">The current context (drives active module set).</param>
        IReadOnlyList<CompletionItem> GetCompletions(string line, int caret, ICommandContext ctx);

        /// <summary>
        /// Resolve a command path to its descriptor, if one exists in the
        /// active module set. Used by UIs that need metadata to build a form
        /// before invocation.
        /// </summary>
        /// <param name="commandPath">Dotted path (or alias).</param>
        /// <param name="ctx">The current context.</param>
        ICommandResolution Resolve(string commandPath, ICommandContext ctx);

        /// <summary>
        /// Snapshot of every currently active command. UIs walk this to build
        /// menus and command palettes. The list is re-materialized on every
        /// call; store it briefly and refresh on
        /// <see cref="ICommandContext.HostChanged"/>.
        /// </summary>
        /// <param name="ctx">The current context.</param>
        IReadOnlyList<ICommandDescriptor> GetActiveCommands(ICommandContext ctx);
    }
}
