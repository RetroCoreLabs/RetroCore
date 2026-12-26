//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Optional extension of <see cref="IMachineConsole"/>: the name a person knows the port by on
    /// the real machine, shown as the title of its terminal tab.
    /// </summary>
    /// <remarks>
    /// <para><see cref="IMachineConsole.Name"/> stays the port's stable identifier (the machine
    /// setting and <c>console.*</c> commands use it, such as <c>tty0</c>). A machine whose users
    /// call the port something else sets this, such as <c>COM1</c> on the PC/AT.</para>
    /// <para>Empty means the port has no such name, and the host builds its own title from
    /// <see cref="IMachineConsole.Name"/>.</para>
    /// </remarks>
    public interface IConsoleDisplayName
    {
        /// <summary>
        /// Gets the name a person knows the port by, such as <c>COM1</c>; empty when there is none.
        /// </summary>
        string DisplayName { get; }
    }
}
