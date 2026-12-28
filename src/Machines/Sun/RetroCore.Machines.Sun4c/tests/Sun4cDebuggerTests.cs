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

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// The Sun-4c machines as the debugger sees them: every model shows its MMU.
    /// </summary>
    [TestFixture]
    public class Sun4cDebuggerTests
    {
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
