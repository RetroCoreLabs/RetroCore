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
    /// Links a chip class to its register-offset enum so generic tooling — the
    /// Cli chip browser, host UI inspectors, snapshot dumpers — can enumerate
    /// the chip's port / register layout without per-chip code.
    /// </summary>
    /// <remarks>
    /// Apply at the chip class. The pointed-to enum's members are interpreted
    /// as register offsets from the chip's base address; descriptions are read
    /// from the standard <see cref="System.ComponentModel.DescriptionAttribute"/>
    /// on each enum value. Bit-level decode for an individual register is
    /// declared via <see cref="ChipRegisterBitsAttribute"/> on the enum value.
    /// <para>
    /// Decoration is opt-in. A chip without <c>[ChipRegisterMap]</c> still
    /// participates in <c>chip.list</c> / <c>chip.info</c> / <c>chip.read</c> /
    /// <c>chip.write</c> via raw offsets — only the register-name-based
    /// introspection becomes unavailable.
    /// </para>
    /// <para>
    /// Example:
    /// <code>
    /// [Chip(Name = "MC6845", PartNumber = "MC6845", Manufacturer = "Motorola", Year = 1977)]
    /// [ChipRegisterMap(typeof(CrtcRegister))]
    /// public sealed class Mc6845 : IIODevice { ... }
    ///
    /// public enum CrtcRegister
    /// {
    ///     [System.ComponentModel.Description("Horizontal Total")]
    ///     HTotal = 0,
    ///     [System.ComponentModel.Description("Video Control Register")]
    ///     [ChipRegisterBits(typeof(VideoControlBits), Access = RegisterAccess.ReadWrite)]
    ///     VideoControl = 8,
    /// }
    /// </code>
    /// </para>
    /// </remarks>
    /// <remarks>
    /// Repeatable: a chip with several distinct register banks (e.g. the Apple
    /// RBV — a 4-byte-stride RAMDAC at offset 0 plus a pseudo-VIA bank at
    /// 0x2000) declares one attribute per bank, each with its own enum,
    /// <see cref="BaseOffset"/>, <see cref="Stride"/> and <see cref="RegionName"/>.
    /// Tooling enumerates all of them.
    /// A member of the enum that is no register, such as a count of them, carries
    /// <see cref="System.ComponentModel.BrowsableAttribute"/> with false and is not listed. The same goes for a member of a bit enum
    /// that names again what a wider member shows.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class ChipRegisterMapAttribute : Attribute
    {
        /// <summary>
        /// The enum type whose values are the chip's register offsets. Must be
        /// an <see cref="Enum"/>; each value is read as an integer offset from
        /// the chip's base address.
        /// </summary>
        public Type RegisterEnum { get; }

        /// <summary>
        /// Optional label for this register bank, shown by tooling when a chip
        /// declares more than one map (e.g. "RAMDAC", "pseudo-VIA"). Null for
        /// single-bank chips.
        /// </summary>
        public string? RegionName { get; set; }

        /// <summary>
        /// Byte distance between consecutive register indices. Default 1 — the
        /// enum value IS the byte offset. Set to a larger value for chips wired
        /// on every-Nth byte: e.g. 2 when registers occupy 16-bit lanes
        /// (MM58167B, MC68901 on the Atari ST), or 0x200 for soft-switch
        /// controllers selected by <c>(addr shifted right by 9)</c> (IWM / SWIM1).
        /// </summary>
        /// <remarks>
        /// Tooling computes the effective byte offset as
        /// <c>BaseOffset + (enumValue) * Stride</c>. When the enum values are
        /// already the true byte offsets (the common case), leave Stride = 1 and
        /// BaseOffset = 0.
        /// </remarks>
        public int Stride { get; set; } = 1;

        /// <summary>
        /// Byte offset of register index 0 from the chip's base address.
        /// Default 0. Set when the register bank sits at a fixed offset inside a
        /// larger window — e.g. the Apple Sound Chip control bank at 0x800, or a
        /// timekeeper's clock registers near the top of its NVRAM.
        /// </summary>
        public int BaseOffset { get; set; } = 0;

        /// <summary>
        /// Width in bytes of every register of the map: 1, 2 or 4. Default 1. A register that differs from the rest
        /// carries <see cref="ChipRegisterWidthAttribute"/>.
        /// </summary>
        /// <remarks>
        /// A map with a register wider than one byte must state its <see cref="ByteOrder"/>.
        /// </remarks>
        public int RegisterWidthBytes { get; set; } = 1;

        /// <summary>
        /// Which byte of a register wider than one byte is at the lowest address. Default
        /// <see cref="RegisterByteOrder.NotStated"/>, which is right only while every register is one byte.
        /// </summary>
        public RegisterByteOrder ByteOrder { get; set; } = RegisterByteOrder.NotStated;

        /// <summary>
        /// True when the registers are I/O ports of a chip that has memory on the bus as well, such as a video chip with
        /// its screen memory. Default false: a chip that is an <see cref="IMemoryDevice"/> has its registers in memory.
        /// </summary>
        /// <remarks>
        /// Not needed on a chip that has only ports.
        /// </remarks>
        public bool OnPorts { get; set; }

        /// <summary>
        /// Construct the attribute pointing at the chip's register enum.
        /// </summary>
        /// <param name="registerEnum">
        /// Enum type whose members enumerate the chip's registers / ports.
        /// </param>
        public ChipRegisterMapAttribute(Type registerEnum)
        {
            RegisterEnum = registerEnum ?? throw new ArgumentNullException(nameof(registerEnum));
        }
    }
}
