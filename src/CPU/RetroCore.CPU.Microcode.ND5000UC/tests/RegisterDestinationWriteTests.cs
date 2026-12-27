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
    /// A WRITE microword whose OR destination is a REGISTER makes no memory request, so it
    /// must not translate - and must not FAULT on - the address latch it would have used.
    /// </summary>
    /// <remarks>
    /// Rung 15 of the octobus swapper ladder (ND5000UC, 2026-09-09, run696). CPU-STAT's runtime:
    /// <code>
    ///   080046DB: FC AA D0 25   w shl r1,$0x25
    /// </code>
    /// The store-back tail of the shift is two microwords: 0o3270 (SHL_NSC_1+1) forms an address
    /// with ADACT AA,EA1 - and EA1 is STALE for a register operand, it still held the swapper
    /// message address 0x8E30 from earlier microcode - then 0o3271 (SHL_NSC_1+2) carries WRITE
    /// with D,ALU,REG37. The REG37 port lands the result in r1 and the hardware makes no memory
    /// request (C,MEMOT: memory request only if the operand is a data operand). The engine
    /// suppressed the write but had already translated its address in the memory phase:
    /// logical 0x8E30 of process 1's segment 0 has no page, so it raised a page fault
    /// (DMM,STS=0x8000000F LA=0x8E30 CAP=0xC00D WR=1), and the process ended in CLTR_ERR at the
    /// next instruction. Before the segment-0 mapping fix the same phantom write hit PHYSICAL
    /// 0x8E30 - the swapper's message - without anyone noticing.
    /// <para>
    /// The bed is the segment-0 process of <see cref="MmsSegmentZeroDataMappingTests"/> with
    /// data paging on; only page 0 of segment 0 is present. EA1 is preset to 0x8E30 (page 17 of
    /// segment 0, absent) exactly as the live run had it.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class RegisterDestinationWriteTests
    {
        private const uint StaleEa1 = 0x8E30;   // the swapper message address the latch still held

        [Test]
        public void ShiftIntoRegister_WithStaleUnmappedEa1_WritesRegisterAndRaisesNoDataFault()
        {
            // w1 := $0x08000E8C ; w shl r1,$0x25 ; (unmapped end)
            // The shift count 0x25 goes through SHL_C_1 as LC = -27, so r1 becomes 0x08000E8C >> 27 = 1
            // (the segment number of the address), which is what the trace of run696 showed.
            byte[] program = { 0x0C, 0xCF, 0x08, 0x00, 0x0E, 0x8C, 0xFC, 0xAA, 0xD0, 0x25 };
            CpuND5000UC cpu = MmsSegmentZeroDataMappingTests.Build(out ArrayMicroMemory mem, program);
            cpu.Regs.Mod |= CpuND5000UC.ModPondBit;   // DMON: data paging on, segment 0 is mapped
            cpu.Regs.Ea[1] = StaleEa1;

            MmsSegmentZeroDataMappingTests.RunToEnd(cpu, 400);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(1u), "r1 = 0x08000E8C shifted right by 27");
            Assert.That(cpu.Regs.Dmm[11], Is.EqualTo(0u), "DMM,STS: no data-side MMS fault may be latched (LA=0x" + cpu.Regs.Dmm[2].ToString("X8") + ")");
            Assert.That(cpu.Regs.Access.DataMmsTrapPending, Is.EqualTo(0), "no data MMS trap pending");
            Assert.That(mem.Read(MmsSegmentZeroDataMappingTests.DataPage + (StaleEa1 & 0x7FF), 4), Is.EqualTo(0u), "nothing was stored through the stale latch");
        }
    }
}
