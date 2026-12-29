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
    /// The microSPARC-II control space against the microSPARC-II User's Manual (Rev 1.1, July
    /// 1994), Table 30 and section 5.7.
    /// </summary>
    [TestFixture]
    public sealed class MicroSparc2ControlSpaceSpecTests
    {
        private const uint Base = 0x1000_0000u;

        [Test]
        public void Reset_IocrReadsImpl0Ver4_AndMidReads8()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(new MicroSparc2Mmu(), Base);
            cs.Reset();

            // Figure 5.17 (page 92): IMPL 0, VER 4, hardwired. Figure 5.23 (page 99): MID 0x8.
            Assert.That(Read(cs, 0x0000), Is.EqualTo(0x0400_0000u));
            Assert.That(Read(cs, 0x2000), Is.EqualTo(0x0000_0008u));
        }

        [Test]
        public void Mid_ArbitrationFieldIsSixBits_TheConstantIsReadOnly()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(new MicroSparc2Mmu(), Base);
            Write(cs, 0x2000, 0xFFFF_FFFFu);

            // SBAE[5:0] in bits 21:16; SBAE[5] (bit 21) is the SCSI / Ethernet master (page 99).
            Assert.That(Read(cs, 0x2000), Is.EqualTo(0x003F_0008u));
        }

        [Test]
        public void Iocr_KeepsRangeAndMe_Ibar_KeepsBits26To10()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(new MicroSparc2Mmu(), Base);
            Write(cs, 0x0000, 0xFFFF_FFFFu);
            Write(cs, 0x0004, 0xFFFF_FFFFu);

            Assert.That(Read(cs, 0x0000), Is.EqualTo(0x0400_001Du));
            Assert.That(Read(cs, 0x0004), Is.EqualTo(0x07FF_FC00u));
        }

        [Test]
        public void SlotConfiguration_HasNoBit2_AndFiveRegistersFrom0x1010()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(new MicroSparc2Mmu(), Base);
            Write(cs, 0x1010, 0xFFFF_FFFFu);
            Write(cs, 0x101C, 0x0000_0002u);

            // Figure 5.21 (page 96): SA30 16, BA8 1, BY 0; bit 2 is reserved.
            Assert.That(Read(cs, 0x1010), Is.EqualTo(0x0001_0003u));
            Assert.That(Read(cs, 0x101C), Is.EqualTo(0x0000_0002u));
        }

        [Test]
        public void SlotConfiguration4_HoldsOnlyBa8()
        {
            // 0x1020 is SSCR4 here (the microSPARC-I's MFSR address). Page 96: its devices are
            // non-bypass, as BY is hard-wired; SA30 is not used. The SunOS kernel reads it.
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(new MicroSparc2Mmu(), Base);
            Assert.That(Read(cs, 0x1020), Is.EqualTo(0u), "after reset");
            Write(cs, 0x1020, 0xFFFF_FFFFu);
            Assert.That(Read(cs, 0x1020), Is.EqualTo(0x2u));
        }

        [Test]
        public void TheMemoryFaultRegisters_AreAt0x1050_NotBuiltYet()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(new MicroSparc2Mmu(), Base);

            Assert.Throws<NotSupportedException>(() => Read(cs, 0x1050));
            Assert.Throws<NotSupportedException>(() => Read(cs, 0x1054));
        }

        [Test]
        public void AnAddressNotInTable30_Throws()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(new MicroSparc2Mmu(), Base);

            Assert.Throws<NotSupportedException>(() => Read(cs, 0x1008));
            Assert.Throws<NotSupportedException>(() => Write(cs, 0x1024, 0u));
        }

        [Test]
        public void TriggersAtZero_AreAccepted_ATriggerSettingThrows()
        {
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(new MicroSparc2Mmu(), Base);

            Assert.DoesNotThrow(() => Write(cs, 0x3000, 0u));
            Assert.Throws<NotSupportedException>(() => Write(cs, 0x3004, 1u));
        }

        [Test]
        public void FlushAllTlbEntries_InvalidatesOnlyIoEntries()
        {
            MicroSparc2Mmu mmu = new MicroSparc2Mmu();
            mmu.Reset();
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(mmu, Base);
            // Entry 0: a valid CPU entry. Entry 1: a valid entry with the IO bit (lower tag bit 2,
            // Figure 5.36). ASI 6 addresses: 0x300+4n upper tag, 0x100+4n lower tag (Table 41).
            Assert.That(mmu.WriteDiagnostic(0x300u, 0x0000_C008u), Is.True);
            Assert.That(mmu.WriteDiagnostic(0x100u, 0x3F8u), Is.True);
            Assert.That(mmu.WriteDiagnostic(0x304u, 0x0001_0008u), Is.True);
            Assert.That(mmu.WriteDiagnostic(0x104u, 0x004u), Is.True);

            Write(cs, 0x0014, 0u);

            Assert.That(mmu.ReadDiagnostic(0x300u, out uint cpuTag), Is.True);
            Assert.That(mmu.ReadDiagnostic(0x304u, out uint ioTag), Is.True);
            Assert.That(cpuTag & 0x8u, Is.EqualTo(0x8u), "the CPU entry stays valid");
            Assert.That(ioTag & 0x8u, Is.EqualTo(0u), "the I/O entry is flushed (page 94)");
        }

        private static uint Read(MicroSparc2ControlSpace cs, uint offset)
        {
            uint a = Base + offset;
            return (uint)((cs.ReadByte(a) << 24) | (cs.ReadByte(a + 1) << 16) | (cs.ReadByte(a + 2) << 8) | cs.ReadByte(a + 3));
        }

        private static void Write(MicroSparc2ControlSpace cs, uint offset, uint value)
        {
            uint a = Base + offset;
            cs.WriteByte(a, (byte)(value >> 24));
            cs.WriteByte(a + 1, (byte)(value >> 16));
            cs.WriteByte(a + 2, (byte)(value >> 8));
            cs.WriteByte(a + 3, (byte)value);
        }
    }
}
