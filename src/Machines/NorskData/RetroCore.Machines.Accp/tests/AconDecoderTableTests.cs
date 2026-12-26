//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Accp.Rom;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// Pins the meaning of the ACCP command port at <c>0x00220000</c>: it is the ACON decoder of
    /// ND-05.020.01 page 113, table 9, and every word the firmware writes to it decodes as one.
    /// </summary>
    /// <remarks>
    /// <para><b>What this settles</b></para>
    /// The command words were named from their POSITION in the routines that issue them -
    /// "CommandPerform", "CommandAddressLatch", "ClockA"/"ClockB". Those names are guesses, and
    /// two of them are wrong in a way that matters. The manual supplies the real key:
    /// <code>
    ///   bit 15  AEDRL   enable MPC(31-0) to DB(31-0)
    ///   bit 14  EAOB    enable AOB(15-0) to DB(15-0)
    ///   bit 13  MODE    force MODE of the SSRs (MIR/MISR, APR/ASR) to 1
    ///   bit 12  ASDI    force serial data input of the SSRs to 1
    ///   bits 11..5      UNUSED
    ///   bits 4..0       the command code
    /// </code>
    /// Applied to the shipped ROM that key answers the open question of what <c>0x0006</c> is:
    /// ACON command <c>6h</c>, <b>WCS - "write control store"</b>. It is the ONLY write-control-
    /// store strobe in the whole firmware, and it is issued at exactly two sites.
    ///
    /// <para><b>Why the unused field is the load-bearing assertion</b></para>
    /// Any 16-bit value can be forced to "decode" if you are willing to read its bits freely. The
    /// check that can FAIL is bits 11..5: the ACON encoding does not use them, so if this port
    /// were something else, some literal would almost certainly have a bit set there. None does -
    /// across every literal in the image. That is what makes the identification falsifiable rather
    /// than a story that fits.
    ///
    /// <para><b>Both encodings, and why that is not a detail</b></para>
    /// The firmware writes this port two ways: <c>MOVE.W #imm,(0x00220000).L</c> (<c>33FC</c>) and
    /// <c>MOVE.W #imm,(A0)</c> with <c>A0</c> pre-loaded at <c>0x76F2</c>. A sweep for only the
    /// first misses the address phase entirely. Worse, a sweep using the WRONG opcode for the
    /// second returns a confident EMPTY SET: MOVE.W immediate to register-indirect is
    /// <c>0x30BC</c> with the register in bits 11..9, NOT <c>0x30FC</c>, and searching for
    /// <c>30FC</c> finds nothing at all while looking exactly like proof that no such site exists.
    /// </remarks>
    [TestFixture]
    public sealed class AconDecoderTableTests
    {
        /// <summary>
        /// The ACCP command port - the ACON decoder's address.
        /// </summary>
        private const uint AconPort = 0x00220000;

        /// <summary>
        /// ACON command code 6h: write control store.
        /// </summary>
        public const int AconWcs = 0x06;

        /// <summary>
        /// ACON command code 10h: DCLK to the MISR (the microinstruction shift register).
        /// </summary>
        public const int AconMdclk = 0x10;

        /// <summary>
        /// ACON command code Fh: DCLK to the ASR (the AOB shift register).
        /// </summary>
        public const int AconAdclk = 0x0F;

        /// <summary>
        /// ND-05.020.01 table 9, verbatim. A code absent from here is NOT an ACON command.
        /// </summary>
        private static readonly Dictionary<int, string> Table9 = new Dictionary<int, string>
        {
            { 0x00, "DUMMY" },      { 0x01, "TRIG" },      { 0x02, "CLRALIVE" },
            { 0x05, "RAIBF" },      { 0x06, "WCS" },       { 0x07, "MASKAIBF" },
            { 0x09, "CAIB" },       { 0x0A, "ALWAD" },     { 0x0C, "ADWRQ" },
            { 0x0D, "ADRRQ" },      { 0x0F, "ADCLK" },     { 0x10, "MDCLK" },
            { 0x11, "CAPR" },       { 0x13, "CAPRAIB" },   { 0x14, "SHIFT" },
            { 0x15, "ARMA" },       { 0x16, "ARIA" },      { 0x17, "ARMI" },
            { 0x18, "AMIRCK" },     { 0x1A, "ARAL" },
        };

        /// <summary>
        /// The one code the firmware issues that table 9 does not list.
        /// </summary>
        /// <remarks>
        /// Already on record: <c>0x08</c> is what ENKICK issues, the unmask counterpart of
        /// MASKAIBF. See <see cref="AccpOctobusCommandTableTests"/>. It is allowed here BY NAME so
        /// that a second undocumented code cannot slip through under the same excuse.
        /// </remarks>
        private const int UndocumentedEnKick = 0x08;

        /// <summary>
        /// One immediate written to the ACON port.
        /// </summary>
        /// <param name="Address">
        /// ROM offset of the instruction.
        /// </param>
        /// <param name="Word">
        /// The 16-bit value written.
        /// </param>
        /// <param name="ViaRegister">
        /// True when written through <c>(A0)</c> rather than through the absolute address.
        /// </param>
        private readonly record struct AconWrite(int Address, ushort Word, bool ViaRegister);

        /// <summary>
        /// Sweeps the shipped ROM for every immediate written to the ACON port, both encodings.
        /// </summary>
        /// <returns>
        /// The sites, in ROM order.
        /// </returns>
        private static List<AconWrite> SweepAconWrites()
        {
            byte[] rom = AccpRom.Octo;
            List<AconWrite> found = new List<AconWrite>();

            for (int a = 0; a + 8 <= rom.Length; a++)
            {
                // MOVE.W #imm,(0x00220000).L  ->  33 FC <imm16> <abs32>
                if (rom[a] == 0x33 && rom[a + 1] == 0xFC)
                {
                    uint dst = (uint)((rom[a + 4] << 24) | (rom[a + 5] << 16)
                                    | (rom[a + 6] << 8) | rom[a + 7]);
                    if (dst == AconPort)
                    {
                        ushort imm = (ushort)((rom[a + 2] << 8) | rom[a + 3]);
                        found.Add(new AconWrite(a, imm, false));
                    }
                }

                // MOVE.W #imm,(A0)  ->  30 BC <imm16>. Only the A0 form counts: A0 is loaded with
                // the port at 0x76F2, while another address register could point anywhere.
                if (rom[a] == 0x30 && rom[a + 1] == 0xBC)
                {
                    ushort imm = (ushort)((rom[a + 2] << 8) | rom[a + 3]);
                    found.Add(new AconWrite(a, imm, true));
                }
            }

            found.Sort((x, y) => x.Address.CompareTo(y.Address));
            return found;
        }

        /// <summary>
        /// The port is the ACON decoder: every literal fits table 9 encoding.
        /// </summary>
        /// <remarks>
        /// Two assertions, and the FIRST is the one that could have failed. Bits 11..5 are unused
        /// in the ACON encoding, so a single literal with a bit set there would refute the whole
        /// identification. The second assertion - the command code being a table 9 entry - is
        /// weaker on its own, because the code field is only 5 bits and table 9 covers 20 of the
        /// 32 possible values.
        /// </remarks>
        [Test]
        public void EveryCommandLiteral_DecodesAsAnAconCommand()
        {
            List<AconWrite> writes = SweepAconWrites();

            Assert.That(writes.Count, Is.GreaterThan(50),
                "the sweep found almost nothing - the encodings above are wrong, not the firmware");

            Assert.Multiple(() =>
            {
                for (int i = 0; i < writes.Count; i++)
                {
                    ushort w = writes[i].Word;
                    int unused = (w >> 5) & 0x7F;
                    int cmd = w & 0x1F;

                    Assert.That(unused, Is.Zero,
                        $"0x{w:X4} at ROM 0x{writes[i].Address:X5} sets a bit in the UNUSED field "
                        + "11..5 of the ACON encoding - this port is then not the ACON decoder");

                    Assert.That(Table9.ContainsKey(cmd) || cmd == UndocumentedEnKick, Is.True,
                        $"0x{w:X4} at ROM 0x{writes[i].Address:X5} carries command code 0x{cmd:X2}, "
                        + "which is neither in ND-05.020.01 table 9 nor the known ENKICK 0x08");
                }
            });
        }

        /// <summary>
        /// <c>0x0006</c> is WCS, and it is the only write-control-store strobe in the firmware.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This replaces the retracted reading that <c>0x0006</c> is "a second perform". Two sites,
        /// both the middle word of the same three-word group:
        /// <code>
        ///   0x73CA / 0x73D2 / 0x73DA     routine B - no data shifted
        ///   0x7400 / 0x7408 / 0x7410     the routine entered at 0x73EE
        ///     0x3010  MODE+ASDI+MDCLK
        ///     0x0006  WCS - write control store
        ///     0x0010  MDCLK
        /// </code>
        /// </para>
        /// <para>
        /// <b>Knowing the name does not license the retracted change.</b> Modelling <c>0x0006</c>
        /// as a per-microword commit was measured on 2026-08-30 and made the addressed-write test
        /// go from 8 writes (correct) to 20,972 (the first one misaligned). What WCS commits
        /// depends on what the MISR holds at that instant, and the serial shift is deliberately
        /// not simulated bit by bit. Settle the shift model first.
        /// </para>
        /// </remarks>
        [Test]
        public void WriteControlStore_IsCommand06_AndIssuedAtExactlyTwoSites()
        {
            List<AconWrite> writes = SweepAconWrites();
            List<int> wcsSites = new List<int>();
            for (int i = 0; i < writes.Count; i++)
            {
                if ((writes[i].Word & 0x1F) == AconWcs)
                {
                    wcsSites.Add(writes[i].Address);
                }
            }

            Assert.That(wcsSites, Is.EqualTo(new List<int> { 0x73D2, 0x7408 }),
                "WCS (ACON 6h) must be issued at exactly the two carved sites - if this moves, the "
                + "control-store write path changed and every conclusion about it needs re-reading");
        }

        /// <summary>
        /// <c>0x0010</c> and <c>0x000F</c> are two DIFFERENT clocks, not two phases of one.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>Nd5000ControlStoreLink</c> calls them <c>ClockA</c> and <c>ClockB</c> and models the
        /// shift DIRECTION as the order they are issued in. Table 9 says otherwise: <c>0x10</c> is
        /// MDCLK, the clock to the MISR (the microinstruction serial register), and <c>0x0F</c> is
        /// ADCLK, the clock to the ASR (the AOB serial register). They drive SEPARATE shift
        /// registers.
        /// </para>
        /// <para>
        /// The observed order still reproduces the firmware behaviour, so the existing model is
        /// not wrong in its outputs - but its premise is, and that will matter the moment anything
        /// asks what a shift actually moved. Recorded here rather than left to be rediscovered.
        /// </para>
        /// </remarks>
        [Test]
        public void TheTwoClocks_DriveDifferentShiftRegisters()
        {
            Assert.Multiple(() =>
            {
                Assert.That(Table9[AconMdclk], Is.EqualTo("MDCLK"),
                    "0x10 clocks the MISR");
                Assert.That(Table9[AconAdclk], Is.EqualTo("ADCLK"),
                    "0x0F clocks the ASR");
                Assert.That(AconMdclk, Is.Not.EqualTo(AconAdclk),
                    "they are different commands to different registers, not a two-phase pair");
            });
        }

        /// <summary>
        /// The address phase writes the port through <c>(A0)</c>, so an absolute-only sweep misses it.
        /// </summary>
        /// <remarks>
        /// The earlier census counted 52 sites, all <c>33FC</c>. The address-phase routine at
        /// <c>0x76E6</c> loads <c>A0</c> with the port and then issues <c>0x3010</c> at
        /// <c>0x7714</c> and <c>0x0015</c> (ARMA, reclock MAR) at <c>0x7728</c> through it. Those
        /// two are invisible to an absolute-only sweep, and they are precisely the words that show
        /// the three-word group is a generic bracket rather than an address latch.
        /// </remarks>
        [Test]
        public void AddressPhase_WritesThePortThroughA0_NotAbsolute()
        {
            byte[] rom = AccpRom.Octo;

            Assert.Multiple(() =>
            {
                // 0x76F2: movea.l #0x00220000,A0  ->  20 7C 00 22 00 00
                Assert.That(rom[0x76F2], Is.EqualTo((byte)0x20));
                Assert.That(rom[0x76F3], Is.EqualTo((byte)0x7C));
                Assert.That(rom[0x76F4], Is.EqualTo((byte)0x00));
                Assert.That(rom[0x76F5], Is.EqualTo((byte)0x22));

                // 0x7714: move.w #0x3010,(A0)
                Assert.That(rom[0x7714], Is.EqualTo((byte)0x30));
                Assert.That(rom[0x7715], Is.EqualTo((byte)0xBC));
                Assert.That((ushort)((rom[0x7716] << 8) | rom[0x7717]), Is.EqualTo((ushort)0x3010));

                // 0x7728: move.w #0x0015,(A0)   ARMA - ACCP reclock MAR
                Assert.That(rom[0x7728], Is.EqualTo((byte)0x30));
                Assert.That(rom[0x7729], Is.EqualTo((byte)0xBC));
                Assert.That((ushort)((rom[0x772A] << 8) | rom[0x772B]), Is.EqualTo((ushort)0x0015));
            });
        }
    }
}
