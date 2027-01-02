//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using global::Newtonsoft.Json.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    // Special registers, the bit type, and single instructions that few cases looked at.
    public static partial class InputClassCaseGenerator
    {
        private static readonly long[] s_registerValues = { 0, 0x1234, 0x80000000, 0xFFFFFFFF, 0x12345678 };

        /// <summary>
        /// The instructions that load and store one register, 10.2, 10.3, 10.5, 10.6 and 16.7 to 16.9: Z and S of the value, the other data status bits off (6.5.1).
        /// </summary>
        private static void AddSpecialRegisterCases(List<JObject> cases)
        {
            string[] loads = { "l", "hl", "ll", "tos", "tha", "b", "r", "a1", "a2", "a3", "a4", "e1", "e2", "e3", "e4" };
            int[] loadCodes = { 0xFD3B, 0xFDB7, 0xFDB8, 0xFDBD, 0xFDCA, 0xFC08, 0x18, 0xFE30, 0xFE31, 0xFE32, 0xFE33, 0xFE34, 0xFE35, 0xFE36, 0xFE37 };
            for (int r = 0; r < loads.Length; r++)
            {
                for (int v = 0; v < s_registerValues.Length; v++)
                {
                    long value = s_registerValues[v];
                    var row = new Row
                    {
                        Name = $"Register_Load_{loads[r]}_{value:X8}",
                        Assembly = $"{loads[r]}:= I2",
                        Bytes = Code(loadCodes[r], CodeR2),
                        On = FlagsOf((ulong)value, 32),
                    };
                    row.Before.Set("i2", value);
                    if (loads[r] != "b")
                    {
                        row.Before.Set(loads[r], 0x2468ACE0);
                    }
                    row.Changed.Set(loads[r], value);
                    Add(cases, row);
                }
            }

            string[] stores = { "l", "hl", "ll", "tos", "tha", "r", "a1", "a2", "a3", "a4", "e1", "e2", "e3", "e4", "ote1", "ote2", "mte1", "mte2", "cte1", "cte2", "temm1", "temm2" };
            int[] storeCodes = { 0xFDC0, 0xFDC1, 0xFDC2, 0xFDC9, 0xFDCB, 0xFC09, 0xFE38, 0xFE39, 0xFE3A, 0xFE3B, 0xFE3C, 0xFE3D, 0xFE3E, 0xFE3F, 0xFDC5, 0xFDC6, 0xFD70, 0xFD71, 0xFE50, 0xFE51, 0xFE52, 0xFE53 };
            for (int r = 0; r < stores.Length; r++)
            {
                for (int v = 0; v < s_registerValues.Length; v++)
                {
                    long value = s_registerValues[v];
                    if (stores[r] == "ote1" || stores[r] == "mte1")
                    {
                        // Only the enables of traps whose status bit is off in the _OldStatus case too: 22 and 24.
                        value &= 0x01400000;
                        if (v > 1 && value == 0)
                        {
                            continue;
                        }
                    }
                    var row = new Row
                    {
                        Name = $"Register_Store_{stores[r]}_{value:X8}",
                        Assembly = $"{stores[r]}=: B.8",
                        Bytes = Code(storeCodes[r], CodeB8),
                        On = FlagsOf((ulong)value, 32),
                    };
                    row.Before.Set(stores[r], value);
                    row.Memory(Memory8, 0x5A5A5A5A, 4);
                    Surround(row, Memory8, 4);
                    row.MemoryChanged(Memory8, (ulong)value, 4);
                    if ((stores[r] == "ote1" || stores[r] == "mte1") && v == 1)
                    {
                        row.Name = $"Register_Store_{stores[r]}_InRegister";
                        row.Assembly = $"{stores[r]}=: I2";
                        row.Bytes = Code(storeCodes[r], CodeR2);
                        row.RamChanged.Clear();
                        row.Changed.Set("i2", value);
                    }

                    // The store itself is an access that the address trap looks at. The area is LL to HL, and it goes round the end when HL is the lower
                    // (4.4); the register that the case does not give is 0.
                    if ((stores[r] == "hl" && Memory8 < value) || (stores[r] == "ll" && value != 0 && Memory8 >= value))
                    {
                        row.On |= AddressTrapWrite;
                    }
                    Add(cases, row);
                }
            }

            AddTrapEnableLoads(cases);
            AddStatusLoads(cases);
        }

        /// <summary>
        /// OTE1:= and OTE2:=, 16.7.
        /// </summary>
        /// <remarks>
        /// OTE1:= on the ND-500 also puts the BPT, DR, STO and STU bits off of the traps that it switches on (MC 012512B to 012515B); both put IOV off
        /// (012517B, 012530B). For the ND-5000 neither is proved, so those bits are not on before it here.
        /// </remarks>
        private static void AddTrapEnableLoads(List<JObject> cases)
        {
            long[] values = { 0, 0x00400000, 0x20000400, 0x60000000 };
            for (int half = 1; half <= 2; half++)
            {
                for (int v = 0; v < values.Length; v++)
                {
                    var row = new Row
                    {
                        Name = $"Register_Load_ote{half}_{values[v]:X8}",
                        Assembly = $"ote{half}:= I2",
                        Bytes = Code(half == 1 ? 0xFDBB : 0xFDBC, CodeR2),
                        On = FlagsOf((ulong)values[v], 32),
                        NotBefore = half == 1 ? IOV | DR | STO | STU : IOV,
                    };
                    row.Before.Set("i2", values[v]).Set($"ote{half}", 0).Set($"temm{half}", 0xFFFFFFFF);
                    row.Changed.Set($"ote{half}", values[v]);
                    Add(cases, row);
                }

                // A load that the mask refuses: illegal operand value, the register stays, and Z and S are those of the register that stayed. 6.5.3.1 has it
                // end as a NOOP with the data status bits left alone, but both microprograms save the status (MC 012507B and 012525B, MC5000 012137B), and so
                // do the tables of Norsk Data's test program N500-VERIFY, module SPEC-REG, for all three machines. The first operand would give S and the
                // register that stays gives Z; the second the other way round.
                long[] refusedValues = { 0x80000000, 0 };
                long[] registerBefore = { 0, 4 };
                for (int v = 0; v < refusedValues.Length; v++)
                {
                    var row = new Row
                    {
                        Name = $"Register_Load_ote{half}_{refusedValues[v]:X8}_NotInMask",
                        Assembly = $"ote{half}:= I2",
                        Bytes = Code(half == 1 ? 0xFDBB : 0xFDBC, CodeR2),
                        Decided = Data | IOV,
                        On = IOV | FlagsOf((ulong)registerBefore[v], 32),
                    };
                    row.Before.Set("i2", refusedValues[v]).Set($"ote{half}", registerBefore[v]).Set($"temm{half}", 0);
                    Add(cases, row);
                }
            }
        }

        /// <summary>
        /// ST1:= and ST1=:, 16.7 and 16.8: the status bits of the operand, and the status register unchanged by its store.
        /// </summary>
        /// <remarks>
        /// The ND-500 loads the bits 5 to 16 and 22 to 29 (MC 002651B to 002657B) and the ND-5000 the same data status and trap bits (012052B to 012067B). The trace bits 17 to 23 are
        /// treated in different ways, so they are not compared.
        /// </remarks>
        private static void AddStatusLoads(List<JObject> cases)
        {
            const uint Loaded = 0x3F01FFE0;
            const uint Differs = 0x00FE0000;
            uint[] values = { 0, Data | K, Old, Z, C, S, K, O, Z | O, C | S, IVO, DZ, FU, FO, BO, IOV, DR, IX, STO, STU };
            for (int v = 0; v < values.Length; v++)
            {
                var load = new Row
                {
                    Name = $"Status_Load_{values[v]:X8}",
                    Assembly = "st1:= I2",
                    Bytes = Code(0xFDB9, CodeR2),
                    On = values[v],
                    Decided = Loaded,
                    Open = Differs,
                    NoTrap = true,
                };
                load.Before.Set("i2", values[v]);
                Add(cases, load);

                var store = new Row
                {
                    Name = $"Status_Store_{values[v]:X8}",
                    Assembly = "st1=: I2",
                    Bytes = Code(0xFDC3, CodeR2),
                    Start = values[v],
                    Decided = 0,
                };
                store.Changed.Set("i2", values[v]);
                cases.Add(ToJson(store, store.Name, store.Start));
            }
        }

        /// <summary>
        /// The instructions on the type BI: one bit without a sign, in a register bit 0, in memory the lowest bit of the byte B.8 addresses. The other bits of the operand are not looked at, and
        /// those of a byte in memory stay.
        /// </summary>
        private static void AddBitTypeCases(List<JObject> cases)
        {
            for (int first = 0; first < 2; first++)
            {
                for (int other = 0; other < 2; other++)
                {
                    for (int place = 0; place < 2; place++)
                    {
                        bool memory = place != 0;
                        string operand = memory ? "B.8" : "I2";
                        int code = memory ? CodeB8 : CodeR2;
                        string end = $"_{first}{other}{(memory ? "_Memory" : "")}";
                        AddBitType(cases, "Load" + end, $"BI1 := {operand}", Code(0xFC04, code), first, other, memory, other, -1, other == 0 ? Z : 0, 0);
                        AddBitType(cases, "Store" + end, $"BI1 =: {operand}", Code(0xFC0C, code), first, other, memory, -1, first, first == 0 ? Z : 0, 0);
                        AddBitType(cases, "Move" + end, $"BI MOVE I1,{operand}", Code(0xFC0B, CodeR1, code), first, other, memory, -1, first, first == 0 ? Z : 0, 0);
                        AddBitType(cases, "Swap" + end, $"BI SWAP I1,{operand}", Code(0xFCBD, CodeR1, code), first, other, memory, other, first, first == 0 ? Z : 0, 0);
                        AddBitType(cases, "And" + end, $"BI1 AND {operand}", Code(0xFDCC, code), first, other, memory, first & other, -1, (first & other) == 0 ? Z : 0, 0);
                        AddBitType(cases, "Or" + end, $"BI1 OR {operand}", Code(0xFDF8, code), first, other, memory, first | other, -1, (first | other) == 0 ? Z : 0, 0);
                        AddBitType(cases, "Xor" + end, $"BI1 XOR {operand}", Code(0xFDFC, code), first, other, memory, first ^ other, -1, (first ^ other) == 0 ? Z : 0, 0);
                        // 0 less 1: S is not compared, the sign of a difference of bits is not in the manual.
                        uint compared = first == other ? Z | C : first > other ? C : 0;
                        AddBitType(cases, "Comp" + end, $"BI1 COMP {operand}", Code(0xFC18, code), first, other, memory, -1, -1, compared, first < other ? S : 0);
                        AddBitType(cases, "Comp2" + end, $"BI COMP2 I1,{operand}", Code(0xFC15, CodeR1, code), first, other, memory, -1, -1, compared, first < other ? S : 0);
                        if (first == 0)
                        {
                            // C after TEST is on for BI as for the other integer types, in both machines (10.11; Norsk Data's test program, module SIARITH).
                            AddBitType(cases, "Test" + end, $"BI TEST {operand}", Code(0x41, code), first, other, memory, -1, -1, other == 0 ? Z | C : C, 0);
                            AddBitType(cases, "Stz" + end, $"BI STZ {operand}", Code(0xFC85, code), first, other, memory, -1, 0, Z, 0);
                            AddBitType(cases, "Set1" + end, $"BI SET1 {operand}", Code(0xFC86, code), first, other, memory, -1, 1, 0, 0);
                        }
                        if (other == 0 && !memory)
                        {
                            AddBitType(cases, "Inv" + end, "BI1 INV", Code(0xFE10), first, other, false, first ^ 1, -1, first != 0 ? Z : 0, 0);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// One case of the type BI.
        /// </summary>
        /// <param name="cases">
        /// The list.
        /// </param>
        /// <param name="name">
        /// The end of the name.
        /// </param>
        /// <param name="assembly">
        /// The instruction.
        /// </param>
        /// <param name="bytes">
        /// Its bytes.
        /// </param>
        /// <param name="first">
        /// The bit in register 1.
        /// </param>
        /// <param name="other">
        /// The bit of the other operand.
        /// </param>
        /// <param name="memory">
        /// True when the other operand is in memory, false for register 2.
        /// </param>
        /// <param name="register">
        /// Register 1 afterwards, or -1 when it stays.
        /// </param>
        /// <param name="operand">
        /// The other operand afterwards, or -1 when it stays.
        /// </param>
        /// <param name="on">
        /// The status bits that are set.
        /// </param>
        /// <param name="open">
        /// The status bits that are not compared.
        /// </param>
        private static void AddBitType(List<JObject> cases, string name, string assembly, int[] bytes, int first, int other, bool memory, int register, int operand, uint on, uint open)
        {
            const int OtherBits = 0xA6;
            var row = new Row { Name = "BitType_" + name, Assembly = assembly, Bytes = bytes, On = on, Open = open };
            row.Before.Set("i1", 0x5A3C0F96 | first);
            if (register >= 0)
            {
                row.Changed.Set("i1", register);
            }
            if (memory)
            {
                row.Memory(Memory8, (ulong)(OtherBits | other), 1);
                Surround(row, Memory8, 1);
                if (operand >= 0)
                {
                    row.MemoryChanged(Memory8, (ulong)(OtherBits | operand), 1);
                }
            }
            else
            {
                row.Before.Set("i2", 0x3C5AF069 & ~1 | other);
                if (operand >= 0)
                {
                    row.Changed.Set("i2", operand);
                }
            }
            Add(cases, row);
        }

        private static void AddMiscellaneousCases(List<JObject> cases)
        {
            AddInvertWithCarryCases(cases);
            AddParityCases(cases);
            AddBitStringCases(cases);
        }

        /// <summary>
        /// W INVC, 10.14: the inverted register plus the carry. "The contents of the carry bit are also used by the ADDC, SUBC and INVC instructions" (6.5.1).
        /// </summary>
        private static void AddInvertWithCarryCases(List<JObject> cases)
        {
            uint[] values = { 0, 0xFFFFFFFF, 0x80000000, 0x7FFFFFFF, 0x12345678, 1, 0xFFFFFFFE };
            for (int register = 1; register <= 4; register++)
            {
                for (int v = 0; v < values.Length; v++)
                {
                    for (uint carry = 0; carry < 2; carry++)
                    {
                        uint result = unchecked(~values[v] + carry);
                        var row = new Row
                        {
                            Name = $"InvertWithCarry_W{register}_{values[v]:X8}_C{carry}",
                            Assembly = $"W{register} INVC",
                            Bytes = Code(0xFF10 + register - 1),
                            Start = carry != 0 ? C : 0,
                            NotBefore = C,
                            On = FlagsOf(result, 32) | (carry != 0 && values[v] == 0 ? C : 0) | (carry != 0 && values[v] == 0x80000000 ? O : 0),
                        };
                        row.Before.Set("i" + Number(register), values[v]);
                        row.Changed.Set("i" + Number(register), result);
                        Add(cases, row);
                    }
                }
            }
        }

        /// <summary>
        /// BY SCHPAR, 14.20: every mode, a wrong byte at every place, a start after the first byte, and a mode that does not exist.
        /// </summary>
        /// <remarks>
        /// A mode above 3 gives the illegal operand trap and does nothing with the string (MC 004741B, MC5000 010345B). The data status bits after it are not in the manual. Negative modes are
        /// not proved for the ND-5000.
        /// </remarks>
        private static void AddParityCases(List<JObject> cases)
        {
            const long Descriptor = Memory8;
            const long Text = Base + 0x100;
            int[][] right = { new[] { 0x41, 0x43, 0x7F, 0x00 }, new[] { 0xC1, 0xC3, 0xFF, 0x80 }, new[] { 0x41, 0xC3, 0xFF, 0x00 }, new[] { 0xC1, 0x43, 0x7F, 0x80 } };
            for (int mode = 0; mode < 5; mode++)
            {
                int[] text = right[mode < 4 ? mode : 0];
                for (int wrong = 0; wrong <= text.Length; wrong++)
                {
                    for (int start = 0; start < 3; start++)
                    {
                        if (mode == 4 && wrong != 0)
                        {
                            continue;
                        }
                        bool found = wrong >= start && wrong < text.Length;
                        var row = new Row
                        {
                            Name = $"Parity_SCHPAR_Mode{mode}_From{start}{(wrong < text.Length ? $"_WrongAt{wrong}" : "")}",
                            Assembly = $"BY SCHPAR B.8,${mode}",
                            Bytes = Code(0xFDB5, CodeB8, mode),
                            Decided = Data | K | IOV | DR,
                            On = mode == 4 ? IOV : found ? Z : 0,
                            Open = mode == 4 ? Data | K | DR : 0,
                        };
                        row.Memory(Descriptor, (ulong)text.Length, 4);
                        row.Memory(Descriptor + 4, (ulong)Text, 4);
                        for (int i = 0; i < text.Length; i++)
                        {
                            row.Memory(Text + i, (ulong)(i == wrong ? text[i] ^ 0x80 : text[i]), 1);
                        }
                        row.Before.Set("i1", start);
                        row.Changed.Set("i1", mode == 4 ? start : found ? wrong : text.Length);
                        Add(cases, row);
                    }
                }
            }
        }

        /// <summary>
        /// BI SMOVE, 14.2, of 5 or 11 bits that lie on top of each other in the same word. "Overlap is taken care of."
        /// </summary>
        /// <remarks>
        /// Element 0 of a bit string is the leftmost bit of the first byte. The status after the move depends on which string ended first and is tried elsewhere, so it is not compared here.
        /// </remarks>
        private static void AddBitStringCases(List<JObject> cases)
        {
            const uint Bits = 0xB38D1C6B;
            const long Text = Base + 0x100;
            for (int count = 5; count <= 11; count += 6)
            {
                for (int from = 0; from < 8; from++)
                {
                    for (int to = 0; to < 8; to++)
                    {
                        uint mask = uint.MaxValue << (32 - count);
                        uint result = Bits & ~(mask >> to) | ((Bits << from) & mask) >> to;
                        var row = new Row
                        {
                            Name = $"BitString_SMOVE_{count}Bits_From{from}_To{to}",
                            Assembly = "BI SMOVE B.8,B.16",
                            Bytes = Code(0xFD66, CodeB8, 0x44),
                            Open = Data | K | IOV | DR,
                            NotBefore = Old,
                        };
                        row.Memory(Memory8, (ulong)(from + count), 4).Memory(Memory8 + 4, (ulong)Text, 4);
                        row.Memory(Memory8 + 8, 32, 4).Memory(Memory8 + 12, (ulong)Text, 4);
                        row.Memory(Text, Bits, 4);
                        row.MemoryChanged(Text, result, 4);
                        row.Before.Set("i1", from).Set("i2", to);
                        row.Changed.Set("i1", from + count).Set("i2", to + count);
                        cases.Add(ToJson(row, row.Name, 0));
                    }
                }
            }
        }
    }
}
