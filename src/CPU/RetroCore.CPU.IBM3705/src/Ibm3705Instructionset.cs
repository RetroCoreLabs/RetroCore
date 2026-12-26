//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.IBM3705
{
    /// <summary>The 51 instructions and the table that decodes a halfword into one of them.</summary>
    /// <remarks>
    /// Codes: SY27-0107-6 volume 1 page 6-150 and GC30-3004-6 figure 4-1 (page 4-2). Every
    /// halfword that fits none of the rows is an invalid operation code.
    /// </remarks>
    public sealed class Ibm3705Instructionset : IInstructionset
    {
        /// <summary>One entry per halfword.</summary>
        private readonly Ibm3705Instruction[] _table = new Ibm3705Instruction[0x10000];

        private readonly List<Ibm3705Instruction> _instructions = new List<Ibm3705Instruction>(51);

        private readonly Ibm3705ModelProfile _profile;

        internal Ibm3705Instructionset(Ibm3705ModelProfile profile)
        {
            _profile = profile;

            // An invalid code takes the one cycle (I1) in which it is found; figure 4-1 gives no
            // time for it (BUGS.md).
            Invalid = new Ibm3705Instruction(0, string.Empty, Ibm3705Format.Invalid, 1, InstructionFlags.None, Ibm3705Handlers.OpInvalid);
            Array.Fill(_table, Invalid);

            // Code, mask, name, format, cycles on the 3704, on the 3705, on the 3705 with
            // Extended Addressing (only L and ST differ).
            Add(0xA800, 0xF800, "B", Ibm3705Format.RT, 2, 1, 1, InstructionFlags.IsControlInstruction, Ibm3705Handlers.OpB);
            Add(0x9800, 0xF800, "BCL", Ibm3705Format.RT, 2, 1, 1, InstructionFlags.IsConditionalBranch, Ibm3705Handlers.OpBCL);
            Add(0x8800, 0xF800, "BZL", Ibm3705Format.RT, 2, 1, 1, InstructionFlags.IsConditionalBranch, Ibm3705Handlers.OpBZL);
            Add(0xB880, 0xF880, "BCT", Ibm3705Format.RTCount, 3, 1, 1, InstructionFlags.IsConditionalBranch, Ibm3705Handlers.OpBCT);
            Add(0xC800, 0xC800, "BB", Ibm3705Format.RTBit, 3, 1, 1, InstructionFlags.IsConditionalBranch, Ibm3705Handlers.OpBB);
            Add(0x8000, 0xF800, "LRI", Ibm3705Format.RI, 3, 1, 1, InstructionFlags.AffectsFlags | InstructionFlags.UsesImmediate, Ibm3705Handlers.OpLRI);
            Add(0x9000, 0xF800, "ARI", Ibm3705Format.RI, 3, 1, 1, InstructionFlags.AffectsFlags | InstructionFlags.UsesImmediate, Ibm3705Handlers.OpARI);
            Add(0xA000, 0xF800, "SRI", Ibm3705Format.RI, 3, 1, 1, InstructionFlags.AffectsFlags | InstructionFlags.UsesImmediate, Ibm3705Handlers.OpSRI);
            Add(0xB000, 0xF800, "CRI", Ibm3705Format.RI, 3, 1, 1, InstructionFlags.AffectsFlags | InstructionFlags.UsesImmediate, Ibm3705Handlers.OpCRI);
            Add(0xC000, 0xF800, "XRI", Ibm3705Format.RI, 3, 1, 1, InstructionFlags.AffectsFlags | InstructionFlags.UsesImmediate, Ibm3705Handlers.OpXRI);
            Add(0xD000, 0xF800, "ORI", Ibm3705Format.RI, 3, 1, 1, InstructionFlags.AffectsFlags | InstructionFlags.UsesImmediate, Ibm3705Handlers.OpORI);
            Add(0xE000, 0xF800, "NRI", Ibm3705Format.RI, 3, 1, 1, InstructionFlags.AffectsFlags | InstructionFlags.UsesImmediate, Ibm3705Handlers.OpNRI);
            Add(0xF000, 0xF800, "TRM", Ibm3705Format.RI, 3, 1, 1, InstructionFlags.AffectsFlags | InstructionFlags.UsesImmediate, Ibm3705Handlers.OpTRM);
            Add(0x0008, 0x88FF, "LCR", Ibm3705Format.RRByte, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpLCR);
            Add(0x0018, 0x88FF, "ACR", Ibm3705Format.RRByte, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpACR);
            Add(0x0028, 0x88FF, "SCR", Ibm3705Format.RRByte, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpSCR);
            Add(0x0038, 0x88FF, "CCR", Ibm3705Format.RRByte, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpCCR);
            Add(0x0048, 0x88FF, "XCR", Ibm3705Format.RRByte, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpXCR);
            Add(0x0058, 0x88FF, "OCR", Ibm3705Format.RRByte, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpOCR);
            Add(0x0068, 0x88FF, "NCR", Ibm3705Format.RRByte, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpNCR);
            Add(0x0078, 0x88FF, "LCOR", Ibm3705Format.RRByte, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpLCOR);
            Add(0x0080, 0x88FF, "LHR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpLHR);
            Add(0x0090, 0x88FF, "AHR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpAHR);
            Add(0x00A0, 0x88FF, "SHR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpSHR);
            Add(0x00B0, 0x88FF, "CHR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpCHR);
            Add(0x00C0, 0x88FF, "XHR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpXHR);
            Add(0x00D0, 0x88FF, "OHR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpOHR);
            Add(0x00E0, 0x88FF, "NHR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpNHR);
            Add(0x00F0, 0x88FF, "LHOR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpLHOR);
            Add(0x0088, 0x88FF, "LR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpLR);
            Add(0x0098, 0x88FF, "AR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpAR);
            Add(0x00A8, 0x88FF, "SR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpSR);
            Add(0x00B8, 0x88FF, "CR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpCR);
            Add(0x00C8, 0x88FF, "XR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpXR);
            Add(0x00D8, 0x88FF, "OR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpOR);
            Add(0x00E8, 0x88FF, "NR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpNR);
            Add(0x00F8, 0x88FF, "LOR", Ibm3705Format.RR, 3, 1, 1, InstructionFlags.AffectsFlags, Ibm3705Handlers.OpLOR);
            Add(0x0040, 0x88FF, "BALR", Ibm3705Format.RR, 4, 2, 2, InstructionFlags.IsCallInstruction, Ibm3705Handlers.OpBALR);
            Add(0x0010, 0x88FF, "ICT", Ibm3705Format.RSA, 5, 2, 2, InstructionFlags.ReadsMemory, Ibm3705Handlers.OpICT);
            Add(0x0030, 0x88FF, "STCT", Ibm3705Format.RSA, 5, 2, 2, InstructionFlags.WritesMemory, Ibm3705Handlers.OpSTCT);
            Add(0x0800, 0x8880, "IC", Ibm3705Format.RSByte, 4, 2, 2, InstructionFlags.AffectsFlags | InstructionFlags.ReadsMemory, Ibm3705Handlers.OpIC);
            Add(0x0880, 0x8880, "STC", Ibm3705Format.RSByte, 4, 2, 2, InstructionFlags.WritesMemory, Ibm3705Handlers.OpSTC);
            Add(0x0001, 0x8881, "LH", Ibm3705Format.RS, 4, 2, 2, InstructionFlags.AffectsFlags | InstructionFlags.ReadsMemory, Ibm3705Handlers.OpLH);
            Add(0x0081, 0x8881, "STH", Ibm3705Format.RS, 4, 2, 2, InstructionFlags.WritesMemory, Ibm3705Handlers.OpSTH);
            Add(0x0002, 0x8883, "L", Ibm3705Format.RS, 5, 2, 3, InstructionFlags.AffectsFlags | InstructionFlags.ReadsMemory, Ibm3705Handlers.OpL);
            Add(0x0082, 0x8883, "ST", Ibm3705Format.RS, 5, 2, 3, InstructionFlags.WritesMemory, Ibm3705Handlers.OpST);
            Add(0x000C, 0x880F, "IN", Ibm3705Format.RE, 2, 1, 1, InstructionFlags.None, Ibm3705Handlers.OpIN);
            Add(0x0004, 0x880F, "OUT", Ibm3705Format.RE, 2, 1, 1, InstructionFlags.None, Ibm3705Handlers.OpOUT);
            Add(0xB800, 0xF8F0, "BAL", Ibm3705Format.RA, 3, 2, 2, InstructionFlags.IsCallInstruction, Ibm3705Handlers.OpBAL);
            Add(0xB820, 0xF8F0, "LA", Ibm3705Format.RA, 3, 2, 2, InstructionFlags.UsesImmediate, Ibm3705Handlers.OpLA);
            Add(0xB840, 0xFFFF, "EXIT", Ibm3705Format.Exit, 2, 1, 1, InstructionFlags.IsReturnInstruction, Ibm3705Handlers.OpEXIT);
        }

        /// <summary>Gets the entry of every invalid code.</summary>
        public Ibm3705Instruction Invalid { get; }

        /// <inheritdoc/>
        public int InstructionCount => _instructions.Count;

        /// <summary>The instruction with a number, 0 to 50.</summary>
        /// <param name="index">The number.</param>
        /// <returns>The instruction.</returns>
        public Ibm3705Instruction GetInstruction(int index) => _instructions[index];

        /// <summary>Decode a halfword.</summary>
        /// <param name="halfword">The first halfword of the instruction.</param>
        /// <returns>The instruction, <see cref="Invalid"/> when there is none.</returns>
        public Ibm3705Instruction Lookup(uint halfword) => _table[(ushort)halfword];

        /// <inheritdoc/>
        /// <remarks>An instruction is found by its whole first halfword; a byte alone does not say which one it is, so this returns null.</remarks>
        public InstructionBase? LookupInstruction(byte opcode) => null;

        /// <inheritdoc/>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> lines = new List<string>(_instructions.Count);
            for (int i = 0; i < _instructions.Count; i++)
            {
                Ibm3705Instruction inst = _instructions[i];
                lines.Add(inst.OpCode.ToString("X4", CultureInfo.InvariantCulture) + " " + inst.OpCodeName);
            }

            return lines;
        }

        private void Add(uint code, uint mask, string mnemonic, Ibm3705Format format, int cycles3704, int cycles3705, int cyclesExtended, InstructionFlags flags, Ibm3705OpHandler handler)
        {
            int cycles = _profile.Model == Ibm3705Model.Ibm3704 ? cycles3704 : _profile.ExtendedAddressing ? cyclesExtended : cycles3705;
            Ibm3705Instruction inst = new Ibm3705Instruction(code, mnemonic, format, cycles, flags, handler);
            _instructions.Add(inst);
            for (uint halfword = 0; halfword < 0x10000; halfword++)
            {
                if ((halfword & mask) != code) continue;
                if (!ReferenceEquals(_table[halfword], Invalid))
                {
                    throw new InvalidOperationException("Two instructions claim " + halfword.ToString("X4", CultureInfo.InvariantCulture));
                }

                _table[halfword] = inst;
            }
        }
    }
}
