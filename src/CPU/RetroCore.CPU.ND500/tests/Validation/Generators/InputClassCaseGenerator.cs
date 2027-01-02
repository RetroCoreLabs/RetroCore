//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using global::Newtonsoft.Json.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Cases chosen by the kind of input, where the other generators choose them by instruction: status bits that are on from before, operand values
    /// outside the legal range, float results that take two roundings or more bits than a double has, conversions between all types.
    /// </summary>
    /// <remarks>
    /// Every expected value is worked out here from the rule, never by running a processor. The rules are those of ND-05.009.4. "MC" and an octal number
    /// is a word of the ND-500 microprogram (CONT-STORE-10611), "MC5000" one of the ND-5000 (MICRO-5800-B30); they are given where the manual leaves
    /// something open.
    ///
    /// Each case is made twice:
    ///  - with the status register 0 before it (only the bits the case itself needs);
    ///  - with the name ending in _OldStatus, with every other status bit on before it.
    /// The second one shows a bit that the instruction should have reset, and a bit that it should have left alone. ND-05.009.4, 6.5.1: "All data status
    /// bits not mentioned are reset." and Appendix I.
    ///
    /// All registers and all bytes of memory of the start are compared after the instruction too, so that a write to a wrong place is seen.
    ///
    /// A status bit where the two processors differ, or where the rule is not proved, is named in <c>stUnchecked</c>.
    /// </remarks>
    public static partial class InputClassCaseGenerator
    {
        // Bits of ST1 (manual, Table 9).
        internal const uint Z = 1u << 5;
        internal const uint C = 1u << 6;
        internal const uint S = 1u << 7;
        internal const uint K = 1u << 8;
        internal const uint O = 1u << 9;
        internal const uint IVO = 1u << 11;
        internal const uint DZ = 1u << 12;
        internal const uint FU = 1u << 13;
        internal const uint FO = 1u << 14;
        internal const uint BO = 1u << 15;
        internal const uint IOV = 1u << 16;
        internal const uint BT = 1u << 18;
        internal const uint AddressTrapWrite = 1u << 23;
        internal const uint DR = 1u << 25;
        internal const uint IX = 1u << 26;
        internal const uint STO = 1u << 27;
        internal const uint STU = 1u << 28;

        /// <summary>
        /// The data status bits, 6.5.1. K is not one of them.
        /// </summary>
        internal const uint Data = Z | C | S | O | IVO | DZ | FU | FO | BO;

        /// <summary>
        /// The bits that an _OldStatus case has on before it: the data status bits, K and the ignorable trap bits that an instruction can set.
        /// </summary>
        /// <remarks>
        /// Address zero and the trace bits are not among them: the operand access and the end of every instruction change those.
        /// </remarks>
        internal const uint Old = Data | K | IOV | DR | IX | STO | STU;

        private const long Base = 65536;        // the B register
        private const long Memory8 = Base + 8;  // the operand B.8, address code 42H
        private const int CodeB8 = 0x42;
        private const int CodeR1 = 0xD0;
        private const int CodeR2 = 0xD1;
        private const int CodeR3 = 0xD2;
        private const int CodeR4 = 0xD3;

        private static readonly string[] s_integerTypes = { "BY", "H", "W" };

        /// <summary>
        /// Adds the names and values of registers, and replaces a value that is there.
        /// </summary>
        private sealed class RegisterSet
        {
            private readonly List<string> _names = new List<string>();
            private readonly List<long> _values = new List<long>();

            public int Count => _names.Count;

            public string NameAt(int index) => _names[index];

            public long ValueAt(int index) => _values[index];

            public RegisterSet Set(string name, long value)
            {
                int place = _names.IndexOf(name);
                if (place >= 0)
                {
                    _values[place] = value;
                }
                else
                {
                    _names.Add(name);
                    _values.Add(value);
                }
                return this;
            }

            public RegisterSet Copy()
            {
                var copy = new RegisterSet();
                copy._names.AddRange(_names);
                copy._values.AddRange(_values);
                return copy;
            }

            public JObject ToJson()
            {
                var json = new JObject();
                for (int i = 0; i < _names.Count; i++)
                {
                    json[_names[i]] = _values[i];
                }
                return json;
            }
        }

        /// <summary>
        /// One instruction with its start and its end.
        /// </summary>
        private sealed class Row
        {
            public string Name;
            public string Assembly;
            public int[] Bytes;

            /// <summary>
            /// The registers before, without P, B and ST.
            /// </summary>
            public RegisterSet Before = new RegisterSet().Set("i1", 0x11223344).Set("i2", 0x22334455).Set("i3", 0x33445566).Set("i4", 0x44556677);

            /// <summary>
            /// B before the instruction.
            /// </summary>
            public long BaseRegister = Base;

            /// <summary>
            /// The registers that change.
            /// </summary>
            public RegisterSet Changed = new RegisterSet();

            /// <summary>
            /// The bytes of memory before, by address.
            /// </summary>
            public SortedDictionary<long, int> Ram = new SortedDictionary<long, int>();

            /// <summary>
            /// The bytes of memory that change.
            /// </summary>
            public SortedDictionary<long, int> RamChanged = new SortedDictionary<long, int>();

            /// <summary>
            /// The status bits that the instruction sets.
            /// </summary>
            public uint On;

            /// <summary>
            /// The status bits that the instruction sets or resets. The others stay as they were.
            /// </summary>
            public uint Decided = Data;

            /// <summary>
            /// Status bits that the case needs before it.
            /// </summary>
            public uint Start;

            /// <summary>
            /// Status bits that are never on before the instruction, beside those it needs: the instruction reads them, or it is not proved what it does with them.
            /// </summary>
            public uint NotBefore;

            /// <summary>
            /// Status bits that are not compared.
            /// </summary>
            public uint Open;

            /// <summary>
            /// True when the instruction loads the trap bits as values, so that no trap comes with them.
            /// </summary>
            public bool NoTrap;

            /// <summary>
            /// P afterwards, or -1 for the next instruction.
            /// </summary>
            public long Next = -1;

            /// <summary>
            /// The number of a trap from 31 on that stops the instruction, or 0. P stays at the instruction and nothing changes.
            /// </summary>
            public int Fatal;

            /// <summary>
            /// True when the instruction has saved its status before the trap of <see cref="Fatal"/>.
            /// </summary>
            public bool StatusSaved;

            public Row Memory(long address, ulong bits, int bytes)
            {
                int[] split = FloatConstCaseGenerator.Be(bits, bytes);
                for (int i = 0; i < bytes; i++)
                {
                    Ram[address + i] = split[i];
                }
                return this;
            }

            public Row MemoryChanged(long address, ulong bits, int bytes)
            {
                int[] split = FloatConstCaseGenerator.Be(bits, bytes);
                for (int i = 0; i < bytes; i++)
                {
                    RamChanged[address + i] = split[i];
                }
                return this;
            }
        }

        /// <summary>
        /// All cases of this generator that stand alone.
        /// </summary>
        /// <returns>
        /// The cases, in a fixed order.
        /// </returns>
        public static List<JObject> AllCases()
        {
            var cases = new List<JObject>();
            AddBitCases(cases);
            AddBitFieldCases(cases);
            AddShiftCases(cases);
            AddJumpOnStatusCases(cases);
            AddChainCases(cases);
            AddReturnCases(cases);
            AddHeapReturnCases(cases);
            AddHeapReleaseCases(cases);
            AddTrapEnableCases(cases);
            AddRegisterBlockCases(cases);
            AddLoopCases(cases);
            AddPowerCases(cases);
            AddFloatSumCases(cases);
            AddFloatStepCases(cases);
            AddFloatSignCases(cases);
            AddRemainderCases(cases);
            AddPolynomialCases(cases);
            AddConversionCases(cases);
            AddRoundingConversionCases(cases);
            AddSpecialRegisterCases(cases);
            AddBitTypeCases(cases);
            AddMiscellaneousCases(cases);
            AddStringCases(cases);
            AddBlockMoveCases(cases);
            AddAddressCases(cases);
            AddBitFillCases(cases);
            AddFloatStoreCases(cases);
            AddTranslatedMoveCases(cases);
            AddBothEndCases(cases);
            AddLocateOutsideCases(cases);
            AddStringInsideCases(cases);
            AddCalculateIndexCases(cases);
            AddDescriptorCases(cases);
            AddPostIndexCases(cases);
            AddIllegalOperandCases(cases);
            AddTestProgramCases(cases);
            return cases;
        }

        /// <summary>
        /// Adds a case with the status register 0 before it, and the same with all other status bits on.
        /// </summary>
        /// <param name="cases">
        /// The list.
        /// </param>
        /// <param name="row">
        /// The case.
        /// </param>
        private static void Add(List<JObject> cases, Row row)
        {
            cases.Add(ToJson(row, row.Name, row.Start));

            // A trap bit that the instruction sets is off before it: the runners know the trap by the bit that comes on.
            uint before = row.Start | (Old & ~row.NotBefore & ~TrapOf(row));
            cases.Add(ToJson(row, row.Name + "_OldStatus", before));
        }

        private static JObject ToJson(Row row, string name, uint status)
        {
            RegisterSet before = row.Before.Copy().Set("pc", FloatConstCaseGenerator.PC0).Set("b", row.BaseRegister).Set("st", status);
            RegisterSet after = before.Copy();
            for (int i = 0; i < row.Changed.Count; i++)
            {
                after.Set(row.Changed.NameAt(i), row.Changed.ValueAt(i));
            }
            after.Set("pc", row.Fatal != 0 ? FloatConstCaseGenerator.PC0 : row.Next >= 0 ? row.Next : FloatConstCaseGenerator.PC0 + row.Bytes.Length);
            after.Set("st", row.Fatal != 0 && !row.StatusSaved ? status : row.On | (status & ~row.Decided));

            var ram = new JArray();
            var ramAfter = new JArray();
            SortedDictionary<long, int>.Enumerator bytes = row.Ram.GetEnumerator();
            while (bytes.MoveNext())
            {
                long address = bytes.Current.Key;
                ram.Add(new JArray(address, bytes.Current.Value));
                ramAfter.Add(new JArray(address, row.RamChanged.TryGetValue(address, out int changed) ? changed : bytes.Current.Value));
            }
            SortedDictionary<long, int>.Enumerator written = row.RamChanged.GetEnumerator();
            while (written.MoveNext())
            {
                if (!row.Ram.ContainsKey(written.Current.Key))
                {
                    throw new InvalidOperationException($"{name}: byte {written.Current.Key:X} changes but is not in the memory before");
                }
            }

            var json = new JObject
            {
                ["name"] = name,
                ["assembly"] = row.Assembly,
                ["bytes"] = new JArray(row.Bytes),
                ["initial"] = new JObject { ["regs"] = before.ToJson(), ["ram"] = ram },
                ["final"] = new JObject { ["regs"] = after.ToJson(), ["ram"] = ramAfter },
                ["maxInstructions"] = 1,
            };
            uint trap = TrapOf(row);
            if (trap != 0)
            {
                json["expectedTrap"] = TrapName(trap);
                json["expectedTrapBits"] = trap;
            }
            if (row.Fatal != 0)
            {
                json["expectedTrap"] = row.Fatal == IndexScalingTrap ? "IndexScalingError" : row.Fatal == IllegalInstructionTrap ? "IllegalInstructionCode" : "IllegalOperandSpecifier";
                json["expectedTrapBits"] = 1ul << row.Fatal;
            }
            if (row.Open != 0)
            {
                json["stUnchecked"] = row.Open;
            }
            return json;
        }

        /// <summary>
        /// The trap bit that a case is about. Integer overflow is a data status bit first: it is compared with the status register, as in most other cases.
        /// </summary>
        /// <param name="row">
        /// The case.
        /// </param>
        /// <returns>
        /// One bit, or 0.
        /// </returns>
        private static uint TrapOf(Row row)
        {
            uint traps = row.NoTrap ? 0 : row.On & (IVO | DZ | FU | FO | BO | IOV | DR | IX | STO | STU);
            if (traps != 0 && !BitOperations.IsPow2(traps))
            {
                throw new InvalidOperationException($"two traps in one case: {traps:X}");
            }
            return traps;
        }

        private static string TrapName(uint trap)
        {
            switch (trap)
            {
                case IVO: return "InvalidOperation";
                case DZ: return "DivisionByZero";
                case FU: return "FloatingUnderflow";
                case FO: return "FloatingOverflow";
                case BO: return "BcdOverflow";
                case IOV: return "IllegalOperandValue";
                case DR: return "DescriptorRange";
                case IX: return "IllegalIndex";
                case STO: return "StackOverflow";
                case STU: return "StackUnderflow";
                default: throw new ArgumentOutOfRangeException(nameof(trap));
            }
        }

        // ------------------------------------------------------------ operands

        /// <summary>
        /// The code of an instruction: one byte up to FBH, else two.
        /// </summary>
        private static int[] Code(int opcode, params int[] operands)
        {
            int[] first = opcode > 0xFF ? new[] { opcode >> 8, opcode & 0xFF } : new[] { opcode };
            return FloatConstCaseGenerator.Cat(first, operands);
        }

        /// <summary>
        /// A constant operand: one byte for -32 to 31, else the byte, halfword or word constant (Table 13).
        /// </summary>
        private static int[] Constant(long value)
        {
            if (value >= -32 && value <= 31)
            {
                return new[] { (int)(value & 0x3F) };
            }
            if (value >= -128 && value <= 127)
            {
                return new[] { 0xCD, (int)(value & 0xFF) };
            }
            if (value >= -32768 && value <= 32767)
            {
                return new[] { 0xCE, (int)((value >> 8) & 0xFF), (int)(value & 0xFF) };
            }
            return FloatConstCaseGenerator.Cat(new[] { 0xCF }, FloatConstCaseGenerator.Be((ulong)value & 0xFFFFFFFF, 4));
        }

        private static int[] Absolute(long address)
        {
            return FloatConstCaseGenerator.Cat(new[] { 0xC4 }, FloatConstCaseGenerator.Be((ulong)address, 4));
        }

        private static string Number(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string NameOf(long value)
        {
            return value < 0 ? "Minus" + Number(-value) : Number(value);
        }

        private static ulong MaskOf(int bits)
        {
            return bits == 64 ? ulong.MaxValue : (1ul << bits) - 1;
        }

        private static uint FlagsOf(ulong value, int bits)
        {
            value &= MaskOf(bits);
            return (value == 0 ? Z : 0) | (((value >> (bits - 1)) & 1) != 0 ? S : 0);
        }

        /// <summary>
        /// Puts bytes on both sides of an operand in memory, so that a write that is too wide or to the wrong place is seen.
        /// </summary>
        private static void Surround(Row row, long address, int bytes)
        {
            for (int i = 1; i <= 4; i++)
            {
                row.Ram[address - i] = 0xA0 + i;
                row.Ram[address + bytes - 1 + i] = 0xB0 + i;
            }
        }
    }
}
