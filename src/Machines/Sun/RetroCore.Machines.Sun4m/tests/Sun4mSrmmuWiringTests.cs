//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// End-to-end wiring tests for the SRMMU plug-in on a Sun-4m machine.
    /// Verifies the ASI 0x04 dispatcher actually routes alt-space loads and
    /// stores to the SRMMU's control-register accessors, and that the
    /// translator slot on the CPU's state is wired.
    /// </summary>
    [TestFixture]
    public class Sun4mSrmmuWiringTests
    {
        [Test]
        public void Construct_PlugsSrmmuIntoCpuTranslator()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            Assert.That(machine.Mmu, Is.Not.Null,
                "Sun4mMachine must own an Srmmu instance");
            Assert.That(machine.Sparc.State.Translator, Is.SameAs(machine.Mmu),
                "cpu.State.Translator must be set to the machine's SRMMU");
            Assert.That(machine.Sparc.State.PhysicalBus, Is.Not.Null,
                "cpu.State.PhysicalBus must be set so the MMU's post-translation dispatch can reach memory");
        }

        [Test]
        public void AsiWrite_To04_LandsOnSrmmuControlRegister()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            // Mirror the SPARC LDA/STA path: instructions set ActiveASI then
            // call AsiWrite. Offset 0 -> ControlRegister.
            Assert.That(machine.Sparc.State.AsiWrite, Is.Not.Null);
            machine.Sparc.State.AsiWrite!(address: 0x0000_0000u, asi: 0x04, sizeBytes: 4, value: 0x0000_0001u);

            Assert.That(machine.Mmu.ControlRegister, Is.EqualTo(0x0000_0001u),
                "ASI 0x04 write at VA offset 0 must land on the SRMMU's ControlRegister");
            Assert.That(machine.Mmu.IsEnabled, Is.True,
                "Setting bit 0 of ControlRegister must enable the MMU");
        }

        [Test]
        public void AsiWrite_To04_AtOffset100_LandsOnContextTablePointer()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            // Offset 0x100 (bit 8 set) -> ContextTablePointer.
            machine.Sparc.State.AsiWrite!(address: 0x0000_0100u, asi: 0x04, sizeBytes: 4, value: 0x00ABCDEFu);
            Assert.That(machine.Mmu.ContextTablePointer, Is.EqualTo(0x00ABCDEFu));

            machine.Sparc.State.AsiWrite!(address: 0x0000_0200u, asi: 0x04, sizeBytes: 4, value: 0x0000_0007u);
            Assert.That(machine.Mmu.ContextNumber, Is.EqualTo(0x0000_0007u));
        }

        [Test]
        public void AsiRead_From04_ReturnsCurrentControlRegisterValue()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");
            machine.Mmu.ControlRegister = 0xDEAD_BEEFu;

            uint value = machine.Sparc.State.AsiRead!(address: 0x0000_0000u, asi: 0x04, sizeBytes: 4);

            Assert.That(value, Is.EqualTo(0xDEAD_BEEFu),
                "ASI 0x04 read at VA offset 0 must surface the current ControlRegister value");
        }

        [Test]
        public void Reset_ClearsSrmmuControlRegisters()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");
            machine.Mmu.ControlRegister = 0xFFFF_FFFFu;
            machine.Mmu.ContextTablePointer = 0xCAFEBABEu;
            machine.Mmu.ContextNumber = 0xFu;

            machine.Reset();

            Assert.That(machine.Mmu.ControlRegister, Is.EqualTo(0u));
            Assert.That(machine.Mmu.ContextTablePointer, Is.EqualTo(0u));
            Assert.That(machine.Mmu.ContextNumber, Is.EqualTo(0u));
        }
    }
}
