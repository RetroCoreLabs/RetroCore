//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// ENTS is RESTARTABLE: when the new frame's page is not resident, the stand-in commits
    /// nothing (B, L and the pending-call state stay), and after the page is mapped the restarted
    /// ENTS builds the frame.
    /// </summary>
    /// <remarks>
    /// B31 cause 5 (ND5000UC BUGS.md, 2026-09-27): CPU-STAT's trap handler called its heap-grow
    /// routine, whose `ents $0x30` framed at 0x08001804 on a page not yet resident. FrameWrite's
    /// TranslateData raised the page fault and landed the writes harmlessly, but the stand-in
    /// still committed B := newB and cleared PendingCallReturn; the ENTS that SINTRAN restarted
    /// after the page-in found no pending call and built nothing, the paged-in zeros served as
    /// the frame, and the routine's `ret` took the PREVB == 0 underflow arm - straight into the
    /// handler's `entt`. Bed: the one-page segment-0 mapping of
    /// <see cref="MmsSegmentZeroDataMappingTests"/>; the current frame on page 0, its SP field
    /// pointing into page 1, which is absent under the AZI (single-page) PSTE and present once
    /// the PSTE is turned into an ASI page table with two pages.
    /// </remarks>
    [TestFixture]
    public class EnterFrameRestartableUnderPagingTests
    {
        private const uint PstBase = 0x2000;
        private const uint DataPsn = 13, DataPfn = 0x50;
        private const uint TablePfn = 0x60;   // the ASI page table we page in with
        private const uint OldB = 0x100;      // current frame, page 0 of segment 0
        private const uint NewB = 0x900;      // SP field -> page 1 of segment 0
        private const uint Ret = 0x08000200;

        private static uint PhysOfNewB(uint off) => ((DataPfn + 1) << MmsUnit.PageShift) + (NewB & MmsUnit.OffsetMask) + off;

        [Test]
        public void Ents_FramePageAbsent_CommitsNothing_ThenBuildsTheFrameAfterPageIn()
        {
            byte[] program = { 0xB8, 0xCD, 0x10, 0x03 };   // ents $0x10 ; NOOP
            CpuND5000UC cpu = MmsSegmentZeroDataMappingTests.Build(out ArrayMicroMemory mem, program);
            cpu.Regs.Mod |= CpuND5000UC.ModPondBit;   // DMON: data paging on
            uint dataPage = MmsSegmentZeroDataMappingTests.DataPage;
            mem.Write(dataPage + OldB + 8, 4, NewB);   // current frame's SP field: the new frame goes to page 1
            cpu.Regs.B = OldB;
            cpu.Regs.PendingCallReturn = Ret;           // as a preceding CALL would have armed it
            cpu.Regs.PendingCallArgCount = 0;
            uint entsAt = cpu.Regs.P;

            // First attempt: page 1 absent -> the frame writes fault -> NOTHING committed.
            try { cpu.StepOneMacroInstruction(); } catch (System.InvalidOperationException) { }
            TestContext.Out.WriteLine($"attempt 1: B=0x{cpu.Regs.B:X8} L=0x{cpu.Regs.L:X8} PendingCallReturn=0x{cpu.Regs.PendingCallReturn:X8} dataFault={cpu.Regs.Access.DataMmsTrapPending} TrapP1=0x{cpu.Regs.TrapP1:X8}");
            Assert.That(cpu.Regs.Access.DataMmsTrapPending, Is.EqualTo(1u), "the frame write on the absent page must raise the data page fault");
            Assert.That(cpu.Regs.B, Is.EqualTo(OldB), "B must not move on a faulted frame build");
            Assert.That(cpu.Regs.PendingCallReturn, Is.EqualTo(Ret), "the pending call must survive for the restart");

            // Page-in: turn the data segment's PSTE into an ASI page table with pages 0 and 1.
            mem.Write((TablePfn << MmsUnit.PageShift) + 0 * MmsUnit.EntrySize, (int)MmsUnit.EntrySize, DataPfn);
            mem.Write((TablePfn << MmsUnit.PageShift) + 1 * MmsUnit.EntrySize, (int)MmsUnit.EntrySize, DataPfn + 1);
            mem.Write(PstBase + (DataPsn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, (MmsUnit.PsAsi << 30) | TablePfn);
            // The restart the trap path performs: back to the instruction's start, fault cleared.
            cpu.ClearPendingTrapForRestart();
            cpu.Regs.P = entsAt;
            cpu.Regs.Npc = entsAt;
            cpu.State.Mpc = 130;   // 0o202 NOOP: re-dispatch from a boundary

            try { cpu.StepOneMacroInstruction(); } catch (System.InvalidOperationException) { }
            TestContext.Out.WriteLine($"attempt 2: B=0x{cpu.Regs.B:X8} L=0x{cpu.Regs.L:X8} PendingCallReturn=0x{cpu.Regs.PendingCallReturn:X8} [newB+0]=0x{mem.Read(PhysOfNewB(0), 4):X8} [newB+4]=0x{mem.Read(PhysOfNewB(4), 4):X8}");
            Assert.That(cpu.Regs.B, Is.EqualTo(NewB), "the restarted ENTS builds the frame and advances B");
            Assert.That(cpu.Regs.L, Is.EqualTo(Ret), "L = the return address");
            Assert.That(mem.Read(PhysOfNewB(0), 4), Is.EqualTo(OldB), "PREVB written on the paged-in page");
            Assert.That(mem.Read(PhysOfNewB(4), 4), Is.EqualTo(Ret), "RETA written on the paged-in page");
        }
    }
}
