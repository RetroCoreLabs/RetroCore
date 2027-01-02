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
        /// <returns>The register-map attributes, in declaration order. A bank the object does not have (<see cref="IRegisterRegionFilter"/>) is left out.</returns>
        public static ChipRegisterMapAttribute[] GetRegisterMaps(object chip)
        {
            if (chip == null) throw new ArgumentNullException(nameof(chip));
            ChipRegisterMapAttribute[] all = GetRegisterMapsOfType(chip.GetType());
            if (all.Length == 0 || !(chip is IRegisterRegionFilter filter)) return all;

            List<ChipRegisterMapAttribute> present = new List<ChipRegisterMapAttribute>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                if (filter.HasRegisterRegion(all[i].RegionName)) present.Add(all[i]);
            }
            return present.ToArray();
        }

        /// <summary>
        /// Every offset-mapped register bank a chip class declares, also those only some of its objects have.
        /// </summary>
        /// <param name="chipType">
        /// The chip's class.
        /// </param>
        /// <returns>
        /// The register-map attributes, in declaration order.
        /// </returns>
        public static ChipRegisterMapAttribute[] GetRegisterMapsOfType(Type chipType)
        {
            if (chipType == null) throw new ArgumentNullException(nameof(chipType));
            return (ChipRegisterMapAttribute[])chipType.GetCustomAttributes(typeof(ChipRegisterMapAttribute), false);
        }

        /// <summary>The chip's indirect (register-pointer) map, or null when it has none.</summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>The attribute, or null. Null as well when the object does not have that bank (<see cref="IRegisterRegionFilter"/>).</returns>
        public static ChipIndirectRegisterMapAttribute? GetIndirectMap(object chip)
        {
            if (chip == null) throw new ArgumentNullException(nameof(chip));
            ChipIndirectRegisterMapAttribute? map = chip.GetType().GetCustomAttribute<ChipIndirectRegisterMapAttribute>(false);
            if (map != null && chip is IRegisterRegionFilter filter && !filter.HasRegisterRegion(map.RegionName)) return null;
            return map;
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
        /// ports for an <see cref="IIODevice"/>, word ports for an <see cref="IIODevice16"/>.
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

            if (chip is IIODevice16 words && words.IOLength > 0)
            {
                start = words.IOBase;
                end = words.IOBase + words.IOLength - 1;
                return true;
            }

            start = 0;
            end = 0;
            return false;
        }

        /// <summary>True when the chip can be read and written by offset (memory- or port-mapped).</summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>True for memory and IO devices, also those with 16-bit word ports.</returns>
        public static bool CanAccessByOffset(object chip)
        {
            return chip is IMemoryDevice || chip is IIODevice || chip is IIODevice16;
        }

        /// <summary>
        /// Every register the chip declares, offset-mapped banks first (in declaration order), then
        /// the indirect map's logical registers. Empty when the chip declares no map.
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>The descriptors.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a map has a register wider than one byte and states no byte order, or a width that is not 1, 2 or 4.
        /// </exception>
        public static ChipRegisterDescriptor[] DescribeRegisters(object chip)
        {
            return Describe(GetRegisterMaps(chip), GetIndirectMap(chip), chip is IIODevice16);
        }

        /// <summary>
        /// Every register a chip class declares, also those only some of its objects have. For lists made without an
        /// object, such as documentation and tests.
        /// </summary>
        /// <param name="chipType">
        /// The chip's class.
        /// </param>
        /// <returns>
        /// The descriptors, in the order of <see cref="DescribeRegisters"/>.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a map has a register wider than one byte and states no byte order, or a width that is not 1, 2 or 4.
        /// </exception>
        public static ChipRegisterDescriptor[] DescribeRegistersOfType(Type chipType)
        {
            if (chipType == null) throw new ArgumentNullException(nameof(chipType));
            return Describe(GetRegisterMapsOfType(chipType), chipType.GetCustomAttribute<ChipIndirectRegisterMapAttribute>(false),
                typeof(IIODevice16).IsAssignableFrom(chipType));
        }

        /// <summary>
        /// Builds the descriptors of the given maps.
        /// </summary>
        /// <param name="maps">
        /// The offset-mapped banks.
        /// </param>
        /// <param name="indirect">
        /// The indirect map, or null.
        /// </param>
        /// <param name="wordPorts">
        /// True for an <see cref="IIODevice16"/>: a register is one 16-bit port whatever its map says, and has no byte order.
        /// </param>
        /// <returns>
        /// The descriptors.
        /// </returns>
        private static ChipRegisterDescriptor[] Describe(ChipRegisterMapAttribute[] maps, ChipIndirectRegisterMapAttribute? indirect, bool wordPorts)
        {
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
                    if (raw == null || !IsShown(f)) continue;
                    ChipRegisterBitsAttribute? bits = f.GetCustomAttribute<ChipRegisterBitsAttribute>();
                    int width = wordPorts ? 2 : RegisterWidth(map.RegisterEnum, f, map.RegisterWidthBytes);
                    if (!wordPorts && width > 1 && map.ByteOrder == RegisterByteOrder.NotStated)
                    {
                        throw new InvalidOperationException(map.RegisterEnum.Name + "." + f.Name + " is "
                            + width.ToString(CultureInfo.InvariantCulture) + " bytes wide and its [ChipRegisterMap] states no ByteOrder.");
                    }
                    result.Add(new ChipRegisterDescriptor(
                        bank,
                        f.Name,
                        f.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty,
                        EffectiveOffset(map, raw),
                        (int)Convert.ToInt64(raw, CultureInfo.InvariantCulture),
                        isIndirect: false,
                        channelCount: 1,
                        width,
                        bits?.Access ?? RegisterAccess.Unspecified,
                        bits?.BitsEnum,
                        map.ByteOrder,
                        map.OnPorts,
                        debugReadGivesWrittenValue: bits?.DebugReadGivesWrittenValue ?? false));
                }
            }

            if (indirect != null)
            {
                FieldInfo[] fields = indirect.RegisterEnum.GetFields(BindingFlags.Static | BindingFlags.Public);
                for (int i = 0; i < fields.Length; i++)
                {
                    FieldInfo f = fields[i];
                    object? raw = f.GetRawConstantValue();
                    if (raw == null || !IsShown(f)) continue;
                    ChipRegisterBitsAttribute? bits = f.GetCustomAttribute<ChipRegisterBitsAttribute>();
                    int index = (int)Convert.ToInt64(raw, CultureInfo.InvariantCulture);
                    result.Add(new ChipRegisterDescriptor(
                        maps.Length > 0 ? (indirect.RegionName ?? indirect.RegisterEnum.Name) : null,
                        f.Name,
                        f.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty,
                        offset: (ulong)(index < 0 ? 0 : index),
                        index,
                        isIndirect: true,
                        indirect.ChannelCount,
                        RegisterWidth(indirect.RegisterEnum, f, indirect.RegisterWidthBytes),
                        bits?.Access ?? RegisterAccess.Unspecified,
                        bits?.BitsEnum,
                        channelNames: indirect.ChannelNames));
                }
            }

            return result.ToArray();
        }

        /// <summary>
        /// Says whether tools list a member of a register enum or a bit enum. A member that is there for the code only (a
        /// count of the registers, a second name of a bit that a wider member shows) carries <c>[Browsable(false)]</c>.
        /// </summary>
        /// <param name="field">
        /// The enum member.
        /// </param>
        /// <returns>
        /// False for a member marked <c>[Browsable(false)]</c>.
        /// </returns>
        private static bool IsShown(FieldInfo field) => field.GetCustomAttribute<BrowsableAttribute>()?.Browsable ?? true;

        /// <summary>
        /// The width of one register: its own <see cref="ChipRegisterWidthAttribute"/>, else that of its map.
        /// </summary>
        /// <param name="registerEnum">
        /// The register enum, for the error text.
        /// </param>
        /// <param name="field">
        /// The enum member.
        /// </param>
        /// <param name="mapWidth">
        /// The width the map declares.
        /// </param>
        /// <returns>
        /// The width in bytes: 1, 2 or 4.
        /// </returns>
        private static int RegisterWidth(Type registerEnum, FieldInfo field, int mapWidth)
        {
            int width = field.GetCustomAttribute<ChipRegisterWidthAttribute>()?.WidthBytes ?? mapWidth;
            if (width != 1 && width != 2 && width != 4)
            {
                throw new InvalidOperationException(registerEnum.Name + "." + field.Name + " is declared "
                    + width.ToString(CultureInfo.InvariantCulture) + " bytes wide; a register is 1, 2 or 4 bytes wide.");
            }
            return width;
        }

        /// <summary>
        /// Finds a register of the chip by its name, not case-sensitive, in every map the chip has.
        /// </summary>
        /// <param name="chip">
        /// Chip instance.
        /// </param>
        /// <param name="register">
        /// The register name.
        /// </param>
        /// <param name="found">
        /// The register, or null when there is none of that name.
        /// </param>
        /// <returns>
        /// True when the chip has a register of that name.
        /// </returns>
        public static bool TryResolveRegister(object chip, string register, out ChipRegisterDescriptor? found)
        {
            ChipRegisterDescriptor[] all = DescribeRegisters(chip);
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Name, register, StringComparison.OrdinalIgnoreCase))
                {
                    found = all[i];
                    return true;
                }
            }

            found = null;
            return false;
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
        /// Makes a register of a bare port number on a chip whose ports are words, so that a number can be read and
        /// written like a named register.
        /// </summary>
        /// <param name="chip">
        /// The chip instance.
        /// </param>
        /// <param name="number">
        /// The port, counted from the first one, in any supported radix.
        /// </param>
        /// <param name="register">
        /// The register, two bytes wide and without bit names.
        /// </param>
        /// <returns>
        /// False when the chip has no word ports or the text is not the number of one of them.
        /// </returns>
        public static bool TryResolveWordPort(object chip, string number, out ChipRegisterDescriptor? register)
        {
            register = null;
            if (!IsWordPort(chip, out IIODevice16? words)) return false;
            if (!TryParseNumber(number, out ulong offset) || offset >= words!.IOLength) return false;
            register = new ChipRegisterDescriptor(null, number.Trim(), string.Empty, offset, (int)offset, false, 1, 2,
                RegisterAccess.Unspecified, null);
            return true;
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
        /// <see cref="PeekByte"/> (or <see cref="ReadByte"/> when <paramref name="live"/>), a wide one through
        /// <see cref="IMemoryDevice.Peek16"/> or <see cref="IMemoryDevice.Peek32"/>;
        /// indirect registers always go through the side-effect-free
        /// <see cref="IIndirectRegisterFile"/>, in one call of the descriptor's width.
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
                return PeekIndirect(file, channel, register.Index, register.WidthBytes);
            }

            return live ? ReadWide(chip, register) : PeekWide(chip, register);
        }

        /// <summary>
        /// Reads a register, and says why when the chip refuses to answer.
        /// </summary>
        /// <remarks>
        /// Some chips throw <see cref="NotSupportedException"/> from their safe read on purpose, because no document
        /// says what the register holds at that moment. A tool shows the reason and goes on with the next register.
        /// Every other exception is a fault and passes through.
        /// </remarks>
        /// <param name="chip">
        /// Chip instance.
        /// </param>
        /// <param name="register">
        /// Which register.
        /// </param>
        /// <param name="channel">
        /// Channel for an indirect register; ignored otherwise.
        /// </param>
        /// <param name="live">
        /// True for the real read, with its side effects.
        /// </param>
        /// <param name="value">
        /// The value; 0 and without meaning when the method returns false.
        /// </param>
        /// <param name="reason">
        /// Why the register cannot be read now, or null when it was read.
        /// </param>
        /// <returns>
        /// True when the register was read.
        /// </returns>
        public static bool TryReadRegister(object chip, ChipRegisterDescriptor register, int channel, bool live, out ulong value, out string? reason)
        {
            try
            {
                value = ReadRegister(chip, register, channel, live);
                reason = null;
                return true;
            }
            catch (NotSupportedException ex)
            {
                value = 0;
                reason = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Writes a whole register, through the chip's normal write path.
        /// </summary>
        /// <remarks>
        /// A memory-mapped chip sees one write of the register's width. An <see cref="IWordBusDevice"/> gets a 4-byte
        /// register as two 16-bit writes, lower address first, as from its bus. A port-mapped chip gets the bytes in
        /// rising port order. An <see cref="IIODevice16"/> gets one word at its port.
        /// </remarks>
        /// <param name="chip">
        /// Chip instance.
        /// </param>
        /// <param name="register">
        /// Which register.
        /// </param>
        /// <param name="value">
        /// The value to write.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the register cannot be written, or the chip has no bus window.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="value"/> does not fit in the register.
        /// </exception>
        public static void WriteRegister(object chip, ChipRegisterDescriptor register, ulong value)
        {
            if (chip == null) throw new ArgumentNullException(nameof(chip));
            if (register == null) throw new ArgumentNullException(nameof(register));
            if (!register.IsWritable) throw new InvalidOperationException(register.Name + " cannot be written.");
            if (!CanAccessByOffset(chip)) throw new InvalidOperationException(DisplayName(chip) + " has no bus window.");
            if (!FitsIn(register, value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Too large for the " + register.Name + " register.");
            }

            if (IsWordPort(chip, out IIODevice16? words))
            {
                words!.WritePort16(words.IOBase + (uint)register.Offset, (ushort)value);
                return;
            }

            if (register.OnPorts)
            {
                IIODevice io = PortsOf(chip, register);
                for (int i = 0; i < register.WidthBytes; i++)
                {
                    io.WritePort((uint)(io.StartPort + register.Offset + (ulong)i), (byte)(value >> ByteShift(register, i)));
                }
                return;
            }

            if (register.WidthBytes == 1)
            {
                WriteByte(chip, register.Offset, (byte)value);
                return;
            }

            bool big = register.ByteOrder == RegisterByteOrder.BigEndian;
            if (chip is IMemoryDevice mem)
            {
                uint address = (uint)(mem.StartAddress + register.Offset);
                if (register.WidthBytes == 2)
                {
                    mem.Write16(address, (ushort)value, big);
                }
                else if (chip is IWordBusDevice)
                {
                    ushort high = (ushort)(value >> 16);
                    ushort low = (ushort)value;
                    mem.Write16(address, big ? high : low, big);
                    mem.Write16(address + 2, big ? low : high, big);
                }
                else
                {
                    mem.Write32(address, (uint)value, big);
                }
                return;
            }

            for (int i = 0; i < register.WidthBytes; i++)
            {
                WriteByte(chip, register.Offset + (ulong)i, (byte)(value >> ByteShift(register, i)));
            }
        }

        /// <summary>
        /// Says whether the chip answers on 16-bit word ports only, so that an offset counts words and not bytes.
        /// </summary>
        /// <param name="chip">
        /// Chip instance.
        /// </param>
        /// <param name="words">
        /// The chip as a word device, or null.
        /// </param>
        /// <returns>
        /// True for an <see cref="IIODevice16"/> that is not on a byte bus as well.
        /// </returns>
        public static bool IsWordPort(object chip, out IIODevice16? words)
        {
            words = chip is IMemoryDevice || chip is IIODevice ? null : chip as IIODevice16;
            return words != null;
        }

        /// <summary>
        /// Says whether a value fits in a register.
        /// </summary>
        /// <param name="register">
        /// The register.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <returns>
        /// True when no bit of the value lies outside the register.
        /// </returns>
        public static bool FitsIn(ChipRegisterDescriptor register, ulong value)
        {
            if (register == null) throw new ArgumentNullException(nameof(register));
            return register.WidthBytes >= 8 || (value >> (register.WidthBytes * 8)) == 0;
        }

        /// <summary>
        /// Peeks a logical register in one call of the given width.
        /// </summary>
        /// <param name="file">
        /// The chip's register file.
        /// </param>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <param name="index">
        /// The logical register index.
        /// </param>
        /// <param name="widthBytes">
        /// The register's width in bytes.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public static ulong PeekIndirect(IIndirectRegisterFile file, int channel, int index, int widthBytes)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            switch (widthBytes)
            {
                case 1: return file.PeekIndirectRegister(channel, index);
                case 2: return file.PeekIndirectRegister16(channel, index);
                case 4: return file.PeekIndirectRegister32(channel, index);
                default: throw new ArgumentOutOfRangeException(nameof(widthBytes), widthBytes, "a register is 1, 2 or 4 bytes wide");
            }
        }

        /// <summary>
        /// Peeks an offset-mapped register of any width.
        /// </summary>
        /// <param name="chip">
        /// Chip instance.
        /// </param>
        /// <param name="register">
        /// Which register.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        private static ulong PeekWide(object chip, ChipRegisterDescriptor register)
        {
            if (IsWordPort(chip, out IIODevice16? words)) return words!.PeekPort16(words.IOBase + (uint)register.Offset);
            if (register.OnPorts)
            {
                IIODevice io = PortsOf(chip, register);
                ulong ports = 0;
                for (int i = 0; i < register.WidthBytes; i++)
                {
                    ports |= (ulong)io.PeekPort((uint)(io.StartPort + register.Offset + (ulong)i)) << ByteShift(register, i);
                }
                return ports;
            }
            if (register.WidthBytes == 1) return PeekByte(chip, register.Offset);
            if (chip is IMemoryDevice mem)
            {
                bool big = register.ByteOrder == RegisterByteOrder.BigEndian;
                uint address = (uint)(mem.StartAddress + register.Offset);
                return register.WidthBytes == 2 ? mem.Peek16(address, big) : mem.Peek32(address, big);
            }

            ulong value = 0;
            for (int i = 0; i < register.WidthBytes; i++)
            {
                value |= (ulong)PeekByte(chip, register.Offset + (ulong)i) << ByteShift(register, i);
            }
            return value;
        }

        /// <summary>
        /// Reads an offset-mapped register of any width, with the side effects of the real read.
        /// </summary>
        /// <param name="chip">
        /// Chip instance.
        /// </param>
        /// <param name="register">
        /// Which register.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        private static ulong ReadWide(object chip, ChipRegisterDescriptor register)
        {
            if (IsWordPort(chip, out IIODevice16? words)) return words!.ReadPort16(words.IOBase + (uint)register.Offset);
            if (register.OnPorts)
            {
                IIODevice io = PortsOf(chip, register);
                ulong ports = 0;
                for (int i = 0; i < register.WidthBytes; i++)
                {
                    ports |= (ulong)io.ReadPort((uint)(io.StartPort + register.Offset + (ulong)i)) << ByteShift(register, i);
                }
                return ports;
            }
            if (register.WidthBytes == 1) return ReadByte(chip, register.Offset);
            if (chip is IMemoryDevice mem)
            {
                bool big = register.ByteOrder == RegisterByteOrder.BigEndian;
                uint address = (uint)(mem.StartAddress + register.Offset);
                if (register.WidthBytes == 2) return mem.Read16(address, big);
                if (!(chip is IWordBusDevice)) return mem.Read32(address, big);

                // A long is two words on a 16-bit bus, lower address first.
                uint first = mem.Read16(address, big);
                uint second = mem.Read16(address + 2, big);
                return big ? (first << 16) | second : (second << 16) | first;
            }

            ulong value = 0;
            for (int i = 0; i < register.WidthBytes; i++)
            {
                value |= (ulong)ReadByte(chip, register.Offset + (ulong)i) << ByteShift(register, i);
            }
            return value;
        }

        /// <summary>
        /// The ports of a chip whose map says that its registers are ports.
        /// </summary>
        /// <param name="chip">
        /// Chip instance.
        /// </param>
        /// <param name="register">
        /// The register, for the error text.
        /// </param>
        /// <returns>
        /// The chip as a port device.
        /// </returns>
        private static IIODevice PortsOf(object chip, ChipRegisterDescriptor register)
        {
            return chip as IIODevice
                ?? throw new InvalidOperationException(register.Name + " is declared as a port, and " + DisplayName(chip) + " has no ports.");
        }

        /// <summary>
        /// How far the byte at a place in the register is shifted within the value.
        /// </summary>
        /// <param name="register">
        /// The register.
        /// </param>
        /// <param name="byteIndex">
        /// The byte's place, 0 for the lowest address.
        /// </param>
        /// <returns>
        /// The shift in bits.
        /// </returns>
        private static int ByteShift(ChipRegisterDescriptor register, int byteIndex)
        {
            return 8 * (register.ByteOrder == RegisterByteOrder.BigEndian ? register.WidthBytes - 1 - byteIndex : byteIndex);
        }

        /// <summary>
        /// Decode a register value against its bit enum: one entry per enum member with a non-zero
        /// mask, in declaration order. A member marked <c>[Browsable(false)]</c> is left out.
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
                if (raw == null || !IsShown(f)) continue;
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
