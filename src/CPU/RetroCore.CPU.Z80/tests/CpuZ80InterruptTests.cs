//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Interrupt-service pipeline tests — NMI + INT in modes 0 / 1 / 2. Asserts
    /// vector, PC push, IFF flip-flop side-effects, cycle counts, and HALT
    /// wake behaviour.
    /// </summary>
    [TestFixture]
    public class CpuZ80InterruptTests : CpuZ80TestFixture
    {
        // ─── NMI ───────────────────────────────────────────────────────────

        [Test]
        public void NMI_Services_JumpsTo_0x0066_PushesPC_LeavesIFF2()
        {
            Cpu.Registers.PC = 0x1234;
            Cpu.Registers.SP = 0xFF00;
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.IFF2 = true;

            Cpu.SetNMI();
            int cycles = Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0066));
            Assert.That(Cpu.Registers.SP, Is.EqualTo((ushort)0xFEFE));
            ushort pushed = (ushort)((Bus.Memory[0xFEFF] << 8) | Bus.Memory[0xFEFE]);
            Assert.That(pushed, Is.EqualTo((ushort)0x1234));
            Assert.That(Cpu.Registers.IFF1, Is.False, "NMI clears IFF1.");
            Assert.That(Cpu.Registers.IFF2, Is.True,  "NMI leaves IFF2.");
            Assert.That(cycles, Is.EqualTo(11));
        }

        /// <summary>
        /// A second NMI inside the handler of the first does not lose the state of the interrupts: IFF2 stays
        /// as it was before the first (Zilog UM008011-0816 p. 18-19, table of the flip-flops).
        /// </summary>
        [Test]
        public void NMI_InsideAnNmiHandler_KeepsIFF2_AndRetnTurnsInterruptsOnAgain()
        {
            Bus.Memory[0x0066] = 0xED; // RETN
            Bus.Memory[0x0067] = 0x45;
            Cpu.Registers.PC = 0x1234;
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.IFF2 = true;

            Cpu.SetNMI();
            Cpu.ExecuteOne();
            Cpu.SetNMI();
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.IFF2, Is.True, "in the second handler");
            Cpu.ExecuteOne();
            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x1234), "back in the program");
            Assert.That(Cpu.Registers.IFF1, Is.True, "interrupts are on as before");
        }

        [Test]
        public void NMI_FiresEvenWhenInterruptsDisabled()
        {
            Cpu.Registers.IFF1 = false;
            Cpu.SetNMI();
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0066), "NMI is non-maskable.");
        }

        // ─── INT IM 1 ──────────────────────────────────────────────────────

        [Test]
        public void INT_IM1_JumpsTo_0x0038_PushesPC_ClearsBothIFFs()
        {
            Cpu.Registers.PC = 0x5000;
            Cpu.Registers.SP = 0xFF00;
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.IFF2 = true;
            Cpu.Registers.InterruptMode = InterruptMode.Mode1;

            Cpu.SetINT();
            int cycles = Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0038));
            Assert.That(Cpu.Registers.IFF1, Is.False);
            Assert.That(Cpu.Registers.IFF2, Is.False);
            Assert.That(cycles, Is.EqualTo(13));
        }

        /// <summary>
        /// Mode 0 runs the instruction on the data bus in its own time and two T-states more (Zilog
        /// UM008011-0816 p. 19).
        /// </summary>
        /// <param name="onTheBus">
        /// The opcode the device gives.
        /// </param>
        /// <param name="expectedPc">
        /// The program counter afterwards.
        /// </param>
        /// <param name="expectedCycles">
        /// The T-states of the whole.
        /// </param>
        [TestCase((byte)0xFF, 0x0038, 13, TestName = "INT_IM0_Rst38h_Takes13TStates")]
        [TestCase((byte)0xC7, 0x0000, 13, TestName = "INT_IM0_Rst00h_Takes13TStates")]
        [TestCase((byte)0x00, 0x5000, 6, TestName = "INT_IM0_Nop_Takes6TStates")]
        public void INT_IM0_TakesTwoTStatesMoreThanTheInstruction(byte onTheBus, int expectedPc, int expectedCycles)
        {
            Cpu.Registers.PC = 0x5000;
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.InterruptMode = InterruptMode.Mode0;

            Cpu.SetINT(onTheBus);
            int cycles = Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)expectedPc));
            Assert.That(cycles, Is.EqualTo(expectedCycles));
        }

        [Test]
        public void INT_Ignored_WhenIFF1False()
        {
            Cpu.Registers.IFF1 = false;
            Cpu.Registers.PC = 0x0100;
            Bus.Memory[0x0100] = 0x00; // NOP
            Cpu.SetINT();
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0101), "Normal NOP executed — INT not serviced.");
        }

        // ─── INT IM 2 ──────────────────────────────────────────────────────

        [Test]
        public void INT_IM2_VectorsThroughItable()
        {
            // Vector table at (I << 8) | (data & 0xFE).
            // I = 0x30, data = 0x04 → table addr 0x3004, 16-bit pointer = 0x8000.
            Cpu.Registers.I = 0x30;
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.InterruptMode = InterruptMode.Mode2;
            Cpu.Registers.PC = 0x2000;
            Cpu.Registers.SP = 0xFF00;
            Bus.Memory[0x3004] = 0x00; // low byte of jump target
            Bus.Memory[0x3005] = 0x80; // high byte

            Cpu.SetINT(0x04);
            int cycles = Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x8000));
            Assert.That(cycles, Is.EqualTo(19));
            ushort pushed = (ushort)((Bus.Memory[0xFEFF] << 8) | Bus.Memory[0xFEFE]);
            Assert.That(pushed, Is.EqualTo((ushort)0x2000));
        }

        /// <summary>
        /// The device gives its vector in the acknowledge cycle, not when it asks, and hears RETI (ED 4D).
        /// </summary>
        /// <remarks>
        /// RETN and RET are not for it (Zilog UM008101-0601 p. 28-29).
        /// </remarks>
        [Test]
        public void ADevice_GivesItsVectorWhenAsked_AndHearsReti()
        {
            Cpu.Registers.I = 0x30;
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.InterruptMode = InterruptMode.Mode2;
            Cpu.Registers.PC = 0x2000;
            Cpu.Registers.SP = 0xFF00;
            Bus.Memory[0x3006] = 0x00;
            Bus.Memory[0x3007] = 0x80;
            byte[] routine = { 0xED, 0x45, 0xC9, 0xED, 0x4D };   // RETN; RET; RETI
            routine.CopyTo(Bus.Memory, 0x8000);
            int acknowledged = 0, returned = 0;
            Cpu.InterruptAcknowledge = () =>
            {
                acknowledged++;
                Cpu.SetIntLine(active: false);
                return 0x06;
            };
            Cpu.OnReturnFromInterrupt += () => returned++;

            Cpu.SetIntLine(active: true);
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x8000));
            Assert.That(acknowledged, Is.EqualTo(1));
            Cpu.ExecuteOne();
            Cpu.Registers.PC = 0x8002;
            Cpu.ExecuteOne();
            Assert.That(returned, Is.Zero, "RETN and RET");
            Cpu.Registers.PC = 0x8003;
            Cpu.ExecuteOne();
            Assert.That(returned, Is.EqualTo(1), "RETI");
            Assert.That(acknowledged, Is.EqualTo(1), "no second interrupt");
        }

        // ─── HALT wake ─────────────────────────────────────────────────────

        [Test]
        public void HALT_ThenINT_WakesCpu_AndServices()
        {
            Cpu.Registers.PC = 0x1000;
            Bus.Memory[0x1000] = 0x76; // HALT
            Cpu.ExecuteOne();         // enters HALT
            Assert.That(Cpu.Registers.State.IsHalted, Is.True);

            Cpu.Registers.IFF1 = true;
            Cpu.Registers.InterruptMode = InterruptMode.Mode1;
            Cpu.SetINT();
            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.State.IsHalted, Is.False, "Interrupt service woke the CPU.");
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0038));
        }

        // ─── EI: interrupts wait for one more instruction ──────────────────
        // Zilog, Z80 CPU User Manual, UM008011-0816, p. 18: "any pending interrupt request is not
        // accepted until after the instruction following EI is executed"; the same in the
        // description of EI.

        /// <summary>
        /// An interrupt handler that ends with EI, RET with the request still there goes back
        /// first: the interrupt comes after the RET, so the stack does not grow.
        /// </summary>
        [Test]
        public void EI_TheInstructionAfterItRunsBeforeTheInterrupt()
        {
            Cpu.Registers.InterruptMode = InterruptMode.Mode1;
            Cpu.Registers.SP = 0xFF00;
            Bus.Memory[0xFF00] = 0x00;
            Bus.Memory[0xFF01] = 0x40;   // return address $4000
            Bus.Memory[0x1000] = 0xFB;   // EI
            Bus.Memory[0x1001] = 0xC9;   // RET
            Cpu.Registers.PC = 0x1000;
            Cpu.SetINT();

            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.IFF1, Is.True, "EI sets the flip-flop at once");
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x4000), "RET ran, not the interrupt");
            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0038), "now the interrupt");
            Assert.That(Cpu.Registers.SP, Is.EqualTo((ushort)0xFF00), "the stack did not grow");
            Assert.That((Bus.Memory[0xFF01] << 8) | Bus.Memory[0xFF00], Is.EqualTo(0x4000));
        }

        /// <summary>
        /// EI after EI keeps the interrupt waiting. Source: Sean Young, "The Undocumented Z80
        /// Documented", section 5.5, measured with a long row of EI.
        /// </summary>
        [Test]
        public void EI_InARow_KeepsTheInterruptWaiting()
        {
            Cpu.Registers.InterruptMode = InterruptMode.Mode1;
            for (int i = 0; i < 4; i++)
            {
                Bus.Memory[i] = 0xFB;
            }
            Cpu.Registers.PC = 0x0000;
            Cpu.SetINT();
            for (int i = 0; i < 5; i++)
            {
                Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)i));
                Cpu.ExecuteOne();
            }
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0038), "after the NOP at $0004");
        }

        /// <summary>
        /// A nonmaskable interrupt does not wait for EI: "The CPU always accepts a nonmaskable
        /// interrupt" (p. 19).
        /// </summary>
        [Test]
        public void EI_DoesNotHoldUpTheNonmaskableInterrupt()
        {
            Bus.Memory[0x1000] = 0xFB;
            Cpu.Registers.PC = 0x1000;
            Cpu.ExecuteOne();
            Cpu.SetNMI();
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0066));
        }

        // ─── The INT pin is a level, not a latch ───────────────────────────
        // Same manual, p. 12: "The CPU samples the interrupt signal (INT) with the rising edge of
        // the final clock at the end of any instruction. The signal is not accepted if the
        // internal CPU software controlled interrupt enable flip-flop is not set".

        /// <summary>
        /// A request that ends while interrupts are off is never seen.
        /// </summary>
        [Test]
        public void IntLine_ThatGoesHighAgainBeforeInterruptsAreOn_IsNotSeen()
        {
            Cpu.Registers.InterruptMode = InterruptMode.Mode1;
            Cpu.Registers.PC = 0x1000;   // NOPs
            Cpu.SetIntLine(active: true);
            Cpu.ExecuteOne();
            Cpu.SetIntLine(active: false);
            Cpu.Registers.IFF1 = true;
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x1002));
        }

        /// <summary>
        /// A request that is still there when the handler turns interrupts on again interrupts
        /// a second time: accepting it does not end it, the device does.
        /// </summary>
        [Test]
        public void IntLine_StillLowAfterTheHandler_InterruptsAgain()
        {
            Cpu.Registers.InterruptMode = InterruptMode.Mode1;
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.PC = 0x1000;
            Bus.Memory[0x0038] = 0xFB;   // EI
            Bus.Memory[0x0039] = 0xC9;   // RET
            Cpu.SetIntLine(active: true);

            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0038));
            Cpu.ExecuteOne();
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x1000), "back in the program");
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0038), "interrupted again");
        }

        /// <summary>
        /// R counts the first machine cycles, and its bit 7 stays.
        /// </summary>
        /// <remarks>
        /// One for an instruction, one more for a prefix, two for the four bytes of DD CB and FD CB ("The Undocumented
        /// Z80 Documented", 6.1; Zilog UM008011-0816 p. 3 for the seven bits).
        /// </remarks>
        /// <param name="program">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="count">
        /// How much R has to count.
        /// </param>
        [TestCase(new byte[] { 0x00 }, 1, TestName = "R_Nop")]
        [TestCase(new byte[] { 0x3E, 0x12 }, 1, TestName = "R_LoadImmediate")]
        [TestCase(new byte[] { 0xCB, 0x00 }, 2, TestName = "R_CbPrefix")]
        [TestCase(new byte[] { 0xED, 0x44 }, 2, TestName = "R_EdPrefix")]
        [TestCase(new byte[] { 0xED, 0x00 }, 2, TestName = "R_EdWithoutInstruction")]
        [TestCase(new byte[] { 0xDD, 0x23 }, 2, TestName = "R_DdPrefix")]
        [TestCase(new byte[] { 0xFD, 0x00 }, 2, TestName = "R_FdBeforeAnInstructionWithoutHl")]
        [TestCase(new byte[] { 0xDD, 0xDD }, 1, TestName = "R_DdThatIsLost")]
        [TestCase(new byte[] { 0xDD, 0xCB, 0x01, 0x46 }, 2, TestName = "R_DdCb")]
        [TestCase(new byte[] { 0xED, 0xB0 }, 2, TestName = "R_LdirOneRound")]
        [TestCase(new byte[] { 0x76 }, 1, TestName = "R_Halt")]
        public void R_CountsTheFirstMachineCycles_AndKeepsBit7(byte[] program, int count)
        {
            Cpu.Registers.HL = 0x4000;
            Cpu.Registers.DE = 0x5000;
            Cpu.Registers.BC = 0x0010;
            Cpu.Registers.R = 0xFF;

            LoadAndExecute(program);

            Assert.That(Cpu.Registers.R, Is.EqualTo((byte)(0x80 | (count - 1))));
        }

        /// <summary>
        /// LD A,R reads R after the two counts of the instruction itself, and LD R,A writes it after them.
        /// </summary>
        [Test]
        public void R_LoadInstructions_ComeAfterTheirOwnCounts()
        {
            Cpu.Registers.R = 0x10;
            LoadAndExecute(0xED, 0x5F); // LD A,R
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x12));

            Cpu.Registers.A = 0x80;
            LoadAndExecute(0xED, 0x4F); // LD R,A
            Assert.That(Cpu.Registers.R, Is.EqualTo((byte)0x80));
        }

        /// <summary>
        /// Taking an interrupt counts one.
        /// </summary>
        /// <param name="nonmaskable">
        /// True for NMI, false for INT.
        /// </param>
        [Test]
        public void R_CountsOneForAnInterrupt([Values] bool nonmaskable)
        {
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.InterruptMode = InterruptMode.Mode1;
            Cpu.Registers.R = 0x10;
            if (nonmaskable) Cpu.SetNMI(); else Cpu.SetINT(0xFF);

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.R, Is.EqualTo((byte)0x11));
        }

        // ─── RETN restores IFF1 from IFF2 after NMI return ─────────────────

        [Test]
        public void NMI_Then_RETN_Restores_IFF1()
        {
            Cpu.Registers.PC = 0x1234;
            Cpu.Registers.SP = 0xFF00;
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.IFF2 = true;

            Cpu.SetNMI();
            Cpu.ExecuteOne();   // service NMI: IFF1=false, IFF2 stays

            Bus.Memory[0x0066] = 0xED;  // RETN
            Bus.Memory[0x0067] = 0x45;
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.IFF1, Is.True, "RETN copied IFF2 → IFF1, restoring pre-NMI enable state.");
        }
    }
}
