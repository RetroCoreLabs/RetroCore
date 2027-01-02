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
    /// The traps a program can switch on and off (ND-05.009.4, chapter 6; trap board 5109, sheet 5): a bit of status register 1
    /// with the same bit of the trap enable register. The first test is TST03 of the trap test program (ND-30.013.02, 14.4.1).
    /// </summary>
    [TestFixture]
    public sealed class MaskableTrapTests
    {
        private const uint Local = 0x2000;
        private const int TrapEntry = 0x197;                // 000627B
        private const uint ProcessSwitchDisabled = 1u << 4;
        private const uint Overflow = 1u << 9;
        private const uint DescriptorRange = 1u << 25;
        private const uint ProgrammedTrap = 1u << 29;
        private const uint SwitchTimeout = 1u << 30;
        private const uint SwitchError = 1u << 31;

        private bool _trapped;
        private uint _p;
        private uint _register;
        private uint _status;
        private bool _endOfOperation;

        private void Run(byte[] code, uint status, uint enable, uint register = 0, int instructions = 2, int from = 0,
            OracleRunner.MemCell[]? memory = null)
        {
            _trapped = false;
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = register;
            bool set = false;
            try
            {
                OracleRunner.RunMicroOnly(code, seed, memory, null, out _, microCompletions: instructions, budgetOverride: 2000, microPerTick: cpu =>
                {
                    if (!set && cpu.ExecCount[from] != 0)
                    {
                        set = true;
                        cpu.Regs.S1 |= status;
                        cpu.Regs.Te = enable;
                    }

                    if (!_trapped && cpu.ExecCount[TrapEntry] != 0)
                    {
                        _trapped = true;
                        _p = cpu.Regs.P;
                        _register = cpu.Regs.X[0];
                        _status = cpu.Regs.S1;
                        _endOfOperation = cpu.Regs.TrappedAtEop;
                    }
                });
            }
            catch (Exception) when (_trapped)
            {
                // The trap has no handler here: the trap routine reports to the ND-100, which is not there.
            }
        }

        // The bits that the end of each instruction writes: SIT, BT and CT (TraceTrapTests).
        private const uint TraceBits = 7u << 17;

        /// <summary>
        /// Each bit from 9 to 29, but bits 17 to 19 and 21, which the end of each instruction writes (27F, 5109 sheet 4), traps when it is
        /// on in both registers, and not when it is on in one of them. The instruction leaves the status alone. The trap comes when it has ended, and P is the next one.
        /// </summary>
        [Test]
        public void EveryBit([Range(9, 16)] [Values(20)] [Range(22, 29)] int bit)
        {
            uint mask = 1u << bit;
            Run(SetFlagTwice, 0, mask);
            Assert.That(_trapped, Is.False, "enabled, the bit is off");
            Run(SetFlagTwice, mask, ~(mask | TraceBits));
            Assert.That(_trapped, Is.False, "not enabled");
            Run(SetFlagTwice, mask, mask);
            Assert.That((_trapped, _p, _endOfOperation), Is.EqualTo((true, OracleRunner.Program + 2, true)));
        }

        private static readonly byte[] SetFlagTwice = [0xFE, 0x02, 0xFE, 0x02];

        /// <summary>The time-out and the error of a disabled process switch need no enable bit (TST04).</summary>
        /// <param name="status">The bit.</param>
        [TestCase(SwitchTimeout)]
        [TestCase(SwitchError)]
        public void SwitchFaults_NeedNoEnable(uint status)
        {
            Run(SetFlagTwice, status, 0);
            Assert.That((_trapped, _p), Is.EqualTo((true, OracleRunner.Program + 2)));
        }

        /// <summary>The bits below 9 are no trap conditions.</summary>
        [Test]
        public void TheLowBits_DoNotTrap()
        {
            Run(SetFlagTwice, 0x1EF, ~TraceBits);
            Assert.That(_trapped, Is.False);
        }

        /// <summary>An overflow traps after the instruction: the sum is in the register and P is the next instruction.</summary>
        /// <param name="enable">The trap enable register.</param>
        /// <param name="traps">It traps.</param>
        [TestCase(Overflow, true)]
        [TestCase(0u, false)]
        public void Overflow_TrapsAfterTheInstruction(uint enable, bool traps)
        {
            // W1 + 1 ; W2 := 5
            Run([0x54, 0x01, 0x0D, 0x05], 0, enable, 0x7FFFFFFF);
            Assert.That(_trapped, Is.EqualTo(traps));
            if (traps)
            {
                Assert.That((_register, _p, _status & Overflow, _endOfOperation), Is.EqualTo((0x80000000u, OracleRunner.Program + 2, Overflow, true)));
            }
        }

        /// <summary>
        /// "Ignorable trap conditions are ignored in SOLO-TUTTI sequences" (ND-05.009.4, 6.5.4). With the time-out or the error on, they are
        /// not held back any more (sheet 6, gate 17F).
        /// </summary>
        /// <param name="status">The status bits.</param>
        /// <param name="traps">It traps.</param>
        [TestCase(ProgrammedTrap | ProcessSwitchDisabled, false)]
        [TestCase(ProgrammedTrap | ProcessSwitchDisabled | SwitchTimeout, true)]
        [TestCase(ProgrammedTrap | ProcessSwitchDisabled | SwitchError, true)]
        public void ProcessSwitchDisabled_HoldsThemBack(uint status, bool traps)
        {
            Run(SetFlagTwice, status, ProgrammedTrap);
            Assert.That(_trapped, Is.EqualTo(traps));
        }

        /// <summary>
        /// A long instruction can be interrupted: the word with PRF,ISAMP is executed and the next one is trapped (ND-05.012.01, 16.3). P is
        /// the instruction itself, which has not ended.
        /// </summary>
        [Test]
        public void AnInterruptSample_TrapsInsideTheInstruction()
        {
            // BY BMOVE of 40 elements, from B+8 to B+100B; the bit comes on in the loop, after 003221B
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(Local + 8, 4, 0x01020304)];
            Run([0xFE, 0x79, 0x42, 0x50, 0xCD, 0x28], ProgrammedTrap, ProgrammedTrap, instructions: 1, from: 0x691, memory: memory);
            Assert.That((_trapped, _p, _endOfOperation), Is.EqualTo((true, OracleRunner.Program, false)));
        }

        /// <summary>
        /// PCOMP of two fields with a width of zero, which is a descriptor range trap (ND-05.009.4, 17.1). With the trap enabled the instruction goes
        /// to the trap routine itself (007451B), without it to its end.
        /// </summary>
        /// <param name="enable">
        /// The trap enable register.
        /// </param>
        /// <param name="traps">
        /// The trap is expected.
        /// </param>
        [TestCase(DescriptorRange, true)]
        [TestCase(0u, false)]
        public void EmptyDecimalField(uint enable, bool traps)
        {
            Run([0xFE, 0xB3, 0x42, 0x44, 0x03], 0, enable, instructions: 1);
            Assert.That(_trapped, Is.EqualTo(traps));
            if (traps)
            {
                Assert.That((_status & DescriptorRange, _p), Is.EqualTo((DescriptorRange, OracleRunner.Program)));
            }
        }

        private const uint TrapHandlers = 0x3000;           // THA
        private const uint Frame = TrapHandlers + 0x100;    // the data field after 64 addresses
        private const uint Handler = 0x5200;

        /// <summary>
        /// The whole way: the sum overflows, the handler of the program runs (ENTT, W1 := 42, RETT), and the program goes on. Trapping P is the
        /// add and the saved P is the instruction after it, because the trap comes after the instruction (ND-05.009.4, 6.4). The handler sees
        /// the sum in the register block, and the overflow bit is off after its ENTT.
        /// </summary>
        [Test]
        public void Overflow_RunsTheHandler_AndGoesOn()
        {
            OracleState seed = new OracleState { B = Local, Tos = 0x7000 };
            seed.X[0] = 0x7FFFFFFF;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(0x74, 4, Overflow),                        // OTE in the process context
                new OracleRunner.MemCell(TrapHandlers + 9 * 4, 4, Handler),
                new OracleRunner.MemCell(Handler, 4, 0xBC10200C), new OracleRunner.MemCell(Handler + 4, 2, 0x2A83),
            ];
            OracleRunner.MemCell[] check =
            [
                new OracleRunner.MemCell(Frame + 20, 4, 0), new OracleRunner.MemCell(Frame + 24, 4, 0), new OracleRunner.MemCell(Frame + 40, 4, 0),
            ];
            uint statusInHandler = uint.MaxValue;
            uint programCounterInEntt = 0;
            OracleState after = OracleRunner.RunMicroOnly([0x54, 0x01, 0x0D, 0x05], seed, memory, check, out uint[] cells, microCompletions: 5,
                microSetup: cpu =>
                {
                    cpu.Regs.Te = Overflow;
                    cpu.Regs.Al[7] = TrapHandlers;
                },
                budgetOverride: 5000,
                microPerTick: cpu =>
                {
                    if (programCounterInEntt == 0 && cpu.ExecCount[0x13A0] != 0)            // 011640B, the ENTT
                    {
                        programCounterInEntt = cpu.Regs.P;
                    }

                    if (statusInHandler == uint.MaxValue && cpu.ExecCount[0x13DD] != 0)     // 011735B, the end of ENTT
                    {
                        statusInHandler = cpu.Regs.S1;
                    }
                });
            Assert.That((cells[0], cells[1], cells[2]), Is.EqualTo((OracleRunner.Program, OracleRunner.Program + 2, 0x80000000u)));
            Assert.That(statusInHandler & Overflow, Is.Zero);
            Assert.That(programCounterInEntt, Is.EqualTo(OracleRunner.Program + 2), "ENTT does not move P before its last word");
            Assert.That((after.X[0], after.X[1], after.P), Is.EqualTo((0x80000000u, 5u, OracleRunner.Program + 4)));
        }

        /// <summary>ST1 =: stores the status register as it is.</summary>
        [Test]
        public void StoreOfTheStatusRegister()
        {
            const uint Status = 0x1EADBEEF & ~ProcessSwitchDisabled;
            OracleRunner.RunMicroOnly([0xFD, 0xC3, 0x40], new OracleState { B = Local }, null, [new OracleRunner.MemCell(Local, 4, 0)], out uint[] cells,
                microSetup: cpu => cpu.Regs.S1 = Status);
            Assert.That(cells[0], Is.EqualTo(Status));
        }
    }
}
