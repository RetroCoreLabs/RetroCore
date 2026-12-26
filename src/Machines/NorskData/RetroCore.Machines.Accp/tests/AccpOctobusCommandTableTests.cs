//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// Holds the carved octobus command table against the firmware it was carved from.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// The command table in
    /// <c>NDInsight\SINTRAN\ND5000\ACCP-OCTOBUS-COMMAND-TABLE-2026-08-02.md</c> is a document, and
    /// documents drift. These tests re-extract the dispatcher from the installed EPROM image (<see cref="AccpTestRoms.Octo"/>) at
    /// run time and compare it against the table, so a drift fails a build instead of misleading a
    /// reader.
    /// <para><b>What the firmware dispatcher looks like</b></para>
    /// The octobus command dispatcher is a linear compare chain, not a jump table - the ordinary
    /// PLANC CASE shape. Each arm is <c>cmpi.b #imm,D0</c> followed by a <c>bne</c>, i.e. the byte
    /// pattern <c>0C 00 00 imm</c> then <c>66</c>. There are exactly 46 of them.
    /// <para><b>Do not "fix" a failure here by editing the expectations.</b></para>
    /// If the extraction stops matching, either the shipped ROM changed - in which case the whole
    /// carve needs revisiting - or the pattern assumption is wrong. Both are real findings.
    /// </remarks>
    [TestFixture]
    public sealed class AccpOctobusCommandTableTests
    {
        /// <summary>First byte of the dispatcher chain search window.</summary>
        private const int DispatcherStart = 0x4D00;

        /// <summary>One past the last byte of the dispatcher chain search window.</summary>
        private const int DispatcherEnd = 0x6800;

        /// <summary>
        /// The carved table: command code paired with the address of its dispatcher arm.
        /// </summary>
        /// <remarks>
        /// Every entry was read out of the image; see the reference document for the evidence
        /// behind each command NAME. This test only asserts code-to-address, which is the part
        /// the firmware can confirm by itself.
        /// </remarks>
        private static readonly int[,] CarvedArms =
        {
            { 0x0D, 0x583A }, { 0x0E, 0x57E8 }, { 0x0F, 0x5736 }, { 0x10, 0x6562 },
            { 0x11, 0x5980 }, { 0x12, 0x59B6 }, { 0x13, 0x4D50 }, { 0x14, 0x4EDC },
            { 0x15, 0x4FC0 }, { 0x16, 0x519C }, { 0x17, 0x56BC }, { 0x18, 0x58A4 },
            { 0x1B, 0x65B6 }, { 0x1C, 0x562E }, { 0x1D, 0x568C }, { 0x1E, 0x6438 },
            { 0x1F, 0x56EA }, { 0x20, 0x5A46 }, { 0x21, 0x5AB0 }, { 0x22, 0x5B38 },
            { 0x23, 0x5BC8 }, { 0x24, 0x5CC0 }, { 0x25, 0x5D56 }, { 0x26, 0x5E64 },
            { 0x27, 0x5ECE }, { 0x28, 0x5FD6 }, { 0x29, 0x6016 }, { 0x2A, 0x608C },
            { 0x2B, 0x60F6 }, { 0x2C, 0x6178 }, { 0x2D, 0x6326 }, { 0x30, 0x6616 },
            { 0x31, 0x6504 }, { 0x32, 0x6534 }, { 0x33, 0x5C44 }, { 0x34, 0x5F38 },
            { 0x35, 0x5DC0 }, { 0x36, 0x558A }, { 0x37, 0x6390 }, { 0x38, 0x63B8 },
            { 0x39, 0x6408 }, { 0x3A, 0x61F4 }, { 0x3B, 0x547E }, { 0x3C, 0x52C6 },
            { 0x3D, 0x6644 }, { 0x3E, 0x66B6 },
        };

        /// <summary>
        /// Codes inside the dispatcher's range that have NO arm.
        /// </summary>
        /// <remarks>
        /// These four are genuinely absent, not merely unnamed. SINTRAN has no <c>CM*</c> symbol
        /// for any of them either - four for four - which is part of why the arm code space and
        /// the <c>CM*</c> code space are known to be the same numbering.
        /// </remarks>
        private static readonly byte[] KnownHoles = { 0x19, 0x1A, 0x2E, 0x2F };

        /// <summary>
        /// Extracts every dispatcher arm from the shipped ROM.
        /// </summary>
        /// <param name="codes">Receives the command code of each arm found, in address order.</param>
        /// <param name="addresses">Receives the address of each arm found, in address order.</param>
        /// <returns>
        /// The number of arms found.
        /// </returns>
        private static int ExtractArms(byte[] codes, int[] addresses)
        {
            byte[] rom = AccpTestRoms.Octo;
            int found = 0;
            for (int addr = DispatcherStart; addr < DispatcherEnd; addr++)
            {
                // cmpi.b #imm,D0  =  0C 00 00 imm , followed by a bne opcode 66.
                if (rom[addr] != 0x0C) continue;
                if (rom[addr + 1] != 0x00) continue;
                if (rom[addr + 2] != 0x00) continue;
                if (rom[addr + 4] != 0x66) continue;

                if (found < codes.Length)
                {
                    codes[found] = rom[addr + 3];
                    addresses[found] = addr;
                }
                found++;
            }
            return found;
        }

        /// <summary>
        /// The firmware must contain exactly the 46 arms the carve recorded, at the recorded
        /// addresses.
        /// </summary>
        [Test]
        public void ShippedRom_ContainsExactlyTheCarvedDispatcherArms()
        {
            byte[] codes = new byte[128];
            int[] addresses = new int[128];
            int found = ExtractArms(codes, addresses);

            Assert.That(found, Is.EqualTo(CarvedArms.GetLength(0)),
                "the dispatcher arm count changed - the carve was done against 46 arms");

            // Every carved (code, address) pair must be present in the extraction.
            for (int i = 0; i < CarvedArms.GetLength(0); i++)
            {
                int wantCode = CarvedArms[i, 0];
                int wantAddr = CarvedArms[i, 1];

                bool matched = false;
                for (int j = 0; j < found; j++)
                {
                    if (codes[j] == wantCode && addresses[j] == wantAddr)
                    {
                        matched = true;
                        break;
                    }
                }

                Assert.That(matched, Is.True,
                    $"command 0x{wantCode:X2} is carved at 0x{wantAddr:X4} but the ROM does not "
                    + "have an arm there - the table and the firmware disagree");
            }
        }

        /// <summary>
        /// Command codes are unique - no code is dispatched by two arms.
        /// </summary>
        /// <remarks>
        /// Worth asserting separately: a duplicated code would make the second arm dead code, and
        /// the linear compare chain would silently prefer whichever came first.
        /// </remarks>
        [Test]
        public void DispatcherArms_HaveNoDuplicateCommandCodes()
        {
            byte[] codes = new byte[128];
            int[] addresses = new int[128];
            int found = ExtractArms(codes, addresses);

            for (int i = 0; i < found; i++)
            {
                for (int j = i + 1; j < found; j++)
                {
                    Assert.That(codes[i], Is.Not.EqualTo(codes[j]),
                        $"command 0x{codes[i]:X2} has arms at both 0x{addresses[i]:X4} and "
                        + $"0x{addresses[j]:X4}; the second is unreachable");
                }
            }
        }

        /// <summary>
        /// The four known holes really are absent from the firmware.
        /// </summary>
        /// <remarks>
        /// This is the falsifiable half of "codes run 0x0D-0x3E with four holes". Asserting the
        /// arms exist proves what is there; this proves what is not.
        /// </remarks>
        [Test]
        public void KnownHoles_HaveNoDispatcherArm()
        {
            byte[] codes = new byte[128];
            int[] addresses = new int[128];
            int found = ExtractArms(codes, addresses);

            for (int h = 0; h < KnownHoles.Length; h++)
            {
                for (int j = 0; j < found; j++)
                {
                    Assert.That(codes[j], Is.Not.EqualTo(KnownHoles[h]),
                        $"code 0x{KnownHoles[h]:X2} is recorded as having NO arm, but one exists "
                        + $"at 0x{addresses[j]:X4}");
                }
            }
        }

        /// <summary>
        /// ACON command <c>0x08</c> is issued by the firmware even though ND-05.020.01 table 9
        /// does not list it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Table 9 lists 0,1,2,5,6,7,9,A,C,D,F,10,11,13,14,15,16,17,18,1A. There is no 0x08.
        /// The firmware issues it at three sites, one of which is inside the <b>ENKICK</b> arm,
        /// while <b>DISKICK</b> issues 0x07 = MASKAIBF. A kick arrives as an AIB-flag interrupt,
        /// so enabling kicks means unmasking it: <b>0x08 is the unmask counterpart of MASKAIBF</b>.
        /// </para>
        /// <para>
        /// This test exists so that an ACON decoder written from the manual alone cannot quietly
        /// reject a command the real card issues on every ENABLE KICK.
        /// </para>
        /// </remarks>
        [Test]
        public void AconCommand08_IsIssuedByTheFirmware_ThoughUndocumented()
        {
            byte[] rom = AccpTestRoms.Octo;

            // move.w #0x0008,(0x00220000).l  =  33 FC 00 08 00 22 00 00
            int sites = 0;
            int firstSite = -1;
            for (int addr = 0; addr < rom.Length - 8; addr++)
            {
                if (rom[addr] != 0x33 || rom[addr + 1] != 0xFC) continue;
                if (rom[addr + 2] != 0x00 || rom[addr + 3] != 0x08) continue;
                if (rom[addr + 4] != 0x00 || rom[addr + 5] != 0x22) continue;
                if (rom[addr + 6] != 0x00 || rom[addr + 7] != 0x00) continue;

                sites++;
                if (firstSite < 0) firstSite = addr;
            }

            Assert.That(sites, Is.EqualTo(3),
                "expected exactly three ACON 0x08 sites (0x6512 in ENKICK, 0x6888, 0x100EC)");
            Assert.That(firstSite, Is.EqualTo(0x6512),
                "the first ACON 0x08 site should be inside the ENKICK arm at 0x6504-0x6534");
        }

        /// <summary>
        /// The ENKICK / DISKICK pair really is a mask/unmask pair on the same interrupt.
        /// </summary>
        /// <remarks>
        /// ENKICK issues the undocumented 0x08; DISKICK issues 0x07 = MASKAIBF. Asserting both
        /// together is what makes the "0x08 is the unmask" reading falsifiable rather than a
        /// plausible story about one orphan constant.
        /// </remarks>
        [Test]
        public void DisKick_IssuesMaskAibf_MakingTheEnKickPairSymmetric()
        {
            byte[] rom = AccpTestRoms.Octo;

            // move.w #0x0007,(0x00220000).l at 0x6540, inside the DISKICK arm (0x6534-0x6562).
            const int DisKickMaskSite = 0x6540;
            Assert.That(rom[DisKickMaskSite + 0], Is.EqualTo((byte)0x33));
            Assert.That(rom[DisKickMaskSite + 1], Is.EqualTo((byte)0xFC));
            Assert.That(rom[DisKickMaskSite + 3], Is.EqualTo((byte)0x07),
                "DISKICK must issue ACON 0x07 = MASKAIBF");
            Assert.That(rom[DisKickMaskSite + 5], Is.EqualTo((byte)0x22),
                "and it must be writing the ACON port at 0x00220000");
        }
    }
}
