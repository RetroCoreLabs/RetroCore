//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// The bus-clocked CPU (<see cref="CpuMOS6502.AttachBusClock"/>): one clock before each bus
    /// access, RDY in read clocks only, and the clock in which the interrupt lines count.
    /// </summary>
    [TestFixture]
    public class Cpu6502BusClockTests : Cpu6502TestFixture
    {
        private const ushort Program = 0x1000;
        private const ushort IrqHandler = 0x2000;
        private const ushort NmiHandler = 0x3000;

        // The clock number of the current clock, 1 for the first one after Start().
        private int _clock;

        // Clocks in which RDY is low, from first to last. None by default.
        private int _rdyLowFrom;
        private int _rdyLowTo;

        // The clock in which each line is asserted; 0 = never.
        private int _irqAt;
        private int _nmiAt;

        private void Start(params byte[] program)
        {
            _clock = 0;
            _rdyLowFrom = 0;
            _rdyLowTo = -1;
            _irqAt = 0;
            _nmiAt = 0;
            Bus.Load(Program, program);
            Bus.Load(0xFFFA, 0x00, 0x30, 0x00, 0x00, 0x00, 0x20);
            Bus.Load(IrqHandler, 0xEA, 0xEA, 0xEA);
            Bus.Load(NmiHandler, 0xEA, 0xEA, 0xEA);
            Cpu.Registers.State.PC = Program;
            Cpu.Registers.State.I = false;
            Cpu.AttachBusClock(new TestBusClock(Cpu, OneClock));
        }

        private bool OneClock()
        {
            _clock++;
            if (_clock == _irqAt)
            {
                Cpu.RaiseInterrupt(IrqType.IRQ);
            }
            if (_clock == _nmiAt)
            {
                Cpu.RaiseInterrupt(IrqType.NMI);
            }
            return _clock < _rdyLowFrom || _clock > _rdyLowTo;
        }

        /// <summary>The clock is called once per bus access, before that access.</summary>
        [Test]
        public void Store_WritesInItsFourthClock()
        {
            Start(0x8D, 0x00, 0x04);   // STA $0400
            Cpu.Registers.State.A = 0x55;
            int clockOfWrite = 0;
            bool OnClock()
            {
                _clock++;
                if (clockOfWrite == 0 && _clock == 4)
                {
                    Assert.That(Bus.Memory[0x0400], Is.EqualTo(0), "nothing written before clock 4");
                    clockOfWrite = _clock;
                }
                return true;
            }
            Cpu.AttachBusClock(new TestBusClock(Cpu, OnClock));

            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(4));
            Assert.That(clockOfWrite, Is.EqualTo(4));
            Assert.That(Bus.Memory[0x0400], Is.EqualTo(0x55));
        }

        /// <summary>RDY low in a read clock holds the CPU in that clock.</summary>
        [Test]
        public void RdyLow_InAReadClock_AddsTheLostClocks()
        {
            Start(0xEA);
            _rdyLowFrom = 2;
            _rdyLowTo = 6;
            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(2 + 5));
        }

        /// <summary>RDY low does not stop a write (MCS6500 Hardware Manual, "Ready").</summary>
        [Test]
        public void RdyLow_DuringTheWritesOfAReadModifyWrite_IsIgnored()
        {
            Start(0xEE, 0x00, 0x04);   // INC $0400: clocks 5 and 6 are writes
            _rdyLowFrom = 5;
            _rdyLowTo = 6;
            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(6));
            Assert.That(Bus.Memory[0x0400], Is.EqualTo(1));
        }

        /// <summary>
        /// The CPU reports one clock before each of its bus accesses, and each instruction once at its end,
        /// with no clock left over: the other side and the CPU stand at the same clock then.
        /// </summary>
        [Test]
        public void EveryClock_IsReportedOnce_AndEachInstructionAtItsEnd()
        {
            Start(0xAD, 0x00, 0x04, 0xEA);   // LDA $0400 (4 clocks), NOP (2 clocks)
            TestBusClock clock = new TestBusClock();
            Cpu.AttachBusClock(clock);

            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(4));
            Assert.That(clock.ClocksReported, Is.EqualTo(4));
            Assert.That(clock.InstructionsFinished, Is.EqualTo(1));

            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(2));
            Assert.That(clock.ClocksReported, Is.EqualTo(6));
            Assert.That(clock.InstructionsFinished, Is.EqualTo(2));
        }

        /// <summary>
        /// Clocks the other side answers a report with have passed there, so they are part of the instruction.
        /// </summary>
        [Test]
        public void ClocksTheOtherSideAnswersWith_AreAddedToTheInstruction()
        {
            Start(0x8D, 0x00, 0x04);   // STA $0400: three reads and a write
            Cpu.AttachBusClock(new TestBusClock { Wait = 2 });

            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(4 + 4 * 2));
        }

        /// <summary>
        /// The RDY pin is a level that stays as it was set: low before the instruction holds its first read
        /// until the pin goes high, and the interrupt line is looked at in each of those clocks.
        /// </summary>
        [Test]
        public void RdyPin_SetLowFromOutside_HoldsTheReadUntilItIsHigh_AndAnIrqInTheWaitIsSeen()
        {
            Start(0xEA, 0xEA);
            int clocks = 0;
            bool OnClock()
            {
                clocks++;
                // The IRQ comes in the second clock of the wait, which is before the NOP's last clock.
                if (clocks == 2) Cpu.RaiseInterrupt(IrqType.IRQ);
                return clocks >= 4;
            }
            Cpu.AttachBusClock(new TestBusClock(Cpu, OnClock));

            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(2 + 3), "three clocks held, then the NOP");
            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(7), "the interrupt is taken right after it");
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo(IrqHandler));
        }

        /// <summary>
        /// The IRQ pin is a level: while a chip keeps it low, the CPU enters the handler again as
        /// soon as RTI has cleared the I flag, without a new edge.
        /// </summary>
        [Test]
        public void Irq_HeldLow_IsTakenAgainAfterRti()
        {
            Start(0xEA, 0xEA);
            Bus.Load(IrqHandler, 0x40);   // RTI
            Cpu.RaiseInterrupt(IrqType.IRQ);

            Cpu.ExecuteOne();                       // NOP, the line is seen
            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(7), "interrupt entry");
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo(IrqHandler));
            Cpu.ExecuteOne();                       // RTI
            Cpu.ExecuteOne();                       // the line is still low
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo(IrqHandler));
        }

        /// <summary>An IRQ counts for an instruction up to its last clock but one.</summary>
        /// <param name="irqClock">Clock of the two-clock NOP in which the line goes low.</param>
        /// <param name="instructionsBefore">Instructions run before the handler is entered.</param>
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        public void Irq_IsLookedAtInTheLastClockButOne(int irqClock, int instructionsBefore)
        {
            Start(0xEA, 0xEA, 0xEA);
            _irqAt = irqClock;
            Assert.That(InstructionsUntil(IrqHandler), Is.EqualTo(instructionsBefore));
        }

        /// <summary>
        /// A taken branch that stays in its page does not look at the lines in its second clock.
        /// </summary>
        /// <param name="irqClock">Clock of the three-clock branch in which the line goes low.</param>
        /// <param name="instructionsBefore">Instructions run before the handler is entered.</param>
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        [TestCase(3, 2)]
        public void Irq_InTheSecondClockOfATakenBranch_WaitsOneInstruction(int irqClock, int instructionsBefore)
        {
            Start(0xD0, 0x00, 0xEA, 0xEA, 0xEA);   // BNE to the next instruction
            Cpu.Registers.State.Z = false;
            _irqAt = irqClock;
            Assert.That(InstructionsUntil(IrqHandler), Is.EqualTo(instructionsBefore));
        }

        /// <summary>
        /// An access that makes the chip let go of its line comes too late to hide the interrupt from
        /// the clock it is done in. The clock that counts is the last but one: the operand fetch of a
        /// three-clock LDA, the first write of INC.
        /// </summary>
        /// <param name="program">The instruction and a NOP after it.</param>
        /// <param name="register">Address whose access releases the line.</param>
        [TestCase(new byte[] { 0xA5, 0x10, 0xEA }, 0x1001)]
        [TestCase(new byte[] { 0xE6, 0x10, 0xEA }, 0x0010)]
        public void Irq_ReleasedByTheAccessOfTheDecidingClock_IsStillTaken(byte[] program, int register)
        {
            Start(program);
            // The read of INC must not release it, only its writes: the line goes low after it.
            _irqAt = program[0] == 0xE6 ? 4 : 1;
            Bus.OnAccess = address =>
            {
                if (address == register)
                {
                    Cpu.ClearInterrupt(IrqType.IRQ);
                }
            };
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.ReadIrqFlag(IrqType.IRQ), Is.False, "the access released the line");
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo(IrqHandler), "the interrupt is taken all the same");
        }

        /// <summary>CLI lets one more instruction run before a waiting IRQ is taken.</summary>
        [Test]
        public void Irq_WaitingAtCli_IsTakenAfterTheNextInstruction()
        {
            Start(0x58, 0xEA, 0xEA);
            Cpu.Registers.State.I = true;
            Cpu.RaiseInterrupt(IrqType.IRQ);
            Assert.That(InstructionsUntil(IrqHandler), Is.EqualTo(2));
        }

        /// <summary>
        /// RDY holding the second clock of CLI lets a waiting IRQ in at once; without the hold one more
        /// instruction runs first.
        /// </summary>
        [Test]
        public void Irq_WaitingAtCliHeldByRdy_IsTakenAtOnce()
        {
            Start(0x58, 0xEA, 0xEA);
            Cpu.Registers.State.I = true;
            Cpu.RaiseInterrupt(IrqType.IRQ);
            _rdyLowFrom = 2;
            _rdyLowTo = 4;
            Assert.That(InstructionsUntil(IrqHandler), Is.EqualTo(1));
        }

        /// <summary>
        /// An IRQ that comes while RDY holds the second clock of SEI is shut out; one that was there in
        /// the first clock is taken.
        /// </summary>
        /// <param name="irqClock">Clock in which the line goes low.</param>
        /// <param name="taken">Whether the interrupt gets in.</param>
        [TestCase(1, true)]
        [TestCase(3, false)]
        public void Irq_DuringSeiHeldByRdy_OnlyCountsInTheFirstClock(int irqClock, bool taken)
        {
            Start(0x78, 0xEA, 0xEA);
            _irqAt = irqClock;
            _rdyLowFrom = 2;
            _rdyLowTo = 5;
            Cpu.ExecuteOne();
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo(taken ? IrqHandler : Program + 2));
        }

        /// <summary>Clocks in which RDY holds the third clock of a taken branch do not count.</summary>
        [Test]
        public void Irq_WhileATakenBranchIsHeld_WaitsOneInstruction()
        {
            Start(0xD0, 0x00, 0xEA, 0xEA, 0xEA);   // BNE to the next instruction
            Cpu.Registers.State.Z = false;
            _irqAt = 4;
            _rdyLowFrom = 3;
            _rdyLowTo = 7;
            Assert.That(InstructionsUntil(IrqHandler), Is.EqualTo(2));
        }

        /// <summary>
        /// The stores that AND with the high byte of the address plus one lose that AND when RDY holds
        /// the clock before the write.
        /// </summary>
        /// <param name="rdyLow">Clock in which RDY is low, 0 for none.</param>
        /// <param name="expected">Byte stored.</param>
        [TestCase(0, 0x05)]
        [TestCase(3, 0x05)]
        [TestCase(4, 0xFF)]
        public void Shx_HeldBeforeTheWrite_StoresThePlainRegister(int rdyLow, int expected)
        {
            Start(0x9E, 0x00, 0x04);   // SHX $0400,Y
            Cpu.Registers.State.X = 0xFF;
            Cpu.Registers.State.Y = 0;
            if (rdyLow != 0)
            {
                _rdyLowFrom = rdyLow;
                _rdyLowTo = rdyLow;
            }
            Cpu.ExecuteOne();
            Assert.That(Bus.Memory[0x0400], Is.EqualTo(expected));
        }

        /// <summary>ANE loses bit 0 of its constant when RDY holds the operand fetch.</summary>
        /// <param name="held">Whether RDY is low in the second clock.</param>
        /// <param name="expected">Accumulator afterwards.</param>
        [TestCase(false, 0xEF)]
        [TestCase(true, 0xEE)]
        public void Ane_HeldAtTheOperand_LosesBit0(bool held, int expected)
        {
            Start(0x8B, 0xFF);
            Cpu.AneConstant = 0xEF;
            Cpu.Registers.State.A = 0;
            Cpu.Registers.State.X = 0xFF;
            if (held)
            {
                _rdyLowFrom = 2;
                _rdyLowTo = 2;
            }
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.State.A, Is.EqualTo(expected));
        }

        /// <summary>An NMI is an edge: it is taken even if the line has been released again.</summary>
        [Test]
        public void Nmi_ReleasedBeforeItIsTaken_IsStillTaken()
        {
            Start(0xEA, 0xEA, 0xEA);
            Cpu.RaiseInterrupt(IrqType.NMI);
            Cpu.ClearInterrupt(IrqType.NMI);
            Assert.That(InstructionsUntil(NmiHandler), Is.EqualTo(1));
        }

        /// <summary>A line that stays low gives one NMI only.</summary>
        [Test]
        public void Nmi_HeldLow_IsTakenOnce()
        {
            Start(0xEA, 0xEA, 0xEA);
            Bus.Load(NmiHandler, 0x40);
            Cpu.RaiseInterrupt(IrqType.NMI);
            Assert.That(InstructionsUntil(NmiHandler), Is.EqualTo(1));
            Cpu.ExecuteOne();   // RTI
            for (int i = 0; i < 2; i++)
            {
                Cpu.ExecuteOne();
                Assert.That(Cpu.Registers.State.PC, Is.LessThan(NmiHandler));
            }
        }

        /// <summary>An NMI that comes during the pushes of an IRQ entry takes the entry over.</summary>
        [Test]
        public void Nmi_DuringIrqEntry_UsesTheNmiVector()
        {
            Start(0xEA, 0xEA);
            Cpu.RaiseInterrupt(IrqType.IRQ);
            Cpu.ExecuteOne();
            _nmiAt = _clock + 3;
            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(7));
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo(NmiHandler));
        }

        /// <summary>The 65C02 has other unused bus accesses, so it is refused.</summary>
        [Test]
        public void AttachBusClock_OnA65C02_IsRefused()
        {
            CpuMOS6502 cmos = new CpuMOS6502(new TestBus6502(), CpuLevel6502.CMOS_65C02);
            Assert.That(() => cmos.AttachBusClock(new TestBusClock()), Throws.TypeOf<System.NotSupportedException>());
        }

        // Runs until the program counter is at the handler; returns the instructions run before the
        // interrupt entry.
        private int InstructionsUntil(ushort handler)
        {
            for (int i = 0; i < 10; i++)
            {
                Cpu.ExecuteOne();
                if (Cpu.Registers.State.PC == handler)
                {
                    return i;
                }
            }
            Assert.Fail("the handler was not entered");
            return -1;
        }
    }
}
