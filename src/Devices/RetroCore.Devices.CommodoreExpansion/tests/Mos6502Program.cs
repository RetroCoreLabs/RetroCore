//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// Builds a small 6502 program byte by byte for the machine tests, with named places so
    /// branches and jumps need no hand-counted distances.
    /// </summary>
    /// <remarks>
    /// It knows no mnemonics: the test gives the opcode byte and writes the mnemonic beside it
    /// as a comment, so the listing reads like the source it was taken from.
    /// </remarks>
    internal sealed class Mos6502Program
    {
        private readonly List<byte> _bytes = new List<byte>();
        private readonly Dictionary<string, int> _labels = new Dictionary<string, int>();
        private readonly List<Fixup> _fixups = new List<Fixup>();

        /// <summary>Starts an empty program.</summary>
        /// <param name="origin">The address of its first byte.</param>
        public Mos6502Program(ushort origin)
        {
            Origin = origin;
        }

        /// <summary>The address of the first byte.</summary>
        public ushort Origin { get; }

        /// <summary>Names the address of the next byte.</summary>
        /// <param name="name">The name; each may be given once.</param>
        public void Label(string name)
        {
            _labels.Add(name, _bytes.Count);
        }

        /// <summary>Adds an instruction of one byte.</summary>
        /// <param name="opcode">The opcode.</param>
        public void Op(byte opcode)
        {
            _bytes.Add(opcode);
        }

        /// <summary>Adds an instruction with one operand byte (immediate or zero page).</summary>
        /// <param name="opcode">The opcode.</param>
        /// <param name="operand">The operand byte.</param>
        public void Op(byte opcode, byte operand)
        {
            _bytes.Add(opcode);
            _bytes.Add(operand);
        }

        /// <summary>Adds an instruction with a 16-bit address.</summary>
        /// <param name="opcode">The opcode.</param>
        /// <param name="address">The address, stored low byte first.</param>
        public void Abs(byte opcode, ushort address)
        {
            _bytes.Add(opcode);
            _bytes.Add((byte)address);
            _bytes.Add((byte)(address >> 8));
        }

        /// <summary>Adds an instruction with the 16-bit address of a named place.</summary>
        /// <param name="opcode">The opcode.</param>
        /// <param name="label">The name; it may be given later.</param>
        public void Abs(byte opcode, string label)
        {
            _bytes.Add(opcode);
            _fixups.Add(new Fixup(_bytes.Count, label, false));
            _bytes.Add(0);
            _bytes.Add(0);
        }

        /// <summary>Adds a branch to a named place.</summary>
        /// <param name="opcode">The branch opcode.</param>
        /// <param name="label">The name; it may be given later.</param>
        public void Branch(byte opcode, string label)
        {
            _bytes.Add(opcode);
            _fixups.Add(new Fixup(_bytes.Count, label, true));
            _bytes.Add(0);
        }

        /// <summary>Adds plain bytes (text, a table).</summary>
        /// <param name="data">The bytes.</param>
        public void Data(byte[] data)
        {
            _bytes.AddRange(data);
        }

        /// <summary>Adds a named jump to itself: the place a test waits for the program to reach.</summary>
        /// <param name="name">The name of the place.</param>
        public void Halt(string name)
        {
            Label(name);
            Abs(0x4C, name);                // jmp *
        }

        /// <summary>The address of a named place.</summary>
        /// <param name="name">The name.</param>
        /// <returns>The address.</returns>
        public ushort AddressOf(string name)
        {
            return (ushort)(Origin + _labels[name]);
        }

        /// <summary>Fills in the addresses and distances and gives the finished bytes.</summary>
        /// <returns>The program.</returns>
        /// <exception cref="InvalidOperationException">Thrown when a branch is too far.</exception>
        public byte[] Build()
        {
            byte[] result = _bytes.ToArray();
            for (int i = 0; i < _fixups.Count; i++)
            {
                Fixup fixup = _fixups[i];
                int target = _labels[fixup.Label];
                if (fixup.Relative)
                {
                    int distance = target - (fixup.Position + 1);
                    if (distance < -128 || distance > 127)
                    {
                        throw new InvalidOperationException("Branch to '" + fixup.Label + "' is too far.");
                    }
                    result[fixup.Position] = (byte)distance;
                }
                else
                {
                    int address = Origin + target;
                    result[fixup.Position] = (byte)address;
                    result[fixup.Position + 1] = (byte)(address >> 8);
                }
            }
            return result;
        }

        private readonly struct Fixup
        {
            public readonly int Position;
            public readonly string Label;
            public readonly bool Relative;

            public Fixup(int position, string label, bool relative)
            {
                Position = position;
                Label = label;
                Relative = relative;
            }
        }
    }
}
