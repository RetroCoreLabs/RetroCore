//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System;
using System.Text;
using NUnit.Framework;
using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The instruction formats of the prefetch board against the microcode that has to fit
    /// them: every path from an instruction's entry to its end in CONT-STORE-10611.
    /// </summary>
    [TestFixture]
    public sealed class PrefetchInstructionFormatTests
    {
        private const int Eop = 1;
        private const int Fadc = 4;
        private const int Pcont = 7;
        private const int Clear = 9;
        private const int TrapEntry = 0x197;
        private const int SeqJump = 0xC1;
        private const int SeqNext = 0xE9;
        private const int SeqReturn = 0xF1;
        private const int SeqRepeat = 0xF9;
        private const int SeqMap = 0x81;

        /// <summary>One place in a walk: address, subroutine stack, prefetch step, and the steps that used the B operand and the destination (ORB, ORD).</summary>
        private readonly record struct Place(int Address, int Stack1, int Stack2, int Step, int UsedB, int UsedD);

        /// <summary>
        /// For every row: the operand is on the B bus in no step beyond its own steps, and
        /// no path ends the instruction before the last step of an operand that is read. No path takes
        /// more steps than the row has, no result goes to a register that the code does not name, and each step that has
        /// an operand as its destination has a result on some path.
        /// </summary>
        [Test]
        public void EveryRow_FitsTheMicrocode()
        {
            MicrowordCache store = new MicrowordCache(TestImage.LoadStore());
            int rows = 0;
            int paths = 0;
            List<string> wrong = new List<string>();
            for (int ep = 0; ep < InstructionFormat.CodeCount; ep++)
            {
                InstructionFormat f = InstructionFormat.Find(ep);
                int code = ep < 0x400 ? ep : 0xFC00 | (ep & 0x3FF);
                if (!f.Known || !f.Defined)
                {
                    continue;
                }

                MapRow row = DispatchMap500.Lookup(code);
                if (row.Grade == MapGrade.Unmapped)
                {
                    wrong.Add($"{Octal(code)}: no microcode entry");
                    continue;
                }

                rows++;
                int steps = 0;
                bool read = false;
                while (steps < f.Steps.Length && f.Steps[steps].Empty)
                {
                    steps++;                        // the empty steps before the operands of a call or an entry point
                }

                for (int i = 0; i < f.OwnOperands; i++)
                {
                    steps += f.Operands[i].Steps;
                    read |= f.Operands[i].Access is OperandAccess.Read or OperandAccess.ReadWrite;
                }

                paths += Walk(store, code, row.Entry, steps, read, wrong);
            }

            TestContext.Out.WriteLine($"{rows} codes, {paths} ends reached");
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
            Assert.That(rows, Is.GreaterThan(500));
        }

        private static int Walk(MicrowordCache store, int code, int entry, int steps, bool read, List<string> wrong)
        {
            HashSet<Place> seen = new HashSet<Place>();
            Stack<Place> open = new Stack<Place>();
            open.Push(new Place(entry, -1, -1, 0, 0, 0));
            int ends = 0;
            int anyD = 0;
            while (open.Count > 0)
            {
                Place p = open.Pop();
                if (p.Address == TrapEntry || p.Step > 12 || !seen.Add(p))
                {
                    continue;
                }

                Microword w = store.Words[p.Address];
                int usedB = w.OrB != 0 ? p.UsedB | (1 << p.Step) : p.UsedB;
                int usedD = w.OrD != 0 ? p.UsedD | (1 << p.Step) : p.UsedD;
                int step = w.Prf is Pcont or Fadc ? p.Step + 1 : p.Step;
                InstructionFormat row = InstructionFormat.Find(InstructionFormat.OperationCode(code));
                bool repeats = row.Operands.Length != 0 && row.Operands[^1].Repeats;
                if (w.Prf == Fadc)
                {
                    // One more operand of the last format: the step after this one is its first again.
                    if (!repeats || step + 1 != row.Steps.Length)
                    {
                        wrong.Add($"{Octal(code)}: PRF,FADC in step {step + 1}, the row has {row.Steps.Length}");
                    }

                    // An ORB before the next command is then counted one operand too early; the ends are what is checked.
                    Follow(w.SeqTrue, w.CsaAddress, p, step - row.Operands[^1].Steps, usedB, usedD, open);
                    if (w.CSeq != 0)
                    {
                        Follow(w.SeqFalse, w.CsaAddress, p, step - row.Operands[^1].Steps, usedB, usedD, open);
                    }

                    continue;
                }

                // POLY takes its result, clears the prefetch and starts it again. So do the calls and the entry points.
                if (w.Prf == Eop || ((repeats || (row.Steps.Length != 0 && row.Steps[0].Empty)) && w.Prf == Clear))
                {
                    ends++;
                    Judge(code, steps, read, p.Step + 1, usedB, usedD, wrong);
                    anyD |= usedD;
                    continue;
                }

                Follow(w.SeqTrue, w.CsaAddress, p, step, usedB, usedD, open);
                if (w.CSeq != 0)
                {
                    Follow(w.SeqFalse, w.CsaAddress, p, step, usedB, usedD, open);
                }
            }

            PrefetchStep[] list = InstructionFormat.Find(InstructionFormat.OperationCode(code)).Steps;
            for (int i = 0; i < list.Length; i++)
            {
                // An operand that is read first and written after has its result in a later step of its own.
                bool later = false;
                for (int k = i + 1; k < list.Length; k++)
                {
                    later |= list[k].Operand == list[i].Operand && list[k].Result == ResultPlace.ThisOperand;
                }

                if (list[i].Result != ResultPlace.CodeRegister && !later && (anyD & (1 << i)) == 0)
                {
                    wrong.Add($"{Octal(code)}: no result in step {i + 1}, which has {list[i].Result} as destination");
                }
            }

            return ends;
        }

        private static void Follow(int seq, int jump, Place p, int step, int usedB, int usedD, Stack<Place> open)
        {
            int s1 = p.Stack1;
            int s2 = p.Stack2;
            switch ((seq >> 1) & 3)
            {
                case 0:
                    s2 = s1;
                    s1 = p.Address + 1;
                    break;
                case 1:
                    s1 = p.Address + 1;
                    break;
                case 2:
                    s1 = s2;
                    s2 = -1;
                    break;
                default:
                    break;
            }

            int next = (seq & 0xF9) switch
            {
                SeqNext => p.Address + 1,
                SeqJump => jump,
                SeqReturn => p.Stack1,
                SeqRepeat => -1,
                SeqMap => -1,
                _ => -1,
            };
            if (next >= 0)
            {
                open.Push(new Place(next, s1, s2, step, usedB, usedD));
            }
        }

        private static void Judge(int code, int steps, bool read, int taken, int usedB, int usedD, List<string> wrong)
        {
            InstructionFormat f = InstructionFormat.Find(InstructionFormat.OperationCode(code));
            if (steps == 0 && usedB != 0)
            {
                wrong.Add($"{Octal(code)}: no operand in the row, but the microcode uses one");
            }
            else if (steps != 0 && (usedB >> steps) != 0)
            {
                wrong.Add($"{Octal(code)}: operand used after its {steps} step(s): {usedB:B}");
            }

            if (f.Operands.Length != 0 && taken > f.Steps.Length)
            {
                wrong.Add($"{Octal(code)}: {taken} steps, the row has {f.Steps.Length}");
            }

            for (int i = 0; !f.HasRegister && i < f.Steps.Length; i++)
            {
                if ((usedD & (1 << i)) != 0 && f.Steps[i].Result == ResultPlace.CodeRegister && f.Operands[f.Steps[i].Operand].Access != OperandAccess.Address)
                {
                    wrong.Add($"{Octal(code)}: a result in step {i + 1}, but the code names no register");
                }
            }

            // The least significant half may be fetched by the microcode itself, so only the
            // number of steps is judged, not that each step uses the B bus.
            if (read && taken < steps)
            {
                wrong.Add($"{Octal(code)}: ends in step {taken} of {steps}, {f.Type}");
            }
        }

        // The decimal instructions are 177205B to 177207B,
        // 177221B to 177223B and 177260B to 177266B.
        private const string Decimal = "FE85 FE86 FE87 FE91 FE92 FE93 FEB0 FEB1 FEB2 FEB3 FEB4 FEB5 FEB6 ";

        /// <summary>Every code that has an entry in the microprogram has a row, except the decimal ones.</summary>
        [Test]
        public void EveryCodeWithAnEntry_HasARow()
        {
            System.Text.StringBuilder without = new System.Text.StringBuilder();
            for (int ep = 0; ep < InstructionFormat.CodeCount; ep++)
            {
                int code = ep < 0x400 ? ep : 0xFC00 | (ep & 0x3FF);
                if (ep is >= 0xFC and < 0x400 || (InstructionFormat.Find(ep).Known && InstructionFormat.Find(ep).Defined))
                {
                    continue;
                }

                MapRow row = DispatchMap500.Lookup(code);
                if (row.Grade != MapGrade.Unmapped)
                {
                    without.Append(code.ToString("X")).Append(' ');
                }
            }

            Assert.That(without.ToString(), Is.EqualTo(Decimal));
        }

        [TestCase(0x04, 0x004)]
        [TestCase(0xFB, 0x0FB)]
        [TestCase(0xFC00, 0x400)]
        [TestCase(0xFFFF, 0x7FF)]
        public void OperationCode_IsElevenBits(int code, int expected)
        {
            Assert.That(InstructionFormat.OperationCode(code), Is.EqualTo(expected));
        }

        /// <summary>
        /// The board knows from the code alone whether an operand comes right after it, before its control memory has been asked. The rows agree with those gates.
        /// </summary>
        /// <remarks>
        /// NOPR, "no operand", is 19D on sheet 2 of the drawing of board 5018. It is on for three groups:
        ///  - the short codes 200B to 237B and 300B to 337B: bit 7 is on and bit 5 is off.
        ///  - the short codes 0 to 3.
        ///  - the long codes that start with 376B or 377B and have 0 to 37B in the second byte.
        /// An instruction with a direct address after its code has no operand there either.
        /// </remarks>
        [Test]
        public void CodesWithoutAnOperandAfterThem_AreThoseOfTheGates()
        {
            StringBuilder wrong = new StringBuilder();
            for (int ep = 0; ep < InstructionFormat.CodeCount; ep++)
            {
                InstructionFormat format = InstructionFormat.Find(ep);
                if (!format.Known || !format.Defined)
                {
                    continue;
                }

                bool gate = ep < 0x400
                    ? (ep & 0xA0) == 0x80 || ep < 4
                    : (ep & 0x2E0) == 0x200;
                bool noOperand = format.DirectAddress || format.OwnOperands == 0;
                if (gate != noOperand)
                {
                    wrong.Append(Octal(ep < 0x400 ? ep : 0xFC00 | (ep & 0x3FF))).Append(noOperand ? " has none; " : " has one; ");
                }
            }

            Assert.That(wrong.ToString(), Is.Empty);
        }

        /// <summary>NEC-01 3.17.1: the 252 codes 0 to 373B are short, 374B to 377B start a long one.</summary>
        [Test]
        public void ThereAre252ShortCodes()
        {
            int shortCodes = 0;
            for (int b = 0; b < 256; b++)
            {
                shortCodes += InstructionFormat.IsLongCode((byte)b) ? 0 : 1;
            }

            Assert.That(shortCodes, Is.EqualTo(252));
        }

        private static string Octal(int code)
        {
            return System.Convert.ToString(code, 8) + "B";
        }

        /// <summary>
        /// An operand that is written has a step that stores in it, or the microprogram writes it with its own requests. The trap for a constant that is written belongs to that step
        /// (gate 10C, 5019 sheet 4), so without one it would never come.
        /// </summary>
        [Test]
        public void EveryWrittenOperand_HasAStepThatStores()
        {
            StringBuilder wrong = new StringBuilder();
            for (int code = 0; code < InstructionFormat.CodeCount; code++)
            {
                InstructionFormat format = InstructionFormat.Find(code);
                for (int i = 0; i < format.OwnOperands; i++)
                {
                    if (format.Operands[i].OwnRequests || format.Operands[i].Access is not (OperandAccess.Write or OperandAccess.ReadWrite))
                    {
                        continue;
                    }

                    bool stored = false;
                    for (int s = 0; s < format.Steps.Length; s++)
                    {
                        ResultPlace place = format.Steps[s].Result;
                        stored |= (place == ResultPlace.ThisOperand && format.Steps[s].Operand == i) || (place == ResultPlace.FirstOperand && i == 0);
                    }

                    if (!stored)
                    {
                        wrong.AppendLine($"operation code {Convert.ToString(code, 8)}B, operand {i + 1} of {format.Operands.Length}, type {format.Type}");
                    }
                }
            }

            Assert.That(wrong.ToString(), Is.Empty);
        }
    }
}
