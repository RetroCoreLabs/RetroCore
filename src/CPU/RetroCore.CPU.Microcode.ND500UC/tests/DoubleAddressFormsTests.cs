//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// 64-bit operands in memory through every form of address (ND-05.009.4, chapter 4), in each place of the instruction. An operand is two words, and its second half has an address of its own in the
    /// microprogram. The way the address is written must not matter: everything has to end as with the plain local address.
    /// </summary>
    /// <remarks>
    /// Descriptors are not here: <see cref="SeveralOperandsTests"/> has them.
    /// </remarks>
    [TestFixture]
    public sealed class DoubleAddressFormsTests
    {
        private const uint Local = 0x2000;
        private const uint Record = 0x1FC0;                 // below the operands: the displacement has no sign
        private const byte Pointers = 0x70;                 // from B, a pointer to each operand and one to 16 bytes before it
        private const uint Index = 2;                       // R3; 16 bytes with elements of 8
        private const string Plain = "B.d";

        private static readonly string[] s_forms = [Plain, "R.d", "absolute", "B.d(R3)", "B.d:H(R3)", "absolute(R3)", "IND(B.d)", "IND(B.d)(R3)"];

        /// <summary>
        /// One instruction, on the microcode and on the ordinary processor.
        /// </summary>
        /// <param name="name">
        /// The instruction.
        /// </param>
        /// <param name="opcode">
        /// Its code.
        /// </param>
        /// <param name="operands">
        /// The number of operands, all in memory.
        /// </param>
        [TestCase("MOVE", new byte[] { 0x2C }, 2)]
        [TestCase("SWAP", new byte[] { 0xFC, 0xDD }, 2)]
        [TestCase("COMP2", new byte[] { 0x40 }, 2)]
        [TestCase("ADD2", new byte[] { 0xFC, 0x57 }, 2)]
        [TestCase("SUB2", new byte[] { 0xFC, 0x5C }, 2)]
        [TestCase("MUL2", new byte[] { 0xFC, 0x61 }, 2)]
        [TestCase("DIV2", new byte[] { 0xFC, 0x66 }, 2)]
        [TestCase("ADD3", new byte[] { 0xFC, 0x6B }, 3)]
        [TestCase("SUB3", new byte[] { 0xFC, 0x70 }, 3)]
        [TestCase("MUL3", new byte[] { 0xFC, 0x75 }, 3)]
        [TestCase("DIV3", new byte[] { 0xFC, 0x7A }, 3)]
        [TestCase("MULAD", new byte[] { 0xFC, 0xF4 }, 2)]
        [TestCase("PSUM", new byte[] { 0xFD, 0x08 }, 2)]
        [TestCase("D1 DIV", new byte[] { 0xE8 }, 1)]
        public void SameAsTheLocalAddress(string name, byte[] opcode, int operands)
        {
            StringBuilder wrong = new StringBuilder();
            for (int side = 0; side < 2; side++)
            {
                string[] forms = new string[operands];
                System.Array.Fill(forms, Plain);
                string plain = Run(opcode, forms, side == 1);
                for (int place = 0; place < operands; place++)
                {
                    for (int form = 1; form < s_forms.Length; form++)
                    {
                        System.Array.Fill(forms, Plain);
                        forms[place] = s_forms[form];
                        string other = Run(opcode, forms, side == 1);
                        if (other != plain)
                        {
                            wrong.Append($"{(side == 1 ? "ordinary" : "microcode")} operand {place + 1} {s_forms[form]}: {other}, plain {plain}\n");
                        }
                    }
                }
            }

            Assert.That(wrong.ToString(), Is.Empty, name);
        }

        // Registers, status and the operands after one instruction
        private static string Run(byte[] opcode, string[] forms, bool ordinary)
        {
            uint[] values = [0x40600000, 0x12345678, 0x40A80000, 0x9ABCDEF0, 0x40450000, 0x0F0F0F0F];
            List<byte> code = [.. opcode];
            List<OracleRunner.MemCell> memory = [];
            List<OracleRunner.MemCell> check = [];
            for (uint i = 0; i < 3; i++)
            {
                uint at = Local + 0x20 + 16 * i;
                memory.Add(new OracleRunner.MemCell(at, 4, values[2 * i]));
                memory.Add(new OracleRunner.MemCell(at + 4, 4, values[2 * i + 1]));
                memory.Add(new OracleRunner.MemCell(Local + Pointers + 8 * i, 4, at));
                memory.Add(new OracleRunner.MemCell(Local + Pointers + 8 * i + 4, 4, at - 8 * Index));
                for (uint w = 0; w < 16; w += 4)
                {
                    check.Add(new OracleRunner.MemCell(at + w, 4, 0));
                }
            }

            for (int i = 0; i < forms.Length; i++)
            {
                uint at = Local + 0x20 + 16 * (uint)i;
                uint before = at - 8 * Index;
                byte pointer = (byte)(Pointers + 8 * i);
                byte[] operand = forms[i] switch
                {
                    Plain => [0xC1, (byte)(at - Local)],
                    "R.d" => [0xC9, (byte)(at - Record)],
                    "absolute" => [0xC4, 0, 0, (byte)(at >> 8), (byte)at],
                    "B.d(R3)" => [0xD6, (byte)(before - Local)],
                    "B.d:H(R3)" => [0xDA, 0, (byte)(before - Local)],
                    "absolute(R3)" => [0xE2, 0, 0, (byte)(before >> 8), (byte)before],
                    "IND(B.d)" => [0xC5, pointer],
                    _ => [0xE6, (byte)(pointer + 4)],
                };
                code.AddRange(operand);
            }

            OracleState seed = new OracleState { B = Local, R = Record };
            seed.A[0] = 0x40C40000;
            seed.E[0] = 0x11223344;
            seed.X[2] = Index;
            OracleState end = ordinary
                ? OracleRunner.RunFunctionalOnly(code.ToArray(), seed, memory.ToArray(), check.ToArray(), out uint[] after)
                : OracleRunner.RunMicroOnly(code.ToArray(), seed, memory.ToArray(), check.ToArray(), out after, budgetOverride: 5000);
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < after.Length; i++)
            {
                text.Append($"{after[i]:X8} ");
            }

            return text.Append($"D1 {end.A[0]:X8} {end.E[0]:X8} R3 {end.X[2]} Z{end.Zro} S{end.Sgn} C{end.Cry} O{end.Ovfl} length {end.P - OracleRunner.Program - (uint)code.Count}").ToString();
        }
    }
}
