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
    /// One register of a chip, as declared by its <see cref="ChipRegisterMapAttribute"/> or
    /// <see cref="ChipIndirectRegisterMapAttribute"/>. Produced by
    /// <see cref="ChipRegisterInspection.DescribeRegisters"/> so every tool that walks a chip's
    /// registers (the Cli chip browser, the Avalonia chip inspector, snapshot dumpers) sees the
    /// same list in the same order.
    /// </summary>
    /// <remarks>
    /// A register is either offset-mapped (<see cref="IsIndirect"/> false; read through the bus
    /// window at <see cref="Offset"/>) or a logical register of a register-pointer chip
    /// (<see cref="IsIndirect"/> true; read through <see cref="IIndirectRegisterFile"/> by
    /// <see cref="Index"/> and channel). The reader is
    /// <see cref="ChipRegisterInspection.ReadRegister"/>, which picks the right path.
    /// </remarks>
    public sealed class ChipRegisterDescriptor
    {
        /// <summary>
        /// Build a descriptor.
        /// </summary>
        /// <param name="bank">Register-bank label, or null for a single-bank chip.</param>
        /// <param name="name">Enum member name.</param>
        /// <param name="description">The <c>[Description]</c> text, or empty.</param>
        /// <param name="offset">Effective byte offset from the chip's base (offset-mapped registers).</param>
        /// <param name="index">Logical register index (indirect registers); the raw enum value for offset-mapped ones.</param>
        /// <param name="isIndirect">True for a register-pointer chip's logical register.</param>
        /// <param name="channelCount">Channels on the chip (1 for offset-mapped registers).</param>
        /// <param name="widthBytes">Register width in bytes (1, 2 or 4).</param>
        /// <param name="access">Declared access semantics.</param>
        /// <param name="bitsEnum">Bit-decode enum, or null.</param>
        /// <param name="byteOrder">Byte order of a wide offset-mapped register; not stated for one byte and for indirect registers.</param>
        /// <param name="onPorts">True for a port of a chip that has memory on the bus as well.</param>
        /// <param name="channelNames">Names of the channels in the order of the channel index, or null when the chip names none.</param>
        /// <param name="debugReadGivesWrittenValue">True when the debug read of a write-only register gives the value last written.</param>
        public ChipRegisterDescriptor(
            string? bank,
            string name,
            string description,
            ulong offset,
            int index,
            bool isIndirect,
            int channelCount,
            int widthBytes,
            RegisterAccess access,
            Type? bitsEnum,
            RegisterByteOrder byteOrder = RegisterByteOrder.NotStated,
            bool onPorts = false,
            string[]? channelNames = null,
            bool debugReadGivesWrittenValue = false)
        {
            Bank = bank;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Description = description ?? string.Empty;
            Offset = offset;
            Index = index;
            IsIndirect = isIndirect;
            ChannelCount = channelCount < 1 ? 1 : channelCount;
            WidthBytes = widthBytes < 1 ? 1 : widthBytes;
            Access = access;
            BitsEnum = bitsEnum;
            ByteOrder = byteOrder;
            OnPorts = onPorts;
            ChannelNames = channelNames;
            DebugReadGivesWrittenValue = debugReadGivesWrittenValue;
        }

        /// <summary>
        /// Label of the register bank this register belongs to
        /// (<see cref="ChipRegisterMapAttribute.RegionName"/>), or null when the chip declares a
        /// single bank.
        /// </summary>
        public string? Bank { get; }

        /// <summary>Register name — the enum member name.</summary>
        public string Name { get; }

        /// <summary>Human-readable description from the <c>[Description]</c> attribute, or empty.</summary>
        public string Description { get; }

        /// <summary>
        /// Effective byte offset from the chip's base address (offset-mapped registers only).
        /// Already includes the map's <see cref="ChipRegisterMapAttribute.BaseOffset"/> and
        /// <see cref="ChipRegisterMapAttribute.Stride"/>.
        /// </summary>
        public ulong Offset { get; }

        /// <summary>
        /// Logical register index for an indirect register; the raw enum value for an
        /// offset-mapped one.
        /// </summary>
        public int Index { get; }

        /// <summary>True when the register is reached through <see cref="IIndirectRegisterFile"/>, not a bus offset.</summary>
        public bool IsIndirect { get; }

        /// <summary>Number of channels (register banks) the register exists on. 1 unless indirect and multi-channel.</summary>
        public int ChannelCount { get; }

        /// <summary>
        /// Names of the channels in the order of the channel index (<see cref="ChipIndirectRegisterMapAttribute.ChannelNames"/>),
        /// or null for a chip that names none.
        /// </summary>
        public string[]? ChannelNames { get; }

        /// <summary>Width of the register in bytes: 1, 2 or 4.</summary>
        public int WidthBytes { get; }

        /// <summary>
        /// Which byte of a wide offset-mapped register is at the lowest address. Not stated for a register of one byte
        /// and for an indirect register, which the chip hands over as a whole value.
        /// </summary>
        public RegisterByteOrder ByteOrder { get; }

        /// <summary>
        /// True when <see cref="Offset"/> counts ports from <see cref="IIODevice.StartPort"/> although the chip has memory
        /// on the bus as well (<see cref="ChipRegisterMapAttribute.OnPorts"/>).
        /// </summary>
        public bool OnPorts { get; }

        /// <summary>Declared access semantics.</summary>
        public RegisterAccess Access { get; }

        /// <summary>
        /// True when the debug read of a write-only register gives the value last written
        /// (<see cref="ChipRegisterBitsAttribute.DebugReadGivesWrittenValue"/>).
        /// </summary>
        public bool DebugReadGivesWrittenValue { get; }

        /// <summary>The <see cref="FlagsAttribute"/> enum that names the register's bits, or null.</summary>
        public Type? BitsEnum { get; }

        /// <summary>
        /// True when a tool can show the register: every one that is not declared write-only, and a write-only one whose
        /// debug read gives the value last written. An indirect register is always readable: the chip hands over what it
        /// keeps, also when a program cannot read it back.
        /// </summary>
        public bool IsReadable
        {
            get { return IsIndirect || Access != RegisterAccess.WriteOnly || DebugReadGivesWrittenValue; }
        }

        /// <summary>True unless the register is declared read-only. Indirect registers are never writable through tooling.</summary>
        public bool IsWritable
        {
            get { return !IsIndirect && Access != RegisterAccess.ReadOnly; }
        }

        /// <summary>True when a plain read would change chip state, so tooling must peek instead.</summary>
        public bool ReadHasSideEffects
        {
            get { return Access == RegisterAccess.ReadHasSideEffects; }
        }

        /// <summary>
        /// The text a tool shows for one channel of this register: the name the chip gives the channel, else
        /// <c>ch</c> and the channel index.
        /// </summary>
        /// <param name="channel">
        /// Channel index, 0-based.
        /// </param>
        /// <returns>
        /// The name of the channel, or <c>ch0</c>, <c>ch1</c> and so on for a chip that names no channels.
        /// </returns>
        public string ChannelLabel(int channel)
        {
            return ChipIndirectRegisterMapAttribute.LabelOf(ChannelNames, channel);
        }
    }
}
