//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// Says what an ND-100 instruction does to the program flow and to memory: jump, call, return,
    /// skip, reads or writes data. The code analysis reads it.
    /// </summary>
    /// <remarks>
    /// It is worked out from the whole instruction word and not from the entry in the instruction
    /// table, because one entry covers several cases: <c>JMP *3</c> goes to a fixed place and
    /// <c>JMP I ,B 3</c> does not, and <c>EXIT</c> is the register copy "L to P".
    /// Instruction set: the manual ND-06.014, chapter 3.
    /// </remarks>
    internal static class ND100InstructionMarks
    {
        private const ushort IndirectBit = 0x0200;      // bit 9, "I"
        private const ushort AddressingBits = 0x0700;   // bits 10-8: X, I and B
        private const int RegisterP = 2;
        private const int RegisterL = 4;

        private const InstructionFlags Reads = InstructionFlags.ReadsMemory | InstructionFlags.IsDataReference;
        private const InstructionFlags Writes = InstructionFlags.WritesMemory | InstructionFlags.IsDataReference;

        /// <summary>The marks of one instruction.</summary>
        /// <param name="fetched">The instruction word, decoded.</param>
        /// <returns>The marks; none for a word that is no instruction and for plain register work.</returns>
        public static InstructionFlags Of(FetchedInstruction fetched)
        {
            Instruction? instruction = fetched.Instruction;
            if (instruction == null) return InstructionFlags.None;

            ushort word = (ushort)fetched.OpCode;
            switch (instruction.instrType)
            {
                case InstrType.MemoryReferenceInstruction:
                    return OfMemoryReference(instruction.OpCodeName, word);

                case InstrType.ConditionalJump:
                case InstrType.SkipInstruction:
                    return InstructionFlags.IsConditionalBranch;

                case InstrType.BitOperationInstruction:
                    // BSKP, 0175000-0175777 octal, skips on a bit; the others work on it.
                    return (word & 0xFE00) == 0xFA00 ? InstructionFlags.IsConditionalBranch : InstructionFlags.None;

                case InstrType.RegisterOperationInstruction:
                case InstrType.RegisterOperationInstructionBinary:
                    return OfRegisterOperation(instruction.OpCodeName, word);

                case InstrType.DecimalInstructions:
                    // Every decimal instruction skips the next one when it went well.
                    return Reads | Writes | InstructionFlags.IsConditionalBranch;
            }

            switch (instruction.OpCodeName)
            {
                case "LBYT":
                case "LDATX":
                case "LDXTX":
                case "LDDTX":
                case "LDBTX":
                case "EXAM":
                case "RDUS":
                    return Reads;

                case "SBYT":
                case "STATX":
                case "STZTX":
                case "STDTX":
                case "DEPO":
                    return Writes;

                case "MOVEW":
                case "TSET":
                    return Reads | Writes;

                // These skip the next instruction when they went well.
                case "BFILL":
                    return Writes | InstructionFlags.IsConditionalBranch;
                case "MOVB":
                case "MOVBF":
                    return Reads | Writes | InstructionFlags.IsConditionalBranch;

                // A monitor call comes back to the next instruction or to the one after it. CHREENT
                // PAGES skips when it found the end of its list.
                case "MON":
                case "CHREENTPAGES ":
                    return InstructionFlags.IsConditionalBranch;

                // Goes on after the words that follow it, at one of two places.
                case "INIT":
                case "ENTR":
                    return InstructionFlags.IsControlInstruction | InstructionFlags.IsStackInstruction;

                case "LEAVE":
                case "ELEAV":
                    return InstructionFlags.IsReturnInstruction | InstructionFlags.IsStackInstruction;
            }

            return InstructionFlags.None;
        }

        /// <summary>
        /// Adds the places an instruction can go to, other than the next instruction. Nothing is
        /// added when the place depends on what a register holds when the program runs.
        /// </summary>
        /// <param name="fetched">The instruction word, decoded.</param>
        /// <param name="fixedAddress">The address in it, when it does not depend on a register.</param>
        /// <param name="targets">The list the places are added to.</param>
        public static void AddJumpTargets(FetchedInstruction fetched, uint? fixedAddress, List<uint> targets)
        {
            InstructionFlags marks = Of(fetched);
            const InstructionFlags jumps = InstructionFlags.IsCallInstruction | InstructionFlags.IsControlInstruction | InstructionFlags.IsConditionalBranch;
            if ((marks & jumps) == InstructionFlags.None) return;

            uint next = fetched.StartAddress + 1;
            string name = fetched.Instruction!.OpCodeName;
            if (string.Equals(name, "INIT", StringComparison.Ordinal))
            {
                // Five words follow it, then the error return, then the normal one.
                targets.Add((next + 6) & 0xFFFF);
                targets.Add((next + 5) & 0xFFFF);
                return;
            }

            if (string.Equals(name, "ENTR", StringComparison.Ordinal))
            {
                // One word follows it, then the error return, then the normal one.
                targets.Add((next + 2) & 0xFFFF);
                targets.Add((next + 1) & 0xFFFF);
                return;
            }

            bool jumpsConditionally = fetched.Instruction.instrType == InstrType.ConditionalJump;
            if ((marks & InstructionFlags.IsConditionalBranch) != InstructionFlags.None && !jumpsConditionally)
            {
                targets.Add((next + 1) & 0xFFFF);   // a skip
                return;
            }

            if (fixedAddress.HasValue) targets.Add(fixedAddress.Value & 0xFFFF);
        }

        /// <summary>Whether the address in the instruction is the same whatever the registers hold.</summary>
        /// <param name="fetched">The instruction word, decoded.</param>
        /// <returns>True for the two addressing forms that start from the program counter.</returns>
        public static bool AddressIsFixed(FetchedInstruction fetched)
        {
            Instruction? instruction = fetched.Instruction;
            if (instruction == null) return false;
            if (instruction.instrType == InstrType.ConditionalJump) return true;

            return fetched.Adressingmode == AdressingMode.RelativeAdressing
                || fetched.Adressingmode == AdressingMode.IndirectPrelativeAddressing;
        }

        private static InstructionFlags OfMemoryReference(string name, ushort word)
        {
            InstructionFlags indirect = (word & IndirectBit) != 0 ? InstructionFlags.UsesIndirectAddressing : InstructionFlags.None;
            // A jump through B or X also goes to a place only the running program knows.
            InstructionFlags indirectJump = (word & AddressingBits) != 0 ? InstructionFlags.UsesIndirectAddressing : InstructionFlags.None;
            switch (name)
            {
                case "JMP":
                    return InstructionFlags.IsControlInstruction | indirectJump;
                case "JPL":
                    return InstructionFlags.IsCallInstruction | indirectJump;
                case "STZ":
                case "STA":
                case "STT":
                case "STX":
                case "STD":
                case "STF":
                    return Writes | indirect;
                case "MIN":
                    // Adds one to the word and skips the next instruction when it became zero.
                    return Reads | Writes | InstructionFlags.IsConditionalBranch | indirect;
                default:
                    return Reads | indirect;
            }
        }

        private static InstructionFlags OfRegisterOperation(string name, ushort word)
        {
            int source = (word >> 3) & 7;
            int destination = word & 7;
            bool writesP = destination == RegisterP || (source == RegisterP && string.Equals(name, "SWAP", StringComparison.Ordinal));
            if (!writesP) return InstructionFlags.None;

            // EXIT, 0146142 octal, and its forms that add one: L is copied to P.
            const ushort copy = 0x0440;   // the add family (bit 10) with "clear the destination first" (bit 6)
            if (source == RegisterL && (word & copy) == copy) return InstructionFlags.IsReturnInstruction;

            return InstructionFlags.IsControlInstruction | InstructionFlags.UsesIndirectAddressing;
        }
    }
}
