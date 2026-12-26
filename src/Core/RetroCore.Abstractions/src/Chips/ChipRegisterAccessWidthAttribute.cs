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
    /// Applied to a value of a register-offset enum (see <see cref="ChipRegisterMapAttribute"/>)
    /// to say how many bytes the register covers and which CPU access widths it takes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The bus reads this once, when the chip is installed, and refuses an access of any other
    /// width before a byte of it reaches the chip. A refused access is reported to the chip
    /// (<see cref="IWrongWidthAccessDevice"/>), so it can set its own error bit, and to the
    /// machine, which decides what the CPU sees: a trap, a bus error, a logged write fault.
    /// </para>
    /// <para>
    /// A register without this attribute, and a chip that declares none, takes every width, as
    /// before. A width the hardware splits into byte cycles (dynamic bus sizing) is listed as
    /// taken: the bus already hands a device one byte at a time.
    /// </para>
    /// <para>
    /// Example, a 32-bit register that refuses byte and 16-bit accesses:
    /// <code>
    /// public enum Dma2EthernetRegister
    /// {
    ///     [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
    ///     ControlStatus = 0x0,
    /// }
    /// </code>
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
    public sealed class ChipRegisterAccessWidthAttribute : Attribute
    {
        /// <summary>
        /// Declare the register's size and the access widths it takes.
        /// </summary>
        /// <param name="sizeBytes">
        /// How many bytes from the register's offset belong to it.
        /// </param>
        /// <param name="accepted">
        /// The access widths the register takes; every other width is refused.
        /// </param>
        public ChipRegisterAccessWidthAttribute(int sizeBytes, AccessWidths accepted)
        {
            if (sizeBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sizeBytes), "a register covers at least one byte");
            }
            SizeBytes = sizeBytes;
            Accepted = accepted;
        }

        /// <summary>
        /// How many bytes from the register's offset belong to it.
        /// </summary>
        public int SizeBytes { get; }

        /// <summary>
        /// The access widths the register takes.
        /// </summary>
        public AccessWidths Accepted { get; }
    }
}
