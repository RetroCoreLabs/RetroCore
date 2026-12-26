//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using System.Text;
using RetroCore.CPU.S370;

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// Text for S/370 log lines (<see cref="S370Log"/>): unit and channel status, CCW flags,
    /// CSWs and device addresses, in the short names the IBM manuals use (CE, DE, UC, CC, SLI).
    /// Only called when a log part is on, so allocating here costs nothing while logging is off.
    /// </summary>
    public static class S370ChannelLog
    {
        /// <summary>A device address as three hex digits.</summary>
        /// <param name="address">The I/O address.</param>
        /// <returns>For example <c>190</c>.</returns>
        public static string Device(ushort address) => address.ToString("X3", CultureInfo.InvariantCulture);

        /// <summary>Unit status as the manual's short names, for example <c>CE+DE</c>.</summary>
        /// <param name="unit">The unit status byte.</param>
        /// <returns>The names joined by plus signs, or <c>0</c> for none.</returns>
        public static string Unit(S370UnitStatus unit)
        {
            if (unit == S370UnitStatus.None) return "0";
            StringBuilder sb = new StringBuilder();
            Add(sb, unit, S370UnitStatus.Attention, "ATTN");
            Add(sb, unit, S370UnitStatus.StatusModifier, "SM");
            Add(sb, unit, S370UnitStatus.ControlUnitEnd, "CUE");
            Add(sb, unit, S370UnitStatus.Busy, "BUSY");
            Add(sb, unit, S370UnitStatus.ChannelEnd, "CE");
            Add(sb, unit, S370UnitStatus.DeviceEnd, "DE");
            Add(sb, unit, S370UnitStatus.UnitCheck, "UC");
            Add(sb, unit, S370UnitStatus.UnitException, "UX");
            return sb.ToString();
        }

        /// <summary>Channel status as the manual's short names, for example <c>IL+PROG</c>.</summary>
        /// <param name="channel">The channel status byte.</param>
        /// <returns>The names joined by plus signs, or <c>0</c> for none.</returns>
        public static string Channel(S370ChannelStatus channel)
        {
            if (channel == S370ChannelStatus.None) return "0";
            StringBuilder sb = new StringBuilder();
            AddChannel(sb, channel, S370ChannelStatus.ProgramControlledInterruption, "PCI");
            AddChannel(sb, channel, S370ChannelStatus.IncorrectLength, "IL");
            AddChannel(sb, channel, S370ChannelStatus.ProgramCheck, "PROG");
            AddChannel(sb, channel, S370ChannelStatus.ProtectionCheck, "PROT");
            AddChannel(sb, channel, S370ChannelStatus.ChannelDataCheck, "CDC");
            AddChannel(sb, channel, S370ChannelStatus.ChannelControlCheck, "CCC");
            AddChannel(sb, channel, S370ChannelStatus.InterfaceControlCheck, "ICC");
            AddChannel(sb, channel, S370ChannelStatus.ChainingCheck, "CHAIN");
            return sb.ToString();
        }

        /// <summary>CCW flags as the manual's short names, for example <c>CC+SLI</c>.</summary>
        /// <param name="flags">The flag byte.</param>
        /// <returns>The names joined by plus signs, or <c>-</c> for none.</returns>
        public static string Flags(byte flags)
        {
            if (flags == 0) return "-";
            StringBuilder sb = new StringBuilder();
            AddFlag(sb, flags, S370Ccw.ChainData, "CD");
            AddFlag(sb, flags, S370Ccw.ChainCommand, "CC");
            AddFlag(sb, flags, S370Ccw.SuppressLength, "SLI");
            AddFlag(sb, flags, S370Ccw.Skip, "SKIP");
            AddFlag(sb, flags, S370Ccw.ProgramControlledInterruption, "PCI");
            AddFlag(sb, flags, S370Ccw.IndirectData, "IDA");
            return sb.ToString();
        }

        /// <summary>A CSW as its doubleword and its fields.</summary>
        /// <param name="csw">The CSW.</param>
        /// <returns>For example <c>00001008 0C000000 (key 0, ccw+8 001008, CE+DE, ch 0, count 0000)</c>.</returns>
        public static string Csw(ulong csw)
        {
            uint high = (uint)(csw >> 32);
            uint low = (uint)csw;
            S370UnitStatus unit = (S370UnitStatus)(byte)(low >> 24);
            S370ChannelStatus channel = (S370ChannelStatus)(byte)(low >> 16);
            return high.ToString("X8", CultureInfo.InvariantCulture) + " " + low.ToString("X8", CultureInfo.InvariantCulture)
                + " (key " + (high >> 28).ToString(CultureInfo.InvariantCulture)
                + ", ccw+8 " + (high & 0x00FFFFFFu).ToString("X6", CultureInfo.InvariantCulture)
                + ", unit " + Unit(unit) + ", ch " + Channel(channel)
                + ", count " + (low & 0xFFFFu).ToString("X4", CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>Hex text of the first bytes of a buffer (at most <paramref name="max"/>).</summary>
        /// <param name="data">The bytes.</param>
        /// <param name="offset">The first byte.</param>
        /// <param name="length">How many bytes there are.</param>
        /// <param name="max">The most bytes to show; more are shown as <c>...</c>.</param>
        /// <returns>For example <c>80 00 00 00</c>.</returns>
        public static string Bytes(byte[] data, int offset, int length, int max)
        {
            StringBuilder sb = new StringBuilder();
            int shown = length < max ? length : max;
            for (int i = 0; i < shown; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(data[offset + i].ToString("X2", CultureInfo.InvariantCulture));
            }

            if (length > shown) sb.Append(" ...");
            return sb.ToString();
        }

        /// <summary>
        /// Make a table of command names from a device's class of command-code constants (every
        /// <c>public const byte</c> field; the first name for a code wins).
        /// </summary>
        /// <param name="constants">The class holding the constants, such as S370TapeCommand.</param>
        /// <param name="skip">A field that is not a command (a flag bit), or null.</param>
        /// <returns>256 entries, null where no constant has that code.</returns>
        public static string?[] CommandNames(System.Type constants, string? skip)
        {
            System.ArgumentNullException.ThrowIfNull(constants);
            string?[] names = new string?[256];
            System.Reflection.FieldInfo[] fields = constants.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (!fields[i].IsLiteral || fields[i].FieldType != typeof(byte) || fields[i].Name == skip) continue;
                byte code = (byte)fields[i].GetRawConstantValue()!;
                names[code] ??= fields[i].Name;
            }

            return names;
        }

        /// <summary>Add one unit status name when its bit is set.</summary>
        private static void Add(StringBuilder sb, S370UnitStatus set, S370UnitStatus one, string name)
        {
            if ((set & one) == 0) return;
            if (sb.Length > 0) sb.Append('+');
            sb.Append(name);
        }

        /// <summary>Add one channel status name when its bit is set.</summary>
        private static void AddChannel(StringBuilder sb, S370ChannelStatus set, S370ChannelStatus one, string name)
        {
            if ((set & one) == 0) return;
            if (sb.Length > 0) sb.Append('+');
            sb.Append(name);
        }

        /// <summary>Add one CCW flag name when its bit is set.</summary>
        private static void AddFlag(StringBuilder sb, byte set, byte one, string name)
        {
            if ((set & one) == 0) return;
            if (sb.Length > 0) sb.Append('+');
            sb.Append(name);
        }
    }
}
