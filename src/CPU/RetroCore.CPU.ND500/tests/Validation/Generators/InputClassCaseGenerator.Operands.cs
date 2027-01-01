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
    // How an operand is addressed: descriptors, the index after the address, and operand specifiers that are not legal.
    public static partial class InputClassCaseGenerator
    {
        private const int IndexScalingTrap = 32;
        private const int IllegalInstructionTrap = 33;
        private const int IllegalOperandTrap = 34;

        private const long ArrayStart = Base + 0x100;
        private const int ArrayBytes = 128;             // 64 of them before element 0
        private const long FirstElement = ArrayStart + 64;
        private static readonly int[] s_described = { 0xF2, CodeB8 };   // DESC(B.8)(R3)

        /// <summary>
        /// A byte of the array. The exponent of a float at any place in it is not 0.
        /// </summary>
        private static int ArrayByte(int place)
        {
            return ((place * 37 + 0x41) & 0x7F) | ((place & 4) << 5) | 0x40;
        }

        private static ulong ArrayValue(long address, int bytes)
        {
            ulong value = 0;
            for (int i = 0; i < bytes; i++)
            {
                value = value << 8 | (uint)ArrayByte((int)(address + i - ArrayStart));
            }
            return value;
        }

        /// <summary>
        /// Descriptor addressing, 8.15, with a load, a store and LADDR of every type, and an increment.
        /// </summary>
        /// <remarks>
        /// The descriptor at B.8 has the number of elements and the address of element 0. "The index register will be incremented" by an access to the
        /// data, once; LADDR has address access and leaves it (9.1). The last element sets K, and outside the array K and DR are set and the access is
        /// made all the same when the trap is off. Inside, DR is reset and K stays (MC 000565B to 000616B). The index is compared without a sign.
        /// </remarks>
        private static void AddDescriptorCases(List<JObject> cases)
        {
            int[] loads = { 0xFC04, 0x04, 0x08, 0x0C, 0x10, 0x14 };
            int[] stores = { 0xFC0C, 0x1C, 0xFC10, 0x20, 0x24, 0x28 };
            int[] addresses = { 0xFE20, 0xFE24, 0xFE28, 0xFD3C, 0xFD3C, 0xFE2C };
            int[,] sizes = { { 4, 0 }, { 4, 2 }, { 4, 3 }, { 1, 0 }, { 3, 3 }, { 1, 4 }, { 0, 0 }, { 4, -1 }, { 7, -5 } };
            for (int type = 0; type < 6; type++)
            {
                int bits = s_typeBits[type];
                int bytes = bits < 8 ? 1 : bits / 8;
                for (int s = 0; s < sizes.GetLength(0); s++)
                {
                    int elements = sizes[s, 0];
                    int index = sizes[s, 1];
                    bool outside = index < 0 || index >= elements;
                    uint range = (outside || index == elements - 1 ? K : 0) | (outside ? DR : 0);

                    // Bit 0 of a bit array is the leftmost one of the first byte (5.3).
                    long address = FirstElement + (type == 0 ? index >> 3 : index * bytes);
                    int shift = type == 0 ? 7 - (index & 7) : 0;
                    ulong whole = ArrayValue(address, bytes);
                    ulong value = type == 0 ? whole >> shift & 1 : whole;
                    string name = $"Descriptor_{s_allTypes[type]}_{{0}}_{NameOf(index)}Of{Number(elements)}";

                    Row load = DescriptorRow(string.Format(System.Globalization.CultureInfo.InvariantCulture, name, "Load"), $"{s_allTypes[type]}1 := DESC(B.8)(I3)", loads[type], elements, index, range, true);
                    load.On |= type == 0 ? (value == 0 ? Z : 0) : type >= 4 ? FloatFlags(value, type == 5) : FlagsOf(value, bits);
                    load.Open = type == 0 && value != 0 ? S : 0;        // the sign of a bit that is 1 is not the same on the two processors
                    if (type < 4)
                    {
                        load.Before.Set("i1", 0);
                        load.Changed.Set("i1", (long)value);
                    }
                    else
                    {
                        SetFloatRegister(load, 1, 0x4110000012345678ul >> (type == 4 ? 32 : 0), value, type == 5);
                    }
                    Add(cases, load);

                    ulong stored = type == 0 ? value ^ 1 : 0x4220000099AABBCCul >> (64 - bits);
                    Row store = DescriptorRow(string.Format(System.Globalization.CultureInfo.InvariantCulture, name, "Store"), $"{s_allTypes[type]}1 =: DESC(B.8)(I3)", stores[type], elements, index, range, true);
                    store.On |= type == 0 ? (stored == 0 ? Z : 0) : type >= 4 ? FloatFlags(stored, type == 5) : FlagsOf(stored, bits);
                    store.Open = type == 0 && stored != 0 ? S : 0;
                    if (type < 4)
                    {
                        store.Before.Set("i1", (long)stored);
                    }
                    else
                    {
                        store.Before.Set("a1", (long)(type == 5 ? stored >> 32 : stored));
                        if (type == 5)
                        {
                            store.Before.Set("e1", (long)(stored & 0xFFFFFFFF));
                        }
                    }
                    store.MemoryChanged(address, type == 0 ? whole ^ 1ul << shift : stored, bytes);
                    Add(cases, store);

                    Row take = DescriptorRow(string.Format(System.Globalization.CultureInfo.InvariantCulture, name, "Address"), $"{s_allTypes[type]}1 LADDR DESC(B.8)(I3)", addresses[type], elements, index, range, false);
                    take.Changed.Set("i1", address);
                    Add(cases, take);
                }
            }

            // Read and write of the same operand: one access for the index.
            Row increment = DescriptorRow("Descriptor_W_INCR_1Of4", "W INCR DESC(B.8)(I3)", 0x4F, 4, 1, 0, true);
            ulong counted = ArrayValue(FirstElement + 4, 4) + 1;
            increment.MemoryChanged(FirstElement + 4, counted, 4);
            increment.On |= FlagsOf(counted, 32);
            Add(cases, increment);

            // ALT of a descriptor, and a descriptor taken out of an array of them, where the index counts eight bytes (8.15).
            Row alternative = DescriptorRow("Descriptor_W_ALT_1Of4", "W1 := ALT(DESC(B.8)(I3))", 0x0C, 4, 1, 0, true);
            alternative.Bytes = Code(0x0C, 0xC8, 0xF2, CodeB8);
            SetLoaded(alternative, FirstElement + 4);
            Add(cases, alternative);

            Row table = DescriptorRow("Descriptor_W_OutOfATable", "W1 := DESC(B.0(I3))(I3)", 0x0C, 4, 1, 0, true);
            table.Bytes = Code(0x0C, 0xF2, 0xDA, 0x00, 0x00);
            SetLoaded(table, FirstElement + 4);
            Add(cases, table);

            // Outside its table JUMPG goes to the next instruction (13.2). It leaves the data status bits alone.
            for (int s = 0; s < sizes.GetLength(0); s++)
            {
                int elements = sizes[s, 0];
                int index = sizes[s, 1];
                bool outside = index < 0 || index >= elements;
                Row jump = DescriptorRow($"Descriptor_JUMPG_{NameOf(index)}Of{Number(elements)}", "JUMPG DESC(B.8)(I3)", 0xB4, elements, index, (outside || index == elements - 1 ? K : 0) | (outside ? DR : 0), true);
                jump.Decided = DR;
                long element = FirstElement + 4 * index;
                long target = 0x3000 + 16 * (index & 7);
                jump.Memory(element, (ulong)target, 4);
                if (!outside)
                {
                    jump.Next = target;
                }
                Add(cases, jump);
            }
        }

        private static Row DescriptorRow(string name, string assembly, int opcode, int elements, int index, uint range, bool counts)
        {
            var row = new Row
            {
                Name = name,
                Assembly = assembly,
                Bytes = Code(opcode, s_described),
                On = range,
                Decided = Data | DR,
            };
            row.Before.Set("i3", index & 0xFFFFFFFFL);
            if (counts)
            {
                row.Changed.Set("i3", (index + 1) & 0xFFFFFFFFL);
            }
            row.Memory(Memory8, (ulong)elements, 4).Memory(Memory8 + 4, (ulong)FirstElement, 4);
            FillArray(row);
            return row;
        }

        private static void FillArray(Row row)
        {
            for (int i = 0; i < ArrayBytes; i++)
            {
                row.Ram[ArrayStart + i] = ArrayByte(i);
            }
        }

        private static void SetLoaded(Row row, long address)
        {
            ulong value = ArrayValue(address, 4);
            row.Changed.Set("i1", (long)value);
            row.On |= FlagsOf(value, 32);
        }

        /// <summary>
        /// The index after the address counts in the data type of the operand, 8.2.2, also where the operand has a type of its own, and it must fit 32 bits with
        /// a sign after that: "index scaling error" (6.5.5, trap 32).
        /// </summary>
        private static void AddPostIndexCases(List<JObject> cases)
        {
            int[] addresses = { 0xFE24, 0xFE28, 0xFD3C, 0xFE2C };
            string[] types = { "BY", "H", "W", "D" };
            for (int type = 0; type < 4; type++)
            {
                long limit = 0x80000000L >> type;
                long[] indexes = { 1, -1, limit - 1, limit, -limit, -limit - 1 };
                for (int i = 0; i < indexes.Length; i++)
                {
                    long index = indexes[i];
                    if (index > int.MaxValue || index < int.MinValue)
                    {
                        continue;
                    }
                    bool tooLarge = index >= limit || index < -limit;
                    var row = new Row
                    {
                        Name = $"PostIndex_{types[type]}_LADDR_{NameOf(index)}",
                        Assembly = $"{types[type]}1 LADDR B.66(I3)",
                        Bytes = Code(addresses[type], 0xD6, 0x42),
                        NotBefore = Old & ~(Data | K),
                    };
                    row.Before.Set("i3", index & 0xFFFFFFFF);
                    if (tooLarge)
                    {
                        row.Fatal = IndexScalingTrap;
                    }
                    else
                    {
                        long address = (Base + 66 + (index << type)) & 0xFFFFFFFF;
                        row.Changed.Set("i1", address);
                        row.On = FlagsOf((ulong)address, 32);       // the address goes through the arithmetic (microword 000762)
                    }
                    Add(cases, row);
                }
            }

            // The bit number and the field size of these are bytes, whatever the type of the instruction.
            int[] field = { 0xD6, 0x42 };
            for (int type = 1; type < 3; type++)
            {
                string kind = s_integerTypes[type];
                for (int index = 1; index < 4; index++)
                {
                    Row get = ByteOperandRow($"PostIndex_{kind}_GETBI_Bit{Number(index)}", $"{kind}1 GETBI I2,B.66(I3)", Code(type == 2 ? 0xFDD0 : 0xFCB4 + 4 * type, FloatConstCaseGenerator.Cat(new[] { CodeR2 }, field)), index);
                    long bit = 0x5A >> index & 1;
                    get.Changed.Set("i1", bit);
                    get.On = bit == 0 ? Z : 0;
                    Add(cases, get);

                    Row set = ByteOperandRow($"PostIndex_{kind}_SETBI_Bit{Number(index)}", $"{kind} SETBI I2,B.66(I3)", Code(0xFE80 + type, FloatConstCaseGenerator.Cat(new[] { CodeR2 }, field)), index);
                    set.Changed.Set("i2", 0x5A | 1L << index);
                    Add(cases, set);
                }
            }
        }

        private static Row ByteOperandRow(string name, string assembly, int[] bytes, int index)
        {
            // B.66 has the bytes 0, 1, 2, 3 and after that what is not a legal bit number.
            var row = new Row
            {
                Name = name,
                Assembly = assembly,
                Bytes = bytes,
                Decided = Data | IOV,
            };
            row.Before.Set("i3", index).Set("i2", 0x5A);
            row.Memory(Base + 66, 0x00010203, 4).Memory(Base + 70, 0x7071727374757677, 8).Memory(Base + 78, 0x78797A7B, 4);
            return row;
        }

        /// <summary>
        /// Operand specifiers that are not legal: trap 34, and nothing is done (6.5.5, Table 13, 8.12 to 8.15).
        /// </summary>
        /// <remarks>
        /// A constant that is wider than the operand, a constant as destination, the address of a constant or a register, a prefix in front of those,
        /// two descriptors, a descriptor where the operand is one already (14.1), and the address code 300B, which has no meaning.
        /// </remarks>
        private static void AddIllegalOperandCases(List<JObject> cases)
        {
            int[] wide = { 0xCC, 1, 2, 3, 4, 5, 6, 7, 8 };
            int[] word = { 0xCF, 1, 2, 3, 4 };
            AddIllegal(cases, "BY_WideH", "BY1 := 4660:H", 0x04, 0xCE, 0x12, 0x34);
            // The PLANC-500 compiler G writes BY3 := 128 as 06 CE 00 80. Here it is BY1: a case with the code of BY3 would take away the copies that
            // are made of the ordinary BY1 := cases for BY3. The compiler's own bytes are in TestND500_Table13Constants.
            AddIllegal(cases, "BY_WideH128", "BY1 := 128:H", 0x04, 0xCE, 0x00, 0x80);
            AddIllegal(cases, "BY_WideW", "BY1 := 16909060:W", 0x04, word);
            AddIllegal(cases, "H_WideW", "H1 := 16909060:W", 0x08, word);
            AddIllegal(cases, "W_WideD", "W1 := double constant", 0x0C, wide);
            AddIllegal(cases, "F_WideD", "F1 := double constant", 0x10, wide);
            AddIllegal(cases, "BI_WideBY", "BI1 := 1:B", 0xFC04, 0xCD, 1);
            AddIllegal(cases, "StoreInConstant", "W1 =: 5", 0x20, 5);
            AddIllegal(cases, "ZeroInConstant", "W STZ 5", 0x4A, 5);
            AddIllegal(cases, "CountConstant", "W INCR 5", 0x4F, 5);
            AddIllegal(cases, "AddressOfConstant", "W1 LADDR 5", 0xFD3C, 5);
            AddIllegal(cases, "AddressOfRegister", "W1 LADDR I2", 0xFD3C, CodeR2);
            AddIllegal(cases, "ChainFromConstant", "W1 CHAIN 12288,0,0", 0xFD6C, 0xCE, 0x30, 0x00, 0, 0);
            AddIllegal(cases, "ChainFromRegister", "W1 CHAIN I2,0,0", 0xFD6C, CodeR2, 0, 0);
            AddIllegal(cases, "DescOfRegister", "W1 := DESC(I2)(I3)", 0x0C, 0xF2, CodeR2);
            AddIllegal(cases, "DescOfConstant", "W1 := DESC(5)(I3)", 0x0C, 0xF2, 5);
            AddIllegal(cases, "DescOfDesc", "W1 := DESC(DESC(B.8)(I3))(I3)", 0x0C, 0xF2, 0xF2, CodeB8);
            AddIllegal(cases, "DescOfAlt", "W1 := DESC(ALT(B.8))(I3)", 0x0C, 0xF2, 0xC8, CodeB8);
            AddIllegal(cases, "AltOfRegister", "W1 := ALT(I2)", 0x0C, 0xC8, CodeR2);
            AddIllegal(cases, "AltOfConstant", "W1 := ALT(5)", 0x0C, 0xC8, 5);
            AddIllegal(cases, "Code300B", "W1 := address code 300B", 0x0C, 0xC0);
            AddIllegal(cases, "AddToConstant", "W ADD2 5,B.8", 0x53, 5, CodeB8);
            AddIllegal(cases, "AddWide", "W ADD2 B.8,double constant", 0x53, FloatConstCaseGenerator.Cat(new[] { CodeB8 }, wide));
            AddIllegal(cases, "AddWideToRegister", "W ADD2 I1,double constant", 0x53, FloatConstCaseGenerator.Cat(new[] { CodeR1 }, wide));
            // MOVE saves its status with the first operand, before the store (ND-500 000020B, ND-5000 000231B).
            AddIllegal(cases, "MoveToConstant", "W MOVE B.8,5", true, 0x1A, CodeB8, 5);
            AddIllegal(cases, "Add3First", "W ADD3 double constant,B.8,B.8", 0xFC69, FloatConstCaseGenerator.Cat(wide, new[] { CodeB8, CodeB8 }));
            AddIllegal(cases, "Add3Second", "W ADD3 B.8,double constant,B.8", 0xFC69, FloatConstCaseGenerator.Cat(new[] { CodeB8 }, wide, new[] { CodeB8 }));
            AddIllegal(cases, "Add3ToConstant", "W ADD3 B.8,B.8,5", 0xFC69, CodeB8, CodeB8, 5);
            AddIllegal(cases, "Add3ToDescOfRegister", "W ADD3 B.8,B.8,DESC(I2)(I3)", 0xFC69, CodeB8, CodeB8, 0xF2, CodeR2);
            AddIllegal(cases, "DescOfString", "BY SMOVE DESC(B.8)(I3),B.8", 0xFD67, 0xF2, CodeB8, CodeB8);
            AddIllegal(cases, "DescOfSecondString", "BY SMOVE B.8,DESC(B.8)(I3)", 0xFD67, CodeB8, 0xF2, CodeB8);
            AddIllegal(cases, "RegisterAsString", "BY SMOVE I2,B.8", 0xFD67, CodeR2, CodeB8);
            AddIllegal(cases, "ConstantAsString", "BY SMOVE 5,B.8", 0xFD67, 5, CodeB8);
            AddIllegal(cases, "BlockToConstant", "W BMOVE B.8,5,1", 0xFE79, CodeB8, 5, 1);
            AddIllegal(cases, "BlockOfWordsToRegister", "W BMOVE B.8,I2,1", 0xFE79, CodeB8, CodeR2, 1);
            AddIllegal(cases, "BlockOfBytesToRegister", "BY BMOVE B.8,I2,1", 0xFD20, CodeB8, CodeR2, 1);
            AddIllegal(cases, "PolynomialDegreeInMemory", "F1 POLY B.8,B.8,B.8", 0xFCE0, CodeB8, CodeB8, CodeB8);
            AddIllegal(cases, "JumpToAlt", "JUMPG ALT(B.8)", 0xB4, 0xC8, CodeB8);
        }

        private static void AddIllegal(List<JObject> cases, string name, string assembly, int opcode, params int[] operands)
        {
            AddIllegal(cases, name, assembly, false, opcode, operands);
        }

        private static void AddIllegal(List<JObject> cases, string name, string assembly, bool statusSaved, int opcode, params int[] operands)
        {
            var row = new Row
            {
                Name = "IllegalOperand_" + name,
                Assembly = assembly,
                Bytes = Code(opcode, operands),
                Fatal = IllegalOperandTrap,
                StatusSaved = statusSaved,
            };
            row.Memory(Memory8, 0x0000000400010100, 8);
            Surround(row, Memory8, 8);
            Add(cases, row);
        }
    }
}
