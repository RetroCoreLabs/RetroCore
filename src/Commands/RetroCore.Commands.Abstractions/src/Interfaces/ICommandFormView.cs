//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// A custom form that gathers parameters for a command and returns an
    /// <see cref="ICommandInvocation"/> ready for
    /// <see cref="ICommandDispatcher.Invoke"/>. Referenced via
    /// <see cref="CommandUiAttribute"/> to override the auto-generated form
    /// that a GUI host would otherwise build from parameter metadata.
    ///
    /// <para>Implementers are UI-specific — typically an Avalonia
    /// <c>UserControl</c> wrapped in a dialog — but the contract is
    /// framework-agnostic so non-Avalonia hosts can implement it too.</para>
    /// </summary>
    public interface ICommandFormView
    {
        /// <summary>
        /// Shows the form, blocks until the user either submits or cancels,
        /// and returns the resulting invocation (or <see langword="null"/>
        /// on cancel). Implementations own their own UI lifetime — typically
        /// showing a modal dialog and waiting for its result.
        /// </summary>
        /// <param name="descriptor">The command the form is collecting parameters for.</param>
        /// <param name="ctx">The command context the invocation will run in.</param>
        /// <returns>The built <see cref="ICommandInvocation"/>, or <see langword="null"/> when the user cancels.</returns>
        ICommandInvocation? Show(ICommandDescriptor descriptor, ICommandContext ctx);
    }
}
