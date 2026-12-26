//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroIO.Protocols.Tn3270;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// The greeting screen being put together: protected fields at buffer addresses on the
    /// default 24 by 80 screen, written out as one Erase/Write record. A field is a field attribute
    /// (Start Field order) followed by its text, the form TK5's greeting file draws in
    /// (<see cref="Ibm3270GreetingFile"/>).
    /// </summary>
    /// <remarks>
    /// The fields are written in the order they were added, so a later field written over the
    /// same positions wins, as in any 3270 write (GA23-0059-4 chapter 3).
    /// </remarks>
    public sealed class Ibm3270GreetingScreen
    {
        /// <summary>The rows of the screen the greeting is drawn on (the default size of every model, RFC 1576 section 4).</summary>
        public const int Rows = 24;

        /// <summary>The columns of the screen the greeting is drawn on.</summary>
        public const int Columns = 80;

        /// <summary>The field attribute "protected" (GA23-0059-4 Figure 3-8, bit 2).</summary>
        public const byte Protected = 0x20;

        /// <summary>The field attribute "protected, intensified" (bits 2 and 4: display intensified).</summary>
        public const byte ProtectedBright = 0x28;

        private readonly List<GreetingField> _fields = new List<GreetingField>();
        private readonly List<string> _problems = new List<string>();
        private readonly List<string> _unfilled = new List<string>();

        /// <summary>Gets what went wrong while drawing (a field below the last row, a file that could not be read), in order.</summary>
        public IReadOnlyList<string> Problems => _problems;

        /// <summary>
        /// Gets the <c>$(NAME)</c> variables a greeting file asked for that have no value here; each is
        /// shown on the screen by its name. Each name once, in the order first seen.
        /// </summary>
        public IReadOnlyList<string> Unfilled => _unfilled;

        /// <summary>Gets the number of fields drawn.</summary>
        public int FieldCount => _fields.Count;

        /// <summary>
        /// Add one field: its attribute at row, column, its text from the next position on. Text that
        /// runs past the last position of the screen is cut there; a field that starts past the last
        /// position is left out and listed in <see cref="Problems"/>.
        /// </summary>
        /// <param name="row">The row of the attribute position, from 0.</param>
        /// <param name="column">The column of the attribute position, from 0.</param>
        /// <param name="attribute">The field attribute (<see cref="Protected"/> or <see cref="ProtectedBright"/>, or any 6-bit attribute).</param>
        /// <param name="text">The text.</param>
        public void AddField(int row, int column, byte attribute, string text)
        {
            int address = (row * Columns) + column;
            if (address < 0 || address >= Rows * Columns)
            {
                AddProblem("A greeting field at row " + row + ", column " + column + " is outside the 24 by 80 screen and is left out: '" + text + "'.");
                return;
            }

            int room = (Rows * Columns) - address - 1;
            string shown = text.Length > room ? text.Substring(0, room) : text;
            _fields.Add(new GreetingField(address, attribute, shown));
        }

        /// <summary>Note a problem met while drawing.</summary>
        /// <param name="message">The problem in plain words.</param>
        public void AddProblem(string message) => _problems.Add(message);

        /// <summary>Note a variable that has no value; each name is kept once.</summary>
        /// <param name="name">The variable name, without <c>$(</c> and <c>)</c>.</param>
        public void AddUnfilled(string name)
        {
            for (int i = 0; i < _unfilled.Count; i++)
            {
                if (string.Equals(_unfilled[i], name, StringComparison.Ordinal))
                {
                    return;
                }
            }

            _unfilled.Add(name);
        }

        /// <summary>
        /// The Erase/Write record (TN3270 command code, command byte first) that draws the fields:
        /// WCC with keyboard restore (the keyboard unlocked, as on the empty screen sent before the
        /// greeting existed), then per field SBA to its address, SF with its attribute, and its text
        /// in code page 037; a character the code page has no code for becomes '?'. No Insert
        /// Cursor: the cursor stays at address 0, where an Erase/Write leaves it.
        /// </summary>
        /// <returns>The record.</returns>
        public byte[] ToRecord()
        {
            int length = 2;
            for (int i = 0; i < _fields.Count; i++)
            {
                length += 3 + 2 + _fields[i].Text.Length;
            }

            byte[] record = new byte[length];
            int n = 0;
            record[n++] = Command3270.EraseWrite;
            record[n++] = Wcc.KeyboardRestore;
            for (int i = 0; i < _fields.Count; i++)
            {
                GreetingField field = _fields[i];
                record[n++] = Order3270.SetBufferAddress;
                BufferAddress.Encode(field.Address, Rows * Columns, record.AsSpan(n, 2));
                n += 2;
                record[n++] = Order3270.StartField;

                // An outbound attribute byte carries its 6 bits in the graphic form of Figure D-1.
                record[n++] = BufferAddress.EncodeSixBits(field.Attribute & 0x3F);
                string text = field.Text;
                for (int c = 0; c < text.Length; c++)
                {
                    record[n++] = CodePage.Cp037.TryFromUnicode(text[c], out byte code) ? code : (byte)0x6F;   // 0x6F = '?' in CP037
                }
            }

            return record;
        }

        /// <summary>One field: attribute address, attribute, text.</summary>
        private readonly struct GreetingField
        {
            /// <summary>Make a field.</summary>
            /// <param name="address">The attribute's buffer address.</param>
            /// <param name="attribute">The attribute.</param>
            /// <param name="text">The text.</param>
            public GreetingField(int address, byte attribute, string text)
            {
                Address = address;
                Attribute = attribute;
                Text = text;
            }

            /// <summary>Gets the attribute's buffer address.</summary>
            public int Address { get; }

            /// <summary>Gets the attribute.</summary>
            public byte Attribute { get; }

            /// <summary>Gets the text.</summary>
            public string Text { get; }
        }
    }
}
