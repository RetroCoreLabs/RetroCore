//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// Verifies the 6809 CPU honours the <see cref="CpuBase"/> contract —
    /// assigns <c>Bus</c>, <c>CpuRegisters</c>, <c>Endian</c>, clears base
    /// counters on <c>Reset</c>, exposes the typed-registers surface, and
    /// produces a non-empty <see cref="RegisterLayout"/> from reflection.
    /// </summary>
    [TestFixture]
    public class CpuMC6809InheritanceTests : CpuMC6809TestFixture
    {
        [Test]
        public void CpuMC6809_IsCpuBase()
        {
            Assert.That(cpu, Is.InstanceOf<CpuBase>(), "CpuMC6809 must derive from CpuBase for cross-CPU tooling.");
        }

        [Test]
        public void Bus_MatchesConstructorArgument()
        {
            Assert.That(cpu.Bus, Is.SameAs(bus), "Bus reference must be the bus passed into the constructor.");
        }

        [Test]
        public void Endian_IsBigEndian()
        {
            Assert.That(cpu.Endian, Is.EqualTo(Endian.BigEndian), "6809 words are big-endian on the wire.");
        }

        [Test]
        public void AddressMask_Is16Bit()
        {
            Assert.That(cpu.AddressMask, Is.EqualTo(0xFFFFu), "6809 has a 16-bit address bus.");
        }

        [Test]
        public void Reset_ClearsBaseCounters()
        {
            cpu.ExecuteOne();
            Assert.That(cpu.TotalInstructionsExecuted, Is.GreaterThan(0));
            cpu.Reset();
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0));
            Assert.That(cpu.TotalCycles, Is.EqualTo(0));
        }

        [Test]
        public void Reset_LoadsPCFromResetVector()
        {
            // Test fixture puts 0x0400 at the reset vector.
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x0400u));
        }

        [Test]
        public void CpuRegisters_IsConcreteType()
        {
            Assert.That(cpu.CpuRegisters, Is.InstanceOf<MC6809Registers>(), "CpuRegisters must be the concrete MC6809Registers so reflection sees every [Register].");
        }

        [Test]
        public void Registers_PropertyReturnsSameInstance()
        {
            Assert.That(cpu.Registers, Is.SameAs(cpu.CpuRegisters), "Typed accessor must wrap the base CpuRegisters slot.");
        }

        [Test]
        public void GetRegisterLayout_ReturnsAllGroups()
        {
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();
            Assert.That(layout.Groups, Is.Not.Empty);
            Assert.That(layout.Groups, Has.Some.Matches<RegisterGroup>(g => g.GroupName == "Core"));
            Assert.That(layout.Groups, Has.Some.Matches<RegisterGroup>(g => g.GroupName == "Accumulators"));
            Assert.That(layout.Groups, Has.Some.Matches<RegisterGroup>(g => g.GroupName == "Index"));
            Assert.That(layout.Groups, Has.Some.Matches<RegisterGroup>(g => g.GroupName == "Control"));
        }

        [Test]
        public void DRegister_MirrorsABConcatenation()
        {
            cpu.Registers.A = 0x12;
            cpu.Registers.B = 0x34;
            Assert.That(cpu.Registers.D, Is.EqualTo((ushort)0x1234));

            cpu.Registers.D = 0xABCD;
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAB));
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0xCD));
        }

        [Test]
        public void Instructionset_LookupResolvesNOP()
        {
            MC6809Instruction? nop = cpu.Instructionset.Lookup(0x12);
            Assert.That(nop, Is.Not.Null);
            Assert.That(nop!.OpCodeName, Is.EqualTo("NOP"));
            Assert.That(nop.AddressingMode, Is.EqualTo(MC6809AddressingMode.Inherent));
        }

        [Test]
        public void Instructionset_10PrefixTableHasLBRA()
        {
            MC6809Instruction? lbeq = cpu.Instructionset.Lookup10(0x27);
            Assert.That(lbeq, Is.Not.Null);
            Assert.That(lbeq!.OpCodeName, Is.EqualTo("LBEQ"));
        }

        [Test]
        public void Instructionset_11PrefixTableHasCMPU()
        {
            MC6809Instruction? cmpu = cpu.Instructionset.Lookup11(0x83);
            Assert.That(cmpu, Is.Not.Null);
            Assert.That(cmpu!.OpCodeName, Is.EqualTo("CMPU"));
        }

        [Test]
        public void Flags_AsString_UsesEFHINZVC()
        {
            cpu.Registers.CC = CCFlags.E | CCFlags.Z;
            string s = cpu.Registers.GetFlagsAsString();
            Assert.That(s.Length, Is.EqualTo(8), "6809 flags string must have 8 characters (E,F,H,I,N,Z,V,C).");
            Assert.That(s, Does.Contain("E"));
            Assert.That(s, Does.Contain("Z"));
        }
    }
}
