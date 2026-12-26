//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The I/O TLB address flush (section 5.7.4) and the SFSR record of an SBus timeout or error
    /// acknowledge on an ASI 0x20 load (pages 84 and 86), against the microSPARC-II User's Manual
    /// (Rev 1.1, July 1994) and the SS5 boot PROM's own self-tests.
    /// </summary>
    [TestFixture]
    public sealed class MicroSparc2IoFlushAndBusFaultSpecTests
    {
        // ASI 6 addresses (Table 41): 0x000 + 4n data word, 0x100 + 4n lower tag, 0x300 + 4n upper tag.
        private const uint DiagLower = 0x100u;
        private const uint DiagUpper = 0x300u;
        // Upper tag V (Figure 5.35) and lower tag IO (Figure 5.36).
        private const uint UpperValid = 0x8u;
        // The lower tag the SS5 PROM writes for its I/O entries: UR, UW, SR, SW and IO.
        private const uint IoLowerTag = 0x1B4u;
        private const uint CpuLowerTag = 0x1B0u;

        [Test]
        public void AddressFlush_ClearsVOnlyInTheIoEntryOfThatPage_AndKeepsItsTag()
        {
            MicroSparc2Mmu mmu = NewMmu();
            // The SS5 PROM's pattern (ss5.bin 0x70005CFC): entry n is tagged VA (n + 1) << 12, level 0.
            for (uint n = 0; n < 4; n++)
            {
                Assert.That(mmu.WriteDiagnostic(DiagUpper + 4 * n, ((n + 1) << 12) | UpperValid), Is.True);
                Assert.That(mmu.WriteDiagnostic(DiagLower + 4 * n, IoLowerTag), Is.True);
            }

            mmu.FlushIoEntry(0x0000_3000u);

            for (uint n = 0; n < 4; n++)
            {
                Assert.That(mmu.ReadDiagnostic(DiagUpper + 4 * n, out uint upper), Is.True);
                uint expected = ((n + 1) << 12) | (n == 2 ? 0u : UpperValid);
                Assert.That(upper, Is.EqualTo(expected), $"entry {n}");
            }
        }

        [Test]
        public void AddressFlush_LeavesACpuEntryForTheSamePageAlone()
        {
            MicroSparc2Mmu mmu = NewMmu();
            Assert.That(mmu.WriteDiagnostic(DiagUpper, 0x0000_3000u | UpperValid), Is.True);
            Assert.That(mmu.WriteDiagnostic(DiagLower, CpuLowerTag), Is.True);

            mmu.FlushIoEntry(0x0000_3000u);

            Assert.That(mmu.ReadDiagnostic(DiagUpper, out uint upper), Is.True);
            Assert.That(upper & UpperValid, Is.EqualTo(UpperValid), "the IO bit is clear: not an IOPTE entry");
        }

        [Test]
        public void AddressFlush_MeetingAnIoEntryWithAnotherLevelCode_Throws()
        {
            MicroSparc2Mmu mmu = NewMmu();
            Assert.That(mmu.WriteDiagnostic(DiagUpper, 0x0000_3000u | UpperValid | 1u), Is.True);
            Assert.That(mmu.WriteDiagnostic(DiagLower, IoLowerTag), Is.True);

            Assert.Throws<NotSupportedException>(() => mmu.FlushIoEntry(0x0000_3000u));
        }

        [Test]
        public void BypassLoadTimeout_RecordsTheSfsrThePromExpects()
        {
            MicroSparc2Mmu mmu = NewMmu();

            mmu.NoteBypassAccess(0x7CC0_0000u, isWrite: false);
            mmu.RecordBusError(timeout: true);

            // ss5.bin 0x700063C8: SFSR with L (9:8) and AT (7:5) masked off is 0x816 (TO, FT 5,
            // FAV), and the SFAR holds the address. Reading the SFSR at 0x03 clears it.
            Assert.That(mmu.ReadRegister(0x0400u), Is.EqualTo(0x7CC0_0000u));
            Assert.That(mmu.ReadRegister(0x0300u) & ~0x3E0u, Is.EqualTo(0x816u));
            Assert.That(mmu.ReadRegister(0x0300u), Is.EqualTo(0u));
        }

        [Test]
        public void BypassLoadErrorAcknowledge_RecordsBe()
        {
            MicroSparc2Mmu mmu = NewMmu();

            mmu.NoteBypassAccess(0x7140_0300u, isWrite: false);
            mmu.RecordBusError(timeout: false);

            // ss5.bin 0x700062A8: 0x416 (BE, FT 5, FAV).
            Assert.That(mmu.ReadRegister(0x0400u), Is.EqualTo(0x7140_0300u));
            Assert.That(mmu.ReadRegister(0x0300u) & ~0x3E0u, Is.EqualTo(0x416u));
        }

        private static MicroSparc2Mmu NewMmu()
        {
            MicroSparc2Mmu mmu = new MicroSparc2Mmu
            {
                PhysicalReadUInt32 = _ => 0u,
                PhysicalWriteUInt32 = (_, _) => { },
                ClockRead = () => 0,
            };
            mmu.Reset();
            return mmu;
        }
    }
}
