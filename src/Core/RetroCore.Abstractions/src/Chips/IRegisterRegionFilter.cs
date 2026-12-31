//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Implemented by a chip class that comes in several shapes and declares one register map for each of them. Says
    /// which of the maps the object at hand has.
    /// </summary>
    /// <remarks>
    /// The class carries one <see cref="ChipRegisterMapAttribute"/> for each shape, each with its own
    /// <see cref="ChipRegisterMapAttribute.RegionName"/>. <see cref="ChipRegisterInspection"/> leaves out the maps this
    /// interface answers false for. A list made from the class alone, without an object, shows all of them.
    /// </remarks>
    public interface IRegisterRegionFilter
    {
        /// <summary>
        /// Says whether this object has the registers of a map.
        /// </summary>
        /// <param name="regionName">
        /// The region name of the map, or null for a map that has none.
        /// </param>
        /// <returns>
        /// True when the registers of the map are there on this object.
        /// </returns>
        bool HasRegisterRegion(string? regionName);
    }
}
