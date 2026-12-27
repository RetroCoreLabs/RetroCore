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
    /// A DOUBLE memory operand is read through the data capability when data paging is on:
    /// `d wconv $0x00000010,r1` with the double at LOGICAL segment-0 address 0x10 (physical
    /// DataPage+0x10) converts the mapped value, not whatever sits at physical 0x10.
    /// </summary>
    /// <remarks>
    /// B31 cause 4, third defect (ND5000UC BUGS.md, 2026-09-27): the double-AAP block read a
    /// memory operand with <c>dmem.Read(Regs.OcaEa, 4)</c> - the raw logical address. Under
    /// SINTRAN CPU-STAT's `d byconv b.0x1C,r1` ran with B = 0x08001804 (its frame in the THA area)
    /// and the raw 0x08001820 went to the RAM array: IndexOutOfRange at DCONVBY 0o2733. The
    /// bed here is the one-page segment-0 mapping of <see cref="MmsSegmentZeroDataMappingTests"/>
    /// (data cap 0 -> PSN 13 -> page 0x50), so a raw read lands on physical 0x10 (zero) and a
    /// translated read on DataPage+0x10 (1.0) - the value tells the two apart.
    /// </remarks>
    [TestFixture]
    public class DoubleMemoryOperandUnderPagingTests
    {
        [Test]
        public void Dconvw_AbsoluteMemoryDouble_ReadsThroughTheDataCapability()
        {
            // FD 60 C4 00 00 00 10 D0 : d wconv $0x00000010,r1 ; then the unmapped end of the code page.
            byte[] program = { 0xFD, 0x60, 0xC4, 0x00, 0x00, 0x00, 0x10, 0xD0 };
            CpuND5000UC cpu = MmsSegmentZeroDataMappingTests.Build(out ArrayMicroMemory mem, program);
            cpu.Regs.Mod |= CpuND5000UC.ModPondBit;   // DMON: data paging on
            ulong one = Aap.DoubleFromDouble(1.0, out _, out _);
            mem.Write(MmsSegmentZeroDataMappingTests.DataPage + 0x10, 4, (uint)(one >> 32));
            mem.Write(MmsSegmentZeroDataMappingTests.DataPage + 0x14, 4, (uint)one);
            mem.Write(0x10, 4, 0);   // physical 0x10 stays zero: a raw (untranslated) read would convert 0
            mem.Write(0x14, 4, 0);

            MmsSegmentZeroDataMappingTests.RunToEnd(cpu, 400);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(1u), "W1 must be the converted MAPPED double (1.0 -> 1), not the untranslated physical 0x10 (0)");
        }
    }
}
