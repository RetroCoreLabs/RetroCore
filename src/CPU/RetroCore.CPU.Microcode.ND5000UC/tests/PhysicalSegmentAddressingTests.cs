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
    /// RD,PHYS (memory op 12) and WR,PHYS (4) are the hardware's "physical segment address
    /// translation" (RPHS/WPHS memory references, ND-05.020.01): the address is an OFFSET within
    /// the physical segment named by the MM,PHS register (Dmm[6]), walked through the PST. The
    /// microcode keeps PHS current (NEW_PS_1 @015044 sets it to the new process segment; RPHS_1 /
    /// WPHS_1 @010671/010576 load it from I4). Until 2026-09-08 only RD,PHYS below one page was
    /// resolved, against MM,PS, and every WR,PHYS stayed flat-physical - so the swapper's WPHS
    /// writes that build a new process's DIT landed at physical 0x80.. and the process SINTRAN's
    /// `run` started had TE = 0 (ND5000UC run670, "TRAP HANDLER MISSING").
    /// </summary>
    [TestFixture]
    public class PhysicalSegmentAddressingTests
    {
        private const int NoopEntry = 130;
        private const uint PstBase = 0x2000;
        private const int RdPhys = 12, WrPhys = 4, RdPof = 9;

        private static CpuND5000UC Create(out ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            mem = new ArrayMicroMemory(4 * 1024 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.Imm[0] = PstBase >> MmsUnit.PageShift;   // MM,PSTP
            cpu.Regs.Mod = CpuND5000UC.ModPondBit | (1u << 1);  // data + program paging on
            return cpu;
        }

        [Test]
        public void RdPhys_TranslatesTheOffsetThroughThePstEntryOfMmPhs_Azi()
        {
            CpuND5000UC cpu = Create(out ArrayMicroMemory mem);
            // Physical segment 10 = one page (AZI) at page frame 0xBFA (the control's process 1: PST[10] = 0x00000BFA).
            mem.Write(PstBase + 10 * MmsUnit.EntrySize, (int)MmsUnit.EntrySize, 0xBFAu);
            cpu.Regs.Dmm[6] = 10;                                   // MM,PHS := 10 (NEW_PS_1 / RPHS_1 do this)

            uint physical = cpu.ResolveDataAddressForTest(0x96u, RdPhys, isWrite: false);
            Assert.That(physical, Is.EqualTo((0xBFAu << MmsUnit.PageShift) + 0x96u), "DIT byte +0x16 of process segment 10 sits on its page, not at flat 0x96");

            uint physicalWrite = cpu.ResolveDataAddressForTest(0xC8u, WrPhys, isWrite: true);
            Assert.That(physicalWrite, Is.EqualTo((0xBFAu << MmsUnit.PageShift) + 0xC8u), "WR,PHYS (WPHS) resolves the same way - it is how a new process's DIT gets written");
        }

        [Test]
        public void WrPhys_WalksThePageIndex_Asi()
        {
            CpuND5000UC cpu = Create(out ArrayMicroMemory mem);
            // Physical segment 7 = ASI, page table at frame 0x41; page 3 -> frame 0x77.
            mem.Write(PstBase + 7 * MmsUnit.EntrySize, (int)MmsUnit.EntrySize, (1u << 30) | 0x41u);
            mem.Write((0x41u << MmsUnit.PageShift) + 3 * MmsUnit.EntrySize, (int)MmsUnit.EntrySize, 0x77u);
            cpu.Regs.Dmm[6] = 7;

            uint physical = cpu.ResolveDataAddressForTest((3u << MmsUnit.PageShift) | 0x123u, WrPhys, isWrite: true);
            Assert.That(physical, Is.EqualTo((0x77u << MmsUnit.PageShift) | 0x123u));
        }

        [Test]
        public void RdPhys_ZeroPstEntry_RaisesPageFault()
        {
            CpuND5000UC cpu = Create(out ArrayMicroMemory mem);
            cpu.Regs.Dmm[6] = 11;                                   // PST[11] left zero: not paged in
            cpu.Regs.IduSts &= ~0xFFu;

            uint physical = cpu.ResolveDataAddressForTest(0x40u, RdPhys, isWrite: false);
            Assert.That(physical, Is.EqualTo(0u));
            Assert.That(cpu.Regs.IduSts & 0xFFu, Is.EqualTo((uint)MmsUnit.TrapPageFault), "a zero PST entry is 'no mapping exists'");
        }

        [Test]
        public void PhsZero_OrPagingOff_KeepsTheAddressPhysical()
        {
            CpuND5000UC cpu = Create(out ArrayMicroMemory mem);
            mem.Write(PstBase + 10 * MmsUnit.EntrySize, (int)MmsUnit.EntrySize, 0xBFAu);

            cpu.Regs.Dmm[6] = 0;                                    // 017736 sets PHS := 0 at init
            Assert.That(cpu.ResolveDataAddressForTest(0x2A100u, RdPhys, isWrite: false), Is.EqualTo(0x2A100u), "PHS = 0: physical");

            cpu.Regs.Dmm[6] = 10;
            cpu.Regs.Mod = 0;                                       // data paging off
            Assert.That(cpu.ResolveDataAddressForTest(0x96u, RdPhys, isWrite: false), Is.EqualTo(0x96u), "paging off: physical");

            cpu.Regs.Mod = CpuND5000UC.ModPondBit;
            Assert.That(cpu.ResolveDataAddressForTest(0x2A100u, RdPof, isWrite: false), Is.EqualTo(0x2A100u), "RD,POF is never segment-relative (CNTXTLOAD's register-block reads)");
        }
    }
}
