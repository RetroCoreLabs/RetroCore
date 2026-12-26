//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The instruction tables of one model: 256 one-byte operation codes plus a second-level
    /// table for each operation code that continues in another field (B2, and the later groups
    /// when an instruction extension is installed).
    /// </summary>
    /// <remarks>
    /// <para>Built once per CPU from <see cref="S370Opcodes.All"/> and then <see cref="S370Opcodes.Extensions"/>. A row the model lacks (its
    /// group is not installed) and a code no row names both get the same entry: an operation
    /// exception, exactly as an unassigned code behaves (GA22-6821-8 "Operation (OP)": "The
    /// operation code is not assigned or the assigned operation is not available on the
    /// particular CPU").</para>
    /// <para>The tables are built from metadata only: each row of <see cref="S370Opcodes"/>
    /// names its handler, and this constructor copies rows into two flat arrays. Decoding in
    /// the hot path is one array index, never a switch. A row whose handler is not written yet
    /// names <see cref="S370Handlers.NotModeled"/>, which stops the CPU with "not modeled yet:
    /// MNEMONIC"; it never returns a plausible result.</para>
    /// </remarks>
    public sealed class S370Instructionset : IInstructionset
    {
        /// <summary>
        /// One-byte operation codes.
        /// </summary>
        private readonly S370Instruction[] _main = new S370Instruction[256];

        /// <summary>
        /// Second-level tables for the operation codes that continue in another field, indexed
        /// by the first byte; null for a one-byte code. B2 always has one; the later groups
        /// (01, A5, A7, B3, B9, C0, C2, C4, C6, C8, E3, E5, EB, EC, ED) only when an
        /// instruction-extension group is installed.
        /// </summary>
        private readonly S370Instruction[]?[] _groups = new S370Instruction[]?[256];

        /// <summary>
        /// Right shift that brings the group's second field to bit 0, per first byte.
        /// </summary>
        private readonly byte[] _groupShift = new byte[256];

        /// <summary>
        /// Mask of the group's second field after the shift: 0xFF or 0x0F.
        /// </summary>
        private readonly byte[] _groupMask = new byte[256];

        /// <summary>
        /// Number of installed instructions.
        /// </summary>
        private readonly int _count;

        /// <summary>
        /// Build the tables for <paramref name="profile"/>.
        /// </summary>
        /// <param name="profile">
        /// The model.
        /// </param>
        /// <remarks>
        /// Where the second half of the operation code is (SA22-7832-13 page 5-5, "Instruction
        /// Formats"): bits 8-15 for B2, B3, B9, 01 and E5; bits 12-15 for A5, A7, C0, C2, C4,
        /// C6, C8; bits 40-47 for E3, EB, EC, ED. A row whose group is installed overwrites an
        /// earlier row with the same code: with the instruction extension on, BRXH and BRXLE
        /// take 84 and 85 from WRD and RDD, as in ESA/390.
        /// </remarks>
        public S370Instructionset(S370ModelProfile profile)
        {
            for (int i = 0; i < 256; i++)
            {
                _main[i] = Unassigned((uint)i, S370Instruction.LengthFromOpcode((byte)i));
            }

            AddGroup(0xB2, 32, 0xFF);
            if ((profile.Facilities & S370Facility.TurnkeyInstructionExtensions) != 0)
            {
                AddGroup(0x01, 32, 0xFF);
                AddGroup(0xB3, 32, 0xFF);
                AddGroup(0xB9, 32, 0xFF);
                AddGroup(0xE5, 32, 0xFF);
                AddGroup(0xA5, 32, 0x0F);
                AddGroup(0xA7, 32, 0x0F);
                AddGroup(0xC0, 32, 0x0F);
                AddGroup(0xC2, 32, 0x0F);
                AddGroup(0xC4, 32, 0x0F);
                AddGroup(0xC6, 32, 0x0F);
                AddGroup(0xC8, 32, 0x0F);
                AddGroup(0xE3, 0, 0xFF);
                AddGroup(0xEB, 0, 0xFF);
                AddGroup(0xEC, 0, 0xFF);
                AddGroup(0xED, 0, 0xFF);
            }

            S370OpcodeEntry[] rows = S370Opcodes.All();
            S370OpcodeEntry[] extensions = S370Opcodes.Extensions();
            int count = 0;
            for (int i = 0; i < rows.Length + extensions.Length; i++)
            {
                S370OpcodeEntry row = i < rows.Length ? rows[i] : extensions[i - rows.Length];
                if (!profile.Has(row.Facility)) continue;
                S370Instruction inst = new S370Instruction(row.Code, row.Mnemonic, row.Format, row.Operands,
                    row.Facility, row.Privileged, row.Flags, row.Handler);
                if (row.Code > 0xFF)
                {
                    S370Instruction[]? group = _groups[(row.Code >> 8) & 0xFF];
                    if (group == null)
                    {
                        throw new InvalidOperationException("Operation code " + row.Code.ToString("X4", CultureInfo.InvariantCulture)
                            + " has no group table.");
                    }

                    if (group[row.Code & 0xFF].Handler == S370Handlers.OperationException) count++;
                    group[row.Code & 0xFF] = inst;
                }
                else
                {
                    if (_main[row.Code].Handler == S370Handlers.OperationException) count++;
                    _main[row.Code] = inst;
                }
            }

            _count = count;
        }

        /// <summary>
        /// Number of installed instructions.
        /// </summary>
        public int InstructionCount => _count;

        /// <summary>
        /// The entry for a whole instruction (the first byte at bits 47-40, see <see cref="S370Fields"/>).
        /// </summary>
        /// <param name="instruction">
        /// The instruction value. For the E3, EB, EC and ED groups the last byte must be there.
        /// </param>
        /// <returns>
        /// The entry; never null.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public S370Instruction Lookup(ulong instruction)
        {
            int op = (int)(instruction >> 40) & 0xFF;
            S370Instruction[]? group = _groups[op];
            if (group == null) return _main[op];
            return group[(int)(instruction >> _groupShift[op]) & _groupMask[op]];
        }

        /// <summary>
        /// The entry for the first two bytes of an instruction.
        /// </summary>
        /// <param name="firstByte">
        /// Instruction bits 0-7.
        /// </param>
        /// <param name="secondByte">
        /// Instruction bits 8-15.
        /// </param>
        /// <returns>
        /// The entry; never null. For the E3, EB, EC and ED groups, whose code continues in the
        /// last byte, this is the entry for last byte 00: use <see cref="Lookup(ulong)"/> there.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public S370Instruction Lookup(int firstByte, int secondByte)
        {
            return Lookup(((ulong)(uint)(firstByte & 0xFF) << 40) | ((ulong)(uint)(secondByte & 0xFF) << 32));
        }

        /// <inheritdoc/>
        public InstructionBase? LookupInstruction(byte opcode) => _main[opcode];

        /// <inheritdoc/>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> lines = new List<string>(_count);
            for (int i = 0; i < 256; i++) AddLine(lines, _main[i]);
            for (int g = 0; g < 256; g++)
            {
                S370Instruction[]? group = _groups[g];
                if (group == null) continue;
                for (int i = 0; i < group.Length; i++) AddLine(lines, group[i]);
            }

            return lines;
        }

        /// <summary>
        /// Create the second-level table for one first byte, every entry unassigned.
        /// </summary>
        /// <param name="firstByte">The first byte of the group.</param>
        /// <param name="shift">Right shift that brings the second field to bit 0.</param>
        /// <param name="mask">0xFF for a byte, 0x0F for a 4-bit field.</param>
        private void AddGroup(int firstByte, int shift, int mask)
        {
            S370Instruction[] group = new S370Instruction[mask + 1];
            int length = S370Instruction.LengthFromOpcode((byte)firstByte);
            for (int i = 0; i <= mask; i++) group[i] = Unassigned(((uint)firstByte << 8) | (uint)i, length);
            _groups[firstByte] = group;
            _groupShift[firstByte] = (byte)shift;
            _groupMask[firstByte] = (byte)mask;
        }

        /// <summary>
        /// Add one installed entry to a listing.
        /// </summary>
        /// <param name="lines">
        /// The listing.
        /// </param>
        /// <param name="inst">
        /// The entry.
        /// </param>
        private static void AddLine(List<string> lines, S370Instruction inst)
        {
            if (inst.Handler == S370Handlers.OperationException) return;
            string code = inst.OpCode > 0xFF
                ? inst.OpCode.ToString("X4", CultureInfo.InvariantCulture)
                : inst.OpCode.ToString("X2", CultureInfo.InvariantCulture);
            lines.Add(code + " " + inst.OpCodeName + " " + inst.Format);
        }

        /// <summary>
        /// The entry for a code the model does not have.
        /// </summary>
        /// <param name="code">
        /// The code.
        /// </param>
        /// <param name="length">
        /// Its length from bits 0-1, so the instruction-length code is right.
        /// </param>
        /// <returns>
        /// An entry whose handler raises the operation exception.
        /// </returns>
        private static S370Instruction Unassigned(uint code, int length)
        {
            S370Format format = length == 2 ? S370Format.RR : length == 6 ? S370Format.SS1 : S370Format.RX;
            return new S370Instruction(code, "", format, S370Operands.R1R2, S370Facility.None, false,
                InstructionFlags.None, S370Handlers.OperationException);
        }
    }
}
