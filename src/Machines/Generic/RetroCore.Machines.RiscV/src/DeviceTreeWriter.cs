//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Devicetree Specification v0.4, chapter 5 "Flattened Devicetree (DTB) Format": header 5.2,
//   memory reservation block 5.3, structure block 5.4, strings block 5.5.
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Machines.RiscV
{
    /// <summary>
    /// Builds a flattened devicetree blob (DTB), node by node.
    /// </summary>
    /// <remarks>
    /// Every number in the blob is big-endian. The writer emits version 17 (last compatible
    /// version 16), an empty memory reservation block, the structure block, then the strings
    /// block, each property name stored once. Nodes must be closed in order;
    /// <see cref="ToArray"/> refuses a tree with a node still open.
    /// </remarks>
    public sealed class DeviceTreeWriter
    {
        private readonly List<byte> _structure = new List<byte>();
        private readonly List<byte> _strings = new List<byte>();
        private readonly Dictionary<string, int> _nameOffsets = new Dictionary<string, int>();
        private int _depth;

        /// <summary>
        /// The magic number at the start of every DTB.
        /// </summary>
        public const uint Magic = 0xD00DFEED;

        private const uint BeginNodeToken = 0x1;
        private const uint EndNodeToken = 0x2;
        private const uint PropToken = 0x3;
        private const uint EndToken = 0x9;
        private const int HeaderSize = 40;
        private const int ReservationSize = 16;

        /// <summary>
        /// Opens a node; the root node's name is empty.
        /// </summary>
        /// <param name="name">
        /// Node name with its unit address, for example <c>uart@10000000</c>.
        /// </param>
        public void BeginNode(string name)
        {
            AppendU32(_structure, BeginNodeToken);
            AppendPadded(Encoding.ASCII.GetBytes(name + "\0"));
            _depth++;
        }

        /// <summary>
        /// Closes the node opened last.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown when no node is open.
        /// </exception>
        public void EndNode()
        {
            if (_depth == 0) throw new InvalidOperationException("No devicetree node is open.");
            AppendU32(_structure, EndNodeToken);
            _depth--;
        }

        /// <summary>
        /// Adds a property with no value, such as <c>interrupt-controller</c>.
        /// </summary>
        /// <param name="name">
        /// Property name.
        /// </param>
        public void Property(string name) => Property(name, ReadOnlySpan<byte>.Empty);

        /// <summary>
        /// Adds a property with a raw value.
        /// </summary>
        /// <param name="name">
        /// Property name.
        /// </param>
        /// <param name="value">
        /// The value bytes, stored as given.
        /// </param>
        public void Property(string name, ReadOnlySpan<byte> value)
        {
            AppendU32(_structure, PropToken);
            AppendU32(_structure, (uint)value.Length);
            AppendU32(_structure, (uint)NameOffset(name));
            AppendPadded(value);
        }

        /// <summary>
        /// Adds a property holding one or more 32-bit cells.
        /// </summary>
        /// <param name="name">
        /// Property name.
        /// </param>
        /// <param name="cells">
        /// The cells, each stored big-endian.
        /// </param>
        public void Cells(string name, params uint[] cells)
        {
            byte[] value = new byte[cells.Length * 4];
            for (int i = 0; i < cells.Length; i++)
            {
                value[i * 4] = (byte)(cells[i] >> 24);
                value[i * 4 + 1] = (byte)(cells[i] >> 16);
                value[i * 4 + 2] = (byte)(cells[i] >> 8);
                value[i * 4 + 3] = (byte)cells[i];
            }
            Property(name, value);
        }

        /// <summary>
        /// Adds a <c>reg</c>-style property of 64-bit address and size pairs, as two cells each.
        /// </summary>
        /// <param name="name">
        /// Property name.
        /// </param>
        /// <param name="values">
        /// The 64-bit values; each becomes a high cell then a low cell.
        /// </param>
        public void Cells64(string name, params ulong[] values)
        {
            uint[] cells = new uint[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
            {
                cells[i * 2] = (uint)(values[i] >> 32);
                cells[i * 2 + 1] = (uint)values[i];
            }
            Cells(name, cells);
        }

        /// <summary>
        /// Adds a string-list property: each string NUL-terminated, one after another.
        /// </summary>
        /// <param name="name">
        /// Property name.
        /// </param>
        /// <param name="values">
        /// The strings.
        /// </param>
        public void Strings(string name, params string[] values)
        {
            StringBuilder joined = new StringBuilder();
            for (int i = 0; i < values.Length; i++) joined.Append(values[i]).Append('\0');
            Property(name, Encoding.ASCII.GetBytes(joined.ToString()));
        }

        /// <summary>
        /// Lays out the finished blob.
        /// </summary>
        /// <param name="bootCpu">
        /// The physical ID of the boot CPU, for the header.
        /// </param>
        /// <returns>
        /// The DTB.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a node is still open.
        /// </exception>
        public byte[] ToArray(uint bootCpu = 0)
        {
            if (_depth != 0) throw new InvalidOperationException("A devicetree node is still open.");

            List<byte> structure = new List<byte>(_structure);
            AppendU32(structure, EndToken);

            // Header, then the reservation block (8-byte aligned, one terminating entry), then
            // the structure block, then the strings block.
            int reservationOffset = HeaderSize;
            int structureOffset = reservationOffset + ReservationSize;
            int stringsOffset = structureOffset + structure.Count;
            int total = stringsOffset + _strings.Count;

            byte[] blob = new byte[total];
            WriteU32(blob, 0, Magic);
            WriteU32(blob, 4, (uint)total);
            WriteU32(blob, 8, (uint)structureOffset);
            WriteU32(blob, 12, (uint)stringsOffset);
            WriteU32(blob, 16, (uint)reservationOffset);
            WriteU32(blob, 20, 17);
            WriteU32(blob, 24, 16);
            WriteU32(blob, 28, bootCpu);
            WriteU32(blob, 32, (uint)_strings.Count);
            WriteU32(blob, 36, (uint)structure.Count);
            structure.CopyTo(blob, structureOffset);
            _strings.CopyTo(blob, stringsOffset);
            return blob;
        }

        private int NameOffset(string name)
        {
            if (_nameOffsets.TryGetValue(name, out int offset)) return offset;
            offset = _strings.Count;
            byte[] bytes = Encoding.ASCII.GetBytes(name + "\0");
            for (int i = 0; i < bytes.Length; i++) _strings.Add(bytes[i]);
            _nameOffsets.Add(name, offset);
            return offset;
        }

        // Appends bytes to the structure block and pads with zeros to a 4-byte boundary.
        private void AppendPadded(ReadOnlySpan<byte> bytes)
        {
            for (int i = 0; i < bytes.Length; i++) _structure.Add(bytes[i]);
            while ((_structure.Count & 3) != 0) _structure.Add(0);
        }

        private static void AppendU32(List<byte> list, uint value)
        {
            list.Add((byte)(value >> 24));
            list.Add((byte)(value >> 16));
            list.Add((byte)(value >> 8));
            list.Add((byte)value);
        }

        private static void WriteU32(byte[] blob, int offset, uint value)
        {
            blob[offset] = (byte)(value >> 24);
            blob[offset + 1] = (byte)(value >> 16);
            blob[offset + 2] = (byte)(value >> 8);
            blob[offset + 3] = (byte)value;
        }
    }
}
