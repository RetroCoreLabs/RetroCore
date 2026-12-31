//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Applied to a value of a register enum to give that one register another width than the rest of its map
    /// (<see cref="ChipRegisterMapAttribute.RegisterWidthBytes"/> or
    /// <see cref="ChipIndirectRegisterMapAttribute.RegisterWidthBytes"/>).
    /// </summary>
    /// <remarks>
    /// This is the width a tool shows and reads. Which access widths the bus lets through is declared with
    /// <see cref="ChipRegisterAccessWidthAttribute"/>. The byte order always comes from the map.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
    public sealed class ChipRegisterWidthAttribute : Attribute
    {
        /// <summary>
        /// Declares the width of one register.
        /// </summary>
        /// <param name="widthBytes">
        /// The width in bytes: 1, 2 or 4.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="widthBytes"/> is not 1, 2 or 4.
        /// </exception>
        public ChipRegisterWidthAttribute(int widthBytes)
        {
            if (widthBytes != 1 && widthBytes != 2 && widthBytes != 4)
            {
                throw new ArgumentOutOfRangeException(nameof(widthBytes), widthBytes, "a register is 1, 2 or 4 bytes wide");
            }
            WidthBytes = widthBytes;
        }

        /// <summary>
        /// The width in bytes: 1, 2 or 4.
        /// </summary>
        public int WidthBytes { get; }
    }
}
