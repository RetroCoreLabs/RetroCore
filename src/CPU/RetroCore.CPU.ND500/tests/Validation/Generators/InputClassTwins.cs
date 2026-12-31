//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using global::Newtonsoft.Json.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    // Second copies of cases that the other generators made, with something on before the instruction that it has to reset, to keep or to overlook.
    public static partial class InputClassCaseGenerator
    {
        private const int WithoutTrapPerInstruction = 2;
        private const int WideRegistersPerInstruction = 12;

        /// <summary>
        /// Copies of cases of every instruction with old trap bits in the status register, and of BY and H cases with other bits in the upper part of the operand registers.
        /// </summary>
        /// <param name="cases">
        /// The cases of the other generators.
        /// </param>
        /// <param name="instructions">
        /// The instruction table, for the group and the name of an operation code.
        /// </param>
        /// <returns>
        /// The new cases.
        /// </returns>
        public static List<JObject> Twins(JArray cases, InstructionSpec[] instructions)
        {
            var byCode = new Dictionary<int, InstructionSpec>();
            for (int i = 0; i < instructions.Length; i++)
            {
                byCode[Convert.ToInt32(instructions[i].Opcode, 16)] = instructions[i];
            }

            var twins = new List<JObject>();
            var taken = new Dictionary<string, int>();
            var names = new HashSet<string>();
            for (int i = 0; i < cases.Count; i++)
            {
                var one = (JObject)cases[i];
                if (one["isNegativeTest"] != null || ((string)one["name"]).Contains("NegativeTest", StringComparison.Ordinal))
                {
                    continue;
                }
                var bytes = (JArray)one["bytes"];
                int code = (int)bytes[0];
                if (code >= 0xFC)
                {
                    code = code << 8 | (int)bytes[1];
                }
                if (!byCode.TryGetValue(code, out InstructionSpec instruction))
                {
                    continue;
                }

                JObject old = WithOldTrapBits(one, code, instruction);
                if (old != null && !names.Contains((string)old["name"]) && Take(taken, $"{code:X} {(string)one["expectedTrap"]}", one["expectedTrap"] == null ? WithoutTrapPerInstruction : 1))
                {
                    twins.Add(old);
                    names.Add((string)old["name"]);
                }
                JObject target = WithWideTarget(one, code);
                if (target != null && !names.Contains((string)target["name"]) && Take(taken, $"{code:X} target", WideRegistersPerInstruction))
                {
                    twins.Add(target);
                    names.Add((string)target["name"]);
                }
                JObject wide = WithWideRegisters(one, code);
                if (wide != null && !names.Contains((string)wide["name"]) && Take(taken, $"{code:X} wide", WideRegistersPerInstruction))
                {
                    twins.Add(wide);
                    names.Add((string)wide["name"]);
                }
            }
            return twins;
        }

        private static bool Take(Dictionary<string, int> taken, string key, int limit)
        {
            taken.TryGetValue(key, out int count);
            if (count >= limit)
            {
                return false;
            }
            taken[key] = count + 1;
            return true;
        }

        /// <summary>
        /// What an instruction does with trap bits that are on before it: Appendix I of ND-05.009.4, and 6.5.1.
        /// </summary>
        /// <param name="instruction">
        /// The instruction.
        /// </param>
        /// <param name="kept">
        /// The bits that stay on.
        /// </param>
        /// <returns>
        /// The bits that it resets, unless it sets them itself.
        /// </returns>
        /// <remarks>
        /// A bit in neither is one that is tried elsewhere in this class, or whose treatment is not proved for both processors.
        /// </remarks>
        private static uint ResetBy(InstructionSpec instruction, out uint kept)
        {
            const uint DataTraps = IVO | DZ | FU | FO | BO;
            kept = 0;
            switch (instruction.FunctionName)
            {
                // The status register, the trap enables, and instructions with cases of their own above.
                case "St1Get":
                case "St1Set":
                case "Ote1Set":
                case "Ote2Set":
                case "Clrk":
                case "PsSet":
                case "CadSet":
                case "Axi":
                case "Ixi":
                case "Loop":
                case "Loopi":
                case "Loopd":
                case "Ifstgo":
                case "IfStackGo":
                case "Getb":
                case "Jumps":
                    return 0;
                // Packed decimal: BO is a result of the instruction.
                case "Padd":
                case "Paddr":
                case "Psub":
                case "Psubr":
                case "Pmpy":
                case "Pmpyr":
                case "Ppack":
                case "Ppackr":
                case "Pupack":
                case "Pupackr":
                case "Pcomp":
                case "Pshift":
                case "Pshiftr":
                    return DataTraps & ~BO;
                case "Set1":
                case "Laddr":
                case "Rladdr":
                case "Bladdr":
                case "Lind":
                case "Cind":
                case "Int":
                case "Intr":
                    return DataTraps;
                case "Scomp":
                    kept = IX | STO | STU;
                    return DataTraps;
            }
            switch (instruction.Class)
            {
                case "MOVE":
                case "COMPARE":
                case "ARITHMETIC":
                case "LOGICAL":
                case "FLOAT_MATH":
                    kept = IOV | DR | IX | STO | STU;
                    return DataTraps;
                case "SHIFT":
                case "BITFIELD":
                    kept = DR | IX | STO | STU;
                    return DataTraps | IOV;
                case "STRING":
                    kept = IX | STO | STU;
                    return DataTraps;
                case "BRANCH":
                    kept = DataTraps | IOV | DR | IX | STO | STU;
                    return 0;
                default:
                    return 0;
            }
        }

        private static JObject WithOldTrapBits(JObject one, int code, InstructionSpec instruction)
        {
            var before = (JObject)one["initial"]["regs"];
            uint own = one["expectedTrapBits"] == null ? 0 : (uint)((ulong)one["expectedTrapBits"] & 0xFFFFFFFF);
            uint start = before["st"] == null ? 0 : (uint)before["st"];
            uint reset;
            uint kept;
            uint result;
            uint open = 0;
            if (instruction.Class == "CALL")
            {
                if (own != 0 || one["expectedTrap"] != null || !StatusAfterCall(instruction.FunctionName, out reset, out kept, out result))
                {
                    return null;
                }
                // Single instruction, branch and call trace: tried nowhere, they depend on enable bits (Table 9).
                open = 7u << 17;
            }
            else
            {
                reset = ResetBy(instruction, out kept);
                if (one["final"]["regs"]["st"] == null)
                {
                    return null;
                }
                result = (uint)one["final"]["regs"]["st"];
            }
            if (one["stUnchecked"] != null)
            {
                open |= (uint)one["stUnchecked"];
            }
            // A bit whose trap is switched on would start that trap, and a second instruction has its own rules.
            uint enabled = EnabledTraps(before);
            if ((int?)one["maxInstructions"] > 1)
            {
                return null;
            }
            uint preset = (reset | kept) & ~own & ~start & ~open & ~enabled & ~(result & (reset | kept) & ~K);
            // An instruction that stops in a trap that is not ignored changes nothing, so the old bits cannot be told from kept ones.
            if (preset == 0 || (own & ~(Data | IOV | DR | IX | STO | STU)) != 0 || one["expectedTrap"] != null && own == 0)
            {
                return null;
            }

            var twin = (JObject)one.DeepClone();
            twin["name"] = $"OldTrapBits_{code:X}_{(string)one["name"]}";
            twin["initial"]["regs"]["st"] = start | preset;
            twin["final"]["regs"]["st"] = result | (preset & kept);
            if (open != 0)
            {
                twin["stUnchecked"] = open;
            }
            return twin;
        }

        private static uint EnabledTraps(JObject registers)
        {
            uint enabled = 0;
            string[] names = { "ote1", "cte1", "mte1" };
            for (int i = 0; i < names.Length; i++)
            {
                enabled |= registers[names[i]] == null ? 0 : (uint)registers[names[i]];
            }
            return enabled;
        }

        /// <summary>
        /// The status after a call, an entry point and a return, 13.7 to 13.11: the data status bits are unaffected; RET and RETB reset K, RETK and RETBK set it.
        /// </summary>
        private static bool StatusAfterCall(string name, out uint reset, out uint kept, out uint result)
        {
            reset = 0;
            result = 0;
            kept = Data | IOV | DR | IX;
            switch (name)
            {
                case "Call":
                case "Callg":
                    kept |= K | STO | STU;
                    return true;
                case "Entm":
                case "Entd":
                case "Ents":
                case "Entsn":
                case "Entf":
                case "Entfn":
                case "Entb":
                    kept |= STU;
                    return true;
                case "Ret":
                case "Retb":
                    reset = K;
                    kept |= STO;
                    return true;
                case "Retk":
                case "Retbk":
                    result = K;
                    kept |= STO;
                    return true;
                case "Retd":
                    kept |= STO;
                    return true;
                default:
                    return false;
            }
        }

        private static readonly string[] s_readOnlyRegister2 = { ":=", "+", "-", "*", "/", "AND", "OR", "XOR", "COMP" };

        /// <summary>
        /// The same case with other bits above a BY or H value in the registers that the instruction only reads.
        /// </summary>
        /// <remarks>
        /// A BY or H operand in a register is the lowest 8 or 16 bits of it (5.3); the bits above it do not take part.
        /// </remarks>
        private static JObject WithWideRegisters(JObject one, int code)
        {
            string[] words = ((string)one["assembly"]).ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != 3)
            {
                return null;
            }
            bool halfword = words[0][0] == 'H';
            string type = halfword ? "H" : "BY";
            if (!words[0].StartsWith(type, StringComparison.Ordinal) || words[0].Length > type.Length + 1)
            {
                return null;
            }
            string[] operands = words[2].Split(',');
            int read;
            if (words[0].Length > type.Length)
            {
                // BY1 AND I2: register 1 is a source and the result, register 2 a source only.
                read = Array.IndexOf(s_readOnlyRegister2, words[1]) >= 0 && operands.Length == 1 ? 1 : 0;
                if (operands[0].EndsWith(words[0][^1]))
                {
                    return null;
                }
            }
            else
            {
                switch (words[1])
                {
                    case "TEST":
                        read = 1;
                        break;
                    case "COMP2":
                        read = 2;
                        break;
                    case "MOVE":
                    case "ADD2":
                    case "SUB2":
                    case "MUL2":
                    case "DIV2":
                        // The first operand is a source, the second the result (MOVE) or both.
                        read = words[1] == "MOVE" ? 1 : 0;
                        break;
                    case "ADD3":
                    case "SUB3":
                    case "MUL3":
                    case "DIV3":
                        read = 2;
                        break;
                    default:
                        read = 0;
                        break;
                }
            }

            var before = (JObject)one["initial"]["regs"];
            var after = (JObject)one["final"]["regs"];
            uint valueBits = halfword ? 0xFFFFu : 0xFFu;
            JObject twin = null;
            for (int i = 0; i < read && i < operands.Length; i++)
            {
                string name = operands[i].ToLowerInvariant();
                if (name.Length != 2 || name[0] != 'i' || before[name] == null)
                {
                    continue;
                }
                bool written = false;
                for (int other = read; other < operands.Length; other++)
                {
                    written |= operands[other] == operands[i];
                }
                uint value = (uint)before[name];
                if (written || (value & ~valueBits) != 0 || after[name] != null && (uint)after[name] != value)
                {
                    continue;
                }
                twin ??= (JObject)one.DeepClone();
                uint wide = value | (0x5A3CF069u & ~valueBits);
                twin["initial"]["regs"][name] = wide;
                twin["final"]["regs"][name] = wide;
            }
            if (twin != null)
            {
                twin["name"] = $"WideRegister_{code.ToString("X", CultureInfo.InvariantCulture)}_{(string)one["name"]}";
            }
            return twin;
        }

        private static readonly string[] s_readsTarget = { "+", "-", "*", "/", "NEG", "ABS", "INV", "AND", "OR", "XOR" };

        /// <summary>
        /// The same case with other bits above the value in the register that the instruction reads and then writes: BY1 +, H1 NEG and the like.
        /// </summary>
        private static JObject WithWideTarget(JObject one, int code)
        {
            string[] words = ((string)one["assembly"]).ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2 || words.Length > 3)
            {
                return null;
            }
            bool halfword = words[0].Length == 2 && words[0][0] == 'H';
            if (!halfword && (words[0].Length != 3 || !words[0].StartsWith("BY", StringComparison.Ordinal)) || Array.IndexOf(s_readsTarget, words[1]) < 0)
            {
                return null;
            }
            string name = "i" + words[0][^1];
            JToken before = one["initial"]["regs"][name];
            // Without the register after it, the case says nothing about the result.
            if (before == null || one["final"]["regs"][name] == null || words.Length == 3 && words[2].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            uint valueBits = halfword ? 0xFFFFu : 0xFFu;
            var twin = (JObject)one.DeepClone();
            twin["name"] = $"WideTarget_{code.ToString("X", CultureInfo.InvariantCulture)}_{(string)one["name"]}";
            twin["initial"]["regs"][name] = ((uint)before & valueBits) | (0x5A3CF069u & ~valueBits);
            return twin;
        }
    }
}
