//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using static RetroCore.CPU.MC68K.Mc68030Clocks;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The clocks of the MC68040's instructions in the first and the last stage of its pipeline.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> Motorola, "M68040 User's Manual", section 10, "Instruction Timings",
    /// https://www.nxp.com/docs/en/reference-manual/MC68040UM.pdf. The tables with address modes are in
    /// Mc68040Clocks.Tables.cs, the others (table 10.5 on pages 10-11 and 10-12) are in the code below. How the two
    /// numbers of a line become clocks is in <see cref="Mc68040Pipeline"/>.</para>
    /// <para><b>What the tables assume</b> (page 10-4): every access is a hit in the caches, no table search, aligned
    /// operands, and the floating point unit has nothing to do. Bus cycles are counted beside the tables.</para>
    /// <para><b>Not in the manual</b>, and taken from the nearest line that is:</para>
    ///  - STOP takes the clocks of ANDI to SR, and BKPT those of an illegal instruction.
    ///  - CMPA.W takes the clocks of CMPA.L.
    ///  - An interrupt, a trace and an access error take the 16 clocks of TRAP.
    ///  - RTE over a throwaway frame: 23 clocks for that frame, and what the next one takes more than format 0.
    ///  - BFTST of a field in two longs takes the 2 clocks more that BFEXTU takes.
    /// </remarks>
    internal static partial class Mc68040Clocks
    {
        /// <summary>
        /// What a MOVE16 takes more in both stages when the instruction before it was one (page 10-12, note d).
        /// </summary>
        internal const int MoreForNextMove16 = 8;

        /// <summary>
        /// One line of a table.
        /// </summary>
        internal readonly struct Line
        {
            /// <summary>
            /// Clocks in the stage that calculates the address.
            /// </summary>
            public readonly ushort Calculate;

            /// <summary>
            /// Clocks that the instruction can wait for the last stage without taking longer (the "nL" of the tables).
            /// </summary>
            public readonly byte Lead;

            /// <summary>
            /// Clocks in the last stage after the lead.
            /// </summary>
            public readonly ushort Execute;

            /// <summary>
            /// How the line depends on more than the first word of the instruction.
            /// </summary>
            public readonly Varies Varies;

            /// <summary>
            /// Whether the first and the last stage work in lock step: the first is held when the last has to wait
            /// (page 10-4).
            /// </summary>
            public readonly bool IsLocked;

            /// <summary>
            /// Makes a line.
            /// </summary>
            /// <param name="calculate">The clocks of the first stage.</param>
            /// <param name="lead">The lead time.</param>
            /// <param name="execute">The clocks of the last stage after the lead.</param>
            /// <param name="isLocked">Whether the two stages are locked.</param>
            /// <param name="varies">What it depends on.</param>
            public Line(int calculate, int lead, int execute, bool isLocked = false, Varies varies = Varies.No)
            {
                Calculate = (ushort)calculate;
                Lead = (byte)lead;
                Execute = (ushort)execute;
                IsLocked = isLocked;
                Varies = varies;
            }

            /// <summary>
            /// The same line with more clocks.
            /// </summary>
            /// <param name="calculate">More clocks in the first stage.</param>
            /// <param name="execute">More clocks in the last stage.</param>
            /// <param name="lead">A longer lead time.</param>
            /// <returns>
            /// The new line.
            /// </returns>
            public Line Plus(int calculate, int execute, int lead = 0)
            {
                return new Line(Calculate + calculate, Lead + lead, Execute + execute, IsLocked, Varies);
            }

            /// <summary>
            /// The same line for an instruction whose two stages are locked, or that varies.
            /// </summary>
            /// <param name="isLocked">Whether the stages are locked in every address mode.</param>
            /// <param name="varies">What the line depends on.</param>
            /// <returns>
            /// The new line.
            /// </returns>
            public Line With(bool isLocked, Varies varies = Varies.No)
            {
                return new Line(Calculate, Lead, Execute, IsLocked || isLocked, varies);
            }
        }

        // One entry of a table: its two cases, which are the same where the table has one number.
        private readonly struct Entry
        {
            public readonly Line First;
            public readonly Line Second;

            public Entry(Line first, Line second)
            {
                First = first;
                Second = second;
            }
        }

        // The rows of the tables.
        private const int DataRegister = 0;
        private const int AddressRegister = 1;
        private const int ProgramCounterDisplacement = 6;
        private const int Absolute = 7;
        private const int Immediate = 8;
        private const int Brief = 9;
        private const int ProgramCounterBrief = 10;
        private const int Full = 11;
        private const int FullDisplacement = 12;
        private const int Indirect = 13;
        private const int IndirectOuter = 14;
        private const int IndirectThenIndex = 15;
        private const int IndirectThenIndexOuter = 16;

        /// <summary>
        /// A trap, and every other exception (TRAP and ILLEGAL on pages 10-11 and 10-12).
        /// </summary>
        private const int Trap = 16;

        // A line for each of the 65,536 first words, with brief-format addresses; built when the first machine asks.
        private static readonly Lazy<Line[]> s_lines = new Lazy<Line[]>(BuildLines);

        /// <summary>
        /// Gets the line of every first word, with brief-format effective addresses.
        /// </summary>
        internal static Line[] Lines => s_lines.Value;

        private static Line[] BuildLines()
        {
            var lines = new Line[0x10000];
            for (int opcode = 0; opcode < lines.Length; opcode++)
            {
                lines[opcode] = Find((ushort)opcode, 0, 0, hasBranched: false);
            }
            return lines;
        }

        /// <summary>
        /// The clocks of the entry into an exception.
        /// </summary>
        /// <param name="vector">The exception.</param>
        /// <returns>
        /// The clocks.
        /// </returns>
        internal static int Exception(TrapVector vector)
        {
            switch (vector)
            {
                case TrapVector.TrapVInstruction: return 19;
                // Page 10-20: about 16 and the <ea> calculate time of the DIV, which is 8 for most modes.
                case TrapVector.DivideByZero: return 24;
                default: return Trap;
            }
        }

        // ── Reading the tables ──────────────────────────────────────────

        // Reads the string of a table: see the top of Mc68040Clocks.Tables.cs.
        private static Entry[] Read(string table)
        {
            string[] cells = table.Split(' ');
            var entries = new Entry[cells.Length];
            for (int row = 0; row < cells.Length; row++)
            {
                if (cells[row] == "-") continue;
                string[] stages = cells[row].Split(',');
                string[] calculate = stages[0].Split('/');
                string[] execute = stages[1].Split('/');
                // All instructions with a brief or full extension word are locked (page 10-4).
                bool isLocked = row >= Brief;
                Line first = ReadLine(calculate[0], execute[0], isLocked);
                // "1L+3/4" has the lead of the first case for both.
                string second = execute[execute.Length - 1];
                int lead = execute[0].IndexOf('+', StringComparison.Ordinal);
                if (lead >= 0 && !second.Contains('+', StringComparison.Ordinal) && calculate.Length == 1)
                {
                    second = string.Concat(execute[0].AsSpan(0, lead + 1), second);
                }
                entries[row] = new Entry(first, ReadLine(calculate[calculate.Length - 1], second, isLocked));
            }
            return entries;
        }

        private static Line ReadLine(string calculate, string execute, bool isLocked)
        {
            int lead = 0;
            int plus = execute.IndexOf("L+", StringComparison.Ordinal);
            if (plus >= 0)
            {
                lead = int.Parse(execute.AsSpan(0, plus), NumberStyles.None, CultureInfo.InvariantCulture);
                execute = execute.Substring(plus + 2);
            }
            return new Line(
                int.Parse(calculate, NumberStyles.None, CultureInfo.InvariantCulture),
                lead,
                int.Parse(execute, NumberStyles.None, CultureInfo.InvariantCulture),
                isLocked);
        }

        // ── Addresses ───────────────────────────────────────────────────

        private static bool IsIndexed(int mode, int register) => mode == 6 || (mode == 7 && register == 3);

        // The row of an effective address; extension is its index word, 0 for the brief format.
        private static int Row(int mode, int register, ushort extension)
        {
            if (IsIndexed(mode, register))
            {
                if ((extension & 0x0100) != 0) return FullRow(extension);
                return mode == 6 ? Brief : ProgramCounterBrief;
            }
            if (mode < 6) return mode;
            return register switch
            {
                0 or 1 => Absolute,
                2 => ProgramCounterDisplacement,
                _ => Immediate,
            };
        }

        // The full extension word: bit 6 suppresses the index, bits 5-4 give the size of the base displacement, bits 2-0
        // the memory indirection, with bit 2 for an index added after it and bits 1-0 for the outer displacement.
        private static int FullRow(ushort extension)
        {
            int indirect = extension & 7;
            if (indirect == 0) return ((extension >> 4) & 3) == 1 ? Full : FullDisplacement;
            // Without an index the times are those of the index inside (page 10-4, supposition 1).
            bool isIndexAfter = (indirect & 4) != 0 && (extension & 0x0040) == 0;
            bool hasOuter = (indirect & 3) > 1;
            if (isIndexAfter) return hasOuter ? IndirectThenIndexOuter : IndirectThenIndex;
            return hasOuter ? IndirectOuter : Indirect;
        }

        // An instruction's first word taken apart, with what else its clocks depend on.
        private readonly struct Words
        {
            public readonly int Opcode;
            public readonly uint Detail;
            public readonly bool HasBranched;

            // The row of the effective address in bits 5-0.
            public readonly int Source;

            // The row of a MOVE's destination.
            public readonly int Destination;

            // 1 when the address counts from the PC in the full format.
            private readonly int _programCounter;

            public Words(ushort opcode, uint indexWords, uint detail, bool hasBranched)
            {
                Opcode = opcode;
                Detail = detail;
                HasBranched = hasBranched;
                int mode = (opcode >> 3) & 7;
                int register = opcode & 7;
                int toMode = (opcode >> 6) & 7;
                int toRegister = (opcode >> 9) & 7;
                // Only a MOVE has two addresses. With both indexed, the source's word came first.
                bool isMove = opcode >> 12 is >= 1 and <= 3;
                bool hasTwo = isMove && IsIndexed(toMode, toRegister);
                ushort extension = hasTwo ? (ushort)(indexWords >> 16) : (ushort)indexWords;
                Source = Row(mode, register, extension);
                Destination = isMove ? Row(toMode, toRegister, (ushort)indexWords) : 0;
                // Bit 7 of the full format leaves the base register out.
                _programCounter = mode == 7 && Source >= Full && (extension & 0x0080) == 0 ? 1 : 0;
            }

            public int Size => (Opcode >> 6) & 3;

            public bool IsRegister => Source <= AddressRegister;

            // The entry of the source in a table. BR = PC adds a clock to the first stage and to the lead (page 10-4,
            // supposition 1).
            public Line In(Entry[] table, bool isSecond = false)
            {
                Entry entry = table[Source];
                Line line = isSecond ? entry.Second : entry.First;
                return line.Plus(_programCounter, 0, _programCounter);
            }
        }

        // ── Instructions ────────────────────────────────────────────────

        /// <summary>
        /// Finds the line of an instruction.
        /// </summary>
        /// <param name="opcode">Its first word.</param>
        /// <param name="indexWords">
        /// The extension words of its indexed addresses (<see cref="CpuState.IndexWords"/>), the last in the
        /// low half; 0 for the brief format.
        /// </param>
        /// <param name="detail">What it left in <see cref="CpuState.InstructionDetail"/>.</param>
        /// <param name="hasBranched">Whether it went somewhere else than to the next instruction.</param>
        /// <returns>
        /// The line; one of 0 clocks for an instruction the processor does not have.
        /// </returns>
        internal static Line Find(ushort opcode, uint indexWords, uint detail, bool hasBranched)
        {
            var words = new Words(opcode, indexWords, detail, hasBranched);
            switch (opcode >> 12)
            {
                case 0x0: return BitsAndImmediates(in words);
                case 0x1:
                case 0x2:
                case 0x3: return Move(in words);
                case 0x4: return Miscellaneous(in words);
                case 0x5: return QuickAndConditions(in words);
                case 0x6: return Branch(in words);
                case 0x7: return new Line(1, 0, 1);                          // MOVEQ
                case 0x8:
                case 0xC: return LogicalAndMultiply(in words);
                case 0x9:
                case 0xD: return AddAndSubtract(in words);
                case 0xB: return CompareAndExclusiveOr(in words);
                case 0xE: return ShiftsAndBitFields(in words);
                case 0xF: return Coprocessor(in words);
                default: return default;
            }
        }

        // First hexadecimal digit 0: immediate operands, single bits, MOVEP, MOVES, CAS, CAS2, CHK2, CMP2.
        private static Line BitsAndImmediates(in Words words)
        {
            int opcode = words.Opcode;
            if ((opcode & 0x0138) == 0x0108)
            {
                // MOVEP: bit 7 for register to memory, bit 6 for a long.
                bool isLong = (opcode & 0x40) != 0;
                if ((opcode & 0x80) != 0) return isLong ? new Line(13, 2, 11, true) : new Line(11, 2, 9, true);
                return isLong ? new Line(8, 2, 8, true) : new Line(4, 2, 5, true);
            }

            int operation = (opcode >> 9) & 7;
            bool isDynamic = (opcode & 0x0100) != 0;
            if (isDynamic || operation == 4)
            {
                // The second number of each pair is for a bit number in a register. BTST of an immediate operand is not in
                // the table; it takes the clocks of one in a register.
                if (words.Size != 0) return words.In(s_changeBit, isDynamic);
                return words.Source == Immediate ? s_testBit[DataRegister].Second : words.In(s_testBit, isDynamic);
            }
            if (words.Size == 3)
            {
                if (operation >= 5) return CompareAndSwap(in words);
                // CHK2 has bit 11 of its second word set, CMP2 has it clear. An address register (bit 15) takes one more.
                int more = (words.Detail & 0x8000) != 0 ? 1 : 0;
                bool isCheck = (words.Detail & 0x0800) != 0;
                Line line = words.In(isCheck ? s_checkTwoBounds : s_compareTwoBounds);
                return line.Plus(more, more).With(isLocked: true, Varies.Detail);
            }
            if (operation == 7)
            {
                // MOVES: bit 11 of its second word for register to memory, bit 15 for an address register.
                bool toMemory = (words.Detail & 0x0800) != 0;
                Entry[] table = toMemory ? s_toSpace : (words.Detail & 0x8000) != 0 ? s_spaceToAddress : s_spaceToData;
                return words.In(table).With(isLocked: true, Varies.Detail);
            }
            if (words.Source == Immediate)
            {
                return words.Size == 0 ? new Line(1, 0, 4) : new Line(9, 1, 8, true);        // to CCR, to SR
            }
            return words.In(operation == 6 ? s_compareImmediate : s_addImmediate);
        }

        // CAS, and CAS2 (page 10-11), which leaves a 1 when it compared false.
        private static Line CompareAndSwap(in Words words)
        {
            if (words.Source == Immediate)
            {
                return words.Detail != 0 ? new Line(51, 6, 44, true, Varies.Detail) : new Line(56, 6, 49, true, Varies.Detail);
            }
            return words.In(s_compareAndSwap).With(isLocked: true);
        }

        // MOVE and MOVEA.
        private static Line Move(in Words words)
        {
            if (words.Destination == AddressRegister)
            {
                // MOVEA.W takes a clock more from memory (page 10-23, note a).
                bool isExtended = words.Opcode >> 12 == 3 && !words.IsRegister && words.Source != Immediate;
                return words.In(s_moveAddress).Plus(0, isExtended ? 1 : 0);
            }
            int column = words.Destination switch
            {
                DataRegister => 0,
                Absolute => 5,
                Brief => 6,
                Full or FullDisplacement => 7,
                >= Indirect => words.Destination - Indirect + 8,
                _ => words.Destination - 1,                                  // (An), (An)+, -(An), (d16,An)
            };
            // A mode that cannot be written is an illegal instruction.
            if (words.Destination is ProgramCounterDisplacement or Immediate or ProgramCounterBrief) return default;
            return words.In(s_moveTo[column]).With(isLocked: words.Destination >= Brief);
        }

        // First hexadecimal digit 4.
        private static Line Miscellaneous(in Words words)
        {
            int opcode = words.Opcode;
            bool isStatus = words.Size == 3;
            if ((opcode & 0x01C0) == 0x01C0)
            {
                return words.IsRegister ? new Line(1, 0, 1) : words.In(s_loadAddress);       // EXTB, LEA
            }
            if ((opcode & 0x0100) != 0) return words.In(s_checkBounds).With(isLocked: true);

            switch ((opcode >> 8) & 0xF)
            {
                case 0x0: return isStatus ? words.In(s_fromStatus).With(isLocked: true) : words.In(s_negate);    // NEGX
                case 0x2: return words.In(isStatus ? s_fromConditionCodes : s_clear);
                case 0x4: return words.In(isStatus ? s_toConditionCodes : s_negate);
                case 0x6: return isStatus ? words.In(s_toStatus).With(isLocked: true) : words.In(s_negate);      // NOT
                case 0x8: return Extend(in words);
                case 0xA: return isStatus ? words.In(s_testAndSet).With(isLocked: true) : words.In(s_add);       // TST
                case 0xC:
                    if (words.Size == 0) return words.In(s_multiplySigned, isSecond: true);
                    if (words.Size == 1) return words.In(s_divideLong).With(isLocked: true);
                    return MoveMultiple(in words, s_manyFromMemory, isLoad: true);
                case 0xE: return Control(in words);
                default: return default;
            }
        }

        // 48xx: NBCD, SWAP, PEA, EXT, LINK.L, BKPT and MOVEM to memory.
        private static Line Extend(in Words words)
        {
            bool isAddressRegister = words.Source == AddressRegister;
            switch (words.Size)
            {
                case 0: return isAddressRegister ? new Line(3, 2, 1) : words.In(s_negateDecimal);                // LINK.L
                case 1:
                    if (isAddressRegister) return new Line(Trap, 0, Trap, true);                       // BKPT
                    return words.IsRegister ? new Line(1, 0, 2) : words.In(s_pushAddress);                       // SWAP
                default:
                    if (words.IsRegister) return new Line(1, 0, words.Size == 2 ? 2 : 1);                        // EXT
                    return MoveMultiple(in words, s_manyToMemory, isLoad: false);
            }
        }

        // MOVEM (page 10-23): the table and a clock for each register, with at least one of each kind. The instruction
        // leaves the number of all registers in bits 7-0 and of the address registers in bits 15-8.
        private static Line MoveMultiple(in Words words, Entry[] table, bool isLoad)
        {
            int addresses = (int)(words.Detail >> 8) & 0xFF;
            int data = (int)(words.Detail & 0xFF) - addresses;
            int all = Math.Max(data, 1) + Math.Max(addresses, 1);
            int calculate = isLoad ? Math.Max(data, 1) + addresses : all;
            int execute = all;
            if (isLoad && words.Size == 2)
            {
                // A word that is loaded into an address register becomes a long.
                calculate += Math.Max(addresses - 2, 0);
                execute += addresses;
            }
            return words.In(table).Plus(calculate, execute).With(isLocked: true, Varies.Detail);
        }

        // 4Exx (pages 10-11 and 10-12).
        private static Line Control(in Words words)
        {
            int opcode = words.Opcode;
            if (words.Size == 3) return words.In(s_jump);
            if (words.Size == 2) return words.In(s_jumpToSubroutine);
            switch (opcode & 0xF8)
            {
                case 0x50: return new Line(3, 2, 1);                         // LINK.W
                case 0x58: return new Line(2, 1, 1);                         // UNLK
                case 0x60: return new Line(7, 1, 6, true);                   // MOVE An,USP
                case 0x68: return new Line(3, 2, 1);                         // MOVE USP,An
            }
            switch (opcode & 0xFF)
            {
                case 0x70: return new Line(521, 0, 521, true);               // RESET
                case 0x71: return new Line(8, 1, 7, true);                   // NOP
                case 0x72: return new Line(9, 1, 8, true);                   // STOP
                case 0x73: return ReturnFromException(words.Detail);
                case 0x74: return new Line(6, 1, 5, true);                   // RTD
                case 0x75: return new Line(5, 0, 5, true);                   // RTS
                case 0x76: return new Line(5, 0, 5, true);                   // TRAPV without a trap
                case 0x77: return new Line(7, 1, 6, true);                   // RTR
                case 0x7A: return new Line(11, 1, 10, true);                 // MOVEC from a control register
                case 0x7B: return new Line(7, 1, 6, true);                   // MOVEC to a control register
                default: return default;
            }
        }

        // RTE by the format of the frame. The instruction leaves the format of the last frame it took, and 16 more when a
        // throwaway frame (format 1) came before it.
        private static Line ReturnFromException(uint detail)
        {
            Line line = (detail & 0xF) switch
            {
                0x2 => new Line(2, 0, 14, true, Varies.Detail),
                0x3 => new Line(3, 0, 20, true, Varies.Detail),
                0x4 => new Line(2, 0, 15, true, Varies.Detail),
                0x7 => new Line(4, 0, 23, true, Varies.Detail),
                _ => new Line(2, 0, 13, true, Varies.Detail),
            };
            return (detail & 0x10) != 0 ? line.Plus(4 - 2, 23 - 13) : line;
        }

        // First hexadecimal digit 5: ADDQ, SUBQ, Scc, DBcc and TRAPcc.
        private static Line QuickAndConditions(in Words words)
        {
            int opcode = words.Opcode;
            if (words.Size != 3) return words.In(s_addQuick);
            if ((opcode & 0x38) == 0x08)
            {
                int clocks = words.HasBranched ? 3 : 4;
                return new Line(clocks, 0, clocks, true, Varies.Branches);
            }
            if ((opcode & 0x3F) is >= 0x3A and <= 0x3C)
            {
                // TRAPF is "a single-clock instruction that functions as a NOP" in the examples (page 10-5).
                bool isNever = ((opcode >> 8) & 0xF) == 1;
                return isNever ? new Line(1, 0, 1) : new Line(5, 0, 5, true);
            }
            return words.In(s_setOnCondition);
        }

        // BRA, BSR and Bcc.
        private static Line Branch(in Words words)
        {
            int condition = (words.Opcode >> 8) & 0xF;
            if (condition == 1) return new Line(2, 1, 1);
            if (condition == 0) return new Line(2, 0, 2);
            return words.HasBranched ? new Line(2, 0, 2, false, Varies.Branches) : new Line(3, 0, 3, false, Varies.Branches);
        }

        // First hexadecimal digits 8 and C: OR, AND, MUL.W, DIV.W, ABCD, SBCD, PACK, UNPK and EXG.
        private static Line LogicalAndMultiply(in Words words)
        {
            int opcode = words.Opcode;
            bool isAnd = opcode >> 12 == 0xC;
            bool toMemory = (opcode & 0x0100) != 0;
            if (words.Size == 3)
            {
                if (isAnd) return words.In(toMemory ? s_multiplySigned : s_multiplyUnsigned);
                return words.In(s_divideWord).With(isLocked: true);
            }
            if (!toMemory || !words.IsRegister) return words.In(s_add);

            bool inMemory = words.Source == AddressRegister;
            if (words.Size == 0) return inMemory ? new Line(3, 1, 3) : new Line(1, 0, 3);    // ABCD, SBCD
            if (isAnd) return inMemory && words.Size == 1 ? new Line(2, 1, 1) : new Line(1, 0, 1);               // EXG
            int execute = words.Size == 1 ? 3 : 4;                           // PACK, UNPK
            return inMemory ? new Line(3, 2, execute) : new Line(1, 0, execute);
        }

        // First hexadecimal digits 9 and D: SUB, SUBA, SUBX, ADD, ADDA and ADDX.
        private static Line AddAndSubtract(in Words words)
        {
            bool isAdd = words.Opcode >> 12 == 0xD;
            if (words.Size == 3) return words.In(isAdd ? s_addAddress : s_subtractAddress);
            bool isExtended = (words.Opcode & 0x0100) != 0 && words.IsRegister;
            if (!isExtended) return words.In(s_add);
            return words.Source == AddressRegister ? new Line(3, 1, 2) : new Line(1, 0, 1);  // ADDX, SUBX
        }

        // First hexadecimal digit B: CMP, CMPA, CMPM and EOR.
        private static Line CompareAndExclusiveOr(in Words words)
        {
            if (words.Size == 3) return words.In(s_compareAddress);
            if ((words.Opcode & 0x0100) == 0) return words.In(s_compare);
            return words.Source == AddressRegister ? new Line(3, 1, 2) : words.In(s_add);
        }

        // First hexadecimal digit E: shifts, rotates and bit fields.
        private static Line ShiftsAndBitFields(in Words words)
        {
            int opcode = words.Opcode;
            bool isLeft = (opcode & 0x0100) != 0;
            bool inMemory = words.Size == 3;
            if (inMemory && (opcode & 0x0800) != 0) return BitField(in words);
            int kind = inMemory ? (opcode >> 9) & 3 : (opcode >> 3) & 3;
            Entry[] table = kind switch
            {
                0 => isLeft ? s_arithmeticLeft : s_shiftRight,
                1 => s_shiftRight,                                           // LSL is in the table of LSR
                2 => s_rotateWithExtend,
                _ => s_rotate,
            };
            if (inMemory) return words.In(table);
            // The second number is for a count in a register.
            bool isCountInRegister = (opcode & 0x20) != 0;
            return isCountInRegister ? table[DataRegister].Second : table[DataRegister].First;
        }

        /// <summary>
        /// What a bit field instruction leaves when its offset or width comes from a register.
        /// </summary>
        internal const uint FieldFromRegister = 2;

        /// <summary>
        /// What a bit field instruction leaves when its field lies in two longs of memory.
        /// </summary>
        internal const uint FieldInTwoLongs = 4;

        private static Line BitField(in Words words)
        {
            Entry[] table;
            int calculate = 0;
            int execute = 2;
            switch ((words.Opcode >> 8) & 7)
            {
                case 0: table = s_testField; break;
                case 1:
                case 3: table = s_extractField; break;
                case 5: table = s_findFirstOne; break;
                case 7: (table, calculate, execute) = (s_insertField, 7, 7); break;
                default: (table, calculate, execute) = (s_changeField, 10, 9); break;
            }
            Line line = words.In(table, isSecond: words.IsRegister && (words.Detail & FieldFromRegister) != 0);
            if (!words.IsRegister && (words.Detail & FieldInTwoLongs) != 0) line = line.Plus(calculate, execute);
            return line.With(isLocked: true, Varies.Detail);
        }

        // ── First hexadecimal digit F ───────────────────────────────────

        /// <summary>
        /// What FMOVEM adds to its second word: the number of registers, from this bit on.
        /// </summary>
        internal const int FloatRegistersShift = 16;

        /// <summary>
        /// What FDBcc adds to its second word when the condition was false.
        /// </summary>
        internal const uint FloatConditionFalse = 0x10000;

        private static Line Coprocessor(in Words words)
        {
            int opcode = words.Opcode;
            switch ((opcode >> 8) & 0xF)
            {
                case 0x2: return FloatingPoint(in words);
                case 0x3:
                    // FSAVE leaves the bytes of its frame after the first long, FRESTORE too.
                    bool isSave = (opcode & 0x40) == 0;
                    bool isIdle = words.Detail == 0;
                    bool isShort = words.Detail < 0x60;
                    Entry[] frame = isSave
                        ? (isIdle ? s_floatSaveIdle : isShort ? s_floatSaveShort : s_floatSaveLong)
                        : (isIdle ? s_floatRestoreIdle : isShort ? s_floatRestoreShort : s_floatRestoreLong);
                    return words.In(frame).With(isLocked: false, Varies.Detail);
                case 0x4:
                {
                    // CINV and CPUSH (tables 10-3 and 10-4) with nothing to push; bits 4-3 are 1 for a line, 2 for a page.
                    bool isPush = (opcode & 0x20) != 0;
                    int scope = (opcode >> 3) & 3;
                    int clocks;
                    if (isPush) clocks = scope == 1 ? 6 : 267;
                    else clocks = scope == 2 ? 266 : 9;
                    return new Line(clocks, 0, clocks, true);
                }
                case 0x5:
                    if ((opcode & 0x40) != 0) return new Line(25, 11, 14, true);                                 // PTEST
                    return (opcode & 0x18) == 0x10 ? new Line(27, 1, 26, true) : new Line(11, 1, 10, true);      // PFLUSH
                case 0x6:
                    // MOVE16: (Ax)+,(Ay)+; xxx.L,(An); xxx.L,(An)+; and from a register to xxx.L.
                    if ((opcode & 0x20) != 0) return new Line(6, 1, 7, true);
                    return (opcode & 0x18) == 0x08 ? new Line(5, 0, 8, true) : new Line(4, 0, 7, true);
                default: return default;
            }
        }

        // The integer part of a floating point instruction (pages 10-29 to 10-32).
        private static Line FloatingPoint(in Words words)
        {
            int opcode = words.Opcode;
            uint second = words.Detail;
            if ((opcode & 0x80) != 0)
            {
                int clocks = words.HasBranched ? 7 : 6;                      // FBcc, and FNOP as one that does not branch
                return new Line(clocks, 0, clocks, false, Varies.Branches);
            }
            if ((opcode & 0x40) != 0)
            {
                if (words.Source == AddressRegister)
                {
                    bool isFalse = (second & FloatConditionFalse) != 0;      // FDBcc
                    return isFalse ? new Line(11, 1, 9, false, Varies.Detail) : new Line(9, 1, 7, false, Varies.Detail);
                }
                // FTRAPcc has the modes that cannot be written.
                bool isTrap = (opcode & 0x3F) >= 0x3A;
                return isTrap ? new Line(6, 1, 5) : words.In(s_floatSetOnCondition);
            }

            Line line;
            switch ((second >> 13) & 7)
            {
                case 0: line = new Line(2, 1, 2); break;                     // between two registers
                case 2: line = words.In(FloatSource((second >> 10) & 7)); break;
                case 3: line = words.In(FloatDestination((second >> 10) & 7)); break;
                case 4:
                case 5: line = words.In(s_floatControl); break;
                default:
                {
                    // FMOVEM: the table has one register; 3 clocks for each other, and 1 for a list in a register.
                    int registers = (int)(second >> FloatRegistersShift);
                    int more = 3 * Math.Max(registers - 1, 0) + ((second & 0x0800) != 0 ? 1 : 0);
                    line = words.In(s_floatMany).Plus(more, more);
                    break;
                }
            }
            return line.With(isLocked: false, Varies.Detail);
        }

        // The formats in bits 12-10: 0 long, 1 single, 2 extended, 3 packed, 4 word, 5 double, 6 byte. A packed number is
        // not in the tables of the 68040, which leaves it to the system; it takes the clocks of an extended one.
        private static Entry[] FloatSource(uint format)
        {
            return format switch
            {
                0 or 1 => s_floatFromSingle,                                 // the columns of long and single are the same
                4 or 6 => s_floatFromWord,
                5 => s_floatFromDouble,
                _ => s_floatFromExtended,
            };
        }

        private static Entry[] FloatDestination(uint format)
        {
            return format switch
            {
                1 or 5 => s_floatToSingle,
                2 or 3 or 7 => s_floatToExtended,
                _ => s_floatToInteger,
            };
        }
    }
}
