//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// A machine whose consoles have operator keys of their own, such as the REQUEST key of an IBM
    /// 3215 console printer-keyboard.
    /// </summary>
    /// <remarks>
    /// <para>The machine only says which keys belong to a console. Both hosts offer them as
    /// <c>console.key &lt;port&gt; [key]</c>; the window app draws them under that console's
    /// terminal tab, and only there.</para>
    /// <para>Keys press on the machine thread (<see cref="OperatorKey.Press"/>). Building the list
    /// and reading <see cref="OperatorPanelElement.InactiveReason"/> also happens on the UI thread,
    /// so both may read only plain fields and settings.</para>
    /// </remarks>
    public interface IConsoleKeysMachine
    {
        /// <summary>Gets the keys of one console.</summary>
        /// <param name="console">
        /// One of the machine's consoles (<see cref="IConsoleHost.Consoles"/>), or the host's wrapper
        /// of it: compare by <see cref="IMachineConsole.Name"/>, not by reference.
        /// </param>
        /// <returns>The keys; empty for a console without any.</returns>
        IReadOnlyList<OperatorKey> ConsoleKeys(IMachineConsole console);
    }
}
