//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// Names an ISA plug-in card and the slot width it needs.
    /// </summary>
    /// <remarks>
    /// The card catalogue (<see cref="IsaCardCatalogue"/>) finds every class that carries this
    /// attribute and implements <see cref="IIsaCard"/>, without building the card. The card's
    /// jumpers are declared next to it with <see cref="IsaJumperAttribute"/> and its ROMs with
    /// <see cref="IsaCardRomAttribute"/>.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class IsaCardAttribute : Attribute
    {
        /// <summary>
        /// Gets or sets the card's short id, lower case, unique among cards (for example
        /// <c>serial</c> or <c>sb20</c>). Saved configurations and ROM slot names use it.
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the card's name as a person knows it (for example
        /// <c>Sound Blaster 2.0</c>).
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the company that made the card.
        /// </summary>
        public string Maker { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the maker's model or part number of the card.
        /// </summary>
        public string Model { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the year the card came out; 0 when it is not known.
        /// </summary>
        public int Year { get; set; }

        /// <summary>
        /// Gets or sets the slot width the card needs. A 16-bit card is refused in an 8-bit slot.
        /// </summary>
        public IsaSlotWidth Width { get; set; } = IsaSlotWidth.Bits8;

        /// <summary>
        /// Gets or sets a short description of what the card is and does.
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets whether the card's hardware was built into the machine's board before
        /// card lists could name it (for example the PC/AT's hard disk and floppy controllers).
        /// </summary>
        /// <remarks>
        /// A card list written before then names none of these cards, though the machine had the
        /// hardware. <see cref="IsaCardSetup.KeepCardsThatWereOnBoard"/> gives such a list the
        /// cards back, so a saved machine or an .ini line from before comes back the same.
        /// </remarks>
        public bool WasOnBoard { get; set; }

        /// <summary>
        /// Gets or sets the first card list version (<see cref="IsaCardSetup.CurrentListVersion"/>)
        /// written after this card became a card; only used with <see cref="WasOnBoard"/>.
        /// </summary>
        /// <remarks>
        /// A list of an older version was written while the card's hardware was still part of the
        /// board, so <see cref="IsaCardSetup.KeepCardsThatWereOnBoard"/> gives it the card back;
        /// a list of this version or later is taken as written. The PC/AT's disk cards became
        /// cards before version 2 (the default, 2); its video card before version 3.
        /// </remarks>
        public int NamedFromListVersion { get; set; } = 2;

        /// <summary>
        /// Gets or sets the kind of card a machine takes only one of, in plain words (for
        /// example <c>video card</c>); empty for a card any number of which can be fitted.
        /// </summary>
        /// <remarks>
        /// <para>Two cards of the same kind are not fitted together: the machine leaves the second
        /// out and says why. Every PC video card here answers at the VGA's ports 3B0h-3DFh and
        /// its memory at A0000h-BFFFFh, and the bus does not share a port between two cards.</para>
        /// <para>A card list that holds a card of this kind is not given back a card of the same
        /// kind that was on the board before (<see cref="IsaCardSetup.KeepCardsThatWereOnBoard"/>):
        /// a Cirrus card put in place of the VGA card replaces it.</para>
        /// </remarks>
        public string OnlyOneKind { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the card is a network card: it has network
        /// settings of its own in the card list (<see cref="IsaCardSetup.NetworkSetting"/>), and
        /// only such a card is asked about them.
        /// </summary>
        public bool IsNetworkCard { get; set; }
    }
}
