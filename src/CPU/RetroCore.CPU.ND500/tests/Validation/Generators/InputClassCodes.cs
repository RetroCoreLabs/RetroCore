//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using global::Newtonsoft.Json.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    // Copies of cases for the operation codes that no case uses: the other register numbers, and the longer displacements of the jumps.
    public static partial class InputClassCaseGenerator
    {
        private const int CasesPerNewCode = 5;
        private const int JumpsPerNewCode = 4;

        [GeneratedRegex(@"\b([A-Za-z]{1,2})([1-4])\b")]
        private static partial Regex RegisterText();

        /// <summary>
        /// Cases for operation codes that no case in the two lists uses.
        /// </summary>
        /// <param name="others">
        /// The cases of the other generators.
        /// </param>
        /// <param name="own">
        /// The cases of this generator.
        /// </param>
        /// <param name="instructions">
        /// The instruction table.
        /// </param>
        /// <returns>
        /// The new cases.
        /// </returns>
        /// <remarks>
        /// <para><b>Register number</b></para>
        /// "tn" in the manual is an operation code for each of the four registers. The same case with registers 1 and n changed for each other,
        /// in the operation code, in the operands and in the values, has the same result with the same change.
        ///
        /// <para><b>Displacement</b></para>
        /// GO has a byte, a halfword and a word displacement, the conditional jumps have a byte and a halfword (13.1, 13.3).
        /// </remarks>
        public static List<JObject> UnusedCodes(JArray others, List<JObject> own, InstructionSpec[] instructions)
        {
            var byCode = new Dictionary<int, InstructionSpec>();
            for (int i = 0; i < instructions.Length; i++)
            {
                byCode.TryAdd(Convert.ToInt32(instructions[i].Opcode, 16), instructions[i]);
            }

            int total = others.Count + own.Count;
            var used = new HashSet<int>();
            for (int i = 0; i < total; i++)
            {
                used.Add(CodeOf(i < others.Count ? (JObject)others[i] : own[i - others.Count]));
            }

            var made = new List<JObject>();
            var taken = new Dictionary<string, int>();
            var names = new HashSet<string>();
            for (int i = 0; i < total; i++)
            {
                JObject one = i < others.Count ? (JObject)others[i] : own[i - others.Count];
                int code = CodeOf(one);
                if (one["isNegativeTest"] != null || ((string)one["name"]).Contains("NegativeTest", StringComparison.Ordinal) || !byCode.TryGetValue(code, out InstructionSpec instruction))
                {
                    continue;
                }

                if (instruction.Class == "BRANCH")
                {
                    for (int longer = 1; longer < 3; longer++)
                    {
                        if (code > 0xFF || used.Contains(code + longer) || !byCode.TryGetValue(code + longer, out InstructionSpec other) || other.FunctionName != instruction.FunctionName)
                        {
                            continue;
                        }
                        JObject jump = WithLongDisplacement(one, code + longer, 2 * longer);
                        if (jump != null && !names.Contains((string)jump["name"]) && Take(taken, $"{code + longer:X}", JumpsPerNewCode))
                        {
                            made.Add(jump);
                            names.Add((string)jump["name"]);
                        }
                    }
                    continue;
                }

                int first = code & ~3;
                if (!SameInstruction(byCode, first, instruction))
                {
                    continue;
                }
                for (int code2 = first; code2 < first + 4; code2++)
                {
                    // A string fill counts its elements in I2.
                    if (used.Contains(code2) || instruction.FunctionName.StartsWith("Sfill", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    JObject renamed = WithOtherRegister(one, code2, code - first + 1, code2 - first + 1);
                    if (renamed != null && !names.Contains((string)renamed["name"]) && Take(taken, $"{code2:X}{(HasResult(renamed) ? "" : " nothing changes")}", CasesPerNewCode))
                    {
                        made.Add(renamed);
                        names.Add((string)renamed["name"]);
                    }
                }
            }
            return made;
        }

        private static int CodeOf(JObject one)
        {
            var bytes = (JArray)one["bytes"];
            int code = (int)bytes[0];
            return code >= 0xFC && bytes.Count > 1 ? code << 8 | (int)bytes[1] : code;
        }

        /// <summary>
        /// True when four codes after each other are the four registers of one instruction.
        /// </summary>
        private static bool SameInstruction(Dictionary<int, InstructionSpec> byCode, int first, InstructionSpec instruction)
        {
            for (int i = 0; i < 4; i++)
            {
                if (!byCode.TryGetValue(first + i, out InstructionSpec one) || one.FunctionName != instruction.FunctionName)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool HasResult(JObject one)
        {
            var before = (JObject)one["initial"]["regs"];
            IEnumerator<KeyValuePair<string, JToken>> after = ((JObject)one["final"]["regs"]).GetEnumerator();
            while (after.MoveNext())
            {
                string name = after.Current.Key;
                if (name.Length == 2 && char.IsAsciiDigit(name[1]) && (before[name] == null || (uint)before[name] != (uint)after.Current.Value) && (uint)after.Current.Value != 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The same jump with a halfword or a word displacement of 0140H more.
        /// </summary>
        private static JObject WithLongDisplacement(JObject one, int code, int width)
        {
            var bytes = (JArray)one["bytes"];
            if (bytes.Count != 2)
            {
                return null;
            }
            int shorter = (sbyte)(int)bytes[1];
            long next = (long)one["final"]["regs"]["pc"];
            bool jump = next == FloatConstCaseGenerator.PC0 + shorter;
            if (jump == (next == FloatConstCaseGenerator.PC0 + 2))
            {
                return null;
            }
            // Both signs: a displacement of 6 becomes 326, one of 4 becomes -316.
            int distance = shorter + ((shorter & 2) != 0 ? 0x140 : -0x140);
            var twin = (JObject)one.DeepClone();
            twin["name"] = $"LongDisplacement_{code:X}_{(string)one["name"]}";
            string[] words = ((string)one["assembly"]).Split(' ');
            twin["assembly"] = $"{words[0]}{(width == 2 ? ":h" : ":w")} ${distance}";
            twin["bytes"] = new JArray(Code(code, FloatConstCaseGenerator.Be((ulong)distance, width)));
            twin["final"]["regs"]["pc"] = FloatConstCaseGenerator.PC0 + (jump ? distance : 1 + width);
            return twin;
        }

        /// <summary>
        /// The same case with two registers changed for each other.
        /// </summary>
        /// <returns>
        /// The case, or null when the operand codes hold something that is not read here.
        /// </returns>
        private static JObject WithOtherRegister(JObject one, int code, int from, int to)
        {
            // A case that enters a trap handler saves registers in memory, in their own order.
            JToken link = one["final"]["regs"]["l"];
            if (link != null && !JToken.DeepEquals(link, one["initial"]["regs"]["l"]))
            {
                return null;
            }

            var bytes = (JArray)one["bytes"].DeepClone();
            int place = 1;
            if (code > 0xFF)
            {
                bytes[0] = code >> 8;
                place = 2;
            }
            bytes[place - 1] = code & 0xFF;
            while (place < bytes.Count)
            {
                int operand = (int)bytes[place];
                int length;
                switch (operand)
                {
                    case 0xD0:
                    case 0xD1:
                    case 0xD2:
                    case 0xD3:
                        int register = operand - 0xD0 + 1;
                        bytes[place] = 0xD0 + (register == from ? to : register == to ? from : register) - 1;
                        length = 1;
                        break;
                    case 0xC1:
                    case 0xCD:
                        length = 2;
                        break;
                    case 0xC2:
                    case 0xCE:
                        length = 3;
                        break;
                    case 0xC3:
                    case 0xC4:
                        length = 5;
                        break;
                    default:
                        // Short constant, B or R with a short displacement.
                        if (operand >= 0xC0)
                        {
                            return null;
                        }
                        length = 1;
                        break;
                }
                place += length;
            }

            var twin = (JObject)one.DeepClone();
            twin["name"] = $"RegisterNumber_{code:X}_{(string)one["name"]}";
            twin["assembly"] = RegisterText().Replace((string)one["assembly"], new Renamer(from, to).Text);
            twin["bytes"] = bytes;
            twin["initial"]["regs"] = WithRegisters((JObject)one["initial"]["regs"], from, to);
            twin["final"]["regs"] = WithRegisters((JObject)one["final"]["regs"], from, to);
            return twin;
        }

        private static JObject WithRegisters(JObject registers, int from, int to)
        {
            var renamer = new Renamer(from, to);
            var changed = new JObject();
            IEnumerator<KeyValuePair<string, JToken>> all = registers.GetEnumerator();
            while (all.MoveNext())
            {
                string name = all.Current.Key;
                if (name.Length == 2 && name[0] is 'i' or 'a' or 'e' or 'd' && char.IsAsciiDigit(name[1]))
                {
                    name = name[0] + Number(renamer.Number(name[1] - '0'));
                }
                changed[name] = all.Current.Value.DeepClone();
            }
            return changed;
        }

        /// <summary>
        /// Changes two register numbers for each other.
        /// </summary>
        private readonly struct Renamer
        {
            private readonly int _from;
            private readonly int _to;

            public Renamer(int from, int to)
            {
                _from = from;
                _to = to;
            }

            public int Number(int register)
            {
                return register == _from ? _to : register == _to ? _from : register;
            }

            public string Text(Match register)
            {
                return register.Groups[1].Value + InputClassCaseGenerator.Number(Number(register.Groups[2].Value[0] - '0'));
            }
        }
    }
}
