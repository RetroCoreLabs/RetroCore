//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-3 Architecture Manual, Revision 2.0 Preliminary, May 1985, section 4.6: the page map entry and its types
//   SunOS 4.1.3 sun3/pte.h (names of the page types) and sun3/mmu.h (PMGRP_INVALID)
//

using NUnit.Framework;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The page types and the start state of the Sun-3 MMU.
    /// </summary>
    [TestFixture]
    public class Sun3MMUPageTypeTests
    {
        private const int SupervisorData = 5;
        private const uint ValidWritable = 0xC000_0000;

        [TestCase(0u, Sun3MemorySpace.OBMEM)]
        [TestCase(1u, Sun3MemorySpace.OBIO)]
        [TestCase(2u, Sun3MemorySpace.VME_D16)]
        [TestCase(3u, Sun3MemorySpace.VME_D32)]
        public void PageType_IsBits27And26(uint type, Sun3MemorySpace expected)
        {
            Sun3MMU mmu = new Sun3MMU();
            mmu.WriteSegmap(0, 1);
            mmu.WritePte(0x2000, ValidWritable | (type << 26) | 0x1234);
            bool mapped = mmu.Translate(0x2468, AccessKind.Read, SupervisorData, out uint physical, out int space, out _);
            Assert.That(mapped, Is.True);
            Assert.That((Sun3MemorySpace)space, Is.EqualTo(expected));
            Assert.That(physical, Is.EqualTo((0x1234u << 13) | 0x468));
        }

        [Test]
        public void AfterReset_EverySegmentIsInvalid()
        {
            Sun3MMU mmu = new Sun3MMU();
            for (int context = 0; context < 8; context++)
            {
                mmu.Context = (byte)context;
                for (uint segment = 0; segment < 2048; segment++)
                {
                    uint address = segment << 17;
                    if (mmu.ReadSegmap(address) != 255) Assert.Fail($"context {context}, segment {segment}");
                    if (mmu.ReadPte(address) != 0) Assert.Fail($"page map, segment {segment}");
                }
            }

            bool mapped = mmu.Translate(0, AccessKind.Read, SupervisorData, out _, out _, out TranslationFault fault);
            Assert.That(mapped, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
        }
    }
}
