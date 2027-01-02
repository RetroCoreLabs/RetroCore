//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The clocks of the MC68030's instructions when they come from its instruction cache.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> Motorola, "MC68030 Enhanced 32-Bit Microprocessor User's Manual", third edition
    /// 1990, section 11. The numbers are the "I-Cache Case" column of the tables in 11.6 (pages 11-26 to
    /// 11-51) and 11.7 (page 11-60). Each table below names its page.</para>
    /// <para><b>Overlap.</b> The processor begins an instruction while the bus still finishes the last one.
    /// Each line of the tables has a head (clocks at the beginning that can overlap the end of the one
    /// before) and a tail (clocks at the end that the next one can overlap). The clocks of a stream are the
    /// sum of the lines less the smaller of each tail and the head after it (equations 11-1 and 11-2, page
    /// 11-11). The time of the effective address and the time of the operation are two such lines.</para>
    /// <para><b>What the tables assume</b> (page 11-24): two-clock bus cycles without wait states, operands
    /// aligned to long words, a 32-bit bus, the data cache off, no table search. Instructions that are not
    /// in the cache, memory that is slower, and hits in the data cache are not counted here.</para>
    /// <para><b>Not in the manual</b>, and taken from the nearest line that is: a division by zero, NBCD in
    /// memory, and every instruction for the floating point coprocessor (see <see cref="CoprocessorClocks"/>).
    /// </para>
    /// </remarks>
    internal static class Mc68030Clocks
    {
        /// <summary>
        /// One line of a table, or an instruction's lines put together.
        /// </summary>
        internal readonly struct Line
        {
            /// <summary>
            /// Clocks at the beginning that can overlap the tail before it.
            /// </summary>
            public readonly byte Head;

            /// <summary>
            /// Clocks at the end that the next head can overlap.
            /// </summary>
            public readonly byte Tail;

            /// <summary>
            /// All its clocks.
            /// </summary>
            public readonly ushort Clocks;

            /// <summary>
            /// How the line depends on more than the first word of the instruction.
            /// </summary>
            public readonly Varies Varies;

            /// <summary>
            /// For an effective address: its head goes on into the head of the operation ("X + op head",
            /// page 11-14).
            /// </summary>
            public readonly bool HeadGoesOn;

            /// <summary>
            /// Makes a line.
            /// </summary>
            /// <param name="head">The head.</param>
            /// <param name="tail">The tail.</param>
            /// <param name="clocks">The clocks.</param>
            /// <param name="varies">What it depends on.</param>
            /// <param name="headGoesOn">Whether the head includes the operation's.</param>
            public Line(int head, int tail, int clocks, Varies varies = Varies.No, bool headGoesOn = false)
            {
                Head = (byte)head;
                Tail = (byte)tail;
                Clocks = (ushort)clocks;
                Varies = varies;
                HeadGoesOn = headGoesOn;
            }

            /// <summary>
            /// The line of an effective address followed by the line of the operation.
            /// </summary>
            /// <param name="operation">The operation's line.</param>
            /// <returns>
            /// Both as one line.
            /// </returns>
            public Line Then(in Line operation)
            {
                int head = HeadGoesOn ? Head + operation.Head : Head;
                int clocks = Clocks + operation.Clocks - Math.Min(operation.Head, Tail);
                return new Line(head, operation.Tail, clocks, operation.Varies);
            }
        }

        /// <summary>
        /// What an instruction's clocks depend on, besides its first word.
        /// </summary>
        internal enum Varies : byte
        {
            /// <summary>Nothing: the line is right as it is.</summary>
            No,

            /// <summary>
            /// Whether it branches. The line is for one that does not; <see cref="BranchTaken"/> is the other.
            /// </summary>
            Branches,

            /// <summary>
            /// <see cref="CpuState.InstructionDetail"/>, which the instruction leaves: its second word, the
            /// number of registers it moved, the format of the stack frame, or a sign that the longer case of
            /// the table applies.
            /// </summary>
            Detail,
        }

        /// <summary>
        /// Clocks of an instruction for the floating point coprocessor, and of one of its frames saved or
        /// restored. The MC68030's manual does not give them; the MC68881/MC68882 User's Manual does, and has
        /// not been read. This is the number the Macintosh IIci had for every instruction until 28 December
        /// 2026.
        /// </summary>
        internal const int CoprocessorClocks = 4;

        /// <summary>
        /// Bcc that branches (page 11-48).
        /// </summary>
        internal static readonly Line BranchTaken = new Line(6, 0, 6);

        // A line for each of the 65,536 first words, with effective addresses in the brief format; built when
        // the first machine asks for these clocks.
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
                lines[opcode] = Find((ushort)opcode, 0, 0);
            }
            return lines;
        }

        // ── Exceptions (11.6.17 and 11.6.18, pages 11-50 and 11-51) ─────

        /// <summary>
        /// An interrupt whose frame goes on the interrupt stack only.
        /// </summary>
        internal const int Interrupt = 23;

        /// <summary>
        /// An interrupt taken on the master stack, which leaves a second frame on the interrupt stack.
        /// </summary>
        internal const int InterruptFromMasterStack = 33;

        /// <summary>
        /// A trace exception.
        /// </summary>
        internal const int Trace = 22;

        /// <summary>
        /// A bus error at the end of an instruction, with the short frame. An address error has the same frame.
        /// </summary>
        internal const int BusFault = 36;

        /// <summary>
        /// The clocks of the entry into an instruction's trap.
        /// </summary>
        /// <param name="vector">The trap.</param>
        /// <returns>
        /// The clocks.
        /// </returns>
        internal static int Trap(TrapVector vector)
        {
            switch (vector)
            {
                case TrapVector.ChkInstruction: return 28;
                case TrapVector.TrapVInstruction: return 22;
                // Not in the table; its stack frame is that of TRAPV (six words).
                case TrapVector.DivideByZero: return 22;
                default: return 18;
            }
        }

        // ── Effective addresses (11.6.1 to 11.6.5) ──────────────────────

        // The nine address modes with the columns below: Dn or An, (An), (An)+, -(An), (d16,An) or (d16,PC),
        // (xxx).W, (xxx).L, immediate, and the brief format (d8,An,Xn) or (d8,PC,Xn).
        private const int Register = 0;
        private const int Indirect = 1;
        private const int PostIncrement = 2;
        private const int PreDecrement = 3;
        private const int Displacement = 4;
        private const int AbsoluteShort = 5;
        private const int AbsoluteLong = 6;
        private const int Immediate = 7;
        private const int Brief = 8;

        // The rows of the full format (pages 11-27 and on), after the nine above. "B" is the base address: 0,
        // An, PC, Xn, An+Xn or PC+Xn; the rows with and without the index I have the same clocks.
        private const int FullD16 = 9;             // (d16,An) or (d16,PC)
        private const int FullD16Index = 10;       // (d16,An,Xn) or (d16,PC,Xn)
        private const int MemoryD16 = 11;          // ([d16,An]) and ([d16,An],Xn), and with PC
        private const int MemoryD16Outer16 = 12;   // ([d16,An],d16) and ([d16,An],Xn,d16)
        private const int MemoryD16Outer32 = 13;   // ([d16,An],d32) and ([d16,An],Xn,d32)
        private const int Base = 14;               // (B)
        private const int BaseD16 = 15;            // (d16,B)
        private const int BaseD32 = 16;            // (d32,B)
        private const int MemoryBase = 17;         // ([B]), then the same with d16 and d32 outside
        private const int MemoryBaseD16 = 20;      // ([d16,B]), and with d16 and d32 outside
        private const int MemoryBaseD32 = 23;      // ([d32,B]), and with d16 and d32 outside

        // Fetch effective address (11.6.1, pages 11-26 and 11-27). An immediate long takes 4: see Fetch.
        private static readonly Line[] s_fetch =
        {
            new(0, 0, 0, headGoesOn: true), new(1, 1, 3), new(0, 1, 3), new(2, 2, 4), new(2, 2, 4), new(2, 2, 4), new(1, 0, 4), new(2, 0, 2), new(4, 2, 6),
            new(2, 0, 6), new(4, 0, 6), new(2, 0, 10), new(2, 0, 12), new(2, 0, 12), new(4, 0, 6), new(4, 0, 8), new(4, 0, 12),
            new(4, 0, 10), new(4, 0, 12), new(4, 0, 12), new(4, 0, 12), new(4, 0, 14), new(4, 0, 14), new(4, 0, 16), new(4, 0, 18), new(4, 0, 18),
        };

        // Fetch immediate effective address (11.6.2, pages 11-28 to 11-30), for an immediate word (or the
        // second word of an instruction) and for an immediate long.
        private static readonly Line[] s_fetchImmediateWord =
        {
            new(2, 0, 2, headGoesOn: true), new(1, 1, 3), new(2, 1, 5), new(2, 2, 4), new(2, 0, 4), new(4, 2, 6), new(3, 0, 6), new(6, 0, 6, headGoesOn: true), new(6, 2, 8),
            new(4, 0, 8), new(6, 0, 8), new(4, 0, 12), new(4, 0, 14), new(4, 0, 14), new(6, 0, 8), new(6, 0, 10), new(10, 0, 14),
            new(6, 0, 12), new(6, 0, 14), new(6, 0, 14), new(6, 0, 14), new(6, 0, 16), new(6, 0, 16), new(6, 0, 18), new(6, 0, 20), new(6, 0, 20),
        };

        private static readonly Line[] s_fetchImmediateLong =
        {
            new(4, 0, 4, headGoesOn: true), new(1, 0, 4), new(4, 1, 7), new(2, 0, 4), new(4, 0, 6), new(6, 2, 8), new(5, 0, 8), default, new(8, 2, 10),
            new(6, 0, 10), new(8, 0, 10), new(6, 0, 14), new(6, 0, 16), new(6, 0, 16), new(8, 0, 10), new(8, 0, 12), new(12, 0, 16),
            new(8, 0, 14), new(8, 0, 16), new(8, 0, 16), new(8, 0, 16), new(8, 0, 18), new(8, 0, 18), new(8, 0, 20), new(8, 0, 22), new(8, 0, 22),
        };

        // Calculate effective address (11.6.3, pages 11-31 and 11-32).
        private static readonly Line[] s_calculate =
        {
            new(0, 0, 0, headGoesOn: true), new(2, 0, 2, headGoesOn: true), new(0, 0, 2), new(2, 0, 2, headGoesOn: true), new(2, 0, 2, headGoesOn: true), new(2, 0, 2, headGoesOn: true), new(4, 0, 4, headGoesOn: true), default, new(4, 0, 4, headGoesOn: true),
            new(2, 0, 6), new(6, 0, 6, headGoesOn: true), new(2, 0, 10), new(2, 0, 12), new(2, 0, 12), new(6, 0, 6, headGoesOn: true), new(4, 0, 8), new(4, 0, 12),
            new(4, 0, 10), new(4, 0, 12), new(4, 0, 12), new(4, 0, 12), new(4, 0, 14), new(4, 0, 14), new(4, 0, 16), new(4, 0, 18), new(4, 0, 18),
        };

        // Calculate immediate effective address (11.6.4, pages 11-33 to 11-35), for the second word of an
        // instruction. No instruction uses its lines for an immediate long.
        private static readonly Line[] s_calculateImmediate =
        {
            new(2, 0, 2, headGoesOn: true), new(2, 0, 2, headGoesOn: true), new(2, 0, 4), new(2, 0, 2, headGoesOn: true), new(4, 0, 4, headGoesOn: true), new(4, 0, 4, headGoesOn: true), new(6, 0, 6, headGoesOn: true), default, new(6, 0, 6, headGoesOn: true),
            new(4, 0, 8), new(8, 0, 8, headGoesOn: true), new(4, 0, 12), new(4, 0, 14), new(4, 0, 14), new(8, 0, 8, headGoesOn: true), new(6, 0, 10), new(6, 0, 14),
            new(6, 0, 12), new(6, 0, 14), new(6, 0, 14), new(6, 0, 14), new(6, 0, 16), new(6, 0, 16), new(6, 0, 18), new(6, 0, 20), new(6, 0, 20),
        };

        // Jump effective address (11.6.5, pages 11-35 and 11-36).
        private static readonly Line[] s_jump =
        {
            default, new(2, 0, 2, headGoesOn: true), default, default, new(4, 0, 4, headGoesOn: true), new(2, 0, 2, headGoesOn: true), new(2, 0, 2, headGoesOn: true), default, new(6, 0, 6, headGoesOn: true),
            new(2, 0, 6), new(6, 0, 6, headGoesOn: true), new(2, 0, 10), new(2, 0, 12), new(2, 0, 12), new(6, 0, 6, headGoesOn: true), new(4, 0, 8), new(4, 0, 12),
            new(4, 0, 10), new(4, 0, 12), new(4, 0, 12), new(4, 0, 12), new(4, 0, 14), new(4, 0, 14), new(4, 0, 16), new(4, 0, 18), new(4, 0, 18),
        };

        // MOVE and MOVEA by destination (11.6.6, pages 11-37 and 11-38). MOVE from a register to (An), (An)+,
        // -(An) and a register has lines of its own: see Move.
        private static readonly Line[] s_moveTo =
        {
            new(0, 0, 2), new(2, 0, 4), new(2, 0, 4), new(2, 0, 4), new(2, 0, 4), new(2, 0, 4), new(0, 0, 6), default, new(4, 0, 6),
            new(2, 0, 8), new(2, 0, 8), new(2, 0, 10), new(2, 0, 12), new(2, 0, 14), new(4, 0, 8), new(4, 0, 10), new(4, 0, 14),
            new(4, 0, 10), new(4, 0, 12), new(4, 0, 14), new(4, 0, 12), new(4, 0, 14), new(4, 0, 16), new(4, 0, 16), new(4, 0, 18), new(4, 0, 20),
        };

        // The row of an effective address in the tables above. A full-format address takes its row from its
        // extension word; 0 stands for the brief format, which bit 8 of a full one never is.
        private static int Row(int mode, int register, ushort extension)
        {
            if (IsIndexed(mode, register)) return (extension & 0x0100) != 0 ? FullRow(extension) : Brief;
            if (mode < 2) return Register;
            if (mode < 6) return mode - 1;
            return register switch
            {
                0 => AbsoluteShort,
                1 => AbsoluteLong,
                2 => Displacement,
                _ => Immediate,
            };
        }

        private static bool IsIndexed(int mode, int register) => mode == 6 || (mode == 7 && register == 3);

        // The full extension word (page 2-22): bit 7 suppresses the base register, bit 6 the index, bits 5-4
        // give the size of the base displacement, bits 2-0 the memory indirection, with bit 2 for an index
        // added after it and bits 1-0 for the size of the outer displacement.
        private static int FullRow(ushort extension)
        {
            bool hasBase = (extension & 0x0080) == 0;
            bool hasIndex = (extension & 0x0040) == 0;
            int displacement = (extension >> 4) & 3;
            int indirect = extension & 7;
            int outer = Math.Max((indirect & 3) - 1, 0);
            if (indirect == 0)
            {
                if (displacement == 2 && hasBase) return hasIndex ? FullD16Index : FullD16;
                return displacement == 3 ? BaseD32 : displacement == 2 ? BaseD16 : Base;
            }

            // An index added before the indirection is part of the base address B.
            bool indexInside = hasIndex && (indirect & 4) == 0;
            if (displacement == 2 && hasBase && !indexInside) return MemoryD16 + outer;
            return (displacement == 3 ? MemoryBaseD32 : displacement == 2 ? MemoryBaseD16 : MemoryBase) + outer;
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
        /// <returns>
        /// The line. An instruction the processor does not have gives a line of 0 clocks: it traps, and the
        /// trap has clocks of its own (<see cref="Trap"/>).
        /// </returns>
        internal static Line Find(ushort opcode, uint indexWords, uint detail)
        {
            var words = new Words(opcode, indexWords, detail);
            switch (opcode >> 12)
            {
                case 0x0: return BitsAndImmediates(in words);
                case 0x1:
                case 0x2:
                case 0x3: return Move(in words);
                case 0x4: return Miscellaneous(in words);
                case 0x5: return QuickAndConditions(in words);
                case 0x6: return Branch(in words);
                case 0x7: return new Line(2, 0, 2);                          // MOVEQ (page 11-42)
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

        // An instruction's first word taken apart, with what else its clocks depend on.
        private readonly struct Words
        {
            public readonly ushort Opcode;
            public readonly uint IndexWords;
            public readonly uint Detail;

            // The row of the effective address in bits 5-0.
            public readonly int Source;

            public Words(ushort opcode, uint indexWords, uint detail)
            {
                Opcode = opcode;
                IndexWords = indexWords;
                Detail = detail;
                // Only a MOVE has two addresses. With both indexed, the source's word came first.
                bool moves = opcode >> 12 is >= 1 and <= 3;
                bool two = moves && IsIndexed(DestinationMode, DestinationRegister);
                Source = Row((opcode >> 3) & 7, opcode & 7, two ? (ushort)(indexWords >> 16) : (ushort)indexWords);
            }

            // The row of a MOVE's destination, in bits 11-6 with the register first.
            public int Destination => Row(DestinationMode, DestinationRegister, (ushort)IndexWords);

            private int DestinationMode => (Opcode >> 6) & 7;

            private int DestinationRegister => (Opcode >> 9) & 7;

            public int Size => (Opcode >> 6) & 3;

            public bool IsRegister => Source == Register;
        }

        // The operation alone for a register, else the operation after the fetch of its operand (fea).
        private static Line Fetch(in Words words, Line register, Line memory, bool isLong = false)
        {
            if (words.IsRegister) return register;
            Line address = words.Source == Immediate && isLong ? new Line(4, 0, 4) : s_fetch[words.Source];
            return address.Then(in memory);
        }

        // The same after the calculation of its address (cea).
        private static Line Calculate(in Words words, Line register, Line memory)
        {
            return words.IsRegister ? register : s_calculate[words.Source].Then(in memory);
        }

        // The operation after the fetch of an immediate word or long and of the operand (fiea).
        private static Line FetchImmediate(in Words words, Line register, Line memory, bool isLong = false)
        {
            Line[] addresses = isLong ? s_fetchImmediateLong : s_fetchImmediateWord;
            return addresses[words.Source].Then(words.IsRegister ? register : memory);
        }

        /// <summary>
        /// Gives the line of an operation after the fetch of an immediate word and of the operand. CALLM of the 68020 has it
        /// so, which the 68030 does not have.
        /// </summary>
        /// <param name="opcode">The first word, with the address in its last six bits.</param>
        /// <param name="indexWords">The extension words of its address, as for <see cref="Find"/>.</param>
        /// <param name="operation">The line of the operation.</param>
        /// <returns>
        /// The line of both.
        /// </returns>
        internal static Line AfterImmediateWord(ushort opcode, uint indexWords, in Line operation)
        {
            return s_fetchImmediateWord[Row((opcode >> 3) & 7, opcode & 7, (ushort)indexWords)].Then(in operation);
        }

        // MOVE and MOVEA (11.6.6, pages 11-37 and 11-38).
        private static Line Move(in Words words)
        {
            if (words.IsRegister)
            {
                switch (words.Destination)
                {
                    case Register: return new Line(2, 0, 2);
                    case Indirect:
                    case PostIncrement: return new Line(0, 1, 3);
                    case PreDecrement: return new Line(0, 2, 4);
                }
            }
            Line to = s_moveTo[words.Destination];
            return Fetch(in words, to, to, isLong: words.Opcode >> 12 == 2);
        }

        // First hexadecimal digit 0: immediate operands (11.6.9, page 11-42), single bits (11.6.13, page
        // 11-46), MOVEP and MOVES (11.6.7, page 11-39), CAS, CAS2, CHK2 and CMP2, and the immediates to CCR
        // and SR (11.6.16, page 11-49).
        private static Line BitsAndImmediates(in Words words)
        {
            int opcode = words.Opcode;
            if ((opcode & 0x0138) == 0x0108)
            {
                // MOVEP: bit 7 for register to memory, bit 6 for a long.
                return new Line((opcode & 0x80) != 0 ? 4 : 2, 0, (opcode & 0x40) != 0 ? 14 : 10);
            }
            if ((opcode & 0x0100) != 0)
            {
                // A bit whose number is in a register: BTST, BCHG, BCLR, BSET.
                return words.Size == 0
                    ? Fetch(in words, new Line(4, 0, 4), new Line(0, 0, 4))
                    : Fetch(in words, new Line(6, 0, 6), new Line(0, 0, 6));
            }

            int operation = (opcode >> 9) & 7;
            if (operation == 4)
            {
                // A bit whose number is in the second word. In a register it has a complete line.
                if (words.IsRegister) return words.Size == 0 ? new Line(4, 0, 4) : new Line(6, 0, 6);
                return s_fetchImmediateWord[words.Source].Then(words.Size == 0 ? new Line(0, 0, 4) : new Line(0, 0, 6));
            }
            if (operation == 7)
            {
                // MOVES: bit 11 of its second word for register to memory. CAS.L and CAS2.L share the group.
                if (words.Size == 3) return CompareAndSwap(in words);
                bool toMemory = (words.Detail & 0x0800) != 0;
                return s_calculateImmediate[words.Source].Then(toMemory ? new Line(2, 1, 5, Varies.Detail) : new Line(3, 0, 7, Varies.Detail));
            }
            if (words.Size == 3)
            {
                if (operation == 5 || operation == 6) return CompareAndSwap(in words);
                // CHK2 has bit 11 of its second word set, CMP2 has it clear (18 and 20: pages 11-49 and 11-41).
                return s_fetchImmediateWord[words.Source].Then(new Line(2, 0, (words.Detail & 0x0800) != 0 ? 18 : 20, Varies.Detail));
            }
            if (words.Source == Immediate) return new Line(4, 0, 12);        // ANDI, EORI and ORI to CCR and SR

            bool isLong = words.Size == 2;
            return operation == 6
                ? FetchImmediate(in words, new Line(2, 0, 2), new Line(0, 0, 2), isLong)      // CMPI
                : FetchImmediate(in words, new Line(2, 0, 2), new Line(0, 1, 3), isLong);
        }

        // CAS and CAS2 (page 11-49). They leave a 1 when the operand was not the one compared with.
        private static Line CompareAndSwap(in Words words)
        {
            if (words.Source == Immediate) return new Line(2, 0, 24);        // CAS2, the maximum
            return s_calculateImmediate[words.Source].Then(new Line(1, 0, words.Detail != 0 ? 11 : 13, Varies.Detail));
        }

        // First hexadecimal digit 4: single operands (11.6.11, page 11-44), special moves (11.6.7, page 11-39)
        // and control instructions (11.6.16, page 11-49).
        private static Line Miscellaneous(in Words words)
        {
            int opcode = words.Opcode;
            bool inMemory = !words.IsRegister;
            if ((opcode & 0x01C0) == 0x01C0)
            {
                return inMemory ? s_calculate[words.Source].Then(new Line(2, 0, 2)) : new Line(4, 0, 4);      // LEA, EXTB
            }
            if ((opcode & 0x0100) != 0) return Fetch(in words, new Line(8, 0, 8), new Line(0, 0, 8), isLong: words.Size == 0);      // CHK

            switch ((opcode >> 8) & 0xF)
            {
                case 0x0:
                    // MOVE from SR, NEGX.
                    if (words.Size == 3) return Calculate(in words, new Line(2, 0, 4), new Line(2, 0, 4));
                    return Fetch(in words, new Line(2, 0, 2), new Line(0, 1, 3));
                case 0x2:
                    // MOVE from CCR, CLR.
                    if (words.Size == 3) return Calculate(in words, new Line(2, 0, 4), new Line(2, 0, 4));
                    return Calculate(in words, new Line(2, 0, 2), new Line(0, 1, 3));
                case 0x4:
                    // MOVE to CCR, NEG. The table's footnote gives MOVE EA,CCR the time to calculate the
                    // address, but nothing in either line reads the operand; as MOVE EA,SR, which has the time
                    // to fetch it, this takes the fetch.
                    if (words.Size == 3) return Fetch(in words, new Line(4, 0, 4), new Line(0, 0, 4));
                    return Fetch(in words, new Line(2, 0, 2), new Line(0, 1, 3));
                case 0x6:
                    // MOVE to SR, NOT.
                    if (words.Size == 3) return Fetch(in words, new Line(0, 0, 8), new Line(0, 0, 8));
                    return Fetch(in words, new Line(2, 0, 2), new Line(0, 1, 3));
                case 0x8: return Extend(in words);
                case 0xA:
                    // TAS, TST.
                    if (words.Size == 3) return Calculate(in words, new Line(4, 0, 4), new Line(3, 0, 12));
                    return Fetch(in words, new Line(0, 0, 2), new Line(0, 0, 2), isLong: words.Size == 2);
                case 0xC:
                    if (words.Size < 2)
                    {
                        // MULU.L and MULS.L (44), DIVU.L (78) and DIVS.L (90), page 11-41: the maximum. Bit
                        // 11 of the second word is set for the signed ones.
                        if (words.Size == 0) return s_fetchImmediateWord[words.Source].Then(new Line(2, 0, 44));
                        int divide = (words.Detail & 0x0800) != 0 ? 90 : 78;
                        return s_fetchImmediateWord[words.Source].Then(new Line(inMemory ? 0 : 6, 0, divide, Varies.Detail));
                    }
                    return MoveMultiple(in words, new Line(2, 0, 8 + 4 * (int)(words.Detail & 0xFF), Varies.Detail));
                case 0xE: return Control(in words);
                default: return default;
            }
        }

        // MOVEM (page 11-39) for n registers.
        private static Line MoveMultiple(in Words words, Line operation)
        {
            return s_calculateImmediate[words.Source].Then(in operation);
        }

        // 48xx: NBCD, SWAP, PEA, EXT, LINK.L, BKPT and MOVEM to memory.
        private static Line Extend(in Words words)
        {
            int opcode = words.Opcode;
            bool inMemory = !words.IsRegister;
            switch (words.Size)
            {
                case 0:
                    if ((opcode & 0x38) == 0x08) return new Line(2, 0, 6);   // LINK.L
                    // NBCD in memory is not in the table: the time of the register form and a write.
                    return Fetch(in words, new Line(0, 0, 6), new Line(0, 1, 7));
                case 1:
                    if ((opcode & 0x38) == 0x08) return new Line(1, 0, 9);   // BKPT
                    return inMemory ? s_calculate[words.Source].Then(new Line(0, 2, 4)) : new Line(4, 0, 4);       // PEA, SWAP
                default:
                    if (!inMemory) return new Line(4, 0, 4);                 // EXT
                    return MoveMultiple(in words, new Line(2, 0, 4 + 2 * (int)(words.Detail & 0xFF), Varies.Detail));
            }
        }

        // 4Exx (pages 11-39 and 11-49 to 11-51).
        private static Line Control(in Words words)
        {
            int opcode = words.Opcode;
            if (words.Size == 3) return s_jump[words.Source].Then(new Line(4, 0, 4));        // JMP
            if (words.Size == 2) return s_jump[words.Source].Then(new Line(0, 0, 4));        // JSR
            switch (opcode & 0xF8)
            {
                case 0x50: return new Line(0, 0, 4);                         // LINK.W
                case 0x58: return new Line(0, 0, 5);                         // UNLK
                case 0x60:
                case 0x68: return new Line(4, 0, 4);                         // MOVE USP
            }
            switch (opcode & 0xFF)
            {
                case 0x70: return new Line(0, 0, 518);                       // RESET
                case 0x71: return new Line(0, 0, 2);                         // NOP
                case 0x72: return new Line(0, 0, 8);                         // STOP
                case 0x73: return new Line(1, 0, ReturnFromException(words.Detail), Varies.Detail);
                case 0x74: return new Line(2, 0, 10);                        // RTD
                case 0x75: return new Line(1, 0, 9);                         // RTS
                case 0x76: return new Line(4, 0, 4);                         // TRAPV without a trap
                case 0x77: return new Line(1, 0, 12);                        // RTR
                case 0x7A: return new Line(6, 0, 6);                         // MOVEC from a control register
                case 0x7B:
                    // MOVEC to a control register: 12 for SFC, DFC and CACR (000h to 002h), 6 for the others.
                    return (words.Detail & 0xFFF) <= 2 ? new Line(4, 0, 12, Varies.Detail) : new Line(6, 0, 6, Varies.Detail);
                default: return default;
            }
        }

        // RTE by the format of the frame (11.6.18, page 11-51). The instruction leaves the format of the last
        // frame it took, and 16 more when a throwaway frame came before it.
        private static int ReturnFromException(uint detail)
        {
            int clocks = (detail & 0xF) switch
            {
                0x9 => 26,
                0xA => 36,
                0xB => 76,
                _ => 18,
            };
            return (detail & 0x10) != 0 ? clocks + 12 : clocks;
        }

        // First hexadecimal digit 5: ADDQ and SUBQ (page 11-42), Scc (page 11-44), DBcc (page 11-48) and TRAPcc
        // (page 11-50).
        private static Line QuickAndConditions(in Words words)
        {
            int opcode = words.Opcode;
            if (words.Size != 3) return Fetch(in words, new Line(2, 0, 2), new Line(0, 1, 3));
            switch (opcode & 0x3F)
            {
                case 0x3A: return new Line(6, 0, 6);                         // TRAPcc.W, no trap
                case 0x3B: return new Line(8, 0, 8);                         // TRAPcc.L
                case 0x3C: return new Line(4, 0, 4);                         // TRAPcc
            }
            // DBcc leaves a 1 when its counter has run out.
            if ((opcode & 0x38) == 0x08) return words.Detail != 0 ? new Line(10, 0, 10, Varies.Detail) : new Line(6, 0, 6, Varies.Detail);
            return Calculate(in words, new Line(4, 0, 4), new Line(0, 1, 5));
        }

        // BRA and Bcc (page 11-48; the table has no line for BRA, which is a branch that is taken) and BSR
        // (page 11-49).
        private static Line Branch(in Words words)
        {
            int condition = (words.Opcode >> 8) & 0xF;
            if (condition == 1) return new Line(2, 0, 6);
            int displacement = words.Opcode & 0xFF;
            bool isByte = displacement != 0 && displacement != 0xFF;
            // Bcc.W and Bcc.L take the same time either way.
            return condition != 0 && isByte ? new Line(4, 0, 4, Varies.Branches) : BranchTaken;
        }

        // First hexadecimal digits 8 and C: OR, AND, MUL.W, DIV.W (11.6.8, pages 11-40 and 11-41), ABCD, SBCD,
        // PACK and UNPK (11.6.10, page 11-43) and EXG (page 11-39).
        private static Line LogicalAndMultiply(in Words words)
        {
            int opcode = words.Opcode;
            bool isAnd = opcode >> 12 == 0xC;
            bool toMemory = (opcode & 0x0100) != 0;
            if (words.Size == 3)
            {
                // The maximum: MULU.W and MULS.W 28, DIVU.W 44, DIVS.W 56.
                if (isAnd) return Fetch(in words, new Line(2, 0, 28), new Line(2, 0, 28));
                int divide = toMemory ? 56 : 44;
                return Fetch(in words, new Line(2, 0, divide), new Line(0, 0, divide));
            }
            if (toMemory && words.IsRegister)
            {
                bool inMemory = (opcode & 8) != 0;
                if (words.Size == 0) return inMemory ? new Line(2, 1, 13) : new Line(0, 0, 4);       // ABCD, SBCD
                if (isAnd) return new Line(4, 0, 4);                         // EXG
                if (inMemory) return new Line(2, 1, 11);                     // PACK, UNPK
                return words.Size == 1 ? new Line(6, 0, 6) : new Line(8, 0, 8);
            }
            return toMemory
                ? Fetch(in words, default, new Line(0, 1, 3))
                : Fetch(in words, new Line(2, 0, 2), new Line(0, 0, 2), isLong: words.Size == 2);
        }

        // First hexadecimal digits 9 and D: ADD, ADDA, SUB, SUBA (page 11-40) and ADDX, SUBX (page 11-43).
        private static Line AddAndSubtract(in Words words)
        {
            int opcode = words.Opcode;
            bool toMemory = (opcode & 0x0100) != 0;
            if (words.Size == 3)
            {
                return toMemory
                    ? Fetch(in words, new Line(2, 0, 2), new Line(0, 0, 2), isLong: true)
                    : Fetch(in words, new Line(4, 0, 4), new Line(0, 0, 4));
            }
            if (toMemory && words.IsRegister) return (opcode & 8) != 0 ? new Line(2, 1, 9) : new Line(2, 0, 2);
            return toMemory
                ? Fetch(in words, default, new Line(0, 1, 3))
                : Fetch(in words, new Line(2, 0, 2), new Line(0, 0, 2), isLong: words.Size == 2);
        }

        // First hexadecimal digit B: CMP, CMPA, EOR (pages 11-40 and 11-41) and CMPM (page 11-43).
        private static Line CompareAndExclusiveOr(in Words words)
        {
            int opcode = words.Opcode;
            bool secondHalf = (opcode & 0x0100) != 0;
            if (words.Size == 3) return Fetch(in words, new Line(4, 0, 4), new Line(0, 0, 4), isLong: secondHalf);
            if (!secondHalf) return Fetch(in words, new Line(2, 0, 2), new Line(0, 0, 2), isLong: words.Size == 2);
            if ((opcode & 0x38) == 0x08) return new Line(0, 0, 8);
            return Fetch(in words, new Line(2, 0, 2), new Line(0, 1, 3));
        }

        // First hexadecimal digit E: shifts and rotates (11.6.12, page 11-45) and bit fields (11.6.14, page
        // 11-47).
        private static Line ShiftsAndBitFields(in Words words)
        {
            int opcode = words.Opcode;
            bool left = (opcode & 0x0100) != 0;
            if (words.Size == 3)
            {
                if ((opcode & 0x0800) != 0) return BitField(in words);
                int memoryClocks = ((opcode >> 9) & 3) switch
                {
                    0 => left ? 6 : 4,                                       // ASL, ASR
                    3 => 6,                                                  // ROL, ROR
                    _ => 4,                                                  // LSL, LSR, ROXL, ROXR
                };
                return s_fetch[words.Source].Then(new Line(0, 0, memoryClocks));
            }

            bool countInRegister = (opcode & 0x20) != 0;
            // LSL, LSR and ASR leave a 1 or more when the count is greater than the size of the operand.
            bool isLong = words.Detail != 0;
            switch ((opcode >> 3) & 3)
            {
                case 0:
                    if (left) return countInRegister ? new Line(4, 0, 8) : new Line(2, 0, 6);
                    if (!countInRegister) return new Line(4, 0, 4);
                    return isLong ? new Line(10, 0, 10, Varies.Detail) : new Line(6, 0, 6, Varies.Detail);
                case 1:
                    if (!countInRegister) return new Line(4, 0, 4);
                    return isLong ? new Line(8, 0, 8, Varies.Detail) : new Line(6, 0, 6, Varies.Detail);
                case 2: return new Line(10, 0, 12);
                default: return countInRegister ? new Line(6, 0, 8) : new Line(4, 0, 6);
            }
        }

        // The bit field instructions leave a 1 when the field spans five bytes of memory.
        private static Line BitField(in Words words)
        {
            int inRegister;
            int inMemory;
            int fiveBytes;
            switch ((words.Opcode >> 8) & 7)
            {
                case 0: (inRegister, inMemory, fiveBytes) = (8, 10, 14); break;       // BFTST
                case 1:                                                               // BFEXTU
                case 3: (inRegister, inMemory, fiveBytes) = (10, 12, 18); break;      // BFEXTS
                case 5: (inRegister, inMemory, fiveBytes) = (20, 22, 28); break;      // BFFFO
                case 7: (inRegister, inMemory, fiveBytes) = (12, 12, 18); break;      // BFINS
                default: (inRegister, inMemory, fiveBytes) = (14, 14, 22); break;     // BFCHG, BFCLR, BFSET
            }
            if (words.IsRegister) return new Line(inRegister, 0, inRegister);
            return s_calculateImmediate[words.Source].Then(new Line(6, 0, (words.Detail & 1) != 0 ? fiveBytes : inMemory, Varies.Detail));
        }

        // First hexadecimal digit F: the memory management unit (11.7.2, page 11-60), told apart by the second
        // word, and the floating point coprocessor.
        private static Line Coprocessor(in Words words)
        {
            if ((words.Opcode & 0x0E00) != 0) return new Line(0, 0, CoprocessorClocks);
            // The time of the effective address is the calculation's; 11.7.1 has the few that differ, in the
            // full format.
            int second = (int)words.Detail;
            Line operation;
            if ((second & 0xE000) == 0x8000) operation = new Line(0, 0, 88, Varies.Detail);        // PTEST, six levels: the maximum
            else if ((second & 0xFDE0) == 0x2000) operation = new Line(0, 0, (second & 0x18) != 0 ? 8 : 12, Varies.Detail);       // PLOAD
            else if (second == 0x2400) return new Line(0, 0, 12, Varies.Detail);                   // PFLUSHA
            else if ((second & 0xE000) == 0x2000)
            {
                operation = new Line(0, 0, (second & 0x18) != 0 ? 16 : 20, Varies.Detail);          // PFLUSH
                if ((second & 0x0800) == 0) return operation;                                      // without an address
            }
            else operation = MoveMmuRegister(second);
            return s_calculate[words.Source].Then(in operation);
        }

        /// <summary>
        /// What PMOVE to TC adds to its second word when translation is on after it.
        /// </summary>
        internal const int TranslationOn = 0x10000;

        // PMOVE: bits 14-10 of the second word name the register, bit 9 is set for a move from it.
        private static Line MoveMmuRegister(int second)
        {
            bool from = (second & 0x0200) != 0;
            switch ((second >> 10) & 0x1F)
            {
                case 0x02:
                case 0x03: return new Line(0, 0, from ? 8 : 12, Varies.Detail);                    // TT0, TT1
                case 0x10: return from ? new Line(2, 0, 4, Varies.Detail) : new Line(0, 0, (second & TranslationOn) != 0 ? 38 : 14, Varies.Detail);      // TC
                case 0x18: return from ? new Line(2, 0, 4, Varies.Detail) : new Line(0, 0, 6, Varies.Detail);       // MMUSR
                default: return new Line(0, 0, from ? 4 : 12, Varies.Detail);                      // CRP, SRP
            }
        }
    }
}
