//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Editor hint for a single <see cref="MachineOptionAttribute"/>, used by a
    /// generic configuration UI to pick the right control. Purely a presentation
    /// hint — validation of the chosen value still lives in the machine's
    /// <c>ConfigureFromArgs</c> (or the shared parser helper).
    /// </summary>
    public enum MachineOptionKind
    {
        /// <summary>
        /// Infer the control from the other attribute fields: a non-empty
        /// <see cref="MachineOptionAttribute.Values"/> = a dropdown, an empty one =
        /// a free-form text box, and <see cref="MachineOptionAttribute.Repeatable"/>
        /// = a list editor. This is the default and is correct for almost every option.
        /// </summary>
        Auto = 0,

        /// <summary>
        /// A choice from the pipe-separated <see cref="MachineOptionAttribute.Values"/>
        /// list — rendered as a dropdown / radio group.
        /// </summary>
        Enum = 1,

        /// <summary>
        /// Free-form text — rendered as a single-line text box.
        /// </summary>
        Text = 2,

        /// <summary>
        /// A whole number, optionally clamped to
        /// <see cref="MachineOptionAttribute.Min"/> / <see cref="MachineOptionAttribute.Max"/>
        /// — rendered as a numeric stepper.
        /// </summary>
        Int = 3,

        /// <summary>
        /// A boolean toggle. The on/off token pair is taken from
        /// <see cref="MachineOptionAttribute.Values"/> when supplied (e.g.
        /// <c>"on|off"</c>, <c>"true|false"</c>), otherwise <c>"true"</c> / <c>"false"</c>.
        /// Rendered as a checkbox.
        /// </summary>
        Bool = 4,

        /// <summary>
        /// A filesystem path — rendered as a text box plus a "Browse…" button.
        /// </summary>
        File = 5,

        /// <summary>
        /// A choice from <see cref="MachineOptionAttribute.Values"/> where some choices need values
        /// of their own (a telnet server needs a port number) — rendered as a dropdown of the
        /// choices, with one checked field per value the picked choice needs
        /// (<see cref="MachineOptionAttribute.ValueParameters"/>). The setting's text is built from
        /// the fields (<see cref="MachineOptionChoiceText"/>), never typed. Chosen automatically
        /// when <see cref="MachineOptionAttribute.ValueParameters"/> is set.
        /// </summary>
        Choice = 6,

        /// <summary>
        /// The port forwards of the built-in NAT (<c>net-forward</c>): rendered as a table with one
        /// row per rule (a protocol dropdown, the listen address, the host port, the guest's address
        /// and the guest's port) and Add / Remove buttons, never as a text box. The value holds one
        /// rule per line, read by the NAT's reader through <see cref="MachineOptionAttribute.ValueCheck"/>; the option must also be
        /// <see cref="MachineOptionAttribute.Repeatable"/>, so each rule becomes one
        /// <c>--net-forward=RULE</c> argument.
        /// </summary>
        PortForwards = 7,

        /// <summary>
        /// The phone book of the machine's modems (<c>modem-phonebook</c>): rendered as a table with
        /// one row per entry (the telephone number, the host and the TCP port to call) and Add /
        /// Remove buttons, never as a text box. Each value is one entry, <c>NUMBER=HOST:PORT</c>,
        /// read by <see cref="Console.ModemPhoneBook.TryParseEntry"/> through
        /// <see cref="MachineOptionAttribute.ValueCheck"/>; the option must also be
        /// <see cref="MachineOptionAttribute.Repeatable"/>.
        /// </summary>
        PhoneBook = 8
    }
}
