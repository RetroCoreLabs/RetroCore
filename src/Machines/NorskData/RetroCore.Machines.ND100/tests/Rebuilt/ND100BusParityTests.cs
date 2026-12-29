//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Memory;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// What the parity error status and address registers hold after a memory error on the ND-100
    /// bus. Bits 13-8 of the status are data lines 21-16 at the end of the bus cycle, bit 14 is the
    /// grant to a DMA device, bit 15 a fetch, EXAM or DEPO (ND-06.015.02 section 5.8.2; ND-120
    /// drawing 3202D, sheet 13). The Ethernet II card pulls data lines 16, 17 and 21, always all
    /// three (ND-324534 print G, sheet 2, buffer 3A).
    /// </summary>
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100BusParityTests
    {
        private const uint LocalOffset = 0x1_5A00; // byte address in the card's memory
        private const ushort ControlHalt = 0x20;
        private const ushort ControlCheckBitOff = 0x100;

        /// <summary>Lines 21, 17 and 16, moved to bits 13, 9 and 8.</summary>
        private const ushort CardErrorCode = 0x2300;
        private const ushort Dma = 1 << 14;
        private const ushort Fetch = 1 << 15;

        /// <summary>EXAM, octal 150416: T is loaded from the memory address in A and D.</summary>
        private const ushort Exam = 0xD10E;

        /// <summary>DEPO, octal 150417: T is stored at the memory address in A and D.</summary>
        private const ushort Depo = 0xD10F;

        private const ushort ProgramAddress = 0x0600;

        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private Registers _regs = null!;
        private NDBusEthernetII _card = null!;

        /// <summary>The ND-100's word address of the bad word.</summary>
        private uint _badWord;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = _machine.Dbg_Cpu;
            _regs = _cpu.regs;
            _card = (NDBusEthernetII)_machine.CreateAndRegisterDevice("ETH", 0);
            _badWord = (_card.DeviceRAM.StartAddress + LocalOffset) >> 1;

            // A word written while the parity bits are not: 0x0301, the low byte's bit is then wrong.
            _card.Write(3, ControlHalt | ControlCheckBitOff);
            _cpu.WritePhysicalMemory(_badWord, 0x0301);
            _card.Write(3, ControlHalt);
            _regs.IID = 0;
        }

        private bool ParityInterrupt =>
            (_regs.IID & (uint)CpuND100.InternalInterrupt.MEMORY_PARITY_ERROR) != 0;

        private ushort UpperAddress => (ushort)(_badWord >> 16);

        [Test]
        public void ReadingABadWordOnTheCard_GivesTheParityInterrupt_WithCodeAndAddress()
        {
            Assert.That(_cpu.ReadPhysicalMemory(_badWord), Is.EqualTo(0x0301), "the word itself arrives");

            Assert.That(ParityInterrupt, Is.True);
            Assert.That(_regs.PES, Is.EqualTo(CardErrorCode | UpperAddress), "PES");
            Assert.That(_regs.PEA, Is.EqualTo((ushort)_badWord), "PEA");
        }

        [Test]
        public void ReadingAGoodWord_GivesNoInterrupt()
        {
            _cpu.ReadPhysicalMemory(_badWord + 1);

            Assert.That(ParityInterrupt, Is.False);
        }

        [Test]
        public void ADmaDeviceReadsTheBadWord_StatusSaysDma()
        {
            NDBusDeviceBase disk = _machine.CreateAndRegisterDevice("SMD", 1);

            disk.DMARead(_badWord);

            Assert.That(ParityInterrupt, Is.True);
            Assert.That(_regs.PES, Is.EqualTo(CardErrorCode | Dma | UpperAddress));
        }

        [Test]
        public void TheDebuggerLooksAtTheBadWord_NothingHappens()
        {
            uint address = _badWord << 1;
            Assert.That(_cpu.Bus.ReadMemory(address + 1, ReadFlags.Debugger), Is.EqualTo(0x01));
            _cpu.ReadPhysicalWordSafe(_badWord);

            Assert.That(ParityInterrupt, Is.False);
        }

        [Test]
        public void ExamOfTheBadWord_StatusSaysFetch()
        {
            RunWithAddress(Exam, _badWord);

            Assert.That(_regs.currentRegisters.T, Is.EqualTo(0x0301), "EXAM ran");
            Assert.That(ParityInterrupt, Is.True);
            Assert.That(_regs.PES, Is.EqualTo(CardErrorCode | Fetch | UpperAddress));
        }

        [Test]
        public void TheOperatorExaminesABadWord_StatusSaysFetch()
        {
            // The console takes a 16-bit address, so the bad word is in local memory.
            _regs.runState = Registers.STATE.STOP;
            _machine.Run(0u, 10_000); // the operator console comes up
            _cpu.WritePhysicalMemory(ProgramAddress, 0);
            _regs.ECCR = Registers.ECCRFlags.SimulateErrorBit0 | Registers.ECCRFlags.EnableParityInterruptOnAllErrrors;

            const string Typed = "3000/"; // ProgramAddress in octal
            for (int i = 0; i < Typed.Length; i++)
            {
                _machine.SerialDataOutput(Typed[i]);
                _machine.Run(0u, 10_000);
            }

            Assert.That(_regs.PEA, Is.EqualTo(ProgramAddress));
            Assert.That(_regs.PES, Is.EqualTo(0x0300 | Fetch));
        }

        [Test]
        public void AFetchWithAMemoryError_StatusSaysFetch_AReadDoesNot()
        {
            // Local memory: a wrong bit 0 is stored, and every error interrupts (ECCR bits 0 and 2).
            _cpu.WritePhysicalMemory(ProgramAddress, 0);
            _regs.ECCR = Registers.ECCRFlags.SimulateErrorBit0 | Registers.ECCRFlags.EnableParityInterruptOnAllErrrors;
            _cpu.ReadPhysicalMemory(ProgramAddress);
            Assert.That(_regs.PES, Is.EqualTo(0x0300), "a read: error code 3, bit 0");

            _regs.UnlockPEA();
            _regs.UnlockPES();
            _cpu.FetchVirtualMemory(ProgramAddress, CpuND100.PageTable.StandardPageTable);
            Assert.That(_regs.PES, Is.EqualTo(0x0300 | Fetch), "a fetch");
        }

        [TestCase(Exam)]
        [TestCase(Depo)]
        public void NoMemoryThere_ExamAndDepo_StatusSaysFetch(ushort instruction)
        {
            const uint NoMemory = 0xF0_0010;
            RunWithAddress(instruction, NoMemory);

            Assert.That(_regs.IID & (uint)CpuND100.InternalInterrupt.MEMORY_OUT_OF_RANGE, Is.Not.Zero);
            Assert.That(_regs.PES, Is.EqualTo(Fetch | (NoMemory >> 16)));
            Assert.That(_regs.PEA, Is.EqualTo(NoMemory & 0xFFFF));
        }

        private void RunWithAddress(ushort instruction, uint wordAddress)
        {
            _cpu.WritePhysicalMemory(ProgramAddress, instruction);
            _regs.currentRegisters.P = ProgramAddress;
            _regs.currentRegisters.A = (ushort)(wordAddress >> 16);
            _regs.currentRegisters.D = (ushort)wordAddress;
            _regs.runState = Registers.STATE.RUN;
            _cpu.ExecuteOne();
        }
    }
}
