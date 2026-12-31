//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.Intelx86;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address, the linear address of the program, stops the PC/AT, and who watches the
    /// bus sees every access.
    /// </summary>
    [TestFixture]
    public sealed class PcAtDataBreakpointTests
    {
        private static void Check(PcAtMachineBase machine, Action<PcAtMachineBase>? prepare = null)
        {
            using (machine)
            {
                machine.Reset();
                prepare?.Invoke(machine);
                // Real mode with both segments at 0, so an offset is a linear address.
                ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;
                s.CS = 0;
                s.DS = 0;
                LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu80x86, LogicalAccessProgram.For8086(0x5000, 0x6000));
                AccessLoop loop = machine is PcAt286Machine
                    ? AccessLoop.For8086(0x5000, 0x6000, 0xB8000, 0x41)
                    : AccessLoop.For80386(0x5000, 0x6000, 0xB8000, 0x41);
                LoopOnTheBusCheck.Run(machine, machine.Cpu80x86, loop);
                DataBreakpointFormsCheck.Run(machine, machine.Cpu80x86, loop);
            }
        }

        [Test]
        public void DataAccesses_AreSeenOnThe286() => Check(new PcAt286Machine());

        [Test]
        public void DataAccesses_AreSeenOnThe386() => Check(new PcAt386Machine());

        [Test]
        public void DataAccesses_AreSeenOnThe486() => Check(new PcAt486Machine());

        /// <summary>
        /// The BIOS of this board tells the chipset what memory is fitted, and there is none before that: here the
        /// test does it, for the default 16 MB in the first bank.
        /// </summary>
        [Test]
        public void DataAccesses_AreSeenOnTheCs4031Board()
            => Check(new PcAt486Cs4031Machine(), machine =>
            {
                machine.Bus.WriteIO(0x22, (byte)Cs4031Register.DramConfig01);
                machine.Bus.WriteIO(0x23, (byte)Cs4031DramDepth.Deep4M);
            });

        [TestCase(286)]
        [TestCase(386)]
        [TestCase(486)]
        public void ABreakpoint_StopsTheWholeMachine(int model)
        {
            MachineBase machine = Ready(model);
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For8086(0x5000, 0x6000, 0xB8000, 0x41, port: 0x80), null, "io:0x80");
        }

        [TestCase(286)]
        [TestCase(386)]
        [TestCase(486)]
        public void AfterABreakpoint_NothingIsLost(int model)
            => WholeMachineStopsCheck.LosesNothing(() => Ready(model), AccessLoop.For8086(0x5000, 0x6000, 0xB8000, 0x41, port: 0x80), null, "io:0x80");

        private static PcAtMachineBase Ready(int model)
        {
            PcAtMachineBase machine = model switch { 286 => new PcAt286Machine(), 386 => new PcAt386Machine(), _ => new PcAt486Machine() };
            machine.Reset();
            ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            s.CS = 0;
            s.DS = 0;
            return machine;
        }
    }
}
