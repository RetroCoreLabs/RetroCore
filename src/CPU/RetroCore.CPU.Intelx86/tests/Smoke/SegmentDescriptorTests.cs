//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Smoke
{
    /// <summary>
    /// Phase C-3 (2026-05-18) — unit tests for the
    /// <see cref="SegmentDescriptor"/> 8-byte parser. Verifies
    /// Base / Limit / AccessByte / Flags extraction, G-bit page
    /// expansion, type-field interpretation (code vs data vs
    /// system, readable / writable, present), DPL, and the
    /// PackAccess / UnpackAccess shadow-cache pair.
    /// </summary>
    [TestFixture]
    public class SegmentDescriptorTests
    {
        // Reference descriptor from Intel SDM Vol 3A §3.4.5 worked example.
        // Base 0x00400000, Limit 0x0000FFFF (byte-granular), Code segment,
        // DPL 0, Present, default operand-size 32-bit.
        //   limit lo  : 0xFF 0xFF
        //   base 0..15: 0x00 0x00
        //   base 16-23: 0x40
        //   access    : 0x9A   (P=1, DPL=00, S=1, Type=1010 → code/ER/non-conforming)
        //   flags+lim : 0x40   (G=0, D=1, L=0, AVL=0; high nibble of limit = 0)
        //   base 24-31: 0x00
        private static readonly byte[] CodeSegment32 =
            new byte[] { 0xFF, 0xFF, 0x00, 0x00, 0x40, 0x9A, 0x40, 0x00 };

        // 4 GB flat data segment: base 0, limit 0xFFFFFFFF (G=1, raw=0xFFFFF).
        //   limit lo  : 0xFF 0xFF
        //   base 0-15 : 0x00 0x00
        //   base 16-23: 0x00
        //   access    : 0x92   (P=1, DPL=00, S=1, Type=0010 → data/RW/expand-up)
        //   flags+lim : 0xCF   (G=1, D/B=1, L=0, AVL=0; limit high nibble = 0xF)
        //   base 24-31: 0x00
        private static readonly byte[] FlatDataSegment =
            new byte[] { 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x92, 0xCF, 0x00 };

        // System descriptor — TSS (Type=1001 available 32-bit TSS), S=0, DPL=0.
        // Base 0x10000000, Limit 0x0067 (104 bytes — 32-bit TSS).
        private static readonly byte[] Tss32Available =
            new byte[] { 0x67, 0x00, 0x00, 0x00, 0x00, 0x89, 0x00, 0x10 };

        // Null descriptor — all zeros. Index 0 of GDT is always null.
        private static readonly byte[] NullDescriptor =
            new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

        [Test]
        public void Parse_CodeSegment32_ExtractsBaseAndLimit()
        {
            var d = SegmentDescriptor.Parse(CodeSegment32);
            Assert.That(d.Base, Is.EqualTo(0x00400000u));
            Assert.That(d.Limit, Is.EqualTo(0x0000FFFFu));
        }

        [Test]
        public void Parse_CodeSegment32_FlagsAndAccessByte()
        {
            var d = SegmentDescriptor.Parse(CodeSegment32);
            Assert.That(d.AccessByte, Is.EqualTo((byte)0x9A));
            Assert.That(d.Flags, Is.EqualTo((byte)0x4));
            Assert.That(d.Present, Is.True);
            Assert.That(d.Dpl, Is.EqualTo((byte)0));
            Assert.That(d.IsCodeOrData, Is.True);
            Assert.That(d.IsCode, Is.True);
            Assert.That(d.IsData, Is.False);
            Assert.That(d.Readable, Is.True);     // code segment, R bit set
            Assert.That(d.Granular, Is.False);    // G=0 → byte limit
            Assert.That(d.DefaultIs32Bit, Is.True);
        }

        [Test]
        public void Parse_FlatDataSegment_GranularityExpandsLimit()
        {
            var d = SegmentDescriptor.Parse(FlatDataSegment);
            Assert.That(d.Base, Is.EqualTo(0u));
            // G=1, raw limit = 0xFFFFF → effective = (0xFFFFF << 12) | 0xFFF = 0xFFFFFFFF
            Assert.That(d.Limit, Is.EqualTo(0xFFFFFFFFu));
            Assert.That(d.Granular, Is.True);
            Assert.That(d.IsData, Is.True);
            Assert.That(d.Writable, Is.True);
            Assert.That(d.DefaultIs32Bit, Is.True);
        }

        [Test]
        public void Parse_Tss32Available_SystemDescriptor()
        {
            var d = SegmentDescriptor.Parse(Tss32Available);
            Assert.That(d.Base, Is.EqualTo(0x10000000u));
            Assert.That(d.Limit, Is.EqualTo(0x67u));
            Assert.That(d.Present, Is.True);
            Assert.That(d.IsCodeOrData, Is.False, "TSS is a system descriptor (S=0)");
            Assert.That(d.IsCode, Is.False);
            Assert.That(d.IsData, Is.False);
            Assert.That(d.Type, Is.EqualTo((byte)0x9), "32-bit available TSS = type 1001");
        }

        [Test]
        public void Parse_NullDescriptor_NotPresent()
        {
            var d = SegmentDescriptor.Parse(NullDescriptor);
            Assert.That(d.Base, Is.EqualTo(0u));
            Assert.That(d.Limit, Is.EqualTo(0u));
            Assert.That(d.Present, Is.False);
        }

        [Test]
        public void Parse_RejectsShortBuffer()
        {
            byte[] shortBuf = new byte[] { 0xFF, 0xFF, 0x00, 0x00 };
            Assert.Throws<ArgumentException>(() => SegmentDescriptor.Parse(shortBuf));
        }

        [Test]
        public void Parse_OffsetOverload_ReadsExactlyEightBytes()
        {
            // 16-byte buffer with two descriptors back to back; parse the second.
            byte[] combined = new byte[16];
            Array.Copy(NullDescriptor, 0, combined, 0, 8);
            Array.Copy(CodeSegment32, 0, combined, 8, 8);
            var d = SegmentDescriptor.Parse(combined, offset: 8);
            Assert.That(d.Base, Is.EqualTo(0x00400000u));
        }

        [Test]
        public void PackAccess_ThenUnpackAccess_RoundTrips()
        {
            var d = SegmentDescriptor.Parse(CodeSegment32);
            ushort packed = d.PackAccess();
            Assert.That(packed, Is.EqualTo((ushort)((0x4 << 8) | 0x9A)));

            SegmentDescriptor.UnpackAccess(packed, out byte access, out byte flags);
            Assert.That(access, Is.EqualTo((byte)0x9A));
            Assert.That(flags, Is.EqualTo((byte)0x4));
        }

        [Test]
        public void PackAccess_DropsFlagsHighNibbleBits()
        {
            // Manual construction: Flags property only exposes low 4 bits of
            // the byte-6 high nibble; the parser already masks. Verify the
            // pack contract uses 4-bit Flags and 8-bit Access.
            var d = SegmentDescriptor.Parse(FlatDataSegment);
            ushort packed = d.PackAccess();
            // FlatData: Access=0x92, Flags=0xC (G=1, D/B=1).
            Assert.That(packed, Is.EqualTo((ushort)((0xC << 8) | 0x92)));
        }

        // Cross-reference test: an 80286-compatible descriptor (byte 6 high
        // nibble + byte 7 = 0) parses identically under 80286 and 80386
        // interpretations because our parser is format-agnostic.
        [Test]
        public void Parse_286CompatibleDescriptor_NoUpperBaseOrGranularity()
        {
            // 16-bit limit 0xFFFF, 24-bit base 0x00012000, code segment.
            byte[] desc286 = new byte[] { 0xFF, 0xFF, 0x00, 0x20, 0x01, 0x9A, 0x00, 0x00 };
            var d = SegmentDescriptor.Parse(desc286);
            Assert.That(d.Base, Is.EqualTo(0x00012000u));
            Assert.That(d.Limit, Is.EqualTo(0x0000FFFFu));
            Assert.That(d.Granular, Is.False);
            Assert.That(d.DefaultIs32Bit, Is.False, "80286 always 16-bit operand size");
        }
    }
}
