//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// The Sun-4c machines as the debugger sees them: every model shows its MMU.
    /// </summary>
    [TestFixture]
    public class Sun4cDebuggerTests
    {
        /// <summary>
        /// The CPU sees the debugger's byte in data and in an instruction its cache already holds.
        /// </summary>
        [Test]
        public void ADebuggerWrite_ReachesTheLineInTheCache(
            [Values("ss1", "ss1+", "ss2", "ipc", "ipx")] string model, [Values] bool watched)
        {
            Sun4cMachine machine = MachineWithCacheOn(model);
            for (int i = 0; i < SunCachedLoop.Words.Length; i++) ((SystemBus.SystemBus)machine.Bus).WritePhysical32(4 * (uint)i, (int)Sun4cMemorySpace.OBMEM, SunCachedLoop.Words[i]);

            SunCachedLoop.SeesDebuggerWrites(machine, machine.Sparc, watched);
        }

        /// <summary>
        /// A data breakpoint on a physical address stops at a load or store the cache answers.
        /// </summary>
        [TestCase("ss1")]
        [TestCase("ss1+")]
        [TestCase("ss2")]
        [TestCase("ipc")]
        [TestCase("ipx")]
        public void APhysicalDataBreakpoint_StopsAtWhatTheCacheAnswers(string model)
        {
            Sun4cMachine machine = MachineWithCacheOn(model);
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.ForSparc(0x100, 0x800));
        }

        // VA 0 is memory at PA 0, cacheable, with the cache on.
        private static Sun4cMachine MachineWithCacheOn(string model)
        {
            const int controlSpace = 2;
            const uint validAndWritable = 0xC000_0000;
            Sun4cMachine machine = new Sun4cMachine(model, new byte[256 * 1024]);
            machine.MmuChip.WriteSegmap(0, 5);
            machine.MmuChip.WritePte(0, validAndWritable);
            for (uint line = 0; line < 0x1_0000; line += 16) machine.Sparc.State.AsiWrite!(0x8000_0000u + line, controlSpace, 4, 0);
            machine.Sparc.State.AsiWrite!(0x4000_0000u, controlSpace, 1, Sun4cSystemEnable.ENA_NOTBOOT | Sun4cSystemEnable.ENA_CACHE);
            return machine;
        }

        [TestCase("ss1")]
        [TestCase("ss1+")]
        [TestCase("ss2")]
        [TestCase("ipc")]
        [TestCase("ipx")]
        [TestCase("elc")]
        [TestCase("slc")]
        public void TheMmuIsFound_AndShowsTheErrorRegistersWithoutClearingThem(string model)
        {
            Sun4cMachine machine = new Sun4cMachine(model, new byte[256 * 1024]);
            Sun4cMMU mmu = machine.MmuChip;
            mmu.WriteSegmap(0x0004_0000, 5);
            mmu.WritePte(0x0004_0000, 0xC000_0010);
            mmu.ErrorRegisters.LatchSync(Sun4cSyncErrorBits.Invalid, 0x1234_5678, isWrite: true);

            List<IMmuInspectable> found = MmuInspection.FindAll(machine.Cpu, machine.Bus);

            Assert.That(found, Has.Count.EqualTo(1));
            MmuSnapshot look = new MmuSnapshot(found[0]);
            Assert.That(look.Status[2].Value, Is.EqualTo("0x00008080 Invalid, Write"));
            Assert.That(look.Status[3].Value, Is.EqualTo("0x12345678"));
            Assert.That(look.Mappings[0].PhysicalStart, Is.EqualTo(0x0001_0000));
            Assert.That(mmu.ErrorRegisters.SyncError, Is.EqualTo(0x8080));
        }
    }
}
