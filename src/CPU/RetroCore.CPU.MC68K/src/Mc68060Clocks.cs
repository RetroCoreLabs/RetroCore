//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The clocks of the MC68060's instructions, and what decides whether two of them run at the same time.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> Motorola, "M68060 User's Manual", section 10, "Instruction Execution Timing",
    /// https://www.nxp.com/docs/en/data-sheet/MC68060UM.pdf: tables 10-2 to 10-4 for the classes and 10-5 to 10-26 for
    /// the clocks. How they are put together is in <see cref="Mc68060Pipeline"/>.</para>
    /// <para><b>What the tables assume</b> (section 10.2): every access is a hit in the caches, aligned operands, and nothing
    /// to wait for. Bus cycles are counted beside the tables.</para>
    /// <para><b>Worked out from the tables</b></para>
    ///  - CPUSH: its times are for a cache full of changed lines, and every line is ten clocks of them (5,394 clocks for
    ///    512 lines). The lines are bus cycles here, so they are taken out.
    ///  - TAS and CAS always go to the bus, with one read and one write. Those four clocks are in their times, and are taken
    ///    out because they are counted as bus cycles.
    ///  - MOVE16: 11 clocks when its line is in the cache, of which five are the bus cycles of the line it writes.
    /// <para><b>Not counted</b></para>
    ///  - The one or two clocks more for an operand that is not aligned.
    ///  - Word divides take "at most" 22 clocks; they always do here.
    /// </remarks>
    internal static class Mc68060Clocks
    {
        /// <summary>
        /// No register.
        /// </summary>
        internal const byte None = 0xFF;

        /// <summary>
        /// What is special about an instruction.
        /// </summary>
        [Flags]
        internal enum Traits : ushort
        {
            /// <summary>
            /// Nothing.
            /// </summary>
            No = 0,

            /// <summary>
            /// It may run beside the one before it ("pOEP | sOEP").
            /// </summary>
            MayBeSecond = 1,

            /// <summary>
            /// The next one may run beside it (every class but "pOEP-only").
            /// </summary>
            AllowsSecond = 2,

            /// <summary>
            /// It reads or writes an operand in memory.
            /// </summary>
            UsesMemory = 4,

            /// <summary>
            /// MOVE.L to a register: an instruction beside it gets the value at once (section 10.1.6).
            /// </summary>
            LoadsLong = 8,

            /// <summary>
            /// MOVE.L of a data register to memory: it gets the result of the one beside it.
            /// </summary>
            StoresLong = 0x10,

            /// <summary>
            /// Its result is 32 bits wide.
            /// </summary>
            IsLong = 0x20,

            /// <summary>
            /// Its result can be used for an address at once (section 10.2, assumption 3).
            /// </summary>
            ResultIsEarly = 0x40,

            /// <summary>
            /// An address register loaded from memory: one clock until it can be used for an address.
            /// </summary>
            LoadsAddress = 0x80,

            /// <summary>
            /// It has an address with an index, whose word says more.
            /// </summary>
            HasIndex = 0x100,

            /// <summary>
            /// A branch: its clocks come from the branch cache.
            /// </summary>
            Branches = 0x200,

            /// <summary>
            /// Its clocks depend on <see cref="CpuState.InstructionDetail"/>.
            /// </summary>
            Varies = 0x400,

            /// <summary>
            /// It uses the floating point unit.
            /// </summary>
            IsFloatingPoint = 0x800,
        }

        /// <summary>
        /// One instruction.
        /// </summary>
        internal struct Line
        {
            /// <summary>
            /// Its clocks.
            /// </summary>
            public ushort Clocks;

            /// <summary>
            /// What is special about it.
            /// </summary>
            public Traits Traits;

            /// <summary>
            /// The address registers its addresses start from (8 to 15), or <see cref="None"/>. Only a MOVE has the second.
            /// </summary>
            public byte Base;

            /// <summary>
            /// The base of a MOVE's destination.
            /// </summary>
            public byte SecondBase;

            /// <summary>
            /// The registers it calculates with.
            /// </summary>
            public byte First;

            /// <summary>
            /// The other of them.
            /// </summary>
            public byte Second;

            /// <summary>
            /// The register its result goes to.
            /// </summary>
            public byte Result;

            /// <summary>
            /// The address register that (An)+ or -(An) changes.
            /// </summary>
            public byte Stepped;

            /// <summary>
            /// Makes a line of an instruction that runs alone.
            /// </summary>
            /// <param name="clocks">
            /// Its clocks.
            /// </param>
            /// <param name="traits">
            /// What is special about it.
            /// </param>
            public Line(int clocks, Traits traits = Traits.No)
            {
                Clocks = (ushort)clocks;
                Traits = traits;
                Base = None;
                SecondBase = None;
                First = None;
                Second = None;
                Result = None;
                Stepped = None;
            }
        }

        // The two bus cycles of TAS and CAS.
        private const int LockedCycles = 4;
        private const Traits Standard = Traits.MayBeSecond | Traits.AllowsSecond;

        // One line for each first word, with brief addresses; built when the first 68060 asks.
        private static readonly Lazy<Line[]> s_lines = new Lazy<Line[]>(BuildLines);

        /// <summary>
        /// Gets the line of every first word. What the other words change is added by <see cref="Find"/> and
        /// <see cref="ForIndex"/>.
        /// </summary>
        internal static Line[] Lines => s_lines.Value;

        private static Line[] BuildLines()
        {
            var lines = new Line[0x10000];
            for (int opcode = 0; opcode < lines.Length; opcode++) lines[opcode] = Find((ushort)opcode, 0);
            return lines;
        }

        /// <summary>
        /// The clocks of an exception (table 10-26).
        /// </summary>
        /// <param name="vector">
        /// Its vector.
        /// </param>
        /// <returns>
        /// The clocks.
        /// </returns>
        internal static int Exception(TrapVector vector)
        {
            const int FormatError = 14;
            const int FirstInterrupt = 24;
            const int LastInterrupt = 31;
            switch ((int)vector)
            {
                case (int)TrapVector.DivideByZero:
                case (int)TrapVector.ChkInstruction: return 20;
                case FormatError:
                case >= FirstInterrupt and <= LastInterrupt: return 23;
                default: return 19;
            }
        }

        /// <summary>
        /// The clocks that one address with an index takes more (table 10-5).
        /// </summary>
        /// <param name="extension">
        /// Its index word.
        /// </param>
        /// <returns>
        /// The clocks.
        /// </returns>
        internal static int ForIndex(uint extension)
        {
            if ((extension & 0x0100) == 0) return 0;                          // brief
            return (extension & 7) == 0 ? 1 : 3;                             // full, memory indirect
        }

        // ── Addresses ───────────────────────────────────────────────────

        private static byte Address(int register) => (byte)(8 + register);

        private static bool IsMemory(int mode, int register) => mode >= 2 && !(mode == 7 && register == 4);

        // The modes for which several tables have a clock less: all in memory but those with an index and the absolute ones.
        private static bool IsSimple(int mode, int register) => mode <= 5 || (mode == 7 && register == 2);

        // (An), (An)+ and -(An), for which an immediate operand takes no clock more, because the address has no words.
        private static bool IsWithoutWords(int mode) => mode <= 4;

        // Adds what an effective address needs.
        private static void UseAddress(ref Line line, int mode, int register)
        {
            if (!IsMemory(mode, register)) return;
            line.Traits |= Traits.UsesMemory;
            CalculateAddress(ref line, mode, register);
        }

        // The same for an instruction that only calculates it.
        private static void CalculateAddress(ref Line line, int mode, int register)
        {
            if (mode is >= 2 and <= 6) line.Base = Address(register);
            if (mode is 3 or 4) line.Stepped = Address(register);
            if (mode == 6 || (mode == 7 && register == 3)) line.Traits |= Traits.HasIndex;
            // Test 3: no address that counts from the PC beside another instruction.
            if (mode == 7 && register is 2 or 3) line.Traits &= ~Traits.MayBeSecond;
        }

        // The register of an effective address, or None for memory.
        private static byte RegisterOf(int mode, int register) => mode <= 1 ? (byte)((mode * 8) + register) : None;

        // ── Instructions ────────────────────────────────────────────────

        /// <summary>
        /// Finds an instruction.
        /// </summary>
        /// <param name="opcode">
        /// Its first word.
        /// </param>
        /// <param name="detail">
        /// What it left in <see cref="CpuState.InstructionDetail"/>.
        /// </param>
        /// <returns>
        /// Its line, without the clocks of <see cref="ForIndex"/>.
        /// </returns>
        internal static Line Find(ushort opcode, uint detail)
        {
            switch (opcode >> 12)
            {
                case 0x0: return BitsAndImmediates(opcode, detail);
                case 0x1:
                case 0x2:
                case 0x3: return Move(opcode);
                case 0x4: return Miscellaneous(opcode, detail);
                case 0x5: return QuickAndConditions(opcode);
                case 0x6: return new Line(1, Traits.Branches);
                case 0x7:
                {
                    Line line = new Line(1, Standard | Traits.LoadsLong | Traits.IsLong | Traits.ResultIsEarly);
                    line.Result = (byte)((opcode >> 9) & 7);
                    return line;
                }
                case 0x8:
                case 0x9:
                case 0xB:
                case 0xC:
                case 0xD: return Arithmetic(opcode, detail);
                case 0xE: return ShiftsAndBitFields(opcode, detail);
                case 0xF: return Coprocessor(opcode, detail);
                default: return new Line(1);
            }
        }

        // An operand and a register or memory: the standard instructions of table 10-9 and those of one operand.
        private static Line OnAddress(int opcode, int clocks, Traits traits)
        {
            int mode = (opcode >> 3) & 7;
            int register = opcode & 7;
            Line line = new Line(clocks, traits);
            line.First = RegisterOf(mode, register);
            UseAddress(ref line, mode, register);
            return line;
        }

        // An instruction whose result goes back to its operand.
        private static Line ChangesOperand(int opcode, int clocks, Traits traits)
        {
            Line line = OnAddress(opcode, clocks, traits);
            line.Result = line.First;
            if (((opcode >> 6) & 3) == 2) line.Traits |= Traits.IsLong;
            return line;
        }

        // An operation with a constant (tables 10-10 and 10-15): in memory one clock more when the address has words too.
        private static Line WithConstant(int opcode, bool isStandard)
        {
            int mode = (opcode >> 3) & 7;
            bool isShort = IsWithoutWords(mode);
            Traits traits = isStandard && isShort ? Standard : Traits.AllowsSecond;
            return ChangesOperand(opcode, isShort ? 1 : 2, traits);
        }

        // First hexadecimal digit 0.
        private static Line BitsAndImmediates(int opcode, uint detail)
        {
            int mode = (opcode >> 3) & 7;
            int register = opcode & 7;
            int size = (opcode >> 6) & 3;
            int operation = (opcode >> 9) & 7;
            if ((opcode & 0x0100) != 0)
            {
                // A bit by a register (table 10-14). MOVEP is not in the 68060.
                Line line = ChangesOperand(opcode, 1, Traits.No);
                line.Second = (byte)operation;
                line.Traits &= ~Traits.IsLong;
                if (size == 0) line.Result = None;                           // BTST
                return line;
            }
            if (operation == 4)
            {
                Line line = WithConstant(opcode, isStandard: false);
                if (size == 0) line.Result = None;
                return line;
            }
            bool isPlain = IsSimple(mode, register);
            if (size == 3)
            {
                // CAS: 19, and "1 + effective address calculation time" for the addresses that are not simple.
                return OnAddress(opcode, (isPlain ? 19 : 20) - LockedCycles, Traits.No);
            }
            if (operation == 7)
            {
                // MOVES (table 10-23). Bit 11 of its second word is set for register to memory, bits 15-12 are the register.
                Line line = OnAddress(opcode, isPlain ? 1 : 2, Traits.Varies);
                if ((detail & 0x0800) == 0) line.Result = (byte)((detail >> 12) & 0xF);
                return line;
            }
            if (mode == 7 && register == 4)
            {
                // To CCR (table 10-24) and to SR (table 10-22), where ORI is quicker than the others.
                if (size == 0) return new Line(1);
                return new Line(operation == 0 ? 5 : 12);
            }
            Line constant = WithConstant(opcode, isStandard: true);
            if (operation == 6) constant.Result = None;                       // CMPI
            return constant;
        }

        // MOVE and MOVEA (tables 10-6 and 10-7).
        private static Line Move(int opcode)
        {
            int mode = (opcode >> 3) & 7;
            int register = opcode & 7;
            int toMode = (opcode >> 6) & 7;
            int toRegister = (opcode >> 9) & 7;
            bool isLong = opcode >> 12 == 2;
            bool isConstant = mode == 7 && register == 4;
            bool fromMemory = IsMemory(mode, register);

            if (toMode <= 1)
            {
                Line load = OnAddress(opcode, 1, Standard);
                load.Result = RegisterOf(toMode, toRegister);
                if (isLong) load.Traits |= Traits.IsLong | Traits.LoadsLong;
                if (isLong && isConstant) load.Traits |= Traits.ResultIsEarly;
                if (isLong && fromMemory && toMode == 1) load.Traits |= Traits.LoadsAddress;
                return load;
            }

            if (!fromMemory && !isConstant)
            {
                Line store = new Line(1, Standard);
                store.First = RegisterOf(mode, register);
                UseAddress(ref store, toMode, toRegister);
                if (isLong && mode == 0) store.Traits |= Traits.StoresLong;
                return store;
            }

            // Two operations: read and write, or a constant and an address that both have words.
            Line line = new Line(fromMemory || !IsWithoutWords(toMode) ? 2 : 1, Traits.AllowsSecond);
            UseAddress(ref line, toMode, toRegister);
            line.SecondBase = line.Base;
            byte stepped = line.Stepped;
            line.Base = None;
            UseAddress(ref line, mode, register);
            // Both addresses can step; the one of the destination is the one that is most often used next.
            if (stepped != None) line.Stepped = stepped;
            return line;
        }

        // First hexadecimal digit 4.
        private static Line Miscellaneous(int opcode, uint detail)
        {
            int mode = (opcode >> 3) & 7;
            int register = opcode & 7;
            int size = (opcode >> 6) & 3;
            if ((opcode & 0x01C0) == 0x01C0)
            {
                if (mode == 0) return ChangesRegister(opcode);               // EXTB
                Line lea = new Line(1, Standard | Traits.IsLong | Traits.ResultIsEarly);
                CalculateAddress(ref lea, mode, register);
                lea.Result = Address((opcode >> 9) & 7);
                return lea;
            }
            if ((opcode & 0x0100) != 0) return OnAddress(opcode, 2, Traits.No);                                  // CHK

            switch ((opcode >> 8) & 0xF)
            {
                case 0x0: return ChangesOperand(opcode, 1, Traits.No);       // NEGX, MOVE from SR
                case 0x2:
                {
                    if (size == 3) return ChangesOperand(opcode, 1, Traits.No);                                  // MOVE from CCR
                    Line clear = ChangesOperand(opcode, 1, Standard);
                    clear.First = None;
                    if (size == 2) clear.Traits |= Traits.ResultIsEarly;
                    return clear;
                }
                case 0x4:
                    return size == 3 ? OnAddress(opcode, 1, Standard) : ChangesOperand(opcode, 1, Standard);     // to CCR, NEG
                case 0x6:
                    return size == 3 ? OnAddress(opcode, 12, Traits.No) : ChangesOperand(opcode, 1, Standard);   // to SR, NOT
                case 0x8:
                    if (size == 0) return mode == 1 ? Link(register) : ChangesOperand(opcode, 1, Traits.No);     // NBCD
                    if (size == 1)
                    {
                        if (mode == 0) return Alone(ChangesRegister(opcode));                                    // SWAP
                        return mode == 1 ? new Line(1) : PushAddress(mode, register);                            // BKPT
                    }
                    return mode == 0 ? ChangesRegister(opcode) : MoveMultiple(opcode, detail);                   // EXT
                case 0xA:
                    if (size != 3) return OnAddress(opcode, 1, Standard);    // TST
                    if (opcode is 0x4AFA or 0x4AFB or 0x4AFC) return new Line(1);
                    return ChangesOperand(opcode, mode == 0 ? 1 : 17 - LockedCycles, Traits.No);                                // TAS
                case 0xC:
                    if (size >= 2) return MoveMultiple(opcode, detail);
                    return LongArithmetic(opcode, size == 0 ? 2 : 38, detail);
                case 0xE: return Control(opcode, detail);
                default: return new Line(1);
            }
        }

        private static Line Alone(Line line)
        {
            line.Traits &= ~Standard;
            return line;
        }

        // EXT, EXTB and SWAP.
        private static Line ChangesRegister(int opcode)
        {
            Line line = new Line(1, Standard);
            line.First = (byte)(opcode & 7);
            line.Result = line.First;
            bool isWord = (opcode & 0xFFF8) == 0x4880;
            if (!isWord) line.Traits |= Traits.IsLong;
            return line;
        }

        private static Line Link(int register)
        {
            Line line = new Line(2, Traits.AllowsSecond | Traits.UsesMemory | Traits.IsLong);
            line.First = Address(register);
            line.Result = Address(register);
            line.Base = Address(7);
            line.Stepped = Address(7);
            return line;
        }

        // PEA (table 10-20).
        private static Line PushAddress(int mode, int register)
        {
            bool isQuick = mode == 2 || (mode == 7 && register != 3);
            Line line = new Line(isQuick ? 1 : 2, Traits.UsesMemory);
            CalculateAddress(ref line, mode, register);
            line.SecondBase = Address(7);
            line.Stepped = Address(7);
            return line;
        }

        // MOVEM: a clock for each register, and one for an address that is not simple. Bits 7-0 of the detail are the number.
        private static Line MoveMultiple(int opcode, uint detail)
        {
            int mode = (opcode >> 3) & 7;
            int registers = Math.Max((int)(detail & 0xFF), 1);
            return OnAddress(opcode, registers + (IsSimple(mode, opcode & 7) ? 0 : 1), Traits.Varies);
        }

        // MULS.L, MULU.L and the long divides. Bits 14-12 of the second word are the register; a divide can have another for
        // the remainder in bits 2-0.
        private static Line LongArithmetic(int opcode, int clocks, uint detail)
        {
            int mode = (opcode >> 3) & 7;
            bool isPlain = IsSimple(mode, opcode & 7);
            Line line = OnAddress(opcode, clocks + (isPlain ? 0 : 1), Traits.Varies | Traits.IsLong);
            line.Result = (byte)((detail >> 12) & 7);
            line.Second = line.Result;
            return line;
        }

        // 4Exx (tables 10-18, 10-19 and 10-24).
        private static Line Control(int opcode, uint detail)
        {
            int mode = (opcode >> 3) & 7;
            int register = opcode & 7;
            if (((opcode >> 6) & 3) >= 2)
            {
                // JMP and JSR. Only those to a fixed address are in the branch cache.
                bool isFixed = mode == 7 && register <= 2;
                Line jump = new Line(isFixed ? 1 : 5, isFixed ? Traits.Branches : Traits.No);
                CalculateAddress(ref jump, mode, register);
                return jump;
            }
            switch (opcode & 0xF8)
            {
                case 0x50: return Link(register);
                case 0x58:
                {
                    Line unlink = new Line(1, Traits.UsesMemory | Traits.IsLong | Traits.LoadsAddress);
                    unlink.Base = Address(register);
                    unlink.Result = Address(register);
                    return unlink;
                }
                case 0x60: return new Line(2);                               // MOVE An,USP
                case 0x68:
                {
                    Line read = new Line(1, Traits.IsLong);
                    read.Result = Address(register);
                    return read;
                }
            }
            switch (opcode & 0xFF)
            {
                case 0x70: return new Line(520);                             // RESET
                case 0x71: return new Line(9);                               // NOP
                case 0x72: return new Line(8);                               // STOP
                case 0x73: return new Line(17);                              // RTE
                case 0x74: return new Line(7);                               // RTD
                case 0x75: return new Line(7);                               // RTS
                case 0x76: return new Line(1);                               // TRAPV without a trap
                case 0x77: return new Line(8);                               // RTR
                case 0x7A:
                case 0x7B:
                {
                    // MOVEC: bits 11-0 of the second word are the control register. SFC, DFC, USP, VBR and PCR are quicker.
                    bool isQuick = (detail & 0xFFF) is 0x000 or 0x001 or 0x800 or 0x801 or 0x808;
                    bool isWrite = (opcode & 1) != 0;
                    Line line = new Line((isQuick ? 11 : 14) + (isWrite ? 1 : 0), Traits.Varies);
                    if (!isWrite) line.Result = (byte)((detail >> 12) & 0xF);
                    return line;
                }
                default: return new Line(1);
            }
        }

        // First hexadecimal digit 5.
        private static Line QuickAndConditions(int opcode)
        {
            if (((opcode >> 6) & 3) != 3) return ChangesOperand(opcode, 1, Standard);                            // ADDQ, SUBQ
            if ((opcode & 0x38) == 0x08)
            {
                Line loop = new Line(1, Traits.Branches);                    // DBcc
                loop.First = (byte)(opcode & 7);
                loop.Result = loop.First;
                return loop;
            }
            if ((opcode & 0x3F) is >= 0x3A and <= 0x3C)
            {
                bool isNever = ((opcode >> 8) & 0xF) == 1;
                return new Line(1, isNever ? Standard : Traits.No);          // TRAPF, TRAPcc
            }
            Line line = ChangesOperand(opcode, 1, Traits.AllowsSecond);      // Scc
            line.First = None;
            return line;
        }

        // First hexadecimal digits 8, 9, B, C and D: an operand and a register.
        private static Line Arithmetic(int opcode, uint detail)
        {
            int group = opcode >> 12;
            int mode = (opcode >> 3) & 7;
            int register = opcode & 7;
            int size = (opcode >> 6) & 3;
            byte other = (byte)((opcode >> 9) & 7);
            bool isLeft = (opcode & 0x0100) != 0;
            bool isMultiplyOrDivide = group is 0x8 or 0xC;

            if (size == 3)
            {
                if (isMultiplyOrDivide)
                {
                    Line slow = OnAddress(opcode, group == 0xC ? 2 : 22, Traits.IsLong);
                    slow.Second = other;
                    slow.Result = other;
                    return slow;
                }
                // ADDA, SUBA and CMPA: one clock more when the address steps the same register.
                byte address = Address(other);
                bool isSame = mode is 3 or 4 && other == register;
                Line line = OnAddress(opcode, isSame ? 2 : 1, Standard | Traits.IsLong);
                line.Second = address;
                if (group != 0xB) line.Result = address;
                return line;
            }

            if (isLeft && mode <= 1)
            {
                if (group == 0xB)
                {
                    if (mode == 0) return ToOperand(opcode, other);          // EOR Dn,Dn
                    return TwoInMemory(register, other, 2, Traits.AllowsSecond);                                 // CMPM
                }
                if (group == 0xC && size != 0)
                {
                    Line exchange = new Line(1, Traits.IsLong);              // EXG
                    exchange.First = (byte)((mode == 1 ? 8 : 0) + register);
                    exchange.Second = (byte)((opcode & 0xF8) == 0x48 ? 8 + other : other);
                    exchange.Result = exchange.First;
                    return exchange;
                }
                // ABCD, SBCD, PACK, UNPK, ADDX and SUBX (tables 10-21 and 10-24).
                bool isPack = group == 0x8 && size != 0;
                if (mode == 1) return TwoInMemory(register, other, 2, Traits.No);
                Line digits = new Line(isPack ? 2 : 1);
                digits.First = (byte)register;
                digits.Second = other;
                digits.Result = other;
                if (size == 2 && !isPack) digits.Traits |= Traits.IsLong;
                return digits;
            }

            if (isLeft) return ToOperand(opcode, other);
            Line standard = OnAddress(opcode, 1, Standard);
            standard.Second = other;
            if (group != 0xB) standard.Result = other;
            if (size == 2) standard.Traits |= Traits.IsLong;
            return standard;
        }

        private static Line ToOperand(int opcode, byte source)
        {
            Line line = ChangesOperand(opcode, 1, Standard);
            line.Second = source;
            return line;
        }

        private static Line TwoInMemory(int from, int to, int clocks, Traits traits)
        {
            Line line = new Line(clocks, traits | Traits.UsesMemory);
            line.Base = Address(from);
            line.SecondBase = Address(to);
            line.Stepped = Address(to);
            return line;
        }

        // First hexadecimal digit E.
        private static Line ShiftsAndBitFields(int opcode, uint detail)
        {
            bool inMemory = ((opcode >> 6) & 3) == 3;
            if (inMemory && (opcode & 0x0800) != 0) return BitField(opcode, detail);
            int kind = inMemory ? (opcode >> 9) & 3 : (opcode >> 3) & 3;
            bool isWithExtend = kind == 2;
            Traits traits = isWithExtend ? Traits.No : Standard;
            if (inMemory) return OnAddress(opcode, 1, traits);
            Line line = new Line(1, traits);
            line.First = (byte)(opcode & 7);
            line.Result = line.First;
            if ((opcode & 0x20) != 0) line.Second = (byte)((opcode >> 9) & 7);
            if (((opcode >> 6) & 3) == 2) line.Traits |= Traits.IsLong;
            return line;
        }

        // Table 10-16. Bit 0 of the detail is set when the field is in five bytes.
        private static Line BitField(int opcode, uint detail)
        {
            bool isFiveBytes = (detail & 1) != 0;
            int clocks = ((opcode >> 8) & 7) switch
            {
                0 or 1 or 3 => isFiveBytes ? 8 : 6,                          // BFTST, BFEXTU, BFEXTS
                5 => isFiveBytes ? 11 : 9,                                   // BFFFO
                7 => 6,                                                      // BFINS
                _ => isFiveBytes ? 12 : 8,                                   // BFCHG, BFCLR, BFSET
            };
            int mode = (opcode >> 3) & 7;
            return OnAddress(opcode, clocks + (IsSimple(mode, opcode & 7) ? 0 : 1), Traits.Varies);
        }

        // ── First hexadecimal digit F ───────────────────────────────────

        private static Line Coprocessor(int opcode, uint detail)
        {
            switch ((opcode >> 8) & 0xF)
            {
                case 0x2: return FloatingPoint(opcode, detail);
                case 0x3: return OnAddress(opcode, (opcode & 0x40) == 0 ? 3 : 6, Traits.IsFloatingPoint);        // FSAVE, FRESTORE
                case 0x4:
                {
                    int scope = (opcode >> 3) & 3;                           // 1 line, 2 page, 3 all
                    bool isPush = (opcode & 0x20) != 0;
                    if (isPush) return new Line(scope == 1 ? 16 : scope == 2 ? 278 : 274);
                    return new Line(scope == 1 ? 18 : scope == 2 ? 274 : 17);
                }
                case 0x5:
                    if ((opcode & 0x80) != 0) return new Line(15);           // PLPA
                    return new Line((opcode & 0x10) != 0 ? 33 : 18);         // PFLUSHAN and PFLUSHA; PFLUSHN and PFLUSH
                case 0x6: return new Line(11 - 5);                           // MOVE16
                case 0x8: return new Line(15);                               // LPSTOP
                default: return new Line(1);
            }
        }

        // Table 10-25. The clocks are those in the integer unit: the rest of a long one is in FloatingPointUnit.
        private static Line FloatingPoint(int opcode, uint detail)
        {
            int mode = (opcode >> 3) & 7;
            int register = opcode & 7;
            if ((opcode & 0x80) != 0) return new Line(2, Traits.Branches | Traits.IsFloatingPoint);              // FBcc, FNOP
            if ((opcode & 0x40) != 0) return new Line(1, Traits.IsFloatingPoint);

            // Table 10-5 adds 0 for an index or an absolute address, but the columns of this table have one more.
            const Traits Alone = Traits.IsFloatingPoint | Traits.Varies;
            int extra = mode == 0 ? 2 : IsSimple(mode, register) ? 0 : 1;
            uint format = (detail >> 10) & 7;
            bool isInteger = format is 0 or 4 or 6;
            bool isExtended = format is 2 or 3 or 7;
            switch ((detail >> 13) & 7)
            {
                case 0: return new Line(1, Alone | Traits.AllowsSecond);
                case 2:
                {
                    uint operation = detail & 0x7F;
                    bool isConstant = mode == 7 && register == 4;
                    // FMOVE and FTST of a constant do not take the clock more that the others take; FSUB neither.
                    bool isQuick = operation is 0x00 or 0x40 or 0x44 or 0x3A or 0x28 or 0x68 or 0x6C;
                    if (isConstant && isQuick) extra = 0;
                    if (operation is 0x01 or 0x03) extra = mode == 0 ? 1 : 0;        // FINT and FINTRZ have their own columns
                    if (isConstant && format == 5) extra++;
                    if (isInteger) extra += 3;
                    if (isExtended) extra += 2;
                    bool isAlone = mode == 0 || isConstant || isExtended;
                    return OnAddress(opcode, 1 + extra, isAlone ? Alone : Alone | Traits.AllowsSecond);
                }
                case 3:
                    return OnAddress(opcode, 1 + extra + (isInteger ? 3 : isExtended ? 2 : 0), Alone | Traits.AllowsSecond);
                case 4:
                case 5:
                {
                    // Bits 12-10 choose FPCR, FPSR and FPIAR. Several at once have their own line.
                    bool isToMemory = (detail & 0x2000) != 0;
                    bool isOne = System.Numerics.BitOperations.PopCount(format) == 1;
                    if (!isOne) return OnAddress(opcode, isToMemory ? 5 : 7, Alone);
                    return OnAddress(opcode, (isToMemory ? 2 : 6) + extra, Alone);
                }
                default:
                {
                    int registers = (int)(detail >> Mc68040Clocks.FloatRegistersShift);
                    return OnAddress(opcode, 1 + extra + (3 * registers), Alone);
                }
            }
        }

        /// <summary>
        /// The clocks that the floating point unit works on an instruction after its first clock (table 10-25).
        /// </summary>
        /// <param name="opcode">
        /// The first word.
        /// </param>
        /// <param name="detail">
        /// The second word.
        /// </param>
        /// <returns>
        /// The clocks, 0 for those that take one.
        /// </returns>
        internal static int FloatingPointUnit(ushort opcode, uint detail)
        {
            if ((opcode & 0xFFC0) != 0xF200 || ((detail >> 13) & 7) is not (0 or 2)) return 0;
            uint operation = detail & 0x7F;
            if (operation is 0x41 or 0x45) operation = 0x04;                 // FSSQRT, FDSQRT
            if ((operation & 0x40) != 0) operation &= 0x3B;                  // $40 and $44: rounded to single and double
            return operation switch
            {
                0x04 => 68 - 1,                                              // FSQRT
                0x20 or 0x24 => 37 - 1,                                      // FDIV, FSGLDIV
                0x01 or 0x03 or 0x22 or 0x23 or 0x27 or 0x28 => 3 - 1,                // FINT(RZ), FADD, FMUL, FSGLMUL, FSUB
                _ => 0,                                                      // FMOVE, FABS, FNEG, FCMP, FTST
            };
        }
    }
}
