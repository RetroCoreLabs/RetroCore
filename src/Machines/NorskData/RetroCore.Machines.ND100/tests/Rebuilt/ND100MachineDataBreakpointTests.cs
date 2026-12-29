//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100 machine's side of break points on memory and on a change of program level
    /// (IMachineDataBreakpoints), written new for this repository: the debugger keeps the break
    /// points, the machine says what to watch and passes the CPU's question on.
    /// </summary>
    [TestFixture]
    public class ND100MachineDataBreakpointTests
    {
        /// <summary>LDA *+1 : octal 044001, load A from the word after the instruction.</summary>
        private const ushort LoadFromNextWord = 0x4801;

        /// <summary>STA *+1 : octal 004001, store A in the word after the instruction.</summary>
        private const ushort StoreToNextWord = 0x0801;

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

        private static DebugMemoryReference Reference(DebugAddressSpace space, uint address)
        {
            DebugMemoryReference reference = default;
            reference.Space = space;
            reference.Pil = -1;
            reference.Address = address;
            return reference;
        }

        [Test]
        public void PhysicalBreakpoint_WatchesTheTwoBusBytesOfTheWord()
        {
            bool ok = _machine.TryMapDataBreakpoint(Reference(DebugAddressSpace.Physical, 0x12345), out DebugWatchRange range, out string? refusal);

            Assert.That(ok, Is.True, refusal);
            Assert.That(range.IsVirtual, Is.False);
            Assert.That(range.Start, Is.EqualTo(0x2468Au), "word N is the bus bytes 2N and 2N+1");
            Assert.That(range.End, Is.EqualTo(0x2468Bu));
            Assert.That(range.Space, Is.EqualTo(WatchpointSpace.Any));
        }

        [Test]
        public void VirtualBreakpoints_WatchOneWordAddress_InTheSpaceThePrefixNames()
        {
            Assert.That(_machine.TryMapDataBreakpoint(Reference(DebugAddressSpace.ISpace, 0x1000), out DebugWatchRange inst, out _), Is.True);
            Assert.That(inst.IsVirtual, Is.True);
            Assert.That(inst.Start, Is.EqualTo(0x1000u));
            Assert.That(inst.End, Is.EqualTo(0x1000u));
            Assert.That(inst.Space, Is.EqualTo(ND100Machine.StandardPageTableSpace));

            Assert.That(_machine.TryMapDataBreakpoint(Reference(DebugAddressSpace.DSpace, 0x1000), out DebugWatchRange data, out _), Is.True);
            Assert.That(data.IsVirtual, Is.True);
            Assert.That(data.Space, Is.EqualTo(ND100Machine.AlternativePageTableSpace));

            Assert.That(_machine.TryMapDataBreakpoint(Reference(DebugAddressSpace.Virtual, 0x1000), out DebugWatchRange any, out _), Is.True);
            Assert.That(any.IsVirtual, Is.True);
            Assert.That(any.Space, Is.EqualTo(WatchpointSpace.Any));
        }

        [Test]
        public void AddressesOutsideTheMachine_AreRefusedWithAReason()
        {
            Assert.That(_machine.TryMapDataBreakpoint(Reference(DebugAddressSpace.Virtual, 0x10000), out _, out string? virtualRefusal), Is.False);
            Assert.That(virtualRefusal, Is.Not.Null.And.Not.Empty);

            Assert.That(_machine.TryMapDataBreakpoint(Reference(DebugAddressSpace.Physical, 0x1000000), out _, out string? physicalRefusal), Is.False);
            Assert.That(physicalRefusal, Is.Not.Null.And.Not.Empty);

            Assert.That(_machine.TryMapDataBreakpoint(Reference(DebugAddressSpace.Physical, 0xFFFFFF), out _, out _), Is.True, "the last 24 bit word address");
        }

        [Test]
        public void LevelChangeBreakpoint_TakesTheLevels0To15Only()
        {
            Assert.That(_machine.TryAddLevelChangeBreakpoint(0, out _), Is.True);
            Assert.That(_machine.TryAddLevelChangeBreakpoint(15, out _), Is.True);

            Assert.That(_machine.TryAddLevelChangeBreakpoint(16, out string? high), Is.False);
            Assert.That(high, Is.Not.Null.And.Not.Empty);
            Assert.That(_machine.TryAddLevelChangeBreakpoint(-1, out string? low), Is.False);
            Assert.That(low, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void CurrentDebugLevel_IsTheCpusProgramLevel()
        {
            Assert.That(_machine.CurrentDebugLevel, Is.EqualTo((int)_regs.PIL));
        }

        [Test]
        public void TheAttachedDebugger_IsAskedAboutEachAccessByVirtualAddress()
        {
            RecordingDebugger debugger = new RecordingDebugger();
            _machine.AttachDebugger(debugger);

            _cpu.WriteVirtualMemory(ProgramAddress, LoadFromNextWord, CpuND100.PageTable.StandardPageTable);
            _cpu.WriteVirtualMemory(ProgramAddress + 1u, 0x1234, CpuND100.PageTable.StandardPageTable);
            _regs.currentRegisters.P = ProgramAddress;
            _regs.runState = Registers.STATE.RUN;
            debugger.Accesses.Clear();

            _machine.Run(1);

            Assert.That(_regs.currentRegisters.A, Is.EqualTo(0x1234), "the instruction loaded the next word");
            Assert.That(debugger.Has(ProgramAddress + 1u, _machine.CurrentDebugLevel, isWrite: false), Is.True,
                "a read of the loaded word was asked about. Asked: " + debugger.Describe());
            Assert.That(debugger.HasWrite(), Is.False, "a load writes nothing. Asked: " + debugger.Describe());
        }

        [Test]
        public void TheAttachedDebugger_IsAskedAboutAWrite_AsAWrite()
        {
            RecordingDebugger debugger = new RecordingDebugger();
            _machine.AttachDebugger(debugger);

            _cpu.WriteVirtualMemory(ProgramAddress, StoreToNextWord, CpuND100.PageTable.StandardPageTable);
            _regs.currentRegisters.P = ProgramAddress;
            _regs.currentRegisters.A = 0x4321;
            _regs.runState = Registers.STATE.RUN;
            debugger.Accesses.Clear();

            _machine.Run(1);

            Assert.That(_cpu.ReadVirtualMemory(ProgramAddress + 1u, CpuND100.PageTable.StandardPageTable), Is.EqualTo(0x4321));
            Assert.That(debugger.Has(ProgramAddress + 1u, _machine.CurrentDebugLevel, isWrite: true), Is.True,
                "the store was asked about as a write. Asked: " + debugger.Describe());
        }

        [Test]
        public void AfterDetach_NobodyIsAsked()
        {
            RecordingDebugger debugger = new RecordingDebugger();
            _machine.AttachDebugger(debugger);
            _machine.DetachDebugger();

            _cpu.WriteVirtualMemory(ProgramAddress, LoadFromNextWord, CpuND100.PageTable.StandardPageTable);
            _regs.currentRegisters.P = ProgramAddress;
            _regs.runState = Registers.STATE.RUN;
            debugger.Accesses.Clear();

            _machine.Run(1);

            Assert.That(debugger.Accesses.Count, Is.EqualTo(0));
        }

        /// <summary>One question the CPU asked through the machine.</summary>
        private struct Access
        {
            public uint Address;
            public int Space;
            public int Level;
            public bool IsWrite;
        }

        /// <summary>A debugger that never stops the CPU and writes down every question about an access.</summary>
        private sealed class RecordingDebugger : IDebuggerHost, IVirtualAccessCheck
        {
            public readonly List<Access> Accesses = new List<Access>();

            public bool ShouldBreak(uint pc) => false;

            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }

            public bool CheckVirtualAccess(uint virtualAddress, int space, int level, bool isWrite)
            {
                Access access = default;
                access.Address = virtualAddress;
                access.Space = space;
                access.Level = level;
                access.IsWrite = isWrite;
                Accesses.Add(access);
                return false;
            }

            // A write comes with the word it leaves at the address; it is written down the same way.
            public bool CheckVirtualAccess(uint virtualAddress, int space, int level, bool isWrite, ulong value, int valueBits)
            {
                return CheckVirtualAccess(virtualAddress, space, level, isWrite);
            }

            public bool Has(uint address, int level, bool isWrite)
            {
                for (int i = 0; i < Accesses.Count; i++)
                {
                    if (Accesses[i].Address == address && Accesses[i].Level == level && Accesses[i].IsWrite == isWrite) return true;
                }

                return false;
            }

            public bool HasWrite()
            {
                for (int i = 0; i < Accesses.Count; i++)
                {
                    if (Accesses[i].IsWrite) return true;
                }

                return false;
            }

            public string Describe()
            {
                System.Text.StringBuilder text = new System.Text.StringBuilder();
                for (int i = 0; i < Accesses.Count; i++)
                {
                    text.Append(Accesses[i].IsWrite ? "write " : "read ").Append(Accesses[i].Address.ToString("X4"))
                        .Append(" space ").Append(Accesses[i].Space).Append(" level ").Append(Accesses[i].Level).Append("; ");
                }

                return text.ToString();
            }
        }
    }
}
