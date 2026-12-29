//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// Says which of the registers D, B, L, A, T and X an ND-100 instruction reads and which it writes.
    /// </summary>
    /// <remarks>
    /// Worked out from the instruction word, when a stop on a register being read or written is set and
    /// at no other time. "Reads" means that the value the register had before the instruction is used,
    /// also for an address: <c>LDA ,X 3</c> reads X. "Writes" means that a value is put into the
    /// register, also when it is the value that was there. An instruction that can leave a register out,
    /// as the search of <c>SETPT</c> does on an empty list, counts as one that uses it.
    /// Instruction set: the manual ND-06.014, chapter 3; for the ND-110 instructions the microcode notes
    /// beside each of them.
    /// </remarks>
    internal static class ND100RegisterUse
    {
        /// <summary>
        /// The bit of register D.
        /// </summary>
        public const uint D = 1u << (int)ROPRegister.D;

        /// <summary>
        /// The bit of register B.
        /// </summary>
        public const uint B = 1u << (int)ROPRegister.B;

        /// <summary>
        /// The bit of register L.
        /// </summary>
        public const uint L = 1u << (int)ROPRegister.L;

        /// <summary>
        /// The bit of register A.
        /// </summary>
        public const uint A = 1u << (int)ROPRegister.A;

        /// <summary>
        /// The bit of register T.
        /// </summary>
        public const uint T = 1u << (int)ROPRegister.T;

        /// <summary>
        /// The bit of register X.
        /// </summary>
        public const uint X = 1u << (int)ROPRegister.X;

        private const uint All = D | B | L | A | T | X;

        private const ushort IndexedByX = 0x0400;   // bit 10, ",X"
        private const ushort BasedOnB = 0x0100;     // bit 8, ",B"

        /// <summary>
        /// The bit that stands for a register.
        /// </summary>
        /// <param name="name">
        /// The register's name.
        /// </param>
        /// <returns>
        /// The bit, or 0 for a register whose use is not known: P, the status register and its parts.
        /// </returns>
        public static uint BitOf(string name)
        {
            switch (name.ToUpperInvariant())
            {
                case "D": return D;
                case "B": return B;
                case "L": return L;
                case "A": return A;
                case "T": return T;
                case "X": return X;
                default: return 0;
            }
        }

        /// <summary>
        /// The registers one instruction uses.
        /// </summary>
        /// <param name="fetched">
        /// The instruction, decoded.
        /// </param>
        /// <param name="level">
        /// The program level it runs on. An instruction that names a level uses these registers only when it names this one.
        /// </param>
        /// <param name="longFloat">
        /// Whether floating point numbers have 48 bits, in T, A and D, and not 32, in A and D.
        /// </param>
        /// <param name="reads">
        /// Receives the registers read.
        /// </param>
        /// <param name="writes">
        /// Receives the registers written.
        /// </param>
        public static void Of(FetchedInstruction fetched, int level, bool longFloat, out uint reads, out uint writes)
        {
            reads = 0;
            writes = 0;
            Instruction? instruction = fetched.Instruction;
            if (instruction == null) return;

            ushort word = (ushort)fetched.OpCode;
            uint source = GeneralOnly(1u << ((word >> 3) & 7));
            uint destination = GeneralOnly(1u << (word & 7));
            uint accumulator = longFloat ? T | A | D : A | D;
            string name = instruction.OpCodeName;

            switch (instruction.instrType)
            {
                case InstrType.MemoryReferenceInstruction:
                    if ((word & IndexedByX) != 0) reads |= X;
                    if ((word & BasedOnB) != 0) reads |= B;
                    OfMemoryReference(name, accumulator, ref reads, ref writes);
                    return;

                case InstrType.PhysicalMemoryReferenceInstruction:
                    // The address is T (bank) and X.
                    reads = T | X;
                    switch (name)
                    {
                        case "LDATX": writes = A; break;
                        case "LDXTX": writes = X; break;
                        case "LDDTX": writes = A | D; break;
                        case "LDBTX": writes = B; break;
                        case "STATX": reads |= A; break;
                        case "STDTX": reads |= A | D; break;
                    }
                    return;

                case InstrType.ConditionalJump:
                    reads = name[1] == 'A' ? A : X;
                    if (name == "JPC" || name == "JNC") writes = X;   // X is counted up first
                    return;

                case InstrType.SkipInstruction:
                    reads = source | destination;
                    return;

                case InstrType.RegisterOperationInstruction:
                case InstrType.RegisterOperationInstructionBinary:
                    reads = source;
                    writes = destination;
                    if (name == "SWAP") writes |= source;
                    // CLD, bit 6: zero is taken in place of the destination.
                    if ((word & 0x0040) == 0) reads |= destination;
                    return;

                case InstrType.ShiftInstruction:
                    switch ((word >> 7) & 3)
                    {
                        case 0: reads = T; break;
                        case 1: reads = D; break;
                        case 2: reads = A; break;
                        default: reads = A | D; break;
                    }
                    writes = reads;
                    return;

                case InstrType.ArgumentInstruction:
                    writes = BitOf(name.Substring(2));
                    if (name[0] == 'A') reads = writes;   // AAA, AAX, AAT, AAB add; SAA and so on set
                    return;

                case InstrType.BitOperationInstruction:
                    reads = destination;
                    // BSET, BSTC and BSTA put a bit into the register; the others only look at one.
                    if (name.StartsWith("BSET", StringComparison.Ordinal) || name.StartsWith("BST", StringComparison.Ordinal)) writes = destination;
                    return;

                case InstrType.FloatingPointConversion:
                    // NLZ makes a floating number of the integer in A, DNZ the other way round.
                    reads = name == "NLZ" ? A : accumulator;
                    if (name == "DNZ" && longFloat) reads = T | A;   // the low part of the number is only cleared
                    writes = accumulator;
                    return;

                case InstrType.DecimalInstructions:
                    // Two operand descriptions: A and D, X and T.
                    reads = A | D | X | T;
                    if (name == "COMD") writes = A;                        // how the two compare
                    if (name == "UPACK" || name == "PACK") writes = D;   // an error code
                    return;

                case InstrType.RegisterBlockInstruction:
                    reads = X;
                    if (((word >> 3) & 0xF) != level) return;
                    if (name == "SRB") reads = All; else writes = All;
                    return;

                case InstrType.InterlevelRegisterInstruction:
                    bool sameLevel = ((word >> 3) & 0xF) == level;
                    if (name == "IRR")
                    {
                        writes = A;
                        if (sameLevel) reads = destination;
                        return;
                    }
                    reads = A;
                    if (sameLevel) writes = destination & ~A;   // A to A does nothing
                    return;

                case InstrType.IOInstruction:
                    reads = A;
                    writes = A;
                    // An odd device register is written, an even one is read.
                    if ((word & 1) == 0) reads = 0; else writes = 0;
                    return;
            }

            OfOther(name, word, source, destination, ref reads, ref writes);
        }

        private static uint GeneralOnly(uint bit) => bit & All;

        private static void OfMemoryReference(string name, uint accumulator, ref uint reads, ref uint writes)
        {
            switch (name)
            {
                case "STA": reads |= A; break;
                case "STT": reads |= T; break;
                case "STX": reads |= X; break;
                case "STD": reads |= A | D; break;
                case "STF": reads |= T | A | D; break;
                case "LDA": writes = A; break;
                case "LDT": writes = T; break;
                case "LDX": writes = X; break;
                case "LDD": writes = A | D; break;
                case "LDF": writes = T | A | D; break;
                case "ADD":
                case "SUB":
                case "AND":
                case "ORA":
                case "MPY":
                    reads |= A;
                    writes = A;
                    break;
                case "FAD":
                case "FSB":
                case "FMU":
                case "FDV":
                    reads |= accumulator;
                    writes = accumulator;
                    break;
                case "JPL": writes = L; break;
            }
        }

        private static void OfOther(string name, ushort word, uint source, uint destination, ref uint reads, ref uint writes)
        {
            switch (name)
            {
                case "RMPY": reads = source | destination; writes = A | D; break;
                case "RDIV": reads = source | A | D; writes = A | D; break;
                case "EXR": reads = source; break;   // what it carries out is reported by itself
                case "MIX3": reads = A; writes = X; break;

                case "LBYT": reads = T | X; writes = A; break;
                case "SBYT": reads = T | X | A; break;
                case "BFILL": reads = A | X | T; writes = X | T; break;
                case "MOVB":
                case "MOVBF": reads = A | D | X | T; writes = A | D | X | T; break;
                case "MOVEW":
                    // From D to T, L words. A and X are the banks, for an end in physical memory only.
                    int kind = word & 0x3F;
                    reads = D | T | L;
                    if (kind >= 6) reads |= A;
                    if (kind == 2 || kind == 5 || kind == 8) reads |= X;
                    writes = reads;
                    break;

                case "INIT": reads = L | B; writes = B; break;
                case "ENTR": reads = L | B; writes = B; break;
                case "LEAVE": reads = B; writes = B; break;
                case "ELEAV": reads = B | A; writes = B; break;

                case "TRA": writes = A; break;
                case "TRR":
                case "MCL":
                case "MST": reads = A; break;
                case "IDENT PL10":
                case "IDENT PL11":
                case "IDENT PL12":
                case "IDENT PL13": writes = A; break;
                case "IOXT": reads = T | A; writes = A; break;
                case "EXAM": reads = A | D; writes = T; break;
                case "DEPO": reads = A | D | T; break;
                case "VERSN": reads = A; writes = A | D | T; break;

                case "TSET":
                case "RDUS": reads = T; writes = A; break;
                case "TSETP":
                case "RDUSP": reads = T | X; writes = A; break;
                case "SETPT": reads = T | X; writes = A | D | B | X; break;
                case "CLEPT": reads = T | X; writes = A | B | X; break;
                case "CLEPU": reads = T | X | L; writes = A | B | X; break;
                case "CLNREENT":
                case "CNREK": reads = A | X | T; break;
                case "CHREENTPAGES ": reads = D | X | T; writes = A | D | X; break;
                case "WGLOB": reads = T | A | D; break;
                case "RGLOB": writes = T | A | D; break;
                case "INSPL": reads = B | X | T; break;
                case "REMPL": reads = X; break;
                case "CLPT": reads = A | X; writes = B | X; break;
                case "ENPT":
                case "REPT": reads = X; writes = A | B | X; break;
                case "LBIT":
                case "SBIT": reads = A | X; break;
                case "LBITP":
                case "SBITP": reads = A | X | T; break;
                case "LBYTP": reads = D | T | X; writes = A; break;
                case "SBYTP": reads = D | T | X | A; break;
                case "LASB": reads = B; writes = A; break;
                case "SASB": reads = B | A; break;
                case "LACB": reads = X; writes = A; break;
                case "SACB": reads = X | A; break;
                case "LXSB": reads = B; writes = X; break;
                case "LXCB": reads = X; writes = X; break;
                case "SZSB": reads = B; break;
                case "SZCB": reads = X; break;
            }
        }
    }
}
