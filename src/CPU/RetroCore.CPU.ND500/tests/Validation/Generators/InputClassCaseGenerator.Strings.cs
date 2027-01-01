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
    // String moves and fills, block moves and address loads of every data type.
    public static partial class InputClassCaseGenerator
    {
        private const long SourceText = Base + 0x100;
        private const long DestinationText = Base + 0x200;
        private const int CodeB16 = 0x44;

        private static readonly string[] s_stringTypes = { "BY", "H", "W", "F", "D" };
        private static readonly int[] s_stringBytes = { 1, 2, 4, 4, 8 };

        /// <summary>
        /// The value of element <paramref name="index"/> in the strings here: every byte of it is different.
        /// </summary>
        private static ulong Element(int index, int bytes)
        {
            return ((ulong)(index + 1) * 0x1122334455667701ul) & MaskOf(8 * bytes);
        }

        /// <summary>
        /// SMOVE, SMOVN, SFILL and SFILLN of BY, H, W, F and D, 14.2 and 14.7 to 14.9: every way a string can end, with a start after the first element.
        /// </summary>
        /// <remarks>
        /// The status of descriptor range and illegal operand value after a string instruction is not proved, so those two are not on before it.
        /// </remarks>
        private static void AddStringCases(List<JObject> cases)
        {
            for (int type = 0; type < s_stringTypes.Length; type++)
            {
                // elements in the source, in the destination, and the count of the n form
                // { 2, 3 } from 0 and { 5, 5 } from 1: both strings end at the same element. With the count 4 the last element is the end of a string as well.
                int[,] sizes = { { 4, 6, 9 }, { 6, 4, 9 }, { 6, 6, 2 }, { 2, 3, 9 }, { 5, 5, 9 }, { 5, 5, 4 }, { 4, 6, 4 } };
                for (int counted = 0; counted < 2; counted++)
                {
                    for (int v = 0; v < sizes.GetLength(0); v++)
                    {
                        // Without a count these two are the same as rows before them.
                        if (counted == 0 && sizes[v, 2] == 4)
                        {
                            continue;
                        }
                        for (int from = 0; from < 2; from++)
                        {
                            AddStringMove(cases, type, sizes[v, 0], sizes[v, 1], counted == 0 ? -1 : sizes[v, 2], from, 1);
                        }
                    }
                    for (int register = 1; register <= 4; register++)
                    {
                        AddStringFill(cases, type, register, 4, counted == 0 ? -1 : 9);
                        if (counted != 0)
                        {
                            AddStringFill(cases, type, register, 6, 2);
                        }
                    }
                }
            }
        }

        private static void AddStringMove(List<JObject> cases, int type, int sourceSize, int destinationSize, int count, int from, int to)
        {
            int bytes = s_stringBytes[type];
            var row = new Row();
            row.Memory(Memory8, (ulong)sourceSize, 4).Memory(Memory8 + 4, (ulong)SourceText, 4);
            row.Memory(Memory8 + 8, (ulong)destinationSize, 4).Memory(Memory8 + 12, (ulong)DestinationText, 4);
            for (int i = 0; i < sourceSize; i++)
            {
                row.Memory(SourceText + i * bytes, Element(i, bytes), bytes);
            }
            for (int i = 0; i <= destinationSize; i++)
            {
                row.Memory(DestinationText + i * bytes, MaskOf(8 * bytes) & 0xEEEEEEEEEEEEEEEEul, bytes);
            }

            int inSource = sourceSize - from;
            int inDestination = destinationSize - to;
            int moved = inSource < inDestination ? inSource : inDestination;
            // More than one ending at the same time: "the instruction terminates with the first one mentioned in the termination condition list"
            // (manual, chapter 14, TERMINATION CONDITIONS). The lists of 14.2 and 14.7 have m elements moved, source empty, destination full.
            // MC 003704B to 003706B test the count, the source and the destination in that order; MC 005121B to 005123B the source before the destination.
            // MC5000 006366B, 007432B: K only when the destination has fewer elements left than the source; 007436B: m elements moved also when m is all there is.
            bool all = count >= 0 && count <= moved;
            if (all)
            {
                moved = count;
            }
            for (int i = 0; i < moved; i++)
            {
                row.MemoryChanged(DestinationText + (to + i) * bytes, Element(from + i, bytes), bytes);
            }
            // m elements moved: Z. Destination full: K. Source empty, also when the destination is full at the same element: neither.
            row.On = all ? Z : inSource > inDestination ? K : 0;
            row.Decided = Data | K;
            row.NotBefore = IOV | DR;
            row.Name = $"String_{s_stringTypes[type]}_{(count < 0 ? "SMOVE" : "SMOVN" + Number(count))}_{sourceSize}To{destinationSize}_From{from}";
            row.Assembly = $"{s_stringTypes[type]} {(count < 0 ? "SMOVE" : "SMOVN")} B.8,B.16{(count < 0 ? "" : ",$" + Number(count))}";
            row.Bytes = count < 0 ? Code(0xFD67 + type, CodeB8, CodeB16) : Code(0xFD77 + type, CodeB8, CodeB16, count);
            row.Before.Set("i1", from).Set("i2", to);
            row.Changed.Set("i1", from + moved).Set("i2", to + moved);
            Add(cases, row);
        }

        private static void AddStringFill(List<JObject> cases, int type, int register, int size, int count)
        {
            // I2 holds the element number, so it is not free for another value.
            if (register == 2 && type < 3)
            {
                return;
            }
            const int To = 1;
            int bytes = s_stringBytes[type];
            var row = new Row();
            row.Memory(Memory8, (ulong)size, 4).Memory(Memory8 + 4, (ulong)DestinationText, 4);
            for (int i = 0; i <= size; i++)
            {
                row.Memory(DestinationText + i * bytes, MaskOf(8 * bytes) & 0xEEEEEEEEEEEEEEEEul, bytes);
            }
            bool all = count >= 0 && count < size - To;
            int filled = all ? count : size - To;
            ulong value = Element(register, 8);
            for (int i = 0; i < filled; i++)
            {
                // An F register is the upper half of a D register.
                row.MemoryChanged(DestinationText + (To + i) * bytes, s_stringTypes[type] == "F" ? value >> 32 : value, bytes);
            }
            if (type < 3)
            {
                row.Before.Set("i" + Number(register), (long)(value & 0xFFFFFFFF));
            }
            else
            {
                row.Before.Set("a" + Number(register), (long)(value >> 32)).Set("e" + Number(register), (long)(value & 0xFFFFFFFF));
            }
            row.Before.Set("i2", To);
            row.Changed.Set("i2", To + filled);
            row.On = all ? Z : K;
            row.Decided = Data | K;
            row.NotBefore = IOV | DR;
            row.Name = $"String_{s_stringTypes[type]}{register}_{(count < 0 ? "SFILL" : "SFILLN" + Number(count))}_{size}";
            row.Assembly = $"{s_stringTypes[type]}{register} {(count < 0 ? "SFILL" : "SFILLN")} B.8{(count < 0 ? "" : ",$" + Number(count))}";
            row.Bytes = count < 0 ? Code(0xFD80 + 4 * type + register - 1, CodeB8) : Code(0xFD98 + 4 * type + register - 1, CodeB8, count);
            Add(cases, row);
        }

        /// <summary>
        /// BMOVE of every type, 15.1: apart, overlapping both ways, filled from a register, and no element.
        /// </summary>
        /// <remarks>
        /// The data status bits are cleared, and K with them (MC 003016B, 003020B). Overlap is taken care of: the destination gets the source as it was.
        /// </remarks>
        private static void AddBlockMoveCases(List<JObject> cases)
        {
            int[] opcodes = { 0xFD20, 0xFE78, 0xFE79, 0xFE7A, 0xFE7B };
            int[] shifts = { 8, 1, -1, 0, 8 };
            string[] names = { "Apart", "Upward", "Downward", "FromRegister", "None" };
            for (int type = 0; type < s_stringTypes.Length; type++)
            {
                int bytes = s_stringBytes[type];
                for (int v = 0; v < shifts.Length; v++)
                {
                    bool register = names[v] == "FromRegister";
                    int count = names[v] == "None" ? 0 : 4;
                    var row = new Row
                    {
                        Name = $"BlockMove_{s_stringTypes[type]}_{names[v]}",
                        Assembly = $"{s_stringTypes[type]} BMOVE {(register ? (type < 3 ? "I1" : "A1") : "@" + Number(SourceText))},@{Number(SourceText + shifts[v] * bytes)},${count}",
                        Bytes = Code(opcodes[type], FloatConstCaseGenerator.Cat(register ? new[] { CodeR1 } : Absolute(SourceText), Absolute(SourceText + shifts[v] * bytes), new[] { count })),
                        Decided = Data | K,
                    };
                    for (int i = -1; i < 13; i++)
                    {
                        row.Memory(SourceText + i * bytes, Element(i + 1, bytes), bytes);
                    }
                    ulong value = Element(20, 8);
                    if (register)
                    {
                        row.Before.Set(type < 3 ? "i1" : "a1", (long)(value >> 32));
                        if (type == 4)
                        {
                            row.Before.Set("e1", (long)(value & 0xFFFFFFFF));
                        }
                    }
                    for (int i = 0; i < count; i++)
                    {
                        ulong element = !register ? Element(i + 1, bytes) : type == 4 ? value : (value >> 32) & MaskOf(8 * bytes);
                        row.MemoryChanged(SourceText + (shifts[v] + i) * bytes, element, bytes);
                    }
                    Add(cases, row);
                }
            }
        }

        /// <summary>
        /// LADDR of BI, BY, H and D, 15.4: the address of the operand, for every register.
        /// </summary>
        private static void AddAddressCases(List<JObject> cases)
        {
            string[] types = { "BI", "BY", "H", "D" };
            int[] opcodes = { 0xFE20, 0xFE24, 0xFE28, 0xFE2C };
            for (int type = 0; type < types.Length; type++)
            {
                for (int register = 1; register <= 4; register++)
                {
                    for (int absolute = 0; absolute < 2; absolute++)
                    {
                        long address = absolute == 0 ? Memory8 : 0x2100;
                        var row = new Row
                        {
                            Name = $"Address_LADDR_{types[type]}{register}_{(absolute == 0 ? "Local" : "Absolute")}",
                            Assembly = $"{types[type]}{register} LADDR {(absolute == 0 ? "B.8" : "@8448")}",
                            Bytes = Code(opcodes[type] + register - 1, absolute == 0 ? new[] { CodeB8 } : Absolute(address)),
                            NotBefore = Old & ~(Data | K),
                        };
                        row.Changed.Set("i" + Number(register), address);
                        Add(cases, row);
                    }
                }
            }
        }

        /// <summary>
        /// BI SMOVN, BI SFILL and BI SFILLN, 14.7 to 14.9: a count or a string end inside a byte, and the bits on both sides unchanged.
        /// </summary>
        /// <remarks>
        /// Element 0 of a bit string is the leftmost bit of the first byte, 5.3.
        /// </remarks>
        private static void AddBitFillCases(List<JObject> cases)
        {
            const uint Bits = 0xB38D1C6B;
            const uint Old2 = 0x5A3C96E1;
            const int To = 3;
            for (int count = 1; count <= 13; count += 6)
            {
                uint mask = uint.MaxValue << (32 - count);
                for (int from = 0; from < 4; from++)
                {
                    var move = new Row
                    {
                        Name = $"String_BI_SMOVN{count}_From{from}",
                        Assembly = $"BI SMOVN B.8,B.16,${count}",
                        Bytes = Code(0xFD76, CodeB8, CodeB16, count),
                        Decided = Data | K,
                        On = Z,
                        NotBefore = IOV | DR,
                    };
                    move.Memory(Memory8, 32, 4).Memory(Memory8 + 4, (ulong)SourceText, 4).Memory(Memory8 + 8, 32, 4).Memory(Memory8 + 12, (ulong)DestinationText, 4);
                    move.Memory(SourceText, Bits, 4).Memory(DestinationText, Old2, 4);
                    move.MemoryChanged(DestinationText, Old2 & ~(mask >> To) | ((Bits << from) & mask) >> To, 4);
                    move.Before.Set("i1", from).Set("i2", To);
                    move.Changed.Set("i1", from + count).Set("i2", To + count);
                    Add(cases, move);
                }
                for (int register = 1; register <= 4; register++)
                {
                    // I2 holds the element number.
                    if (register == 2)
                    {
                        continue;
                    }
                    for (uint bit = 0; bit < 2; bit++)
                    {
                        for (int counted = 0; counted < 2; counted++)
                        {
                            var fill = new Row
                            {
                                Name = $"String_BI{register}_{(counted == 0 ? "SFILL" : "SFILLN")}_{count}Bits_Of{bit}",
                                Assembly = $"BI{register} {(counted == 0 ? "SFILL B.8" : "SFILLN B.8,$" + Number(count))}",
                                Bytes = counted == 0 ? Code(0xFD7C + register - 1, CodeB8) : Code(0xFD94 + register - 1, CodeB8, count),
                                Decided = Data | K,
                                On = counted == 0 ? K : Z,
                                NotBefore = IOV | DR,
                            };
                            fill.Memory(Memory8, (ulong)(counted == 0 ? To + count : 32), 4).Memory(Memory8 + 4, (ulong)DestinationText, 4);
                            fill.Memory(DestinationText, Old2, 4);
                            fill.MemoryChanged(DestinationText, bit == 0 ? Old2 & ~(mask >> To) : Old2 | (mask >> To), 4);
                            fill.Before.Set("i" + Number(register), bit).Set("i2", To);
                            fill.Changed.Set("i2", To + count);
                            Add(cases, fill);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// F and D SWAP, 10.8, and F and D STZ, 10.17: registers and memory. Z and S of SWAP are those of the first operand as it was.
        /// </summary>
        private static void AddFloatStoreCases(List<JObject> cases)
        {
            ulong[] values = { 0, 0x4110000012345678, 0xC110000087654321 };
            for (int type = 0; type < 2; type++)
            {
                int bytes = type == 0 ? 4 : 8;
                for (int v = 0; v < values.Length; v++)
                {
                    for (int memory = 0; memory < 2; memory++)
                    {
                        ulong first = type == 0 ? values[v] >> 32 : values[v];
                        ulong second = type == 0 ? values[(v + 1) % 3] >> 32 : values[(v + 1) % 3];
                        var row = new Row
                        {
                            Name = $"FloatStore_{(type == 0 ? "F" : "D")}_SWAP_{v}_{(memory == 0 ? "Registers" : "Memory")}",
                            Assembly = $"{(type == 0 ? "F" : "D")} SWAP {(memory == 0 ? "A1" : "B.8")},A3",
                            Bytes = Code(0xFCDC + type, memory == 0 ? CodeR1 : CodeB8, CodeR3),
                            On = FlagsOf(first, 8 * bytes),
                        };
                        SetFloatRegister(row, 3, second, first, type == 1);
                        if (memory == 0)
                        {
                            SetFloatRegister(row, 1, first, second, type == 1);
                        }
                        else
                        {
                            row.Memory(Memory8, first, bytes).MemoryChanged(Memory8, second, bytes);
                            Surround(row, Memory8, bytes);
                        }
                        Add(cases, row);
                    }
                }
                var zero = new Row
                {
                    Name = $"FloatStore_{(type == 0 ? "F" : "D")}_STZ",
                    Assembly = $"{(type == 0 ? "F" : "D")} STZ B.8",
                    Bytes = Code(0x4B + type, CodeB8),
                    On = Z,
                };
                zero.Memory(Memory8, 0xEEEEEEEEEEEEEEEE & MaskOf(8 * bytes), bytes).MemoryChanged(Memory8, 0, bytes);
                Surround(zero, Memory8, bytes);
                Add(cases, zero);
            }
        }

        private static void SetFloatRegister(Row row, int register, ulong before, ulong after, bool isDouble)
        {
            string number = Number(register);
            row.Before.Set("a" + number, (long)(isDouble ? before >> 32 : before));
            row.Changed.Set("a" + number, (long)(isDouble ? after >> 32 : after));
            if (isDouble)
            {
                row.Before.Set("e" + number, (long)(before & 0xFFFFFFFF));
                row.Changed.Set("e" + number, (long)(after & 0xFFFFFFFF));
            }
        }

        /// <summary>
        /// BY SMVTR with strings on top of each other, 14.5: "Overlap is taken care of", so the destination gets the translated source as it was.
        /// </summary>
        private static void AddTranslatedMoveCases(List<JObject> cases)
        {
            const long Table = Base + 0x300;
            const int Length = 6;
            for (int shift = -3; shift <= 3; shift++)
            {
                var row = new Row
                {
                    Name = $"String_BY_SMVTR_Shifted{NameOf(shift)}",
                    Assembly = $"BY SMVTR B.8,B.16,@{Table}",
                    Bytes = Code(0xFD74, FloatConstCaseGenerator.Cat(new[] { CodeB8, CodeB16 }, Absolute(Table))),
                    Decided = Data | K,
                    NotBefore = IOV | DR,
                };
                row.Memory(Memory8, Length, 4).Memory(Memory8 + 4, (ulong)SourceText, 4);
                row.Memory(Memory8 + 8, Length + 4, 4).Memory(Memory8 + 12, (ulong)(SourceText + shift), 4);
                for (int i = -4; i < Length + 4; i++)
                {
                    row.Ram[SourceText + i] = 0x10 + i;
                }
                for (int i = 0; i < 0x20; i++)
                {
                    row.Ram[Table + i] = 0x80 + 3 * i;
                }
                for (int i = 0; i < Length; i++)
                {
                    row.RamChanged[SourceText + shift + i] = 0x80 + 3 * (0x10 + i);
                }
                row.Before.Set("i1", 0).Set("i2", 0);
                row.Changed.Set("i1", Length).Set("i2", Length);
                Add(cases, row);
            }
        }

        /// <summary>
        /// The other string moves with a source and a destination that end at the same element: BY SMVWH, SMVUN, SMVTR and SMVTU, 14.3 to 14.6, and BI SMOVE and SMOVN, 14.2 and 14.7.
        /// </summary>
        /// <remarks>
        /// Source empty is before destination full in the list of every one of them, so K is off (MC 005122B, 005126B, 003706B;
        /// MC5000 006262B, 007170B, 007223B, 007263B, 007350B, 007405B). SMVWH has Z on with source empty (MC 005130B), the others not.
        /// </remarks>
        private static void AddBothEndCases(List<JObject> cases)
        {
            const long Table = Base + 0x300;
            const int To = 2;
            string[] names = { "SMVWH", "SMVUN", "SMVTR", "SMVTU" };
            for (int operation = 0; operation < names.Length; operation++)
            {
                bool translated = operation >= 2;
                for (int count = 1; count <= 5; count += 4)
                {
                    for (int from = 0; from < 4; from += 3)
                    {
                        // Every element equal to the test operand after the mask for "while", none of them for "until".
                        int[] operands = translated ? Absolute(Table) : FloatConstCaseGenerator.Cat(Constant(0x70), Constant(operation == 0 ? 0x40 : 0x20));
                        var row = new Row
                        {
                            Name = $"String_BY_{names[operation]}_BothEnd_{count}_From{from}",
                            Assembly = $"BY {names[operation]} B.8,B.16,{(translated ? "@" + Number(Table) : "$112,$" + Number(operation == 0 ? 0x40 : 0x20))}",
                            Bytes = Code(0xFD72 + operation, FloatConstCaseGenerator.Cat(new[] { CodeB8, CodeB16 }, operands)),
                            Decided = Data | K,
                            On = operation == 0 ? Z : 0,
                            NotBefore = IOV | DR,
                        };
                        row.Memory(Memory8, (ulong)(from + count), 4).Memory(Memory8 + 4, (ulong)SourceText, 4);
                        row.Memory(Memory8 + 8, (ulong)(To + count), 4).Memory(Memory8 + 12, (ulong)DestinationText, 4);
                        for (int i = 0; i < 0x10; i++)
                        {
                            row.Ram[SourceText + i] = 0x40 + i;
                            row.Ram[DestinationText + i] = 0xEE;
                            if (translated)
                            {
                                row.Ram[Table + 0x40 + i] = 0x90 + i;
                            }
                        }
                        for (int i = 0; i < count; i++)
                        {
                            row.RamChanged[DestinationText + To + i] = (translated ? 0x90 : 0x40) + from + i;
                        }
                        row.Before.Set("i1", from).Set("i2", To);
                        row.Changed.Set("i1", from + count).Set("i2", To + count);
                        Add(cases, row);
                    }
                }
            }

            const uint Bits = 0xB38D1C6B;
            const uint Old2 = 0x5A3C96E1;
            // SMOVE, SMOVN with a greater count, SMOVN with exactly the elements that are there: m elements moved is the first in the list.
            for (int form = 0; form < 3; form++)
            {
                for (int count = 1; count <= 13; count += 6)
                {
                    uint mask = uint.MaxValue << (32 - count);
                    for (int from = 0; from < 4; from += 3)
                    {
                        int elements = form == 1 ? 20 : count;
                        var row = new Row
                        {
                            Name = $"String_BI_{(form == 0 ? "SMOVE" : "SMOVN" + Number(elements))}_BothEnd_{count}_From{from}",
                            Assembly = form == 0 ? "BI SMOVE B.8,B.16" : $"BI SMOVN B.8,B.16,${elements}",
                            Bytes = form == 0 ? Code(0xFD66, CodeB8, CodeB16) : Code(0xFD76, CodeB8, CodeB16, elements),
                            Decided = Data | K,
                            On = form == 2 ? Z : 0,
                            NotBefore = IOV | DR,
                        };
                        row.Memory(Memory8, (ulong)(from + count), 4).Memory(Memory8 + 4, (ulong)SourceText, 4);
                        row.Memory(Memory8 + 8, (ulong)(To + count), 4).Memory(Memory8 + 12, (ulong)DestinationText, 4);
                        row.Memory(SourceText, Bits, 4).Memory(DestinationText, Old2, 4);
                        row.MemoryChanged(DestinationText, Old2 & ~(mask >> To) | ((Bits << from) & mask) >> To, 4);
                        row.Before.Set("i1", from).Set("i2", To);
                        row.Changed.Set("i1", from + count).Set("i2", To + count);
                        Add(cases, row);
                    }
                }
            }
        }

        /// <summary>
        /// BI and BY SLOCA with a start outside the string, 14.15: descriptor range, K off, I1 as it was.
        /// </summary>
        /// <remarks>
        /// Z is off, not on as 14.15 says: the last word saves the status of the constant 1 (MC 004516B; MC5000 010133B for bits, 010153B for bytes).
        /// </remarks>
        private static void AddLocateOutsideCases(List<JObject> cases)
        {
            for (int type = 0; type < 2; type++)
            {
                for (int start = 5; start < 8; start += 2)
                {
                    var row = new Row
                    {
                        Name = $"String_{(type == 0 ? "BI" : "BY")}_SLOCA_Length5_From{start}",
                        Assembly = $"{(type == 0 ? "BI" : "BY")} SLOCA B.8,$1",
                        Bytes = Code(0xFDAF + type, CodeB8, 1),
                        Decided = Data | K,
                        On = DR,
                        NotBefore = IOV,
                    };
                    row.Memory(Memory8, 5, 4).Memory(Memory8 + 4, (ulong)SourceText, 4);
                    row.Memory(SourceText, 0x0101010101010101, 8);
                    row.Before.Set("i1", start);
                    Add(cases, row);
                }
            }
        }

        /// <summary>
        /// SLOCA (14.15), SSPAR (14.19) and SCOPT (14.13) with every pointer inside its string: an old descriptor range bit goes off.
        /// </summary>
        /// <remarks>
        /// The command K,1IFZ resets DR: MC 004475B, 004622B, 004422B; MC5000 010130B and 010150B, 010264B, 010020B.
        /// </remarks>
        private static void AddStringInsideCases(List<JObject> cases)
        {
            // the type, the string, the elements, the start, what is looked for, where the search ends; the bits of a byte count from the most significant one
            long[,] located = { { 0, 0x1000000000000000, 8, 0, 1, 3 }, { 0, 0x1000000000000000, 8, 4, 1, 8 }, { 1, 0x0102030405000000, 5, 1, 4, 3 }, { 1, 0x0102030405000000, 5, 1, 9, 5 } };
            for (int i = 0; i < located.GetLength(0); i++)
            {
                string type = located[i, 0] == 0 ? "BI" : "BY";
                var row = new Row
                {
                    Name = $"String_{type}_SLOCA_Inside_{(located[i, 5] < located[i, 2] ? "Found" : "NotFound")}",
                    Assembly = $"{type} SLOCA B.8,${located[i, 4]}",
                    Bytes = Code(0xFDAF + (int)located[i, 0], CodeB8, (int)located[i, 4]),
                    Decided = Data | K | DR,
                    On = located[i, 5] < located[i, 2] ? Z : 0,
                    NotBefore = IOV,
                };
                row.Memory(Memory8, (ulong)located[i, 2], 4).Memory(Memory8 + 4, (ulong)SourceText, 4);
                row.Memory(SourceText, (ulong)located[i, 1], 8);
                row.Before.Set("i1", located[i, 3]);
                row.Changed.Set("i1", located[i, 5]);
                Add(cases, row);
            }

            // Bytes with an odd and an even number of bits, with and without bit 7: clear, set, even and odd parity.
            ulong[] parity = { 0x01030103, 0x81838183, 0x81038103, 0x01830183 };
            for (int mode = 0; mode < parity.Length; mode++)
            {
                var row = new Row
                {
                    Name = $"String_BY_SSPAR_Inside_Mode{mode}",
                    Assembly = $"BY SSPAR B.8,${mode}",
                    Bytes = Code(0xFDB4, CodeB8, mode),
                    Decided = Data | K | IOV | DR,
                    On = K,
                };
                row.Memory(Memory8, 5, 4).Memory(Memory8 + 4, (ulong)SourceText, 4);
                row.Memory(SourceText, 0x8101038183818183, 8);
                row.MemoryChanged(SourceText + 1, parity[mode], 4);
                row.Before.Set("i1", 1);
                row.Changed.Set("i1", 5);
                Add(cases, row);
            }

            // Two strings of bytes that the table makes equal (1 and 2) or not, and one that is a pad byte longer: the sizes, the strings, I1 and I2 afterwards.
            string[] names = { "Equal", "Smaller", "Greater", "Padded" };
            ulong[,] compared = { { 2, 2, 0x01030000, 0x02030000, 2, 2, Z }, { 3, 3, 0x01030400, 0x02030500, 2, 2, K | S }, { 3, 3, 0x02030500, 0x01030400, 2, 2, K }, { 3, 2, 0x01030400, 0x02030000, 3, 2, Z } };
            const int CodeB24 = 0x46;
            for (int i = 0; i < names.Length; i++)
            {
                var row = new Row
                {
                    Name = $"String_BY_SCOPT_Inside_{names[i]}",
                    Assembly = "BY SCOPT B.8,B.16,B.24,$4",
                    Bytes = Code(0xFDBF, CodeB8, CodeB16, CodeB24, 4),
                    Decided = Data | K | DR,
                    On = (uint)compared[i, 6],
                    NotBefore = IOV,
                };
                row.Memory(Memory8, compared[i, 0], 4).Memory(Memory8 + 4, (ulong)SourceText, 4);
                row.Memory(Memory8 + 8, compared[i, 1], 4).Memory(Memory8 + 12, (ulong)DestinationText, 4);
                row.Memory(Memory8 + 16, 0x0001010304050607, 8);
                row.Memory(SourceText, compared[i, 2], 4).Memory(DestinationText, compared[i, 3], 4);
                row.Before.Set("i1", 0).Set("i2", 0);
                row.Changed.Set("i1", (long)compared[i, 4]).Set("i2", (long)compared[i, 5]);
                Add(cases, row);
            }
        }

        private static long CutTo(int bits, long exact, ref bool overflow)
        {
            long kept = exact << (64 - bits) >> (64 - bits);
            overflow |= kept != exact;
            return kept;
        }

        /// <summary>
        /// BY, H and W CIND, 15.9: inside and outside the limits, and a result that does not fit.
        /// </summary>
        private static void AddCalculateIndexCases(List<JObject> cases)
        {
            int[] opcodes = { 0xFD14, 0xFD18, 0xB0 };
            for (int type = 0; type < 3; type++)
            {
                int bits = 8 << type;
                long top = (1L << (bits - 1)) - 1;
                // the register, the index, the lower and the upper limit
                long[,] values = { { 4, 3, 1, 3 }, { 0, 0, 0, 3 }, { -2, 1, 0, 3 }, { 4, 5, 1, 3 }, { 4, -3, 1, 3 }, { top, 1, 1, 2 }, { -top, -4, -4, 9 }, { top, 0, 0, 0 }, { top, 1, 1, 1 }, { top - 1, 1, 1, 1 }, { 0, 0, -1, top }, { 0, 5, 0, top }, { 1, 3, -top, 9 }, { (top + 1) / 2, -1, -1, 0 } };
                for (int v = 0; v < values.GetLength(0); v++)
                {
                    for (int register = 1; register <= 4; register++)
                    {
                        long index = values[v, 1];
                        long exact = values[v, 0] * (values[v, 3] - values[v, 2] + 1) + index;
                        bool outside = index < values[v, 2] || index > values[v, 3];
                        // Each step counts: upper - lower, + 1, * the register, + index (MC 002200B to 002214B, MC5000 027116B to 027122B).
                        bool overflow = false;
                        long step = CutTo(bits, values[v, 3] - values[v, 2], ref overflow);
                        step = CutTo(bits, step + 1, ref overflow);
                        step = CutTo(bits, values[v, 0] * step, ref overflow);
                        CutTo(bits, step + index, ref overflow);
                        ulong result = (ulong)exact & MaskOf(bits);
                        int other = register == 1 ? 2 : 1;
                        var row = new Row
                        {
                            Name = $"CalculateIndex_{s_integerTypes[type]}{register}_{v}",
                            Assembly = $"{s_integerTypes[type]}{register} CIND I{other},${values[v, 2]},${values[v, 3]}",
                            Bytes = Code(opcodes[type] + register - 1, FloatConstCaseGenerator.Cat(new[] { CodeR1 + other - 1 }, Constant(values[v, 2]), Constant(values[v, 3]))),
                            Decided = Data | K,
                            On = FlagsOf(result, bits) | (overflow ? O : 0) | (outside ? K | IX : 0),
                            NotBefore = IOV | IX,
                        };
                        row.Before.Set("i" + Number(register), values[v, 0] & 0xFFFFFFFF).Set("i" + Number(other), index & 0xFFFFFFFF);
                        row.Changed.Set("i" + Number(register), (long)result);
                        Add(cases, row);
                    }
                }
            }
        }
    }
}
