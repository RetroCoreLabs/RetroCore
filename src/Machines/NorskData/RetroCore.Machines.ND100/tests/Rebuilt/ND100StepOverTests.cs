//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100 CPU's answer to the debugger's "step over" question: is the next instruction
    /// a subroutine call, and where does the subroutine come back to.
    /// </summary>
    [TestFixture]
    public class ND100StepOverTests
    {
        /// <summary>JPL *+10 : octal 134010, P-relative, saves the link.</summary>
        private const ushort JplRelative = 0xB808;

        /// <summary>JPL I *+10 : octal 135010, indirect, saves the link.</summary>
        private const ushort JplIndirect = 0xBA08;

        /// <summary>JPL 10,X,B : octal 136410, the one form that does not save the link.</summary>
        private const ushort JplIndexedB = 0xBD08;

        /// <summary>JMP *+10 : octal 124010, a jump and no call.</summary>
        private const ushort JmpRelative = 0xA808;

        /// <summary>LDA *+1 : octal 044001.</summary>
        private const ushort LoadFromNextWord = 0x4801;

        private const ushort ProgramAddress = 0x0600;

        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private Registers _regs = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _regs = (Registers)_cpu.CpuRegisters;
        }

        private void PutInstructionAtP(ushort address, ushort word)
        {
            _cpu.WriteVirtualMemory(address, word, CpuND100.PageTable.StandardPageTable);
            _regs.currentRegisters.P = address;
        }

        [Test]
        public void JplThatSavesTheLink_IsACall_AndComesBackToTheNextWord()
        {
            PutInstructionAtP(ProgramAddress, JplRelative);

            bool isCall = _cpu.TryGetStepOverTarget(out uint address);

            Assert.That(isCall, Is.True);
            Assert.That(address, Is.EqualTo(ProgramAddress + 1u));
        }

        [Test]
        public void IndirectJpl_IsACall()
        {
            PutInstructionAtP(ProgramAddress, JplIndirect);

            Assert.That(_cpu.TryGetStepOverTarget(out uint address), Is.True);
            Assert.That(address, Is.EqualTo(ProgramAddress + 1u));
        }

        [Test]
        public void TheAddressAfterTheJpl_IsTheOneTheLRegisterGets()
        {
            PutInstructionAtP(ProgramAddress, JplRelative);
            Assert.That(_cpu.TryGetStepOverTarget(out uint address), Is.True);

            _regs.runState = Registers.STATE.RUN;
            _machine.Run(1);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(ProgramAddress + 8), "the JPL jumped");
            Assert.That((uint)_regs.currentRegisters.L, Is.EqualTo(address), "step over waits where the subroutine returns to");
        }

        [Test]
        public void JplIndexedOnB_DoesNotSaveTheLink_SoItIsNoCall()
        {
            PutInstructionAtP(ProgramAddress, JplIndexedB);

            Assert.That(_cpu.TryGetStepOverTarget(out uint address), Is.False);
            Assert.That(address, Is.EqualTo(0u));
        }

        [Test]
        public void AJump_IsNoCall()
        {
            PutInstructionAtP(ProgramAddress, JmpRelative);

            Assert.That(_cpu.TryGetStepOverTarget(out _), Is.False);
        }

        [Test]
        public void ALoad_IsNoCall()
        {
            PutInstructionAtP(ProgramAddress, LoadFromNextWord);

            Assert.That(_cpu.TryGetStepOverTarget(out _), Is.False);
        }

        [Test]
        public void AJplInTheLastWord_ComesBackToAddressZero()
        {
            PutInstructionAtP(0xFFFF, JplRelative);

            Assert.That(_cpu.TryGetStepOverTarget(out uint address), Is.True);
            Assert.That(address, Is.EqualTo(0u), "the program counter is 16 bits");
        }

        [Test]
        public void DebuggerWrite_AtTheTopOfTheAddressSpace_GoesWhereTheCpuReads()
        {
            // Paging is off, so 0xFFFE is a word of the page tables and not of main memory.
            uint underneath = 0xFFFE;
            ushort ramBefore = _cpu.ReadPhysicalWordSafe(underneath)!.Value;

            Assert.That(_cpu.Dbg_WriteVirtualWord(underneath, 0x1234, useAPT: false, pil: -1), Is.True);

            Assert.That(_cpu.ReadPhysicalMemory(underneath), Is.EqualTo(0x1234), "what the CPU reads there");
            Assert.That(_cpu.Dbg_ReadVirtualWord(underneath, useAPT: false, pil: -1), Is.EqualTo((ushort)0x1234));
            Assert.That(_cpu.ReadPhysicalWordSafe(underneath), Is.EqualTo(ramBefore), "main memory under it is not touched");
        }

        [Test]
        public void AskingTheQuestion_ChangesNoRegister()
        {
            PutInstructionAtP(ProgramAddress, JplRelative);
            ushort linkBefore = _regs.currentRegisters.L;

            _cpu.TryGetStepOverTarget(out _);

            Assert.That(_regs.currentRegisters.P, Is.EqualTo(ProgramAddress));
            Assert.That(_regs.currentRegisters.L, Is.EqualTo(linkBefore));
        }
    }
}
