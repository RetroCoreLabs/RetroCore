//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// One fitted slot as a machine's saved settings hold it: the slot number, the card's id, the
    /// jumpers that are not at their default setting, and what each of the card's serial ports
    /// is connected to.
    /// </summary>
    /// <remarks>
    /// <para>This is the <c>IsaSlots</c> section of the ISA design (section 5), written by a
    /// host's settings file as it stands, for example
    /// <c>{ "Slot": 3, "Card": "serial", "Jumpers": { "port": "COM3" }, "Ports": { "1": "tcp-server:2323" } }</c>.
    /// A slot that is not listed is empty. <see cref="IsaCardSetup.ToEntries"/> builds the list
    /// and <see cref="IsaCardSetup.FromEntries(IIsaCardMachine, System.Collections.Generic.IReadOnlyList{IsaSlotEntry}, System.Collections.Generic.List{string})"/> reads it back.</para>
    /// <para>A port's setting is keyed by the port's number on the card (decision D5), as text
    /// because a settings file keeps the names of an object's members as text.</para>
    /// </remarks>
    public sealed class IsaSlotEntry
    {
        /// <summary>
        /// Gets or sets the slot's number, from 1.
        /// </summary>
        public int Slot { get; set; }

        /// <summary>
        /// Gets or sets the card's id (<see cref="IsaCardAttribute.Id"/>).
        /// </summary>
        public string Card { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the jumpers that are not at their default setting, by jumper name, or
        /// null when every jumper is.
        /// </summary>
        public Dictionary<string, string>? Jumpers { get; set; }

        /// <summary>
        /// Gets or sets what each serial port of the card is connected to, by the port's number
        /// on the card written as text, or null when every port has the machine's default.
        /// </summary>
        public Dictionary<string, string>? Ports { get; set; }

        /// <summary>
        /// Gets or sets the network settings of a network card, by the setting's name
        /// (<see cref="IsaCardSetup.NetworkSettingNames"/>: <c>net</c>, <c>net-device</c>,
        /// <c>net-forward</c>); null when the card has none of its own.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, string>? Network { get; set; }
    }
}
