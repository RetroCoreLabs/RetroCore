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
    /// The latch of the trap (LTRAP), the switch of the trap system (TON) and what D,TRAPCLR clears (trap board 5109, sheets 5 and 6).
    /// The trap is put on while a program runs, and the words of the trap routine are the real ones.
    /// </summary>
    [TestFixture]
    public sealed class TrapLatchTests
    {
        private const int TrapEntry = 0x197;                // 000627B
        private const int ActivateHandler = 0xF78;          // 007570B
        private const int TrapWriterClears = 0x129A;        // 011232B, D,TRAPCLR
        private const uint ProgrammedTrap = 1u << 29;
        private const uint ProcessSwitchDisabled = 1u << 4;

        private static readonly byte[] SetFlagTwice = [0xFE, 0x02, 0xFE, 0x02];

        /// <summary>
        /// Runs two instructions, changes the registers in the first word of the first, and looks after each word.
        /// </summary>
        private static void Run(Action<CpuND500UC> change, Func<CpuND500UC, bool> look)
        {
            bool changed = false;
            bool seen = false;
            try
            {
                OracleRunner.RunMicroOnly(SetFlagTwice, new OracleState { B = 0x2000 }, null, null, out _, microCompletions: 2, budgetOverride: 3000,
                    microPerTick: cpu =>
                    {
                        if (!changed && cpu.ExecCount[0] != 0)
                        {
                            changed = true;
                            change(cpu);
                        }
                        else if (changed && !seen)
                        {
                            seen = look(cpu);
                        }
                    });
            }
            catch (Exception) when (seen)
            {
                // The trap routine reports to the ND-100, which is not there.
            }
        }

        /// <summary>A trap does not switch the trap system off: only D,TRAPONOFF and the master clear reach that flip-flop (11F).</summary>
        [Test]
        public void ATrap_LeavesTheTrapSystemOn()
        {
            uint on = 0;
            bool trapped = false;
            Run(cpu =>
            {
                cpu.Regs.S1 |= ProgrammedTrap;
                cpu.Regs.Te = ProgrammedTrap;
            }, cpu =>
            {
                trapped = cpu.ExecCount[TrapEntry] != 0;
                on = cpu.Regs.TrapOnOff;
                return trapped;
            });
            Assert.That((trapped, on), Is.EqualTo((true, 1u)));
        }

        /// <summary>
        /// While a trap is latched, no condition gives a second one. D,TRAPCLR takes the latch away, and then the next one traps.
        /// </summary>
        /// <param name="afterTheClear">The illegal code comes after D,TRAPCLR and not before it.</param>
        /// <param name="traps">The number of traps.</param>
        [TestCase(false, 1)]
        [TestCase(true, 2)]
        public void ASecondCondition(bool afterTheClear, int traps)
        {
            int raisedAt = afterTheClear ? TrapWriterClears : TrapEntry;
            long raisedTick = 0;
            long count = 0;
            Run(cpu =>
            {
                cpu.Regs.S1 |= ProgrammedTrap;
                cpu.Regs.Te = ProgrammedTrap;
            }, cpu =>
            {
                if (raisedTick == 0 && cpu.ExecCount[raisedAt] != 0)
                {
                    raisedTick = cpu.TickCount;
                    cpu.Regs.S2 |= (uint)S2TrapStatus.IllegalInstructionCode;
                }

                count = cpu.ExecCount[TrapEntry];
                return raisedTick != 0 && cpu.TickCount > raisedTick + 3;
            });
            Assert.That(count, Is.EqualTo(traps));
        }

        /// <summary>
        /// The gate clocks the flip-flop of the trap (12F into 12E), so a condition that is still on after D,TRAPCLR does not trap again.
        /// The microprogram takes such a bit away itself (011352B, 011367B).
        /// </summary>
        [Test]
        public void AConditionThatStaysOn_TrapsOnce()
        {
            long count = 0;
            uint status = 0;
            Run(cpu => cpu.Regs.S2 |= (uint)S2TrapStatus.IllegalInstructionCode, cpu =>
            {
                count = cpu.ExecCount[TrapEntry];
                status = cpu.Regs.S2;
                return cpu.ExecCount[TrapWriterClears + 1] != 0 || cpu.ExecCount[0xFF4] != 0;   // 007764B, the word after the clear
            });
            Assert.That((count, status), Is.EqualTo((1L, (uint)S2TrapStatus.IllegalInstructionCode)));
        }

        /// <summary>
        /// A data failure is one more input of the trap gate (16B into 23G, 5019 sheet 5). While another condition of that gate is still on after
        /// D,TRAPCLR there is no edge, so it does not trap. The ND-500/2 has a way past the gate for it (SETDF, 5109 sheet 5).
        /// </summary>
        [Test]
        public void ADataFailure_BehindAConditionThatStaysOn()
        {
            long raisedTick = 0;
            long count = 0;
            Run(cpu => cpu.Regs.S2 |= (uint)S2TrapStatus.IllegalInstructionCode, cpu =>
            {
                if (raisedTick == 0 && cpu.ExecCount[TrapWriterClears] != 0)
                {
                    raisedTick = cpu.TickCount;
                    cpu.Regs.S2 |= (uint)S2TrapStatus.DataFailure;
                }

                count = cpu.ExecCount[TrapEntry];
                return raisedTick != 0 && cpu.TickCount > raisedTick + 3;
            });
            Assert.That((raisedTick != 0, count), Is.EqualTo((true, 1L)));
        }

        /// <summary>
        /// D,TRAPCLR clears the two failures (15G and 10H). The errors of codes and of the processor stay until D,S2 (18H and 28H), and the
        /// outside requests are lines from the ND-100 (5C, sheet 6).
        /// </summary>
        /// <param name="before">Status register 2 before the word.</param>
        /// <param name="after">Status register 2 after it.</param>
        [TestCase(0x300u, 0u)]
        [TestCase(0x80Fu, 0x80Fu)]
        [TestCase(0x460u, 0x460u)]
        public void TrapClear_ClearsTheFailuresOnly(uint before, uint after)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Regs.S2 = before;
            cpu.State.Mpc = 0x5B3;                          // 002663B, D,TRAPCLR AD,PC
            cpu.Tick();
            Assert.That(cpu.Regs.S2, Is.EqualTo(after));
        }

        /// <summary>D,S2 does not reach the lines of the outside requests, and COND,TRAP looks at them only (XTRQ, sheets 3 and 6).</summary>
        [Test]
        public void AWriteOfStatus2_LeavesTheOutsideRequests()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Regs.S2 = 0x72F;
            cpu.State.Mpc = 0x14F2;                         // 012362B, S2 := 0
            cpu.Tick();
            Assert.That(cpu.Regs.S2, Is.EqualTo(0x420u));
        }

        /// <summary>
        /// An outside request traps at the end of an instruction, through the same gate as the traps with an enable bit (27E): P is the next
        /// instruction. It is held back while the process switch is disabled.
        /// </summary>
        /// <param name="status">Bits of status register 1.</param>
        /// <param name="traps">It traps.</param>
        [TestCase(0u, true)]
        [TestCase(ProcessSwitchDisabled, false)]
        public void AnActivate_TrapsAtTheEndOfAnInstruction(uint status, bool traps)
        {
            bool trapped = false;
            bool handled = false;
            uint p = 0;
            Run(cpu =>
            {
                // The handler starts with a transfer to the interface of the ND-100 (007570B), so there has to be one.
                cpu.IoSink = new Nd3022Model();
                cpu.Regs.S1 |= status;
                cpu.Regs.S2 |= (uint)S2TrapStatus.ActivateFromNd100;
            }, cpu =>
            {
                if (!trapped && cpu.ExecCount[TrapEntry] != 0)
                {
                    trapped = true;
                    p = cpu.Regs.P;
                }

                handled = cpu.ExecCount[ActivateHandler] != 0;
                return handled;
            });
            Assert.That((trapped, handled), Is.EqualTo((traps, traps)));
            if (traps)
            {
                Assert.That(p, Is.EqualTo(OracleRunner.Program + 2));
            }
        }
    }
}
