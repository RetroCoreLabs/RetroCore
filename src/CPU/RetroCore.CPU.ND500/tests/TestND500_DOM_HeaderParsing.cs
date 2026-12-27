//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: TestND500_DOM_HeaderParsing.cs
// PURPOSE: SELF-CONTAINED DOM/SEG header parsing tests - no external files.
//
// Builds synthetic 4096-byte (:DOM) headers in memory and verifies that
// DomFile / FileHeader / DOMHeader / CommonPart decode every field at the
// documented offsets. Complements TestND500_DOM_Loading.cs, which needs the
// real nc-a06.dom sample from disk.
//
// Layout references (all octal offsets from the ND Linker Manual layout as
// implemented in the parsers):
//   FileHeader:  0000 LINKLOCK(32, little-endian via BitConverter)
//                0004 Version  0005 Revision  0006 FLAGS  0007 MACHINE
//                0010 OSId     0012-0017 SubsystemKey
//   CommonPart:  0306 FREIND   0310/0314 DEBUG LB/SZ  0320/0324 LINK LB/SZ
//                0330 STADDR   0334 RESTADDR  0340 THA  0344.. trap block
//                (all BIG-endian via HelperBase.Load16/Load32)
// ============================================================================

using System;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.ND500.Helpers.Headers;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("DOM")]
    public class TestND500_DOM_HeaderParsing
    {
        // FLAGS byte (octal 0006): bit 4 = :DOM file, bit 7 = ND-500 domain/segment
        private const byte FLAGS_DOM_ND500 = 0x90; // IsDomainFile | IsND500
        private const byte FLAGS_SEG_ND500 = 0x80; // IsND500 only -> segment file
        private const byte MACHINE_ND500 = 0x01;   // TargetMachine_NorskData | type 1 (ND-500)

        /// <summary>
        /// Store a 32-bit value BIG-endian (HelperBase.Load32 order: MSB first).
        /// </summary>
        private static void PutBE32(byte[] buf, int offset, uint value)
        {
            buf[offset] = (byte)(value >> 24);
            buf[offset + 1] = (byte)(value >> 16);
            buf[offset + 2] = (byte)(value >> 8);
            buf[offset + 3] = (byte)value;
        }

        /// <summary>
        /// Build a minimal, valid synthetic :DOM header (4096 bytes).
        /// </summary>
        private static byte[] BuildDomHeader()
        {
            byte[] h = new byte[4096];

            // FileHeader part (LINKLOCK read little-endian by FileHeader)
            byte[] linkLock = BitConverter.GetBytes(0x12345678u);
            Array.Copy(linkLock, 0, h, 0, 4);
            h[4] = 4;                  // Version
            h[5] = 2;                  // Revision
            h[6] = FLAGS_DOM_ND500;    // FLAGS: :DOM + ND-500
            h[7] = MACHINE_ND500;      // MACHINE: Norsk Data / ND-500
            h[8] = 3;                  // OSId: ND-OS (SINTRAN-III) range 0-9
            for (int i = 0; i < 6; i++)
                h[10 + i] = (byte)(0xA0 + i); // SubsystemKey

            // CommonPart (big-endian fields)
            PutBE32(h, 0xD8, 0x08000010);  // Octal 0330: STADDR (start address)
            PutBE32(h, 0xDC, 0x08000020);  // Octal 0334: RESTADDR
            PutBE32(h, 0xE0, 0x08001000);  // Octal 0340: THA (trap handler)
            PutBE32(h, 0xE8, 0x00000001);  // Octal 0350: MTE1
            PutBE32(h, 0xF0, 0x00000002);  // Octal 0360: OTE1
            PutBE32(h, 0xF8, 0x00000003);  // Octal 0370: CTE1
            PutBE32(h, 0x100, 0x00000004); // Octal 0376: TEMM1

            return h;
        }

        // ─── POSITIVE: DOM header parse ───

        [Test]
        public void DomHeader_Parses_AsDomainFile()
        {
            var dom = new DomFile(BuildDomHeader());

            Assert.That(dom.FileType, Is.EqualTo(DOMFileType.DomainFile), "FLAGS bit 4 set => :DOM file");
            Assert.That(dom.DOMhdr, Is.Not.Null, "DOM header must be present");
            Assert.That(dom.SEGhdr, Is.Null, "SEG header must NOT be present for a :DOM file");
        }

        [Test]
        public void DomHeader_FileHeaderFields_Decode()
        {
            var dom = new DomFile(BuildDomHeader());
            var fh = dom.FileHeader;

            Assert.That(fh.LinkLock, Is.EqualTo(0x12345678u), "LINKLOCK at octal 0000");
            Assert.That(fh.GetVersionString(), Is.EqualTo("4.2"), "Version.Revision at octal 0004/0005");
            Assert.That(fh.Flags.HasFlag(DomainFlags.IsDomainFile), Is.True, "FLAGS bit 4");
            Assert.That(fh.Flags.HasFlag(DomainFlags.IsND500), Is.True, "FLAGS bit 7");
            Assert.That(fh.GetMachineName(), Is.EqualTo("Norsk Data"), "MACHINE bits 5-7");
            Assert.That(fh.OSId, Is.EqualTo(3), "OSId at octal 0010");
            Assert.That(fh.GetOSTypeName(), Does.Contain("SINTRAN-III"), "OSId 0-9 = ND-OS");
        }

        [Test]
        public void DomHeader_CommonPart_Decodes_BigEndian()
        {
            var dom = new DomFile(BuildDomHeader());
            var c = dom.DOMhdr.common;

            Assert.That(c.STADDR, Is.EqualTo(0x08000010u), "STADDR at octal 0330 (big-endian)");
            Assert.That(c.RESTADDR, Is.EqualTo(0x08000020u), "RESTADDR at octal 0334");
            Assert.That(c.THA, Is.EqualTo(0x08001000u), "THA at octal 0340");
            Assert.That(c.MTE1, Is.EqualTo(0x00000001u), "MTE1 at octal 0350");
            Assert.That(c.OTE1, Is.EqualTo(0x00000002u), "OTE1 at octal 0360");
            Assert.That(c.CTE1, Is.EqualTo(0x00000003u), "CTE1 at octal 0370");
            Assert.That(c.TEMM1, Is.EqualTo(0x00000004u), "TEMM1 at octal 0376");
        }

        [Test]
        public void DomHeader_EmptySegmentTable_NoSegmentsPresent()
        {
            var dom = new DomFile(BuildDomHeader());

            for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
            {
                Assert.That(dom.DOMhdr.SegmentDescriptors[i].IsPresent, Is.False,
                    $"zeroed segment table: descriptor {i} must not be present");
            }
        }

        // ─── POSITIVE: SEG header discrimination ───

        [Test]
        public void SegHeader_Parses_AsSegmentFile()
        {
            byte[] h = BuildDomHeader();
            h[6] = FLAGS_SEG_ND500; // clear bit 4 -> segment file

            var seg = new DomFile(h);

            Assert.That(seg.FileType, Is.EqualTo(DOMFileType.SegmentFile), "FLAGS bit 4 clear => :SEG file");
            Assert.That(seg.SEGhdr, Is.Not.Null, "SEG header must be present");
            Assert.That(seg.DOMhdr, Is.Null, "DOM header must NOT be present for a :SEG file");
        }

        // ─── NEGATIVE: invalid input ───

        [Test]
        public void Header_Null_Throws()
        {
            Assert.Throws<ArgumentException>(() => new DomFile(null),
                "null header must be rejected");
        }

        [Test]
        public void Header_WrongSize_Throws()
        {
            Assert.Throws<ArgumentException>(() => new DomFile(new byte[100]),
                "100-byte header must be rejected (needs 4096)");
            Assert.Throws<ArgumentException>(() => new DomFile(new byte[4095]),
                "4095-byte header must be rejected");
            Assert.Throws<ArgumentException>(() => new DomFile(new byte[8192]),
                "8192-byte header must be rejected");
        }
    }
}
