//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Optional extension of <see cref="IMachineConsole"/>: where the port is in the machine, such
    /// as <c>ISA slot 2</c> for a serial card's port.
    /// </summary>
    /// <remarks>
    /// <para>Shown next to the port's name where a person picks a port from a list, so two ports
    /// with the same guest name (two cards set to COM1, one of them refused) or ports on several
    /// cards of one kind can be told apart. The shared serial server's port list shows it
    /// (<c>COM1 (tty0, ISA slot 2)</c>). Added 2026-11-18.</para>
    /// <para>Empty means the port is not on a card, or the machine does not say where it is.</para>
    /// </remarks>
    public interface IConsolePlace
    {
        /// <summary>
        /// Gets where the port is, such as <c>ISA slot 2</c>; empty when the machine does not say.
        /// </summary>
        string Place { get; }
    }
}
