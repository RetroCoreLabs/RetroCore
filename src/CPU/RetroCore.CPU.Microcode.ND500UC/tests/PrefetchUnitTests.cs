//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>The prefetch commands, one microword at a time.</summary>
    [TestFixture]
    public sealed class PrefetchUnitTests
    {
        private const uint Base = 0x1000;

        private sealed class Ports : IOperandPorts
        {
            private readonly byte[] _program;

            public Ports(byte[] program)
            {
                _program = program;
            }

            /// <summary>Program reads at or above this address fault.</summary>
            public uint FaultFrom = uint.MaxValue;

            public uint B => 0x2000;

            public uint R => 0x3000;

            public uint Index(int number) => 0;

            public void InstructionBegins(uint address)
            {
            }

            public bool ReadAddressWord(uint address, out uint value)
            {
                value = 0;
                return true;
            }

            public bool ReadInstruction(uint address, int bytes, out uint value)
            {
                value = 0;
                if (address + (uint)bytes > FaultFrom)
                {
                    return false;
                }

                for (int i = 0; i < bytes; i++)
                {
                    value = (value << 8) | _program[address - Base + (uint)i];
                }

                return true;
            }
        }

        private static PrefetchUnit Run(params byte[] program)
        {
            return Run(new Ports(program));
        }

        private static PrefetchUnit Run(Ports ports)
        {
            PrefetchUnit u = new PrefetchUnit(ports);
            u.Start(Base);
            u.TakeNext(false);
            return u;
        }

        /// <summary>W2 := 5, then NOOP: PRF,EOP moves from one to the other.</summary>
        [Test]
        public void EndOfOperation_TakesTheNextInstruction()
        {
            PrefetchUnit u = Run(0x0D, 0x05, 0x03);
            Assert.That((u.State, u.OperationCode, u.Register, u.HasOperand), Is.EqualTo((PrefetchState.Executing, 0x0D, 1, true)));
            Assert.That((u.Counters.P, u.Counters.Next), Is.EqualTo((Base, Base + 2)));
            u.TakeNext(false);
            Assert.That((u.OperationCode, u.HasOperand, u.Counters.P, u.Counters.SavedP), Is.EqualTo((0x03, false, Base + 2, Base)));
        }

        /// <summary>A long code has two bytes; B := takes one word operand.</summary>
        [Test]
        public void LongCode_HasTwoBytes()
        {
            PrefetchUnit u = Run(0xFC, 0x08, 0x05, 0x03);
            Assert.That((u.OperationCode, u.Counters.Next), Is.EqualTo((0x408, Base + 3)));
        }

        /// <summary>The second step of a double takes no bytes from the program.</summary>
        [Test]
        public void Double_HasTwoSteps_AndNoThird()
        {
            PrefetchUnit u = Run(0x14, 0x40, 0x03);
            uint next = u.Counters.Next;
            Assert.That(u.SecondStep, Is.False);
            u.NextStep();
            Assert.That((u.SecondStep, u.Counters.Next), Is.EqualTo((true, next)));
            Assert.That(() => u.NextStep(), Throws.InvalidOperationException);
        }

        /// <summary>
        /// IF = GO -2 with the jump taken: P is the target before the PRF,EOP of 000266B, and saved
        /// P is the IF. That EOP does not fetch again.
        /// </summary>
        [TestCase(true, Base)]
        [TestCase(false, Base + 3)]
        public void ConditionalEnd_StartsTheNextInstruction(bool branch, uint expected)
        {
            PrefetchUnit u = Run(0x03, 0xC4, 0xFF, 0x03);
            u.TakeNext(false);
            u.EndWithBranch(branch, false);
            Assert.That((u.State, u.Counters.P, u.Counters.SavedP), Is.EqualTo((PrefetchState.Ready, expected, Base + 1)));
            u.TakeNext(false);
            Assert.That((u.State, u.Counters.P, u.Counters.SavedP), Is.EqualTo((PrefetchState.Executing, expected, Base + 1)));
        }

        /// <summary>
        /// The end of a loop, 002252B to 002325B: the branch command, then P is read, CLEAR, START at
        /// that address and an EOP with bit 142. Saved P must still be the loop instruction.
        /// </summary>
        [Test]
        public void ClearAndStartAfterABranch_KeepSavedP()
        {
            PrefetchUnit u = Run(0x03, 0xC4, 0xFF, 0x03);
            u.TakeNext(false);
            u.EndWithBranch(true, false);
            uint p = u.Counters.P;
            u.Clear();
            u.Start(p);
            Assert.That(u.Counters.P, Is.EqualTo(p));
            u.TakeNext(true);
            Assert.That((u.Counters.P, u.Counters.SavedP), Is.EqualTo((Base, Base + 1)));
        }

        /// <summary>A halfword displacement is signed.</summary>
        [Test]
        public void HalfwordDisplacement_IsSigned()
        {
            PrefetchUnit u = Run(0x03, 0x03, 0xC5, 0xFF, 0xFE, 0x03);
            u.TakeNext(false);
            u.TakeNext(false);
            u.EndWithBranch(true, false);
            Assert.That(u.Counters.P, Is.EqualTo(Base));
        }

        /// <summary>
        /// GO: the prefetch decodes it itself (PAL 15C, 5104 sheet 2) and next P is the target before the PRF,EOP of 000266B. P is the GO.
        /// </summary>
        [Test]
        public void Go_IsTakenByThePrefetchAlone()
        {
            PrefetchUnit u = Run(0x03, 0xC0, 0xFF, 0x03);
            u.TakeNext(false);
            Assert.That((u.State, u.Counters.P, u.Counters.Next, u.HasOperand), Is.EqualTo((PrefetchState.Executing, Base + 1, Base, false)));
            u.TakeNext(false);
            Assert.That((u.OperationCode, u.Counters.P, u.Counters.SavedP), Is.EqualTo((0x03, Base, Base + 1)));
        }

        /// <summary>A fault in the displacement of GO: P is the GO, and the step can go on.</summary>
        [Test]
        public void Go_FaultInTheDisplacement_GoesOnWhereItStopped()
        {
            Ports ports = new Ports([0xC2, 0x00, 0x00, 0x00, 0x06, 0x00, 0x03]) { FaultFrom = Base + 4 };
            PrefetchUnit u = new PrefetchUnit(ports);
            u.Start(Base);
            Assert.That(u.TakeNext(false), Is.False);
            Assert.That((u.State, u.Counters.P), Is.EqualTo((PrefetchState.Fetching, Base)));
            ports.FaultFrom = uint.MaxValue;
            Assert.That(u.TakeNext(false), Is.True);
            Assert.That((u.Counters.P, u.Counters.Next), Is.EqualTo((Base, Base + 6)));
        }

        /// <summary>A fault in the operand: P is the instruction, and the step can go on.</summary>
        [Test]
        public void FaultInTheOperand_GoesOnWhereItStopped()
        {
            Ports ports = new Ports([0x0C, 0xC2, 0x12, 0x34, 0x03]) { FaultFrom = Base + 1 };
            PrefetchUnit u = new PrefetchUnit(ports);
            u.Start(Base);
            Assert.That(u.TakeNext(false), Is.False);
            Assert.That((u.State, u.Counters.P, u.Counters.Next), Is.EqualTo((PrefetchState.Fetching, Base, Base + 1)));
            ports.FaultFrom = uint.MaxValue;
            Assert.That(u.TakeNext(false), Is.True);
            Assert.That((u.State, u.Counters.P, u.Counters.SavedP), Is.EqualTo((PrefetchState.Executing, Base, 0u)));
            Assert.That((u.Counters.Next, u.Operand.Address), Is.EqualTo((Base + 4, 0x3234u)));
        }

        /// <summary>
        /// A fault in the code: PRF,EOP has moved P to the instruction that is missing, once. The microprogram starts at P after the page is
        /// there (012207B and on), and at saved P, the instruction before, when the segment is missing (012417B).
        /// </summary>
        [Test]
        public void FaultInTheCode_PIsTheMissingInstruction()
        {
            Ports ports = new Ports([0x03, 0xFC, 0x08, 0x05]) { FaultFrom = Base + 2 };
            PrefetchUnit u = Run(ports);
            Assert.That(u.TakeNext(false), Is.False);
            Assert.That((u.Counters.P, u.Counters.SavedP, u.Counters.Next), Is.EqualTo((Base + 1, Base, Base + 1)));
            ports.FaultFrom = uint.MaxValue;
            Assert.That(u.TakeNext(false), Is.True);
            Assert.That((u.Counters.P, u.Counters.SavedP), Is.EqualTo((Base + 1, Base)));
        }

        /// <summary>What has no format, or is cleared, stops with a message.</summary>
        [Test]
        public void WhatIsNotKnown_Stops()
        {
            Assert.That(() => Run(0xFE, 0x85), Throws.TypeOf<NotSupportedException>());
            PrefetchUnit u = Run(0x03, 0x03);
            Assert.That(() => u.EndWithBranch(true, false), Throws.InvalidOperationException);
            u.Clear();
            Assert.That(() => u.TakeNext(false), Throws.InvalidOperationException);
        }
    }
}
