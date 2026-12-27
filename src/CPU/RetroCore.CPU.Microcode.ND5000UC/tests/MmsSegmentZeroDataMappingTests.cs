//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// A user process's LOGICAL SEGMENT 0 is a mapped data segment when data paging is on
    /// (modus POND), and physical memory only when it is off (DMOF). Rung 14 of the octobus
    /// swapper ladder (ND5000UC, 2026-09-09): CPU-STAT's stack is segment 0 -> data capability
    /// 0xC00D -> PSN 13, and its stack fill `w bmove $0xF0F0F0F0,r1.(0),r2` wrote over the
    /// mailbox at physical 0x8DB4.. because ResolveDataAddressCore returned every segment-0
    /// address untranslated; SINTRAN halted in ERRFATAL (run688/692).
    /// </summary>
    [TestFixture]
    public class MmsSegmentZeroDataMappingTests
    {
        private const int NoopEntry = 130;      // octal 000202
        private const uint PstBase = 0x2000;
        private const uint Domain = 0;

        // The process: MM,PS = 5 -> DIT page 0x30; program cap seg1 -> PSN 3 -> code page 0x40;
        // DATA cap seg0 -> 0xC00D (write permit | PSN 13) -> data page 0x50.
        private const uint Ps = 5, DitPfn = 0x30, ProgPsn = 3, ProgPfn = 0x40, DataPsn = 13, DataPfn = 0x50;
        internal const uint CodePage = ProgPfn << MmsUnit.PageShift;
        internal const uint DataPage = DataPfn << MmsUnit.PageShift;

        /// <summary>The bed's default program: w1 := $0x1234 ; w1 =: $0x00000004 ; (unmapped end).</summary>
        private static readonly byte[] DefaultProgram = { 0x0C, 0xCE, 0x12, 0x34, 0x20, 0xC4, 0x00, 0x00, 0x00, 0x04 };

        private static CpuND5000UC Build(out ArrayMicroMemory mem) => Build(out mem, DefaultProgram);

        /// <summary>
        /// The process bed, shared with other fixtures that need a mapped segment 0 (e.g.
        /// <see cref="RegisterDestinationWriteTests"/>): PS 5, program cap seg1 -> PSN 3 -> page 0x40,
        /// data cap seg0 -> 0xC00D -> PSN 13 -> a ONE-page table (only page 0 of segment 0 is
        /// present, every other page of segment 0 has a zero PTE). <paramref name="program"/> is
        /// placed at virtual seg1 offset 0x100 and must run off the end of the mapped code.
        /// </summary>
        internal static CpuND5000UC Build(out ArrayMicroMemory mem, byte[] program)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            mem = new ArrayMicroMemory(1024 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;

            uint ditBase = DitPfn << MmsUnit.PageShift;
            mem.Write(PstBase + (Ps * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, DitPfn);
            mem.Write(ditBase + (Domain * MmsUnit.PcbStride) + MmsUnit.PcbProgramCapOffset + (1u * 2u), 2, ProgPsn);
            mem.Write(PstBase + (ProgPsn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, ProgPfn);
            mem.Write(ditBase + (Domain * MmsUnit.PcbStride) + MmsUnit.PcbDataCapOffset + (0u * 2u), 2, 0x8000u | DataPsn);   // DC_WRP | psn 13
            mem.Write(PstBase + (DataPsn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, DataPfn);

            // The program at virtual seg1 offset 0x100 (the default: w1 := $0x1234 ; w1 =: $0x00000004),
            // followed by the unmapped end of the code page's mapping.
            uint code = CodePage + 0x100;
            for (uint i = 0; i < program.Length; i++) mem.Write(code + i, 1, program[i]);

            cpu.Regs.Imm[0] = PstBase >> MmsUnit.PageShift;   // MM,PSTP
            cpu.Regs.Imm[7] = Domain;                         // MM,DOM
            cpu.Regs.Imm[5] = Ps;                             // MM,PS
            cpu.Regs.P = (1u << 27) | 0x100;
            return cpu;
        }

        internal static void RunToEnd(CpuND5000UC cpu, int ticks = 80)
        {
            try
            {
                cpu.Run(ticks);
                Assert.Fail("program must terminate by fetching the unmapped end byte");
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.That(ex.Message, Does.Contain("no entry"), ex.Message);
            }
        }

        [Test]
        public void SegmentZeroStore_WithDataPagingOn_GoesThroughDataCapabilityZero()
        {
            CpuND5000UC cpu = Build(out ArrayMicroMemory mem);
            cpu.Regs.Mod |= CpuND5000UC.ModPondBit;   // DMON: data paging on
            RunToEnd(cpu);
            Assert.That(cpu.ProgramMmsEnabled, Is.True, "the first virtual fetch enables the MMS");
            Assert.That(mem.Read(DataPage + 4, 4), Is.EqualTo(0x1234u), "the store to logical 0x00000004 lands on PSN 13's page (data cap 0 = 0xC00D)");
            Assert.That(mem.Read(4, 4), Is.EqualTo(0u), "physical address 4 (the mailbox page in the live machine) must stay untouched");
        }

        [Test]
        public void SegmentZeroStore_WithDataPagingOff_IsPhysical()
        {
            CpuND5000UC cpu = Build(out ArrayMicroMemory mem);
            cpu.Regs.Mod &= ~CpuND5000UC.ModPondBit;   // DMOF: the swapper's physical-memory mode
            RunToEnd(cpu);
            Assert.That(mem.Read(4, 4), Is.EqualTo(0x1234u), "with POND clear the address is physical");
            Assert.That(mem.Read(DataPage + 4, 4), Is.EqualTo(0u), "nothing on the data page");
        }
    }
}
