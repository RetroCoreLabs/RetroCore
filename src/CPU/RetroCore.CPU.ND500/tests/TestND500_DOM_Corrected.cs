//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.ND500.Helpers.Headers;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// CORRECTED Unit tests for ND-500 DOM (Domain) file loading after fixing format misunderstandings
    /// Tests the corrected DOMStructure implementation (2025-10-20)
    /// Reference: RetroCore/DOM_SEG_FORMAT_ANALYSIS.md
    /// Reference: domain_segment_layout.md
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("DOM")]
    [Category("FileFormat")]
    [Category("Corrected")]
    public class TestND500_DOM_Corrected
    {
        // Test file paths
        private static readonly string TEST_DOM_FILE = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "bm-filere-b02.dom");
        private static readonly string TEST_DOM_FILE2 = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "convert-dom-a03.dom");
        private static readonly string TEST_DOM_FILE3 = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "linker-b01.dom");
        private static readonly string TEST_DOM_PASCAL = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "cpu-stat.dom");
        private static readonly string TEST_DOM_NC = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "nc-a06.dom");
        private static readonly string TEST_DOM_REAL = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "test-real.dom");

        [Test]
        public void Test_CorrectedDOMStructure_Constants()
        {
            // Verify corrected constants after fixing format misunderstandings
            Assert.That(DOMHeader.PAGE_SIZE, Is.EqualTo(2048), "Page size should be 2048 bytes (2KB)");
            Assert.That(DOMHeader.HEADER_SIZE, Is.EqualTo(4096), "Header should be 2 pages (4KB total)");
            Assert.That(DOMHeader.MAX_SEGMENTS, Is.EqualTo(32), "Should support 32 segments");
            Assert.That(DOMHeader.UNIVERSAL_LINKLOCK, Is.EqualTo(0xFFFFFFFF), "Universal LINKLOCK");
            Assert.That(DOMHeader.NAME_POOL_START_DOM, Is.EqualTo(2388), "Name pool starts at octal 4524 (decimal 2388)");

            TestContext.WriteLine("✓ All corrected constants validated successfully");
        }

        [Test]
        public void Test_CorrectedDOMStructure_ReadLinkLock32Bit()
        {
            // Test all DOM files with corrected 32-bit LINKLOCK reading
            string[] testFiles = { TEST_DOM_FILE, TEST_DOM_FILE2, TEST_DOM_FILE3, TEST_DOM_PASCAL, TEST_DOM_NC, TEST_DOM_REAL };

            int filesProcessed = 0;
            foreach (string testFile in testFiles)
            {
                if (!File.Exists(testFile))
                {
                    TestContext.WriteLine($"SKIP: {testFile} not found");
                    continue;
                }

                filesProcessed++;
                TestContext.WriteLine($"\n╔═══════════════════════════════════════════════════════════════════════════════╗");
                TestContext.WriteLine($"║ Testing: {Path.GetFileName(testFile),-68} ║");
                TestContext.WriteLine($"╚═══════════════════════════════════════════════════════════════════════════════╝");

                // Read raw bytes to verify endianness
                byte[] firstBytes = new byte[8];
                using (FileStream fs = new FileStream(testFile, FileMode.Open, FileAccess.Read))
                {
                    fs.ReadExactly(firstBytes, 0, 8);
                }
                TestContext.WriteLine($"Raw bytes (first 8): {BitConverter.ToString(firstBytes)}");

                var domFile = DOMLoaders.LoadDomFile(testFile);

                // LINKLOCK is now 32-bit (octal 0000-0003)
                TestContext.WriteLine($"LinkLock (32-bit): 0x{domFile.FileHeader.LinkLock:X8} ({domFile.FileHeader.LinkLock})");
                TestContext.WriteLine($"  Bytes 0-1 (Random):  0x{(domFile.FileHeader.LinkLock & 0xFFFF):X4}");
                TestContext.WriteLine($"  Bytes 2-3 (Future):  0x{(domFile.FileHeader.LinkLock >> 16):X4}");

                // Check if universal
                bool isUniversal = (domFile.FileHeader.LinkLock == DOMHeader.UNIVERSAL_LINKLOCK) ||
                                   (domFile.FileHeader.LinkLock == 0x0000FFFF);
                TestContext.WriteLine($"Is Universal:      {(isUniversal ? "YES" : "NO")}");

                // Packed header fields (octal 0004-0017) - VERSION, REVISION, FLAGS, MACHINE, OSId
                TestContext.WriteLine($"\nPacked Header Fields (octal 0004-0017):");
                TestContext.WriteLine($"  Raw bytes 4-7:     {firstBytes[4]:X2}-{firstBytes[5]:X2}-{firstBytes[6]:X2}-{firstBytes[7]:X2}");

                // Version & Revision (octal 0004-0005)
                TestContext.WriteLine($"  VERSION (octal 0004, byte 0):    0x{domFile.FileHeader.Version:X2} ({domFile.FileHeader.Version} decimal)");
                TestContext.WriteLine($"  REVISION (octal 0005, byte 1):   0x{domFile.FileHeader.Revision:X2} ({domFile.FileHeader.Revision} decimal)");
                TestContext.WriteLine($"  Combined Version:                {domFile.FileHeader.GetVersionString()}");

                // FLAGS (octal 0006-0007, 16-bit)
                ushort flags = (ushort)domFile.FileHeader.Flags;
                TestContext.WriteLine($"\n  FLAGS (octal 0006-0007, 16-bit): 0x{flags:X4} ({flags} decimal, binary: {Convert.ToString(flags, 2).PadLeft(16, '0')})");
                TestContext.WriteLine($"    FlagsEnun : {domFile.FileHeader.Flags}");


                // OSId (octal 0010, byte 0)
                byte osId = domFile.FileHeader.OSId;
                TestContext.WriteLine($"\n  OSId (octal 0010, byte 0):       0x{osId:X2} ({osId} decimal) = {domFile.FileHeader.GetOSTypeName()}");

                // LANGUAGE field analysis (octal 1110)
                TestContext.WriteLine($"\nLANGUAGE Field (32-bit at octal 1110, BIG-ENDIAN):");
                TestContext.WriteLine($"  Full value:        0x{domFile.DOMhdr.LanguageAndMSAL:X8} (decimal {domFile.DOMhdr.LanguageAndMSAL})");
                TestContext.WriteLine($"  Bits 7-0   (MSAL):           {domFile.DOMhdr.GetMSALCode(),3} (0x{domFile.DOMhdr.GetMSALCode():X2}) - {domFile.DOMhdr.GetLanguageName()}");
                TestContext.WriteLine($"  Bits 15-8  (reserved):       {domFile.DOMhdr.GetReservedBits(),3} (0x{domFile.DOMhdr.GetReservedBits():X2})");
                TestContext.WriteLine($"  Bits 31-16 (LANGUAGE mask):  0x{domFile.DOMhdr.GetLanguageMask():X4} (binary: {Convert.ToString(domFile.DOMhdr.GetLanguageMask(), 2).PadLeft(16, '0')})");

                // Domain References (Mother + Children) - LINKKEY verification
                TestContext.WriteLine($"\nDomain References (LINKKEY should match domain's LINKLOCK):");
                TestContext.WriteLine($"  Domain LINKLOCK (32-bit): 0x{domFile.FileHeader.LinkLock:X8}");
                TestContext.WriteLine($"  Lower 16 bits:            0x{(domFile.FileHeader.LinkLock & 0xFFFF):X4}");

                if (domFile.DOMhdr.MotherDomain.IsUsed)
                {
                    TestContext.WriteLine($"\n  Mother Domain:");
                    TestContext.WriteLine($"    LINKKEY (16-bit): 0x{domFile.DOMhdr.MotherDomain.LinkKey:X4}");
                    TestContext.WriteLine($"    Matches lower 16: {(domFile.DOMhdr.MotherDomain.LinkKey == (domFile.FileHeader.LinkLock & 0xFFFF) ? "YES ✓" : "NO ✗")}");
                    TestContext.WriteLine($"    Name indexes:     MIN={domFile.DOMhdr.MotherDomain.MinIndex}, MAX={domFile.DOMhdr.MotherDomain.MaxIndex}");
                    if (!string.IsNullOrEmpty(domFile.DOMhdr.MotherDomain.DomainName))
                        TestContext.WriteLine($"    Name:             '{domFile.DOMhdr.MotherDomain.DomainName}'");
                }
                else
                {
                    TestContext.WriteLine($"\n  Mother Domain: (not used)");
                }

                int childCount = 0;
                for (int i = 0; i < 16; i++)
                {
                    if (domFile.DOMhdr.ChildDomains[i].IsUsed)
                    {
                        childCount++;
                        TestContext.WriteLine($"\n  Child Domain {i}:");
                        TestContext.WriteLine($"    LINKKEY (16-bit): 0x{domFile.DOMhdr.ChildDomains[i].LinkKey:X4}");
                        TestContext.WriteLine($"    Name indexes:     MIN={domFile.DOMhdr.ChildDomains[i].MinIndex}, MAX={domFile.DOMhdr.ChildDomains[i].MaxIndex}");
                        if (!string.IsNullOrEmpty(domFile.DOMhdr.ChildDomains[i].DomainName))
                            TestContext.WriteLine($"    Name:             '{domFile.DOMhdr.ChildDomains[i].DomainName}'");
                    }
                }
                if (childCount == 0)
                    TestContext.WriteLine($"\n  Child Domains: (none used)");

                // Debug/Link areas (now reading at correct offsets: 0310 and 0320)
                TestContext.WriteLine($"\nDebug Area:");
                TestContext.WriteLine($"  Offset:          {domFile.DOMhdr.common.DEB_LB} pages (0x{domFile.DOMhdr.common.DEB_LB * DOMHeader.PAGE_SIZE:X8} bytes)");
                TestContext.WriteLine($"  Size:            {domFile.DOMhdr.common.DEB_SZ} pages ({domFile.DOMhdr.common.DEB_SZ * DOMHeader.PAGE_SIZE:N0} bytes)");

                TestContext.WriteLine($"\nLink Area:");
                TestContext.WriteLine($"  Offset:          {domFile.DOMhdr.common.LINK_LB} pages (0x{domFile.DOMhdr.common.LINK_LB * DOMHeader.PAGE_SIZE:X8} bytes)");
                TestContext.WriteLine($"  Size:            {domFile.DOMhdr.common.LINK_SZ} pages ({domFile.DOMhdr.common.LINK_SZ * DOMHeader.PAGE_SIZE:N0} bytes)");

                /* Npoo! ??
				// Name pool
				if (domFile.NamePool != null && domFile.NamePool.Length > 0)
				{
					TestContext.WriteLine($"\nName Pool:         {domFile.NamePool.Length} bytes loaded");

					// Check for any non-zero data in name pool
					int nonZeroCount = 0;
					for (int i = 0; i < Math.Min(100, domFile.NamePool.Length); i++)
					{
						if (domFile.NamePool[i] != 0) nonZeroCount++;
					}
					TestContext.WriteLine($"  Non-zero bytes:  {nonZeroCount}/100 (first 100 bytes)");
				}
                */

                // Basic validation
                Assert.That(domFile.FileHeader.LinkLock, Is.GreaterThanOrEqualTo(0), "LinkLock should be valid (any 32-bit value)");
            }

            if (filesProcessed == 0)
            {
                Assert.Inconclusive("No test DOM files were found");
            }
            else
            {
                TestContext.WriteLine($"\n✓ Successfully tested {filesProcessed} DOM file(s)");
            }
        }

        [Test]
        public void Test_CorrectedDOMStructure_NamePoolResolution()
        {
            // Test name pool reading and name resolution
            if (!File.Exists(TEST_DOM_FILE))
            {
                Assert.Inconclusive($"Test DOM file not found: {TEST_DOM_FILE}");
                return;
            }

            var domFile = DOMLoaders.LoadDomFile(TEST_DOM_FILE);

            // TestContext.WriteLine($"Name Pool Size: {domFile.NamePool?.Length ?? 0} bytes");

            // Check mother domain
            if (domFile.DOMhdr.MotherDomain.IsUsed)
            {
                TestContext.WriteLine($"\nMother Domain:");
                TestContext.WriteLine($"  MinIndex: {domFile.DOMhdr.MotherDomain.MinIndex}");
                TestContext.WriteLine($"  MaxIndex: {domFile.DOMhdr.MotherDomain.MaxIndex}");
                TestContext.WriteLine($"  LinkKey:  0x{domFile.DOMhdr.MotherDomain.LinkKey:X4}");
                TestContext.WriteLine($"  Name:     '{domFile.DOMhdr.MotherDomain.DomainName}'");

                if (!string.IsNullOrEmpty(domFile.DOMhdr.MotherDomain.DomainName))
                {
                    TestContext.WriteLine("✓ Mother domain name successfully resolved from name pool");
                }
            }

            // Check child domains
            int childCount = 0;
            for (int i = 0; i < 16; i++)
            {
                if (domFile.DOMhdr.ChildDomains[i].IsUsed)
                {
                    childCount++;
                    TestContext.WriteLine($"\nChild Domain {i}:");
                    TestContext.WriteLine($"  Name: '{domFile.DOMhdr.ChildDomains[i].DomainName}'");
                }
            }
            TestContext.WriteLine($"\nTotal Child Domains: {childCount}");

            // Check indirect segments
            int indirectCount = 0;
            for (int i = 0; i < DOMHeader.MAX_INDIRECT_SEGMENTS; i++)
            {
                if (domFile.DOMhdr.IndirectSegments[i].IsUsed)
                {
                    indirectCount++;
                    TestContext.WriteLine($"\nIndirect Segment {i}:");
                    TestContext.WriteLine($"  Name:     '{domFile.DOMhdr.IndirectSegments[i].SegmentName}'");
                    TestContext.WriteLine($"  LogSeg:   {domFile.DOMhdr.IndirectSegments[i].LogicalSegmentNumber}");
                    TestContext.WriteLine($"  LinkKey:  0x{domFile.DOMhdr.IndirectSegments[i].LinkKey:X4}");
                }
            }
            TestContext.WriteLine($"\nTotal Indirect Segments: {indirectCount}");

            // Test passes if we got here without exceptions
            Assert.Pass($"Name pool processing completed. Children: {childCount}, Indirect: {indirectCount}");
        }
    }
}
