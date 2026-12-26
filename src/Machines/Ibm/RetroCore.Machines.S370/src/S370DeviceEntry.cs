//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// One line of the machine's device list: a device type, its device address and the type's
    /// own values. Written as text <c>TYPE:ADDRESS[:VALUE...]</c>, for example <c>3215:009</c>
    /// or <c>3270:0C0:3270:2:127.0.0.1</c>.
    /// </summary>
    /// <remarks>
    /// <para>The text is the same one a configuration window builds for a
    /// <see cref="MachineOptionKind.Choice"/> setting (<see cref="MachineOptionChoiceText"/>): the
    /// choice is the type, the fields are the parameters, the address first.</para>
    /// <para>The address is three hexadecimal digits: the channel number in the first digit
    /// (0-F), the device on that channel in the other two (GA22-7000-4 "I/O Addressing": an
    /// 8-bit device address behind a channel address).</para>
    /// </remarks>
    public sealed class S370DeviceEntry
    {
        /// <summary>The text of an empty list position.</summary>
        public const string NoneText = "none";

        /// <summary>Make an entry.</summary>
        /// <param name="typeName">The device type, as the registry names it.</param>
        /// <param name="address">The device address, 0x000-0xFFF.</param>
        /// <param name="parameters">Every parameter as text, the address first.</param>
        public S370DeviceEntry(string typeName, ushort address, string[] parameters)
        {
            ArgumentNullException.ThrowIfNull(typeName);
            ArgumentNullException.ThrowIfNull(parameters);
            if (address > 0xFFF) throw new ArgumentOutOfRangeException(nameof(address), "A device address is 000 to FFF.");
            TypeName = typeName;
            Address = address;
            Parameters = parameters;
        }

        /// <summary>Gets the device type name, such as <c>3215</c>.</summary>
        public string TypeName { get; }

        /// <summary>Gets the device address: channel in bits 8-11, device in bits 0-7.</summary>
        public ushort Address { get; }

        /// <summary>Gets the channel number, 0-15.</summary>
        public int Channel => Address >> 8;

        /// <summary>
        /// Gets the parameters as text, as given; index 0 is the address as written. A type that
        /// takes short entries (<see cref="IS370DeviceTypeValueCounts"/>) may get fewer than it
        /// declares and reads the missing ones as its own defaults.
        /// </summary>
        public string[] Parameters { get; }

        /// <summary>Gets the address as three hexadecimal digits, such as <c>009</c>.</summary>
        public string AddressText => Address.ToString("X3", CultureInfo.InvariantCulture);

        /// <summary>
        /// A value of the entry, or a default when the entry stops before it (a type that takes
        /// short entries, <see cref="IS370DeviceTypeValueCounts"/>).
        /// </summary>
        /// <param name="index">The value's position (0 is the address).</param>
        /// <param name="fallback">The default.</param>
        /// <returns>The value as written, or the default.</returns>
        public string ValueOr(int index, string fallback) => index < Parameters.Length ? Parameters[index] : fallback;

        /// <summary>
        /// Read one entry and check it against the registry: the type must be registered, the
        /// number of values must match its declaration, each value must pass its check, and the
        /// type's own check must pass.
        /// </summary>
        /// <param name="text">The text, such as <c>3215:009</c>; <c>none</c> gives null.</param>
        /// <param name="registry">Where the types are looked up.</param>
        /// <returns>The entry, or null for <c>none</c>.</returns>
        /// <exception cref="ArgumentException">With a plain-words message when the text is not a valid entry.</exception>
        public static S370DeviceEntry? Parse(string text, S370DeviceRegistry registry)
        {
            ArgumentNullException.ThrowIfNull(registry);
            string value = (text ?? string.Empty).Trim();
            if (value.Length == 0 || string.Equals(value, NoneText, StringComparison.OrdinalIgnoreCase)) return null;

            string[] parts = JoinDriveLetters(value.Split(':'));
            string typeName = parts[0].Trim();
            if (!registry.TryFind(typeName, out IS370DeviceType? type))
            {
                throw new ArgumentException("Device type '" + typeName + "' is not known. Known types: " + registry.NamesText + ".");
            }

            MachineOptionParameter[] declared = MachineOptionParameter.ParseList(type!.ParameterDeclaration);
            int given = parts.Length - 1;

            // A type may take entries with values left out at the end (the 3270's short form); the
            // values given are kept as given, so the entry writes back as it was read.
            bool shortened = given < declared.Length && given >= 1
                && type is IS370DeviceTypeValueCounts counts && counts.AcceptsValueCount(given);
            if (given != declared.Length && !shortened)
            {
                throw new ArgumentException("Device type " + type.Name + " takes " + declared.Length.ToString(CultureInfo.InvariantCulture)
                    + " values (" + Labels(declared) + "), not " + (parts.Length - 1).ToString(CultureInfo.InvariantCulture) + ": '" + value + "'.");
            }

            string[] parameters = new string[given];
            for (int i = 0; i < given; i++)
            {
                parameters[i] = parts[i + 1].Trim();
                if (!declared[i].Validate(parameters[i], out string error))
                {
                    throw new ArgumentException("Device " + value + ": " + error);
                }
            }

            ushort address = ParseAddress(parameters[0]);
            S370DeviceEntry entry = new S370DeviceEntry(type.Name, address, parameters);
            if (!type.Check(entry, out string typeError))
            {
                throw new ArgumentException("Device " + value + ": " + typeError);
            }

            return entry;
        }

        /// <summary>Read a device address of three hexadecimal digits.</summary>
        /// <param name="text">The text, such as <c>009</c> or <c>0C0</c>.</param>
        /// <returns>The address.</returns>
        /// <exception cref="ArgumentException">When the text is not three hexadecimal digits.</exception>
        public static ushort ParseAddress(string text)
        {
            if (text == null || text.Length != 3
                || !ushort.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort address))
            {
                throw new ArgumentException("A device address is three hexadecimal digits from 000 to FFF (channel, then device), not '" + text + "'.");
            }

            return address;
        }

        /// <summary>Gets the entry as the text it is read from, such as <c>3215:009</c>.</summary>
        /// <returns>The text.</returns>
        public override string ToString()
        {
            StringBuilder text = new StringBuilder(TypeName);
            for (int i = 0; i < Parameters.Length; i++)
            {
                text.Append(':').Append(Parameters[i]);
            }

            return text.ToString();
        }

        /// <summary>
        /// Put a Windows drive letter back onto its path: a value of one letter followed by a
        /// value that starts with <c>\</c> or <c>/</c> (<c>C</c>, <c>\images\a.350</c>) is one value,
        /// <c>C:\images\a.350</c>. Only from the third part on (after the type and the address),
        /// so a disk entry can name an image by its full path.
        /// </summary>
        /// <param name="parts">The text split at every ':'.</param>
        /// <returns>The parts with drive letters joined; the same array when there is none.</returns>
        private static string[] JoinDriveLetters(string[] parts)
        {
            int joins = 0;
            for (int i = 2; i + 1 < parts.Length; i++)
            {
                if (IsDriveLetterBefore(parts[i], parts[i + 1])) joins++;
            }

            if (joins == 0) return parts;
            string[] joined = new string[parts.Length - joins];
            int n = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (i >= 2 && i + 1 < parts.Length && IsDriveLetterBefore(parts[i], parts[i + 1]))
                {
                    joined[n++] = parts[i] + ":" + parts[i + 1];
                    i++;
                }
                else
                {
                    joined[n++] = parts[i];
                }
            }

            return joined;
        }

        /// <summary>True when <paramref name="part"/> is a drive letter and <paramref name="next"/> the rest of its path.</summary>
        /// <param name="part">One part.</param>
        /// <param name="next">The part after it.</param>
        /// <returns>True for a drive letter.</returns>
        private static bool IsDriveLetterBefore(string part, string next)
        {
            string letter = part.Trim();
            return letter.Length == 1 && char.IsAsciiLetter(letter[0]) && next.Length > 0 && (next[0] == '\\' || next[0] == '/');
        }

        /// <summary>The labels of a declaration, for a message.</summary>
        /// <param name="declared">The parameters.</param>
        /// <returns>The labels joined by commas.</returns>
        private static string Labels(MachineOptionParameter[] declared)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < declared.Length; i++)
            {
                if (i > 0) text.Append(", ");
                text.Append(declared[i].Label);
            }

            return text.ToString();
        }
    }
}
