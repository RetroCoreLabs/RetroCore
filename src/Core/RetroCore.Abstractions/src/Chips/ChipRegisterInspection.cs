//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// The one place that turns a chip's metadata attributes into something a tool can show:
    /// its registers, their offsets, their bit layout, and a debug-safe way to read and write
    /// them. The Cli <c>chip.*</c> commands and the Avalonia chip inspector both go through here,
    /// so a chip decorated once is inspectable everywhere and the two surfaces cannot drift apart.
    /// </summary>
    /// <remarks>
    /// <para>Everything here is cold-path reflection over <see cref="ChipAttribute"/>,
    /// <see cref="ChipRegisterMapAttribute"/>, <see cref="ChipIndirectRegisterMapAttribute"/> and
    /// <see cref="ChipRegisterBitsAttribute"/>. It is meant to be called from a tool at a human
    /// pace, never from an emulation tick.</para>
    /// <para>Reads default to the side-effect-free peek (<see cref="IMemoryDevice.PeekByte"/>,
    /// <see cref="IIODevice.PeekPort"/>, <see cref="IIndirectRegisterFile.PeekIndirectRegister"/>)
    /// so looking at a status register never clears it. A live read is an explicit choice.</para>
    /// <para>None of this takes the emulation lock. A host that reads a running machine must wrap
    /// the calls in its own exclusive section (the engine's <c>Invoke</c>), or the value may be
    /// torn by the CPU mid-instruction.</para>
    /// </remarks>
    public static class ChipRegisterInspection
    {
        /// <summary>Namespace prefix of the bus plumbing that is not a real chip.</summary>
        private const string InfrastructureNamespace = "RetroCore.SystemBus";

        /// <summary>The <see cref="ChipAttribute"/> on the chip's class, or null when it has none.</summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>The attribute, or null.</returns>
        public static ChipAttribute? Metadata(object chip)
        {
            if (chip == null) throw new ArgumentNullException(nameof(chip));
            return (ChipAttribute?)Attribute.GetCustomAttribute(chip.GetType(), typeof(ChipAttribute));
        }

        /// <summary>
        /// The name a tool shows for a chip: <see cref="ChipAttribute.Name"/> when declared, else
        /// the class name.
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>The display name.</returns>
        public static string DisplayName(object chip)
        {
            ChipAttribute? attr = Metadata(chip);
            return !string.IsNullOrEmpty(attr?.Name) ? attr!.Name : chip.GetType().Name;
        }

        /// <summary>
        /// True when the type is bus plumbing (RAM / ROM region wrappers, lambda handlers, overlay
        /// devices) rather than an emulated chip. Tools hide these by default.
        /// </summary>
        /// <param name="chipType">The chip's class.</param>
        /// <returns>True for infrastructure.</returns>
        public static bool IsInfrastructure(Type chipType)
        {
            if (chipType == null) throw new ArgumentNullException(nameof(chipType));
            string? ns = chipType.Namespace;
            return ns != null && ns.StartsWith(InfrastructureNamespace, StringComparison.Ordinal);
        }

        /// <summary>Every offset-mapped register bank the chip declares. Empty when it declares none.</summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>The register-map attributes, in declaration order.</returns>
        public static ChipRegisterMapAttribute[] GetRegisterMaps(object chip)
        {
            if (chip == null) throw new ArgumentNullException(nameof(chip));
            return (ChipRegisterMapAttribute[])chip.GetType().GetCustomAttributes(typeof(ChipRegisterMapAttribute), false);
        }

        /// <summary>The chip's indirect (register-pointer) map, or null when it has none.</summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>The attribute, or null.</returns>
        public static ChipIndirectRegisterMapAttribute? GetIndirectMap(object chip)
        {
            if (chip == null) throw new ArgumentNullException(nameof(chip));
            return chip.GetType().GetCustomAttribute<ChipIndirectRegisterMapAttribute>();
        }

        /// <summary>True when the chip declares any register map, offset-mapped or indirect.</summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>True when inspectable by register name.</returns>
        public static bool HasRegisterMap(object chip)
        {
            return GetRegisterMaps(chip).Length > 0 || GetIndirectMap(chip) != null;
        }

        /// <summary>
        /// The access-width rules of the chip's offset-mapped registers, from
        /// <see cref="ChipRegisterAccessWidthAttribute"/>; null when no register declares one.
        /// </summary>
        /// <remarks>
        /// The bus calls this once when the chip is installed. Registers of an indirect map are
        /// not bus addresses and carry no width rule.
        /// </remarks>
        /// <param name="chip">
        /// Chip instance.
        /// </param>
        /// <returns>
        /// One rule per declaring register, in declaration order, or null.
        /// </returns>
        public static AccessWidthRule[]? GetAccessWidthRules(object chip)
        {
            ChipRegisterMapAttribute[] maps = GetRegisterMaps(chip);
            List<AccessWidthRule>? rules = null;
            for (int m = 0; m < maps.Length; m++)
            {
                ChipRegisterMapAttribute map = maps[m];
                FieldInfo[] fields = map.RegisterEnum.GetFields(BindingFlags.Static | BindingFlags.Public);
                for (int i = 0; i < fields.Length; i++)
                {
                    ChipRegisterAccessWidthAttribute? width = fields[i].GetCustomAttribute<ChipRegisterAccessWidthAttribute>();
                    object? raw = fields[i].GetRawConstantValue();
                    if (width == null || raw == null) continue;
                    ulong first = EffectiveOffset(map, raw);
                    rules ??= new List<AccessWidthRule>();
                    rules.Add(new AccessWidthRule(first, first + (ulong)width.SizeBytes - 1, width.Accepted));
                }
            }
            return rules?.ToArray();
        }

        /// <summary>
        /// Effective byte offset of a register-enum value:
        /// <c>BaseOffset + enumValue * Stride</c>. With the defaults (0, 1) this is the raw value.
        /// </summary>
        /// <param name="map">The register map the value belongs to.</param>
        /// <param name="rawEnumValue">The enum member's underlying constant.</param>
        /// <returns>The byte offset from the chip's base address; never negative.</returns>
        public static ulong EffectiveOffset(ChipRegisterMapAttribute map, object rawEnumValue)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            long index = Convert.ToInt64(rawEnumValue, CultureInfo.InvariantCulture);
            long offset = map.BaseOffset + index * map.Stride;
            return offset < 0 ? 0UL : (ulong)offset;
        }

        /// <summary>
        /// The bus window the chip answers on: memory addresses for an <see cref="IMemoryDevice"/>,
        /// ports for an <see cref="IIODevice"/>.
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        /// <param name="start">First address or port.</param>
        /// <param name="end">Last address or port.</param>
        /// <returns>False when the chip is neither kind and has no window.</returns>
        public static bool TryGetAddressWindow(object chip, out uint start, out uint end)
        {
            if (chip is IMemoryDevice mem)
            {
                start = mem.StartAddress;
                end = mem.EndAddress;
                return true;
            }

            if (chip is IIODevice io)
            {
                start = io.StartPort;
                end = io.EndPort;
                return true;
            }

            start = 0;
            end = 0;
            return false;
        }

        /// <summary>True when the chip can be read and written by byte offset (memory- or port-mapped).</summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>True for memory and IO devices.</returns>
        public static bool CanAccessByOffset(object chip)
        {
            return chip is IMemoryDevice || chip is IIODevice;
        }

        /// <summary>
        /// Every register the chip declares, offset-mapped banks first (in declaration order), then
        /// the indirect map's logical registers. Empty when the chip declares no map.
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>The descriptors.</returns>
        public static ChipRegisterDescriptor[] DescribeRegisters(object chip)
        {
            ChipRegisterMapAttribute[] maps = GetRegisterMaps(chip);
            ChipIndirectRegisterMapAttribute? indirect = GetIndirectMap(chip);
            List<ChipRegisterDescriptor> result = new List<ChipRegisterDescriptor>();

            for (int m = 0; m < maps.Length; m++)
            {
                ChipRegisterMapAttribute map = maps[m];
                // A multi-bank chip labels each bank; a single bank carries no label at all, so a
                // tool does not print a heading over a list that has only one section.
                string? bank = maps.Length > 1 ? (map.RegionName ?? map.RegisterEnum.Name) : null;
                FieldInfo[] fields = map.RegisterEnum.GetFields(BindingFlags.Static | BindingFlags.Public);
                for (int i = 0; i < fields.Length; i++)
                {
                    FieldInfo f = fields[i];
                    object? raw = f.GetRawConstantValue();
                    if (raw == null) continue;
                    ChipRegisterBitsAttribute? bits = f.GetCustomAttribute<ChipRegisterBitsAttribute>();
                    result.Add(new ChipRegisterDescriptor(
                        bank,
                        f.Name,
                        f.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty,
                        EffectiveOffset(map, raw),
                        (int)Convert.ToInt64(raw, CultureInfo.InvariantCulture),
                        isIndirect: false,
                        channelCount: 1,
                        widthBytes: 1,
                        bits?.Access ?? RegisterAccess.Unspecified,
                        bits?.BitsEnum));
                }
            }

            if (indirect != null)
            {
                FieldInfo[] fields = indirect.RegisterEnum.GetFields(BindingFlags.Static | BindingFlags.Public);
                for (int i = 0; i < fields.Length; i++)
                {
                    FieldInfo f = fields[i];
                    object? raw = f.GetRawConstantValue();
                    if (raw == null) continue;
                    ChipRegisterBitsAttribute? bits = f.GetCustomAttribute<ChipRegisterBitsAttribute>();
                    int index = (int)Convert.ToInt64(raw, CultureInfo.InvariantCulture);
                    result.Add(new ChipRegisterDescriptor(
                        maps.Length > 0 ? indirect.RegisterEnum.Name : null,
                        f.Name,
                        f.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty,
                        offset: (ulong)(index < 0 ? 0 : index),
                        index,
                        isIndirect: true,
                        indirect.ChannelCount,
                        indirect.RegisterWidthBytes,
                        bits?.Access ?? RegisterAccess.Unspecified,
                        bits?.BitsEnum));
                }
            }

            return result.ToArray();
        }

        /// <summary>
        /// Resolve a register name (case-insensitive) or a numeric offset to a byte offset on an
        /// offset-mapped chip.
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        /// <param name="register">Register name from the map, or a number in any supported radix.</param>
        /// <param name="offset">The effective byte offset.</param>
        /// <param name="bits">The register's bit metadata when it was found by name; null for a raw offset.</param>
        /// <param name="label">The register's canonical name when found; the input text otherwise.</param>
        /// <returns>False when the text is neither a known register nor a number.</returns>
        public static bool TryResolveOffset(
            object chip,
            string register,
            out ulong offset,
            out ChipRegisterBitsAttribute? bits,
            out string label)
        {
            offset = 0;
            bits = null;
            label = register;

            ChipRegisterMapAttribute[] maps = GetRegisterMaps(chip);
            for (int m = 0; m < maps.Length; m++)
            {
                ChipRegisterMapAttribute map = maps[m];
                FieldInfo[] fields = map.RegisterEnum.GetFields(BindingFlags.Static | BindingFlags.Public);
                for (int i = 0; i < fields.Length; i++)
                {
                    if (string.Equals(fields[i].Name, register, StringComparison.OrdinalIgnoreCase))
                    {
                        object? raw = fields[i].GetRawConstantValue();
                        if (raw == null) return false;
                        offset = EffectiveOffset(map, raw);
                        bits = fields[i].GetCustomAttribute<ChipRegisterBitsAttribute>();
                        label = fields[i].Name;
                        return true;
                    }
                }
            }

            return TryParseNumber(register, out offset);
        }

        /// <summary>
        /// Resolve a logical register name (case-insensitive) or a numeric index on a
        /// register-pointer chip.
        /// </summary>
        /// <param name="map">The chip's indirect map.</param>
        /// <param name="register">Register name from the map, or a number in any supported radix.</param>
        /// <param name="index">The logical register index.</param>
        /// <param name="bits">The register's bit metadata when found by name; null for a raw index.</param>
        /// <param name="label">The register's canonical name when found; the input text otherwise.</param>
        /// <returns>False when the text is neither a known register nor a number.</returns>
        public static bool TryResolveIndirectRegister(
            ChipIndirectRegisterMapAttribute map,
            string register,
            out int index,
            out ChipRegisterBitsAttribute? bits,
            out string label)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            index = 0;
            bits = null;
            label = register;

            FieldInfo[] fields = map.RegisterEnum.GetFields(BindingFlags.Static | BindingFlags.Public);
            for (int i = 0; i < fields.Length; i++)
            {
                if (string.Equals(fields[i].Name, register, StringComparison.OrdinalIgnoreCase))
                {
                    object? raw = fields[i].GetRawConstantValue();
                    if (raw == null) return false;
                    index = (int)Convert.ToInt64(raw, CultureInfo.InvariantCulture);
                    bits = fields[i].GetCustomAttribute<ChipRegisterBitsAttribute>();
                    label = fields[i].Name;
                    return true;
                }
            }

            if (TryParseNumber(register, out ulong u))
            {
                index = (int)u;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Debug-safe read of one byte at an offset into the chip's window. Calls
        /// <see cref="IMemoryDevice.PeekByte"/> or <see cref="IIODevice.PeekPort"/>, so a status
        /// register is not cleared and a FIFO does not advance.
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        /// <param name="offset">Byte offset from the chip's base.</param>
        /// <returns>The byte, or 0 when the chip has no bus window.</returns>
        public static byte PeekByte(object chip, ulong offset)
        {
            if (chip is IMemoryDevice mem) return mem.PeekByte((uint)(mem.StartAddress + offset));
            if (chip is IIODevice io) return io.PeekPort((uint)(io.StartPort + offset));
            return 0;
        }

        /// <summary>
        /// Live read of one byte at an offset into the chip's window, with whatever side effects
        /// the real hardware has (interrupt flag cleared, FIFO advanced).
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        /// <param name="offset">Byte offset from the chip's base.</param>
        /// <returns>The byte, or 0 when the chip has no bus window.</returns>
        public static byte ReadByte(object chip, ulong offset)
        {
            if (chip is IMemoryDevice mem) return mem.ReadByte((uint)(mem.StartAddress + offset));
            if (chip is IIODevice io) return io.ReadPort((uint)(io.StartPort + offset));
            return 0;
        }

        /// <summary>Write one byte at an offset into the chip's window. Does nothing for a chip with no bus window.</summary>
        /// <param name="chip">Chip instance.</param>
        /// <param name="offset">Byte offset from the chip's base.</param>
        /// <param name="value">The byte to write.</param>
        public static void WriteByte(object chip, ulong offset, byte value)
        {
            if (chip is IMemoryDevice mem)
            {
                mem.WriteByte((uint)(mem.StartAddress + offset), value);
                return;
            }

            if (chip is IIODevice io)
            {
                io.WritePort((uint)(io.StartPort + offset), value);
            }
        }

        /// <summary>
        /// Read a described register. Offset-mapped registers go through
        /// <see cref="PeekByte"/> (or <see cref="ReadByte"/> when <paramref name="live"/>);
        /// indirect registers always go through the side-effect-free
        /// <see cref="IIndirectRegisterFile"/>, byte or word according to the descriptor's width.
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        /// <param name="register">Which register.</param>
        /// <param name="channel">Channel for an indirect register; ignored otherwise.</param>
        /// <param name="live">True for the side-effecting read of an offset-mapped register.</param>
        /// <returns>The register value. Write-only registers and chips without the needed interface read as 0.</returns>
        public static ulong ReadRegister(object chip, ChipRegisterDescriptor register, int channel, bool live)
        {
            if (chip == null) throw new ArgumentNullException(nameof(chip));
            if (register == null) throw new ArgumentNullException(nameof(register));
            if (!register.IsReadable) return 0;

            if (register.IsIndirect)
            {
                if (!(chip is IIndirectRegisterFile file)) return 0;
                if (channel < 0 || channel >= register.ChannelCount) return 0;
                return register.WidthBytes >= 2
                    ? file.PeekIndirectRegister16(channel, register.Index)
                    : file.PeekIndirectRegister(channel, register.Index);
            }

            return live ? ReadByte(chip, register.Offset) : PeekByte(chip, register.Offset);
        }

        /// <summary>
        /// Decode a register value against its bit enum: one entry per enum member with a non-zero
        /// mask, in declaration order.
        /// </summary>
        /// <param name="value">The register value.</param>
        /// <param name="bitsEnum">The <see cref="FlagsAttribute"/> enum naming the bits.</param>
        /// <returns>The decoded bits.</returns>
        public static ChipBitDecode[] DecodeBits(ulong value, Type bitsEnum)
        {
            if (bitsEnum == null) throw new ArgumentNullException(nameof(bitsEnum));
            FieldInfo[] fields = bitsEnum.GetFields(BindingFlags.Static | BindingFlags.Public);
            List<ChipBitDecode> result = new List<ChipBitDecode>(fields.Length);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo f = fields[i];
                object? raw = f.GetRawConstantValue();
                if (raw == null) continue;
                ulong mask = Convert.ToUInt64(raw, CultureInfo.InvariantCulture);
                if (mask == 0) continue;
                int shift = LowestBitIndex(mask);
                ulong fieldValue = (value & mask) >> shift;
                result.Add(new ChipBitDecode(
                    f.Name,
                    mask,
                    BitIndexOf(mask),
                    fieldValue,
                    f.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty));
            }

            return result.ToArray();
        }

        /// <summary>Bit number of a single-bit mask; -1 for zero or a multi-bit mask.</summary>
        /// <param name="mask">The mask.</param>
        /// <returns>The bit index, or -1.</returns>
        public static int BitIndexOf(ulong mask)
        {
            if (mask == 0) return -1;
            if ((mask & (mask - 1)) != 0) return -1;
            return LowestBitIndex(mask);
        }

        /// <summary>
        /// Parse a number the way the Cli does: <c>0x</c> hex, <c>0o</c> octal, <c>0b</c> binary,
        /// <c>$</c> hex, otherwise decimal.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="value">The parsed value.</param>
        /// <returns>False when the text is not a number in any of those forms.</returns>
        public static bool TryParseNumber(string text, out ulong value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            try
            {
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    value = Convert.ToUInt64(t.Substring(2), 16);
                else if (t.StartsWith("0o", StringComparison.OrdinalIgnoreCase))
                    value = Convert.ToUInt64(t.Substring(2), 8);
                else if (t.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
                    value = Convert.ToUInt64(t.Substring(2), 2);
                else if (t.StartsWith("$", StringComparison.Ordinal))
                    value = Convert.ToUInt64(t.Substring(1), 16);
                else
                    value = ulong.Parse(t, CultureInfo.InvariantCulture);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
            catch (OverflowException)
            {
                return false;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        /// <summary>Parse a byte in any supported radix; false when out of range or not a number.</summary>
        /// <param name="text">The text.</param>
        /// <param name="value">The parsed byte.</param>
        /// <returns>True on success.</returns>
        public static bool TryParseByte(string text, out byte value)
        {
            value = 0;
            if (TryParseNumber(text, out ulong u) && u <= 0xFF)
            {
                value = (byte)u;
                return true;
            }

            return false;
        }

        /// <summary>Index of the lowest set bit of a non-zero mask.</summary>
        /// <param name="mask">A non-zero mask.</param>
        /// <returns>The bit index.</returns>
        private static int LowestBitIndex(ulong mask)
        {
            int idx = 0;
            while ((mask & 1) == 0)
            {
                mask >>= 1;
                idx++;
            }

            return idx;
        }
    }
}
