//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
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
        /// The debugger's write to a page with no chip behind it is lost: no exception, no error and no interrupt,
        /// whatever instruction ran last.
        /// </summary>
        [Test]
        public void ADebuggerWrite_NobodyAnswers_IsLost(
            [Values("ss1", "ss1+", "ss2", "ipc", "ipx", "elc", "slc")] string model, [Values] bool afterAStore)
        {
            const uint nop = 0x0100_0000, storeByte = 0xC028_0000, nothingThere = 0xC000_0000 | (1u << 26) | 0x1000;   // type 1, OBIO
            Sun4cMachine machine = new Sun4cMachine(model, PromOf(nop));
            machine.MmuChip.WriteSegmap(0, 5);
            machine.MmuChip.WritePte(0x2000, nothingThere);
            machine.Run(3);
            if (afterAStore) machine.Sparc.State.IR = storeByte;

            Assert.DoesNotThrow(() => machine.Sparc.WriteByteForDebugger(0x2001, 0xAB));

            Assert.That(machine.MmuChip.ErrorRegisters.AsyncError, Is.Zero);
            Assert.That(machine.Sparc.PendingInterruptLevel, Is.Zero);
        }

        /// <summary>
        /// The debugger writes into a word whose parity was made wrong in 33-bit SIMM mode, whatever ran last. What a
        /// byte store does to that parity is not known; the debugger's write is no store and leaves it alone.
        /// </summary>
        [TestCase("ss2")]
        [TestCase("ipx")]
        public void ADebuggerWrite_IntoAWordWithWrongParity_LeavesTheParity(string model)
        {
            const uint nop = 0x0100_0000;
            Sun4cMachine machine = new Sun4cMachine(model, PromOf(nop));
            machine.MmuChip.WriteSegmap(0, 5);
            machine.MmuChip.WritePte(0x2000, 0xC000_0000 | 2);
            machine.Run(3);
            machine.ParityRegister.WriteByte(machine.ParityRegister.StartAddress + 7, Sun4cParityRegister.MER_SIMM33);
            machine.ParityRegister.WriteByte(machine.ParityRegister.StartAddress + 3, Sun4cParityRegister.PAR_TEST);

            Assert.DoesNotThrow(() => machine.Sparc.WriteByteForDebugger(0x2001, 0xAB));

            Assert.That(machine.Sparc.ReadByteForDebugger(0x2001), Is.EqualTo(0xAB));
        }

        private static byte[] PromOf(uint instruction)
        {
            byte[] prom = new byte[256 * 1024];
            for (int i = 0; i < prom.Length; i += 4) BinaryPrimitives.WriteUInt32BigEndian(prom.AsSpan(i), instruction);
            return prom;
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
