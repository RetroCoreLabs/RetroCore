//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Calls, entry points and returns against ND-05.009.4, sections 13.7 to 13.11. The answers are worked out by hand and not taken from either processor.
    /// </summary>
    /// <remarks>
    /// The local data area starts with PREVB, RETA, SP, AUX and N, then the addresses of the arguments. A word that the manual does not list for an instruction must keep what it had.
    /// </remarks>
    [TestFixture]
    public class CallManualTests
    {
        private const uint OldB = 0x6000;
        private const uint EntryPoint = 0x5100;
        private const uint Before = 0xEEEEEEEE;

        /// <summary>
        /// A call and the entry point it goes to, or INIT alone. The status bits stay as they are.
        /// </summary>
        /// <param name="name">
        /// The instructions, for the report.
        /// </param>
        /// <param name="call">
        /// The bytes of the call.
        /// </param>
        /// <param name="entry">
        /// The bytes of the entry point instruction, empty for INIT.
        /// </param>
        /// <param name="area">
        /// The address of the eight words that are looked at.
        /// </param>
        /// <param name="p">
        /// The program counter afterwards.
        /// </param>
        /// <param name="l">
        /// The link register afterwards.
        /// </param>
        /// <param name="b">
        /// The base register afterwards.
        /// </param>
        /// <param name="tos">
        /// The top of stack register afterwards.
        /// </param>
        /// <param name="words">
        /// The eight words afterwards.
        /// </param>
        [TestCase("CALL, ENTS", "C3 00 00 51 00 02 48 C4 00 00 88 00", "B8 CE 01 00", 0x7000u, "5104", "0000500C", "7000", "F000", "00006000 0000500C 00007100 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALL, ENTSN 1", "C3 00 00 51 00 02 48 C4 00 00 88 00", "BA CE 01 00 01", 0x7000u, "5105", "0000500C", "7000", "F000", "00006000 0000500C 00007100 EEEEEEEE 00000001 00006020 EEEEEEEE EEEEEEEE")]
        [TestCase("CALL, ENTSN 3", "C3 00 00 51 00 02 48 C4 00 00 88 00", "BA CE 01 00 03", 0x7000u, "5105", "0000500C", "7000", "F000", "00006000 0000500C 00007100 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALL, ENTF", "C3 00 00 51 00 02 48 C4 00 00 88 00", "DD 00 00 A0 00", 0xA000u, "5105", "0000500C", "A000", "F000", "00006000 0000500C 00007000 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALL, ENTFN 1", "C3 00 00 51 00 02 48 C4 00 00 88 00", "DE 00 00 A0 00 01", 0xA000u, "5106", "0000500C", "A000", "F000", "00006000 0000500C 00007000 EEEEEEEE 00000001 00006020 EEEEEEEE EEEEEEEE")]
        [TestCase("CALL, ENTFN 3", "C3 00 00 51 00 02 48 C4 00 00 88 00", "DE 00 00 A0 00 03", 0xA000u, "5106", "0000500C", "A000", "F000", "00006000 0000500C 00007000 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALL, ENTM", "C3 00 00 51 00 02 48 C4 00 00 88 00", "DF 00 00 A0 00 CE 01 00 CE 08 00", 0xA000u, "510B", "0000500C", "A000", "A800", "00006000 0000500C 0000A100 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALL, ENTM, the old TOS", "C3 00 00 51 00 02 48 C4 00 00 88 00", "DF 00 00 A0 00 CE 01 00 CE 08 00", 0x7000u, "510B", "0000500C", "A000", "A800", "0000F000 EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE")]
        [TestCase("CALLG, ENTS", "B5 4B 02 48 C4 00 00 88 00", "B8 CE 01 00", 0x7000u, "5104", "00005009", "7000", "F000", "00006000 00005009 00007100 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALLG, ENTSN 1", "B5 4B 02 48 C4 00 00 88 00", "BA CE 01 00 01", 0x7000u, "5105", "00005009", "7000", "F000", "00006000 00005009 00007100 EEEEEEEE 00000001 00006020 EEEEEEEE EEEEEEEE")]
        [TestCase("CALLG, ENTSN 3", "B5 4B 02 48 C4 00 00 88 00", "BA CE 01 00 03", 0x7000u, "5105", "00005009", "7000", "F000", "00006000 00005009 00007100 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALLG, ENTF", "B5 4B 02 48 C4 00 00 88 00", "DD 00 00 A0 00", 0xA000u, "5105", "00005009", "A000", "F000", "00006000 00005009 00007000 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALLG, ENTFN 1", "B5 4B 02 48 C4 00 00 88 00", "DE 00 00 A0 00 01", 0xA000u, "5106", "00005009", "A000", "F000", "00006000 00005009 00007000 EEEEEEEE 00000001 00006020 EEEEEEEE EEEEEEEE")]
        [TestCase("CALLG, ENTFN 3", "B5 4B 02 48 C4 00 00 88 00", "DE 00 00 A0 00 03", 0xA000u, "5106", "00005009", "A000", "F000", "00006000 00005009 00007000 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALLG, ENTM", "B5 4B 02 48 C4 00 00 88 00", "DF 00 00 A0 00 CE 01 00 CE 08 00", 0xA000u, "510B", "00005009", "A000", "A800", "00006000 00005009 0000A100 EEEEEEEE 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALLG, ENTM, the old TOS", "B5 4B 02 48 C4 00 00 88 00", "DF 00 00 A0 00 CE 01 00 CE 08 00", 0x7000u, "510B", "00005009", "A000", "A800", "0000F000 EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE")]
        [TestCase("CALL, ENTB", "C3 00 00 51 00 02 48 C4 00 00 88 00", "BD 03", 0xA000u, "5102", "0000500C", "A000", "F000", "00006000 0000500C 00007000 00000003 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALL, ENTB with the size in a register", "C3 00 00 51 00 02 48 C4 00 00 88 00", "BD D0", 0xA000u, "5102", "0000500C", "A000", "F000", "00006000 0000500C 00007000 00000003 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALLG, ENTB", "B5 4B 02 48 C4 00 00 88 00", "BD 03", 0xA000u, "5102", "00005009", "A000", "F000", "00006000 00005009 00007000 00000003 00000002 00006020 00008800 EEEEEEEE")]
        [TestCase("CALL without arguments, ENTS", "C3 00 00 51 00 00", "B8 CE 01 00", 0x7000u, "5104", "00005006", "7000", "F000", "00006000 00005006 00007100 EEEEEEEE 00000000 EEEEEEEE EEEEEEEE EEEEEEEE")]
        [TestCase("CALL without arguments, ENTF", "C3 00 00 51 00 00", "DD 00 00 A0 00", 0xA000u, "5105", "00005006", "A000", "F000", "00006000 00005006 00007000 EEEEEEEE 00000000 EEEEEEEE EEEEEEEE EEEEEEEE")]
        [TestCase("CALL without arguments, ENTD", "C3 00 00 51 00 00", "9C", 0x7000u, "5101", "00005006", "6000", "F000", "EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE")]
        [TestCase("INIT", "DC 00 00 A0 00 CE 01 00 CE 08 00", "", 0xA000u, "500B", "00000000", "A000", "A800", "00000000 00000000 0000A100 EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE EEEEEEEE")]
        public void Call(string name, string call, string entry, uint area, string p, string l, string b, string tos, string words)
        {
            byte[] callBytes = Convert.FromHexString(call.Replace(" ", ""));
            byte[] entryBytes = Convert.FromHexString(entry.Replace(" ", ""));
            byte[] code = callBytes;
            int instructions = 1;
            if (entryBytes.Length > 0)
            {
                code = new byte[EntryPoint - OracleRunner.Program + entryBytes.Length];
                Array.Fill(code, (byte)0x03);
                callBytes.CopyTo(code, 0);
                entryBytes.CopyTo(code, (int)(EntryPoint - OracleRunner.Program));
                instructions = 2;
            }

            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[20];
            OracleRunner.MemCell[] check = new OracleRunner.MemCell[8];
            for (int i = 0; i < 8; i++)
            {
                memory[i] = new OracleRunner.MemCell(0x7000 + 4 * (uint)i, 4, Before);
                memory[i + 8] = new OracleRunner.MemCell(0xA000 + 4 * (uint)i, 4, Before);
                check[i] = new OracleRunner.MemCell(area + 4 * (uint)i, 4, 0);
            }

            memory[16] = new OracleRunner.MemCell(OldB + 8, 4, 0x7000);
            memory[17] = new OracleRunner.MemCell(OldB + 0x2C, 4, EntryPoint);

            // The heap for ENTB: the largest size, and one element of 8 words.
            memory[18] = new OracleRunner.MemCell(0xF000, 4, 4);
            memory[19] = new OracleRunner.MemCell(0xF00C + 4 * 3, 4, 0xA000);
            for (int status = 0; status < 32; status += 31)
            {
                OracleState seed = Seed(status);
                seed.B = OldB;
                seed.Tos = 0xF000;
                seed.X[0] = 0x77777703;
                string expected = $"P {p} L {l} B {b} TOS {tos} status {status}: {words}";
                OracleState micro = OracleRunner.RunMicroOnly(code, seed, memory, check, out uint[] microWords, budgetOverride: 5000);
                OracleState ordinary = OracleRunner.RunFunctionalOnly(code, seed, memory, check, out uint[] ordinaryWords, instructions);
                Assert.Multiple(() =>
                {
                    Assert.That(Text(micro) + Words(microWords), Is.EqualTo(expected), $"{name} on the microcode");
                    Assert.That(Text(ordinary) + Words(ordinaryWords), Is.EqualTo(expected), $"{name} on the ordinary processor");
                });
            }
        }

        /// <summary>
        /// The returns. The caller has the base register 6000, and the return address in the local data area is 5200. Only K may change.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The byte of the instruction.
        /// </param>
        /// <param name="k">
        /// K before the instruction.
        /// </param>
        /// <param name="kAfter">
        /// K afterwards.
        /// </param>
        /// <param name="p">
        /// The program counter afterwards.
        /// </param>
        /// <param name="l">
        /// The link register afterwards.
        /// </param>
        /// <param name="b">
        /// The base register afterwards.
        /// </param>
        [TestCase("RET", (byte)0x80, 0, 0, "5200", "00005200", "6000")]
        [TestCase("RET", (byte)0x80, 1, 0, "5200", "00005200", "6000")]
        [TestCase("RETK", (byte)0x81, 0, 1, "5200", "00005200", "6000")]
        [TestCase("RETK", (byte)0x81, 1, 1, "5200", "00005200", "6000")]
        [TestCase("RETD", (byte)0x82, 0, 0, "5300", "00005300", "7000")]
        [TestCase("RETD", (byte)0x82, 1, 1, "5300", "00005300", "7000")]
        [TestCase("IF K RET", (byte)0x9D, 1, 1, "5200", "00005200", "6000")]
        [TestCase("IF K RET", (byte)0x9D, 0, 0, "5001", "00005300", "7000")]
        public void Return(string name, byte code, int k, int kAfter, string p, string l, string b)
        {
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(0x7000, 4, OldB), new OracleRunner.MemCell(0x7004, 4, 0x5200)];
            for (int status = 0; status < 16; status += 15)
            {
                OracleState seed = Seed(status | (k << 4));
                seed.B = 0x7000;
                seed.L = 0x5300;
                seed.Tos = 0xF000;
                string expected = $"P {p} L {l} B {b} TOS F000 status {status | (kAfter << 4)}: ";
                OracleState micro = OracleRunner.RunMicroOnly([code], seed, memory, null, out _, budgetOverride: 5000);
                OracleState ordinary = OracleRunner.RunFunctionalOnly([code], seed, memory, null, out _);
                Assert.Multiple(() =>
                {
                    Assert.That(Text(micro), Is.EqualTo(expected), $"{name} on the microcode");
                    Assert.That(Text(ordinary), Is.EqualTo(expected), $"{name} on the ordinary processor");
                });
            }
        }

        private static OracleState Seed(int status)
        {
            OracleState seed = new OracleState();
            seed.Zro = status & 1;
            seed.Cry = (status >> 1) & 1;
            seed.Sgn = (status >> 2) & 1;
            seed.Ovfl = (status >> 3) & 1;
            seed.K = (status >> 4) & 1;
            return seed;
        }

        private static string Text(OracleState end)
        {
            int status = end.Zro | (end.Cry << 1) | (end.Sgn << 2) | (end.Ovfl << 3) | (end.K << 4);
            return $"P {end.P:X} L {end.L:X8} B {end.B:X} TOS {end.Tos:X} status {status}: ";
        }

        private static string Words(uint[] values)
        {
            string text = "";
            for (int i = 0; i < values.Length; i++)
            {
                text += (i > 0 ? " " : "") + values[i].ToString("X8");
            }

            return text;
        }
    }
}
