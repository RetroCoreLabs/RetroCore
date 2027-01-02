//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Numerics;
using global::Newtonsoft.Json.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    // Operand values at the ends of the legal range and outside it: bits, bit fields, shifts, jumps on a status bit, CHAIN, SETE and CLTE, loops, powers.
    public static partial class InputClassCaseGenerator
    {
        // The upper part of a register that a byte or halfword instruction must not look at.
        private const long OtherBits = 0xA5C30F00;

        private static long InRegister(ulong value, int bits)
        {
            return bits == 32 ? (long)value : (long)((ulong)(OtherBits | 0x96) & 0xFFFFFFFF & ~MaskOf(bits) | value);
        }

        /// <summary>
        /// GETBI, PUTBI, SETBI and CLEBI, 10.27 to 10.30.
        /// </summary>
        /// <remarks>
        /// A bit number that is negative, or not below the number of bits in the operand, is an illegal operand value. GETBI then gives 0 and Z, CLEBI Z,
        /// SETBI nothing, PUTBI Z from the bit it should have put; the operand stays as it was (MC 001461B to 001513B, MC5000 003335B to 003352B).
        /// </remarks>
        private static void AddBitCases(List<JObject> cases)
        {
            string[] names = { "GETBI", "PUTBI", "SETBI", "CLEBI" };
            int[] opcodes = { 0xFCB4, 0xFDD4, 0xFE80, 0xFE7D };
            for (int type = 0; type < 3; type++)
            {
                int bits = 8 << type;
                int[] numbers = { 0, 3, bits - 1, bits, bits + 1, 127, -1, -bits, -100 };
                ulong[] operands = { 0x80000001 >> (32 - bits) | 1, (MaskOf(bits) >> 1) & ~1ul };
                for (int op = 0; op < 4; op++)
                {
                    int code = op == 0 && type == 2 ? 0xFDD0 : opcodes[op] + (op < 2 ? 4 : 1) * type;
                    for (int n = 0; n < numbers.Length; n++)
                    {
                        for (int v = 0; v < operands.Length; v++)
                        {
                            for (int place = 0; place < 3; place++)
                            {
                                // 0: operand in R2. 1: operand in memory. 2: operand in memory and the bit number in R3, with other bits above it.
                                int number = numbers[n];
                                bool outside = number < 0 || number >= bits;
                                ulong operand = operands[v];
                                ulong bit = outside ? 0 : (operand >> number) & 1;
                                bool put = v == 0;      // the bit that PUTBI puts
                                var row = new Row
                                {
                                    Name = $"Bit_{names[op]}_{s_integerTypes[type]}_{operand:X}_Bit{NameOf(number)}{(place == 0 ? "_R" : place == 1 ? "_Memory" : "_NumberInR")}",
                                    Assembly = $"{s_integerTypes[type]}{(op < 2 ? "1" : "")} {names[op]} {(place == 0 ? "I2" : "B.8")},{(place == 2 ? "I3" : "$" + Number(number))}",
                                    Bytes = Code(code, FloatConstCaseGenerator.Cat(new[] { place == 0 ? CodeR2 : CodeB8 }, place == 2 ? new[] { CodeR3 } : Constant(number))),
                                    Decided = Data | IOV,
                                };
                                if (place == 2)
                                {
                                    row.Before.Set("i3", OtherBits | (number & 0xFF));
                                }

                                ulong result = operand;
                                if (op == 0)
                                {
                                    row.Changed.Set("i1", (long)bit);
                                    row.On = bit == 0 ? Z : 0;
                                }
                                else if (op == 1)
                                {
                                    row.Before.Set("i1", put ? 0x12345679 : 0xFFFFFFFE);
                                    row.On = put ? 0 : Z;
                                    result = outside ? operand : put ? operand | 1ul << number : operand & ~(1ul << number);
                                }
                                else if (op == 2)
                                {
                                    result = outside ? operand : operand | 1ul << number;
                                }
                                else
                                {
                                    row.On = Z;
                                    result = outside ? operand : operand & ~(1ul << number);
                                }
                                if (outside)
                                {
                                    row.On |= IOV;
                                }

                                if (place == 0)
                                {
                                    // Only GETBI leaves its operand alone. What the others do with the upper part of a register is not what is tried here.
                                    row.Before.Set("i2", op == 0 ? InRegister(operand, bits) : (long)operand);
                                    if (result != operand)
                                    {
                                        row.Changed.Set("i2", (long)result);
                                    }
                                }
                                else
                                {
                                    row.Memory(Memory8, operand, bits / 8);
                                    Surround(row, Memory8, bits / 8);
                                    row.MemoryChanged(Memory8, result, bits / 8);
                                }
                                Add(cases, row);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// GETBF and PUTBF with a field that is not inside the operand, 10.31 and 10.32.
        /// </summary>
        /// <remarks>
        /// "An illegal operand value trap condition is caused if [bit No.] is negative, if [field size] is zero or negative, or if [bit No.] or
        /// [bit No.] + [field size] is greater than the number of bits in the data type." GETBF then gives 0 (MC 001516B, MC5000 003353B), PUTBF leaves the
        /// operand (MC 001524B to 001526B, MC5000 003473B). Z and S after PUTBF are not compared: the ND-500 takes them from the register, and what the ND-5000
        /// does at 003474B is not proved. A legal field is tried by the bit field generator.
        /// </remarks>
        private static void AddBitFieldCases(List<JObject> cases)
        {
            for (int type = 0; type < 3; type++)
            {
                int bits = 8 << type;
                int[,] fields = { { -1, 4 }, { -100, 4 }, { 0, 0 }, { 3, 0 }, { 0, -1 }, { 4, -100 }, { 0, bits + 1 }, { 1, bits }, { bits - 1, 2 }, { bits, 1 }, { 100, 20 } };
                for (int f = 0; f < fields.GetLength(0); f++)
                {
                    int number = fields[f, 0];
                    int size = fields[f, 1];
                    ulong operand = 0xA5A5A5A5 & MaskOf(bits);
                    for (int put = 0; put < 2; put++)
                    {
                        for (int memory = 0; memory < 2; memory++)
                        {
                            string name = put == 0 ? "GETBF" : "PUTBF";
                            var row = new Row
                            {
                                Name = $"Field_{name}_{s_integerTypes[type]}_Bit{NameOf(number)}_Size{NameOf(size)}{(memory == 0 ? "_R" : "_Memory")}",
                                Assembly = $"{s_integerTypes[type]}1 {name} {(memory == 0 ? "I2" : "B.8")},${Number(number)},${Number(size)}",
                                Bytes = Code((put == 0 ? 0xFDE0 : 0xFDEC) + 4 * type, FloatConstCaseGenerator.Cat(new[] { memory == 0 ? CodeR2 : CodeB8 }, Constant(number), Constant(size))),
                                Decided = Data | IOV,
                                On = put == 0 ? Z | IOV : IOV,
                                Open = put == 0 ? 0 : Z | S,
                            };
                            if (put == 0)
                            {
                                row.Changed.Set("i1", 0);
                            }
                            if (memory == 0)
                            {
                                row.Before.Set("i2", put == 0 ? InRegister(operand, bits) : (long)operand);
                            }
                            else
                            {
                                row.Memory(Memory8, operand, bits / 8);
                                Surround(row, Memory8, bits / 8);
                            }
                            Add(cases, row);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// SHL, SHA and SHR, 10.24 to 10.26.
        /// </summary>
        /// <remarks>
        /// "A shiftcount equal to or greater than the size of the operand will produce an illegal operand value trap condition." The operand is left as it was,
        /// and Z and S follow it (MC 001450B to 001460B, MC5000 003260B to 003265B, 003300B to 003304B, 003317B to 003323B).
        /// </remarks>
        private static void AddShiftCases(List<JObject> cases)
        {
            string[] names = { "SHL", "SHA", "SHR" };
            for (int type = 0; type < 3; type++)
            {
                int bits = 8 << type;
                int[] counts = { 1, -1, 3, -3, bits - 1, 1 - bits, bits, -bits, bits + 1, -bits - 1, 127, -100 };
                ulong[] operands = { 1ul << (bits - 1) | 1, MaskOf(bits) >> 1, 0 };
                for (int op = 0; op < 3; op++)
                {
                    for (int n = 0; n < counts.Length; n++)
                    {
                        for (int v = 0; v < operands.Length; v++)
                        {
                            for (int place = 0; place < 3; place++)
                            {
                                // 0: operand in R2. 1: operand in memory. 2: operand in memory and the count in R3, with other bits above it.
                                if (place == 2 && v != 0)
                                {
                                    continue;
                                }
                                int count = counts[n];
                                ulong operand = operands[v];
                                bool outside = count >= bits || count <= -bits;
                                ulong result = outside ? operand : Shifted(op, operand, count, bits);
                                var row = new Row
                                {
                                    Name = $"Shift_{names[op]}_{s_integerTypes[type]}_{operand:X}_By{NameOf(count)}{(place == 0 ? "_R" : place == 1 ? "_Memory" : "_CountInR")}",
                                    Assembly = $"{s_integerTypes[type]} {names[op]} {(place == 0 ? "I2" : "B.8")},{(place == 2 ? "I3" : "$" + Number(count))}",
                                    Bytes = Code(0xFCA8 + 3 * op + type, FloatConstCaseGenerator.Cat(new[] { place == 0 ? CodeR2 : CodeB8 }, place == 2 ? new[] { CodeR3 } : Constant(count))),
                                    Decided = Data | IOV,
                                    On = FlagsOf(result, bits) | (outside ? IOV : 0),
                                };
                                if (place == 2)
                                {
                                    row.Before.Set("i3", OtherBits | (count & 0xFF));
                                }
                                if (place == 0)
                                {
                                    row.Before.Set("i2", (long)operand);
                                    row.Changed.Set("i2", (long)result);
                                }
                                else
                                {
                                    row.Memory(Memory8, operand, bits / 8);
                                    Surround(row, Memory8, bits / 8);
                                    row.MemoryChanged(Memory8, result, bits / 8);
                                }
                                Add(cases, row);
                            }
                        }
                    }
                }
            }
        }

        private static ulong Shifted(int op, ulong value, int count, int bits)
        {
            ulong mask = MaskOf(bits);
            int distance = count < 0 ? -count : count;
            if (op == 2)
            {
                int left = count < 0 ? bits - distance : distance;
                return left == 0 || left == bits ? value : (value << left | value >> (bits - left)) & mask;
            }
            if (count >= 0)
            {
                return (value << distance) & mask;
            }
            ulong result = value >> distance;
            if (op == 1 && ((value >> (bits - 1)) & 1) != 0)
            {
                result |= mask & ~(mask >> distance);
            }
            return result;
        }

        /// <summary>
        /// IF ST GO and IF -ST GO, 13.3, for every status bit that has a meaning after an instruction, and for bit numbers that do not exist.
        /// </summary>
        /// <remarks>
        /// Bits 0 to 29 can be tested. "Other values for [bit No.] will cause an illegal operand value trap condition; no jump is performed if [rel] is ST, the jump
        /// is performed if [rel] is -ST" (MC 002232B to 002240B, MC5000 003644B, 003645B and 003665B). The data status bits stay. Bit 16 itself is not tried,
        /// because the instruction changes it. The branch trap bit stays off after a jump, because its enable bit is off.
        /// </remarks>
        private static void AddJumpOnStatusCases(List<JObject> cases)
        {
            int[] opcodes = { 0xFC7B, 0xFD64, 0xFD65, 0xFC84 };     // ST with a byte and a halfword displacement, -ST with both
            int[] numbers = { 5, 6, 7, 8, 9, 11, 12, 13, 14, 15, 25, 26, 27, 28, 30, 31, 32, 127, -1, -100, 16 };
            for (int op = 0; op < 4; op++)
            {
                bool negated = op >= 2;
                bool half = op == 1 || op == 3;
                for (int n = 0; n < numbers.Length; n++)
                {
                    int number = numbers[n];
                    bool outside = number < 0 || number > 29;
                    for (int on = 0; on < 2; on++)
                    {
                        if (outside && on != 0)
                        {
                            continue;
                        }
                        uint bit = outside ? 0 : 1u << number;
                        bool jump = outside ? negated : (on != 0) != negated;
                        int distance = half ? (n % 2 == 0 ? 0x0120 : -0x0110) : (n % 2 == 0 ? 0x20 : -0x30);
                        var row = new Row
                        {
                            Name = $"JumpStatus_{(negated ? "Not" : "")}ST_{(half ? "H" : "BY")}_Bit{NameOf(number)}{(outside ? "" : on != 0 ? "_On" : "_Off")}",
                            Assembly = $"if{(negated ? "-" : "")}stgo{(half ? ":h" : "")} ${Number(number)}, ${Number(distance)}",
                            Bytes = Code(opcodes[op], FloatConstCaseGenerator.Cat(Constant(number), FloatConstCaseGenerator.Be((ulong)distance, half ? 2 : 1))),
                            Decided = IOV,
                            On = outside ? IOV : 0,
                            Start = on != 0 ? bit : 0,
                            NotBefore = bit,
                            Next = jump ? FloatConstCaseGenerator.PC0 + distance : -1,
                        };
                        Add(cases, row);
                    }
                }
            }
        }

        /// <summary>
        /// CHAIN, 15.7: 0 levels, a negative number of levels, a chain that is long enough and one that is too short.
        /// </summary>
        /// <remarks>
        /// MC 005340B to 005356B, MC5000 010412B to 010441B: with 0 levels or fewer the start address goes to the register, a negative number sets IOV, and an address of 0 sets K.
        /// When a link is 0 before the levels are done, the register holds the last element and K is set. The manual gives IOV there as well; neither microprogram does.
        /// With one level or more the ND-500 does not touch an old IOV and the ND-5000 resets it: that bit is not on before those cases.
        /// </remarks>
        private static void AddChainCases(List<JObject> cases)
        {
            const long First = 0x6000;
            const long Second = 0x6100;
            const long Third = 0x6200;
            for (int register = 0; register < 4; register++)
            {
                for (int far = 0; far < 2; far++)
                {
                    int offset = far == 0 ? 4 : 0x48;
                    int[] levels = { 0, 1, 2, 3, 4, 31, -1, -32, -1000, -0x7FFFFFFF };
                    long[] starts = { First, 0 };
                    for (int s = 0; s < starts.Length; s++)
                    {
                        for (int n = 0; n < levels.Length; n++)
                        {
                            int level = levels[n];
                            if (starts[s] == 0 && level > 0)
                            {
                                continue;
                            }
                            var row = new Row
                            {
                                Name = $"Chain_W{register + 1}_{(starts[s] == 0 ? "From0" : "FromFrame")}_Offset{offset}_Levels{NameOf(level)}",
                                Assembly = $"W{register + 1} chain 0x{starts[s]:X},${offset},${Number(level)}",
                                Bytes = Code(0xFD6C + register, FloatConstCaseGenerator.Cat(Absolute(starts[s]), Constant(offset), Constant(level))),
                                Decided = Data | K | IOV,
                                NotBefore = level > 0 ? IOV : 0,
                            };
                            row.Memory(First + offset, (ulong)Second, 4);
                            row.Memory(Second + offset, (ulong)Third, 4);
                            row.Memory(Third + offset, 0, 4);
                            long result = starts[s];
                            if (level > 0)
                            {
                                result = level == 1 ? Second : Third;
                                row.On = level > 2 ? K : 0;
                            }
                            else
                            {
                                row.On = (result == 0 ? Z | K : 0) | (level < 0 ? IOV : 0);
                            }
                            row.Changed.Set("i" + Number(register + 1), result);
                            Add(cases, row);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// SETE and CLTE, 16.5 and 16.6: one bit of the trap enable register, where the modify mask has it and where it does not.
        /// </summary>
        /// <remarks>
        /// The bits are those that no status bit of the _OldStatus cases belongs to, so that no trap is taken. A bit number above 63 is not tried: nothing says what it does.
        /// The bit number is a byte: of a register only bits 0 to 7 count, and of memory the one byte at the address.
        /// </remarks>
        private static void AddTrapEnableCases(List<JObject> cases)
        {
            string[] places = { "", "_Register", "_Memory" };
            int[] numbers = { 1, 10, 22, 29, 31, 32, 33, 40, 63 };
            for (int variant = 0; variant < 2 * places.Length; variant++)
            {
                int clear = variant & 1;
                int place = variant >> 1;
                for (int n = 0; n < numbers.Length; n++)
                {
                    for (int allowed = 0; allowed < 2; allowed++)
                    {
                        for (int was = 0; was < 2; was++)
                        {
                            int number = numbers[n];
                            // A bit that is as wanted already is no change, and the mask is not asked (ND-500 012533B, ND-5000 012141B).
                            bool refused = allowed == 0 && was == clear;
                            string register = number < 32 ? "ote1" : "ote2";
                            string mask = number < 32 ? "temm1" : "temm2";
                            long bit = 1L << (number & 31);
                            var row = new Row
                            {
                                Name = $"TrapEnable_{(clear == 0 ? "SETE" : "CLTE")}_Bit{number}{(allowed != 0 ? "" : "_NotInMask")}{(was != 0 ? "_WasOn" : "_WasOff")}{places[place]}",
                                Assembly = $"{(clear == 0 ? "sete" : "clte")} {(place == 0 ? "$" + number : place == 1 ? "r3" : "b.8")}",
                                Bytes = Code(clear == 0 ? 0xFD39 : 0xFD3A, place == 0 ? Constant(number) : new[] { place == 1 ? CodeR3 : CodeB8 }),
                                Decided = IOV,
                                On = refused ? IOV : 0,
                            };
                            row.Before.Set(register, was != 0 ? bit : 0).Set(mask, allowed != 0 ? bit : 0xFFFFFFFF & ~bit);
                            if (place == 1)
                            {
                                row.Before.Set("i3", OtherBits | (long)number);
                            }
                            else if (place == 2)
                            {
                                row.Memory(Memory8, (ulong)number, 1);
                                Surround(row, Memory8, 1);
                            }

                            if (!refused)
                            {
                                row.Changed.Set(register, clear == 0 ? bit : 0);
                            }
                            Add(cases, row);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// LREGBL of one register, 16.27, with the privilege and without it, and LCNTXT and SCNTXT without it (trap 33).
        /// </summary>
        /// <remarks>
        /// Without the privilege the mask is ANDed with 00307377777B (ND-5000, MC5000 011371B): PS, THA, CED, CAD, CTE, MTE and TEMM stay as they were.
        /// The manual names the same registers but THA, and ST2, which the microprogram loads together with ST1. ST2 has no case.
        /// </remarks>
        private static void AddRegisterBlockCases(List<JObject> cases)
        {
            const uint Privilege = 1u << 1;
            const long Block = 0x10400;
            string[] registers = { "l", "r", "i1", "e4", "ps", "tos", "ll", "hl", "tha", "ced", "cad", "ote1", "cte1", "mte1", "temm1" };
            int[] bits = { 1, 3, 4, 15, 17, 18, 19, 20, 21, 22, 23, 25, 26, 27, 28 };
            int[] words = { 1, 3, 4, 15, 18, 19, 20, 21, 22, 23, 24, 29, 31, 33, 35 };
            bool[] ordinary = { true, true, true, true, false, true, true, true, false, false, false, true, false, false, false };
            for (int i = 0; i < registers.Length; i++)
            {
                for (int privileged = 0; privileged < 2; privileged++)
                {
                    // OTE, CTE, MTE and TEMM are two words in the block.
                    bool two = bits[i] >= 25;
                    var row = new Row
                    {
                        Name = $"RegisterBlock_LREGBL_{registers[i].ToUpperInvariant()}{(privileged != 0 ? "_Privileged" : "")}",
                        Assembly = $"lregbl ${1 << bits[i]},${Block}",
                        Bytes = Code(0xFFF6, FloatConstCaseGenerator.Cat(Constant(1L << bits[i]), Constant(Block))),
                        Decided = 0,
                        Start = privileged != 0 ? Privilege : 0,
                        NotBefore = privileged != 0 ? 0 : Privilege,
                    };
                    row.Before.Set(registers[i], 5);
                    if (registers[i] == "ll")
                    {
                        // LL above HL guards everything outside HL to LL, the block too: the read would set ATR.
                        row.Before.Set("hl", 0x100);
                    }
                    row.Memory(Block + 4 * words[i], two ? 0x0000000200000000UL : 2, two ? 8 : 4);
                    if (privileged != 0 || ordinary[i])
                    {
                        row.Changed.Set(registers[i], 2);
                    }
                    Add(cases, row);
                }
            }

            for (int save = 0; save < 2; save++)
            {
                var row = new Row
                {
                    Name = $"RegisterBlock_{(save != 0 ? "SCNTXT" : "LCNTXT")}_NotPrivileged",
                    Assembly = save != 0 ? $"scntxt $16,${Block}" : $"lcntxt $16,${Block},$0",
                    Bytes = Code(0xFFF8 + save, FloatConstCaseGenerator.Cat(Constant(16), save != 0 ? Constant(Block) : FloatConstCaseGenerator.Cat(Constant(Block), Constant(0)))),
                    Decided = 0,
                    NotBefore = Privilege,
                    Fatal = IllegalInstructionTrap,
                };
                row.Memory(Block + 16, 2, 4);
                Add(cases, row);
            }
        }

        /// <summary>
        /// RET, RETK, IF K RET and RETD, 13.11: a normal return, and one with 0 for the old base register, for the return address or for both.
        /// </summary>
        /// <remarks>
        /// "If B.PREVB or B.RETA is zero ... a stack underflow trap condition occurs", when there is no domain to return to: CAD and CED are both 0 here.
        /// The trap is not enabled, so the return is done all the same: P and L are B.RETA and B is B.PREVB, also when that is 0. RETD does the same with L.
        /// A normal return resets an old STU.
        /// ND-500: MC 002541B to 002557B and 012615B to 012622B. ND-5000: MC5000 004406B to 004430B.
        /// </remarks>
        private static void AddReturnCases(List<JObject> cases)
        {
            const long OldBase = 0x10100;
            const long Return = 0x2000;
            string[] names = { "RET", "RETK", "IFKRET", "RETD" };
            string[] texts = { "ret", "retk", "if k ret", "retd" };
            int[] opcodes = { 0x80, 0x81, 0x9D, 0x82 };
            for (int op = 0; op < 4; op++)
            {
                bool direct = op == 3;
                for (int zero = 0; zero < 4; zero++)
                {
                    if (direct && zero > 1)
                    {
                        continue;
                    }
                    bool addressIsZero = direct ? zero == 1 : (zero & 1) != 0;
                    long address = addressIsZero ? 0 : Return;
                    long oldBase = (zero & 2) != 0 ? 0 : OldBase;
                    var row = new Row
                    {
                        Name = $"Return_{names[op]}{(zero == 0 ? "_Normal" : "")}{(addressIsZero ? "_Address0" : "")}{(oldBase == 0 ? "_OldBase0" : "")}",
                        Assembly = texts[op],
                        Bytes = Code(opcodes[op]),
                        On = (zero != 0 ? STU : 0) | (op == 1 || op == 2 ? K : 0),
                        Decided = STU | (direct ? 0 : K),
                        Start = op == 2 ? K : 0,
                        // Trace bits: they depend on the enable bits (Table 9).
                        Open = 7u << 17,
                        Next = address,
                    };
                    row.Before.Set("l", direct ? address : 0x5300);
                    if (!direct)
                    {
                        row.Memory(Base, (ulong)oldBase, 4);
                        row.Memory(Base + 4, (ulong)address, 4);
                        row.Changed.Set("b", oldBase);
                        row.Changed.Set("l", address);
                    }
                    Add(cases, row);
                }
            }
        }

        private const long HeapVariables = 0x12000;     // the TOS register
        private const long HeapLimit = 8;               // MAXL

        /// <summary>
        /// The heap of a case, 3.3: MAXL, STAH, ENDH, then one word for each log size. One list has a first block, and the words beside it have other values.
        /// </summary>
        private static void HeapBlockReleased(Row row, long block, int logSize)
        {
            const long OldHead = 0x14500;
            long list = HeapVariables + 12 + 4 * logSize;
            row.Before.Set("tos", HeapVariables);
            row.Memory(HeapVariables, (ulong)HeapLimit, 4);
            Surround(row, list, 4);
            row.Memory(list, (ulong)OldHead, 4);
            row.MemoryChanged(list, (ulong)block, 4);
            row.MemoryChanged(block, (ulong)OldHead, 4);
        }

        /// <summary>
        /// RETB and RETBK, 13.11: the block goes back to the heap, then the return as in <see cref="AddReturnCases"/>.
        /// </summary>
        /// <remarks>
        /// The block is released before B.PREVB and B.RETA are tested, so also when the return ends in a stack underflow. Nothing else is tested: not the log size against MAXL, and
        /// not B, which can be 0.
        /// ND-500: MC 000334B, 000335B, 002560B to 002562B, 002642B to 002650B, 002543B. ND-5000: MC5000 000706B, 000707B, 004363B to 004375B, 004406B.
        /// </remarks>
        private static void AddHeapReturnCases(List<JObject> cases)
        {
            const long OldBase = 0x10100;
            const long Return = 0x2000;
            int[] logSizes = { 0, 4, (int)HeapLimit, (int)HeapLimit + 1, 20 };
            for (int op = 0; op < 2; op++)
            {
                for (int size = 0; size < logSizes.Length; size++)
                {
                    for (int zero = 0; zero < 4; zero++)
                    {
                        for (int place = 0; place < 2; place++)
                        {
                            if (zero != 0 && size != 1)
                            {
                                continue;
                            }
                            long address = (zero & 1) != 0 ? 0 : Return;
                            long oldBase = (zero & 2) != 0 ? 0 : OldBase;
                            long block = place == 0 ? Base : 0;
                            var row = new Row
                            {
                                Name = $"HeapReturn_{(op == 0 ? "RETB" : "RETBK")}_LogSize{logSizes[size]}{(address == 0 ? "_Address0" : "")}{(oldBase == 0 ? "_OldBase0" : "")}{(block == 0 ? "_BlockAt0" : "")}",
                                Assembly = op == 0 ? "retb" : "retbk",
                                Bytes = Code(0xFE1C + op),
                                BaseRegister = block,
                                On = (zero != 0 ? STU : 0) | (op == 1 ? K : 0),
                                Decided = STU | K,
                                // Trace bits and address zero: other rules decide them (Table 9, 6.5.3).
                                Open = 7u << 17 | 1u << 24,
                                Next = address,
                            };
                            row.Before.Set("l", 0x5300);
                            row.Memory(block, (ulong)oldBase, 4);
                            row.Memory(block + 4, (ulong)address, 4);
                            row.Memory(block + 12, (ulong)logSizes[size], 4);
                            HeapBlockReleased(row, block, logSizes[size]);
                            row.Changed.Set("b", oldBase);
                            row.Changed.Set("l", address);
                            Add(cases, row);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// FREEB, 15.14: log sizes up to MAXL and above it, and a block at address 0.
        /// </summary>
        /// <remarks>
        /// The trap conditions are the addressing traps only: neither the log size nor the address is tested. The log size is an unsigned byte.
        /// ND-500: MC 000457B, 002566B to 002570B, 002643B to 002650B. ND-5000: MC5000 001000B, 004403B to 004405B.
        /// </remarks>
        private static void AddHeapReleaseCases(List<JObject> cases)
        {
            int[] logSizes = { 0, 4, (int)HeapLimit, (int)HeapLimit + 1, 20 };
            for (int size = 0; size < logSizes.Length; size++)
            {
                for (int place = 0; place < 2; place++)
                {
                    long block = place == 0 ? 0x14100 : 0;
                    var row = new Row
                    {
                        Name = $"HeapRelease_FREEB_LogSize{logSizes[size]}{(block == 0 ? "_BlockAt0" : "")}",
                        Assembly = $"freeb ${logSizes[size]},0x{block:X}",
                        Bytes = Code(0xFDB6, FloatConstCaseGenerator.Cat(Constant(logSizes[size]), new[] { 0xC4 }, FloatConstCaseGenerator.Be((ulong)block, 4))),
                        Decided = 0,
                        // Address zero: another rule decides it (6.5.3).
                        Open = 1u << 24,
                    };
                    row.Memory(block, 0x55667788, 4);
                    HeapBlockReleased(row, block, logSizes[size]);
                    Add(cases, row);
                }
            }
        }

        /// <summary>
        /// LOOPI, LOOPD and LOOP, 13.4 to 13.6: the index just before, at and after the limit, both signs of the step, and the step 0.
        /// </summary>
        /// <remarks>
        /// Z and S follow the new index. The step 0 is an illegal operand value and the next instruction follows; Z and S are not compared then, because the ND-500 takes them from the
        /// index (MC 002332B) as the manual says, and in the ND-5000 both are off (003676B, 003703B). The branch trap bit is not compared after a jump, see <see cref="AddJumpOnStatusCases"/>.
        /// </remarks>
        private static void AddLoopCases(List<JObject> cases)
        {
            string[] types = { "BY", "H", "W", "F", "D" };
            int[][] byteCodes = { new[] { 0xFCDE, 0xFCDF, 0xBF, 0xFD1C, 0xFD1D }, new[] { 0xFD23, 0xFD24, 0xFD25, 0xFD26, 0xFD27 }, new[] { 0xFD2D, 0xFD2E, 0xFD2F, 0xFD30, 0xFD31 } };
            int[][] halfCodes = { new[] { 0xFD1E, 0xFD1F, 0xE1, 0xFD21, 0xFD22 }, new[] { 0xFD28, 0xFD29, 0xFD2A, 0xFD2B, 0xFD2C }, new[] { 0xFD32, 0xFD33, 0xFD34, 0xFD35, 0xFD36 } };
            string[] names = { "LOOPI", "LOOPD", "LOOP" };
            // index, step, limit
            int[,] values = { { 3, 1, 5 }, { 4, 1, 5 }, { 5, 1, 5 }, { -1, 1, 5 }, { -9, 1, -5 }, { 6, -1, 5 }, { 5, -1, 5 }, { 1, -1, -3 }, { 0, -1, 0 }, { 4, 3, 7 }, { 5, 3, 7 }, { -6, 3, 7 }, { 9, -4, 5 }, { 8, -4, 5 }, { 4, -4, -5 }, { 3, 0, 5 }, { 7, 0, 5 }, { 0, 0, 5 }, { -7, 0, 5 } };
            for (int type = 0; type < 5; type++)
            {
                for (int v = 0; v < values.GetLength(0); v++)
                {
                    int index = values[v, 0];
                    int step = values[v, 1];
                    int limit = values[v, 2];
                    for (int op = 0; op < 3; op++)
                    {
                        if (op == 0 && step != 1 || op == 1 && step != -1)
                        {
                            continue;
                        }
                        for (int half = 0; half < 2; half++)
                        {
                            for (int memory = 0; memory < 2; memory++)
                            {
                                int next = index + step;
                                bool jump = step > 0 ? next <= limit : step < 0 && next >= limit;
                                int distance = half == 0 ? -0x24 : 0x0140;
                                string register = type < 3 ? "I" : "A";
                                int[] operands = FloatConstCaseGenerator.Cat(new[] { memory == 0 ? CodeR1 : CodeB8 }, op == 2 ? new[] { CodeR2 } : new int[0], new[] { CodeR3 }, FloatConstCaseGenerator.Be((ulong)distance, 1 + half));
                                var row = new Row
                                {
                                    Name = $"Loop_{names[op]}_{types[type]}_{NameOf(index)}{(op == 2 ? "_Step" + NameOf(step) : "")}_To{NameOf(limit)}{(memory == 0 ? "_R" : "_Memory")}{(half == 0 ? "_BY" : "_H")}",
                                    Assembly = $"{types[type]} {names[op]}{(half == 0 ? "" : ":h")} {(memory == 0 ? register + "1" : "B.8")},{(op == 2 ? register + "2," : "")}{register}3,${distance}",
                                    Bytes = Code((half == 0 ? byteCodes : halfCodes)[op][type], operands),
                                    Decided = op == 2 ? Data | IOV : Data,
                                    On = (next == 0 ? Z : 0) | (next < 0 ? S : 0) | (step == 0 ? IOV : 0),
                                    Open = step == 0 ? Z | S : 0,
                                    Next = jump ? FloatConstCaseGenerator.PC0 + distance : -1,
                                };
                                if (op == 2)
                                {
                                    SetOperand(row, 2, step, type, true);
                                }
                                SetOperand(row, 3, limit, type, true);
                                if (memory == 0)
                                {
                                    SetOperand(row, 1, index, type, false);
                                    SetResult(row, 1, next, type);
                                }
                                else
                                {
                                    row.Memory(Memory8, BitsOf(index, type), BytesOf(type));
                                    Surround(row, Memory8, BytesOf(type));
                                    row.MemoryChanged(Memory8, BitsOf(next, type), BytesOf(type));
                                }
                                Add(cases, row);
                            }
                        }
                    }
                }
            }
        }

        // Types are numbered 0 BY, 1 H, 2 W, 3 F, 4 D.
        private static int BytesOf(int type)
        {
            return type == 0 ? 1 : type == 1 ? 2 : type == 4 ? 8 : 4;
        }

        private static ulong BitsOf(long value, int type)
        {
            return type >= 3 ? FloatConstCaseGenerator.Encode(value, type == 4) : (ulong)value & MaskOf(8 << type);
        }

        /// <summary>
        /// Puts a whole number in register <paramref name="register"/> before the instruction.
        /// </summary>
        private static void SetOperand(Row row, int register, long value, int type, bool otherBits)
        {
            SetOperandBits(row, register, BitsOf(value, type), type, otherBits);
        }

        private static void SetOperandBits(Row row, int register, ulong bits, int type, bool otherBits)
        {
            if (type < 3)
            {
                row.Before.Set("i" + Number(register), otherBits ? InRegister(bits, 8 << type) : (long)bits);
                return;
            }
            row.Before.Set("a" + Number(register), type == 4 ? (long)(bits >> 32) : (long)bits);
            row.Before.Set("e" + Number(register), type == 4 ? (long)(bits & 0xFFFFFFFF) : 0x5A5A0000 + register);
        }

        private static void SetResult(Row row, int register, long value, int type)
        {
            SetResultBits(row, register, BitsOf(value, type), type);
        }

        private static void SetResultBits(Row row, int register, ulong bits, int type)
        {
            if (type < 3)
            {
                row.Changed.Set("i" + Number(register), (long)bits);
                return;
            }
            if (type == 4)
            {
                row.Changed.Set("a" + Number(register), (long)(bits >> 32));
                row.Changed.Set("e" + Number(register), (long)(bits & 0xFFFFFFFF));
                return;
            }
            // The lower half belongs to double float only.
            row.Before.Set("e" + Number(register), 0x5A5A0000 + register);
            row.Changed.Set("a" + Number(register), (long)bits);
        }

        /// <summary>
        /// IXI and AXI, 12.1 and 12.2, with a power that is negative or 0.
        /// </summary>
        /// <remarks>
        /// IXI: "A negative value of [j] and a value of [i] different from 1 or -1 will give zero. A negative value of [j] and a value of [i] equal to zero cause an illegal
        /// operand value trap condition and a zero result." AXI: 0 to a negative power gives the largest number and the same trap; the power 0 gives one.
        /// An IXI whose result does not fit is in <see cref="AddTooLargePowerCases"/>: the ND-500 leaves the largest number, the manual the lowest bits.
        /// </remarks>
        private static void AddPowerCases(List<JObject> cases)
        {
            int[] numbers = { 0, 1, -1, 2, -2, 5, -7 };
            int[] powers = { 0, 1, 2, -1, -2, -3, -32 };
            for (int type = 0; type < 3; type++)
            {
                for (int n = 0; n < numbers.Length; n++)
                {
                    for (int p = 0; p < powers.Length; p++)
                    {
                        int number = numbers[n];
                        int power = powers[p];
                        long result = number == 1 || number == -1 ? (power % 2 == 0 ? 1 : number) : power < 0 ? 0 : power == 0 ? 1 : power == 1 ? number : number * number;
                        var row = new Row
                        {
                            Name = $"Power_IXI_{s_integerTypes[type]}_{NameOf(number)}_To{NameOf(power)}",
                            Assembly = $"{s_integerTypes[type]}1 IXI I2,${power}",
                            Bytes = Code(0xFCC8 + 4 * type, FloatConstCaseGenerator.Cat(new[] { CodeR2 }, Constant(power))),
                            Decided = Data | IOV,
                            On = FlagsOf((ulong)result, 8 << type) | (number == 0 && power < 0 ? IOV : 0),
                        };
                        SetOperand(row, 2, number, type, true);
                        SetResult(row, 1, result, type);
                        Add(cases, row);
                    }
                }
            }
            for (int type = 3; type < 5; type++)
            {
                int[] zeroPowers = { 0, -1, -2, -32 };
                for (int p = 0; p < zeroPowers.Length; p++)
                {
                    for (int zero = 0; zero < 2; zero++)
                    {
                        if (zero == 0 && zeroPowers[p] != 0)
                        {
                            continue;
                        }
                        bool dbl = type == 4;
                        ulong result = zeroPowers[p] == 0 ? FloatConstCaseGenerator.Encode(1, dbl) : FloatConstCaseGenerator.Largest(0, dbl);
                        var row = new Row
                        {
                            Name = $"Power_AXI_{(dbl ? "D" : "F")}_{(zero != 0 ? "0" : "Minus3")}_To{NameOf(zeroPowers[p])}",
                            Assembly = $"{(dbl ? "D" : "F")}1 AXI A2,${zeroPowers[p]}",
                            Bytes = Code(dbl ? 0xFCC4 : 0xFCC0, FloatConstCaseGenerator.Cat(new[] { CodeR2 }, Constant(zeroPowers[p]))),
                            Decided = Data | IOV,
                            On = zeroPowers[p] < 0 ? IOV : 0,
                        };
                        SetOperand(row, 2, zero != 0 ? 0 : -3, type, true);
                        SetResultBits(row, 1, result, type);
                        Add(cases, row);
                    }
                }
            }
        }
    }
}
