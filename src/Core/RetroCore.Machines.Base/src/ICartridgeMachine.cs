//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Describes one cartridge the machine bundles in ROM and can insert on demand.
    /// </summary>
    /// <remarks>
    /// A built-in cartridge is a ROM image shipped inside the machine package (for example the
    /// Dragon's DragonDOS), as opposed to a cartridge image the user supplies from a file. Both end
    /// up inserted through the same expansion-port mechanism; only the source of the bytes differs.
    /// </remarks>
    public sealed class CartridgeDescriptor
    {
        /// <summary>Stable id used to insert this cartridge (for example <c>dragondos</c>).</summary>
        public string Id { get; }

        /// <summary>Human-readable name shown in the cartridge picker.</summary>
        public string DisplayName { get; }

        /// <summary>Free-form description of what the cartridge does.</summary>
        public string Description { get; }

        /// <summary>
        /// Initializes a new <see cref="CartridgeDescriptor"/>.
        /// </summary>
        /// <param name="id">
        /// Stable insert id.
        /// </param>
        /// <param name="displayName">
        /// Human-readable name.
        /// </param>
        /// <param name="description">
        /// What the cartridge does.
        /// </param>
        public CartridgeDescriptor(string id, string displayName, string description)
        {
            Id = id;
            DisplayName = displayName;
            Description = description;
        }
    }

    /// <summary>
    /// Describes the cartridge currently inserted in the machine's slot.
    /// </summary>
    public sealed class CartridgeInfo
    {
        /// <summary>
        /// Shared empty detail list, so a cartridge without details allocates nothing.
        /// </summary>
        private static readonly CartridgeDetail[] NoDetails = System.Array.Empty<CartridgeDetail>();

        /// <summary>Name of the inserted cartridge (built-in display name or the file's name).</summary>
        public string Name { get; }

        /// <summary>
        /// <c>true</c> when the cartridge is a bundled built-in; <c>false</c> when loaded from a file.
        /// </summary>
        public bool IsBuiltIn { get; }

        /// <summary>
        /// Gets what the machine knows about the inserted cartridge, in display order.
        /// </summary>
        /// <value>
        /// Labelled facts such as the hardware type, size, banks or socket; empty when the machine
        /// reports none.
        /// </value>
        public IReadOnlyList<CartridgeDetail> Details { get; }

        /// <summary>
        /// Initializes a new <see cref="CartridgeInfo"/> with no details.
        /// </summary>
        /// <param name="name">
        /// Inserted cartridge name.
        /// </param>
        /// <param name="isBuiltIn">
        /// Whether the cartridge is a bundled built-in.
        /// </param>
        public CartridgeInfo(string name, bool isBuiltIn)
            : this(name, isBuiltIn, null)
        {
        }

        /// <summary>
        /// Initializes a new <see cref="CartridgeInfo"/> with the machine's details about it.
        /// </summary>
        /// <param name="name">
        /// Inserted cartridge name.
        /// </param>
        /// <param name="isBuiltIn">
        /// Whether the cartridge is a bundled built-in.
        /// </param>
        /// <param name="details">
        /// Labelled facts about the cartridge, or <c>null</c> for none.
        /// </param>
        public CartridgeInfo(string name, bool isBuiltIn, IReadOnlyList<CartridgeDetail>? details)
        {
            Name = name;
            IsBuiltIn = isBuiltIn;
            Details = details ?? NoDetails;
        }

        /// <summary>
        /// Finds a detail by its label.
        /// </summary>
        /// <param name="label">
        /// The label, matched exactly.
        /// </param>
        /// <returns>
        /// The first detail's value with that label, or <c>null</c> when there is none.
        /// </returns>
        public string? GetDetail(string label) => CartridgeInspection.FindDetail(Details, label);

        /// <summary>
        /// Describes the expansion card in a cartridge port.
        /// </summary>
        /// <remarks>
        /// The one place a port turns its card into a <see cref="CartridgeInfo"/>, so every port
        /// reports cards the same way. A card that implements
        /// <see cref="Expansion.IDescribedExpansionCard"/> adds its own details; any other card is
        /// reported by name only.
        /// </remarks>
        /// <param name="card">
        /// The card in the port, or <c>null</c> when the port is empty.
        /// </param>
        /// <param name="isBuiltIn">
        /// Whether the card is a bundled built-in rather than built from a user file.
        /// </param>
        /// <returns>
        /// The description, or <c>null</c> when <paramref name="card"/> is <c>null</c>.
        /// </returns>
        public static CartridgeInfo? FromCard(Expansion.IExpansionCard? card, bool isBuiltIn)
        {
            if (card == null)
            {
                return null;
            }

            List<CartridgeDetail>? details = null;
            if (card is Expansion.IDescribedExpansionCard described)
            {
                details = new List<CartridgeDetail>(6);
                described.Describe(details);
            }
            return new CartridgeInfo(card.Name, isBuiltIn, details);
        }
    }

    /// <summary>
    /// Opt-in capability for machines with a user-swappable cartridge slot (Dragon, etc.).
    /// </summary>
    /// <remarks>
    /// Cartridges are distinct from disk/tape media: a cartridge remaps the machine's hardware (ROM
    /// overlay, an on-cart disk controller, interrupt lines) rather than inserting media into an
    /// existing controller. This capability lets a host insert a bundled built-in cartridge (from
    /// <see cref="BuiltInCartridges"/>) or one from a file, and eject the current one. Insertion is
    /// explicit; a machine may still auto-insert a built-in as a convenience (the Dragon auto-inserts
    /// DragonDOS when a floppy is mounted with no cart present), but the user can always insert/eject
    /// directly through this interface.
    /// </remarks>
    public interface ICartridgeMachine
    {
        /// <summary>
        /// Gets the cartridges this machine bundles in ROM and can insert without a file.
        /// </summary>
        /// <value>
        /// The built-in cartridge catalogue; empty when the machine bundles none.
        /// </value>
        IReadOnlyList<CartridgeDescriptor> BuiltInCartridges { get; }

        /// <summary>
        /// Gets the file extensions accepted for cartridge images (for the host's file picker).
        /// </summary>
        /// <value>
        /// Extensions including the leading dot, for example <c>.rom</c>, <c>.ccc</c>.
        /// </value>
        string[] CartridgeFileExtensions { get; }

        /// <summary>
        /// Gets the cartridge currently inserted, or <c>null</c> when the slot is empty.
        /// </summary>
        /// <value>
        /// The inserted cartridge, or <c>null</c>.
        /// </value>
        CartridgeInfo? CurrentCartridge { get; }

        /// <summary>
        /// Inserts a bundled built-in cartridge by its <see cref="CartridgeDescriptor.Id"/>.
        /// </summary>
        /// <remarks>
        /// Replaces any currently-inserted cartridge.
        /// </remarks>
        /// <param name="id">
        /// The built-in cartridge id from <see cref="BuiltInCartridges"/>.
        /// </param>
        /// <returns>
        /// <c>true</c> when inserted; <c>false</c> when the id is unknown.
        /// </returns>
        bool InsertBuiltInCartridge(string id);

        /// <summary>
        /// Inserts a cartridge image from a file, replacing any currently-inserted cartridge.
        /// </summary>
        /// <param name="path">
        /// Path to the cartridge image.
        /// </param>
        /// <returns>
        /// <c>true</c> when inserted; <c>false</c> when the file could not be read or recognised.
        /// </returns>
        bool InsertCartridgeFromFile(string path);

        /// <summary>
        /// Ejects the currently-inserted cartridge.
        /// </summary>
        /// <returns>
        /// <c>true</c> when a cartridge was ejected; <c>false</c> when the slot was already empty.
        /// </returns>
        bool EjectCartridge();
    }
}
