//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// Replays the control-store WRITE exactly as the firmware routine at <c>0x73B2</c> drives it,
    /// and the control-store READ exactly as <c>0x741E</c> drives it.
    /// </summary>
    /// <remarks>
    /// <para><b>Why a second fixture, when Nd5000ControlStoreLinkTests already exists</b></para>
    /// Because that fixture replays a sequence the firmware never issues. Its
    /// <c>WriteOneMicroword</c> opens the <c>0x330000</c> gate, shifts eight words, and finishes
    /// with <c>0x0018</c>. Read from the ROM with Ghidra on 2026-08-31, that is two different
    /// routines welded together:
    /// <code>
    ///   0x73B2  WRITE one word   24 callers
    ///             jsr 0x76E6    address phase
    ///             jsr 0x7776    shift the eight words at 0x1144F0 OUT
    ///             0x3010 / 0x0006 / 0x0010      0x0006 = ACON WCS, "write control store"
    ///             clr.w (0x11314A)
    ///           NO GATE ANYWHERE IN IT.
    ///
    ///   0x741E  READ one word    17 callers
    ///             jsr 0x76E6    address phase
    ///             gate on (bit 2 of the 0x1144EE shadow -> 0x330000)
    ///             0x0018        ACON AMIRCK - "reclock MIR without ECMIR", loads MIR FROM the word
    ///             test 0x660000 bit 0
    ///             gate off
    ///             jsr 0x775A -> 0x2010, then 0x77B6 shifts the eight words IN
    /// </code>
    /// The gate and <c>0x0018</c> belong to the READ. Welding them onto a write produced a test and
    /// a model that agree with each other and disagree with the ROM.
    ///
    /// <para><b>How the direction was proven, since a name is not evidence</b></para>
    /// The caller at <c>0x8CE0</c> calls <c>0x73B2</c>, then calls <c>0x741E</c>, then COMPARES the
    /// eight words the second one left in the buffer against its own source and prints an error on
    /// mismatch. A routine you call to read back and compare is a read. Independently, <c>0x74A6</c>
    /// uses <c>0x741E</c> to SAVE control-store words <c>0x3FF0..0x3FF4</c> to <c>0x114500</c> and
    /// <c>0x756C</c> uses <c>0x73B2</c> to RESTORE them.
    ///
    /// <para><b>The dead twin, which is why the old refutation held for two days</b></para>
    /// <c>0x73EE</c> is <c>0x73B2</c> without the <c>jsr 0x7776</c>. It was cited as proof that
    /// <c>0x0006</c> cannot be a commit - "the same triple with no data would commit garbage". It
    /// has ZERO callers, and the constant <c>0x000073EE</c> appears nowhere in the 131072-byte
    /// image, so it is not reached through a table either. Dead code is not a control.
    /// </remarks>
    [TestFixture]
    public class Nd5000ControlStoreWritePathTests
    {
        /// <summary>ACON command 6h - WCS, write control store. The real commit.</summary>
        private const ushort AconWcs = 0x0006;

        /// <summary>ACON command 15h - ARMA, ACCP reclock MAR. Ends the address phase.</summary>
        private const ushort AconArma = 0x0015;

        /// <summary>ACON 10h MDCLK - clocks the MISR.</summary>
        private const ushort AconMdclk = 0x0010;

        /// <summary>ACON Fh ADCLK - clocks the ASR.</summary>
        private const ushort AconAdclk = 0x000F;

        /// <summary>MODE + ASDI + MDCLK - the bracket the firmware opens WCS and ARMA with.</summary>
        private const ushort AconModeAsdiMdclk = 0x3010;

        /// <summary>ACON 18h AMIRCK - reclock MIR from the addressed word. The READ strobe.</summary>
        private const ushort AconAmirck = 0x0018;

        /// <summary>Records what the ND-5000 side was asked to store.</summary>
        private sealed class RecordingSink : IControlStoreSink
        {
            /// <summary>Every word the link committed, in order.</summary>
            public readonly List<(int Address, ulong Hi, ulong Lo)> Writes =
                new List<(int, ulong, ulong)>();

            /// <summary>The ND-5000 control store holds 16384 microwords.</summary>
            public int WordCount => 16384;

            /// <summary>
            /// Stores one committed microword.
            /// </summary>
            /// <param name="address">
            /// Control-store address the link resolved.
            /// </param>
            /// <param name="hi">
            /// High 64 bits.
            /// </param>
            /// <param name="lo">
            /// Low 64 bits.
            /// </param>
            public void WriteWord(int address, ulong hi, ulong lo)
            {
                Writes.Add((address, hi, lo));
            }

            /// <summary>
            /// Serves read-back from what was actually stored, newest write winning.
            /// </summary>
            /// <param name="address">
            /// Control-store address to read.
            /// </param>
            /// <param name="hi">
            /// High 64 bits of the stored word.
            /// </param>
            /// <param name="lo">
            /// Low 64 bits of the stored word.
            /// </param>
            /// <returns>
            /// True when the address has been written.
            /// </returns>
            public bool TryReadWord(int address, out ulong hi, out ulong lo)
            {
                for (int i = Writes.Count - 1; i >= 0; i--)
                {
                    if (Writes[i].Address == address)
                    {
                        hi = Writes[i].Hi;
                        lo = Writes[i].Lo;
                        return true;
                    }
                }

                hi = 0;
                lo = 0;
                return false;
            }
        }

        /// <summary>
        /// The eight words the firmware shifts out, distinct so their order is observable.
        /// </summary>
        private static readonly ushort[] Microword =
        {
            0x1122, 0x3344, 0x5566, 0x7788, 0x99AA, 0xBBCC, 0xDDEE, 0xF001
        };

        /// <summary>
        /// Replays the address phase at ROM <c>0x76E6</c>.
        /// </summary>
        /// <param name="link">
        /// The link under test.
        /// </param>
        /// <param name="address">
        /// The control-store address to latch.
        /// </param>
        /// <remarks>
        /// The address word goes to <c>0x550000</c> once, then sixteen MDCLK/ADCLK pairs shift it
        /// through the ASR, then the <c>0x3010</c> bracket opens, ARMA latches it into the MAR, and
        /// a trailing MDCLK closes. ARMA - not <c>0x3010</c> - is what latches the address: the
        /// firmware issues <c>0x3010</c> twice per write, once here and once before WCS, so a model
        /// that latches on <c>0x3010</c> takes the last DATA word as its second address.
        /// </remarks>
        private static void AddressPhase(Nd5000ControlStoreLink link, ushort address)
        {
            link.WriteData(address);
            for (int c = 0; c < 16; c++)
            {
                link.WriteCommand(AconMdclk);
                link.WriteCommand(AconAdclk);
            }

            link.WriteCommand(AconModeAsdiMdclk);
            link.WriteCommand(AconArma);
            link.WriteCommand(AconMdclk);
        }

        /// <summary>
        /// Replays the shift-out at ROM <c>0x7776</c>: eight words, each followed by eight clock pairs.
        /// </summary>
        /// <param name="link">
        /// The link under test.
        /// </param>
        /// <param name="words">
        /// The eight words of the microword, word 0 most significant.
        /// </param>
        private static void ShiftOut(Nd5000ControlStoreLink link, ushort[] words)
        {
            for (int w = 0; w < words.Length; w++)
            {
                link.WriteData(words[w]);
                for (int c = 0; c < 8; c++)
                {
                    link.WriteCommand(AconMdclk);
                    link.WriteCommand(AconAdclk);
                }
            }
        }

        /// <summary>
        /// Replays the whole write routine at ROM <c>0x73B2</c>, instruction for instruction.
        /// </summary>
        /// <param name="link">
        /// The link under test.
        /// </param>
        /// <param name="address">
        /// The control-store address to write.
        /// </param>
        /// <param name="words">
        /// The eight words to write.
        /// </param>
        private static void WriteOneMicroword_AsTheFirmwareDoes(
            Nd5000ControlStoreLink link, ushort address, ushort[] words)
        {
            AddressPhase(link, address);      // 0x73BE  jsr 0x76E6
            ShiftOut(link, words);            // 0x73C4  jsr 0x7776
            link.WriteCommand(AconModeAsdiMdclk);  // 0x73CA
            link.WriteCommand(AconWcs);            // 0x73D2  <-- the commit
            link.WriteCommand(AconMdclk);          // 0x73DA
        }

        /// <summary>
        /// A WCS write lands exactly one microword, at the addressed word, with the shifted data.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the whole of item 3, stated as an assertion. It replays only instructions that
        /// are in the ROM, in the order they are in the ROM, and asks for the one outcome the
        /// firmware's own read-back-and-compare at <c>0x8CE0</c> demands: the word is there, and it
        /// is what was shifted.
        /// </para>
        /// <para>
        /// <b>Expected to be RED before the model is corrected</b>, in two independent ways, and
        /// they are worth naming so a partial fix cannot look like a pass. First, <c>0x0006</c>
        /// currently falls into the link's <c>default</c> arm and is counted as an unknown command,
        /// so nothing commits at all. Second, the second <c>0x3010</c> is handled as an address
        /// latch, so even a commit would land at the last data word's value instead of the address.
        /// </para>
        /// </remarks>
        [Test]
        public void WcsWrite_LandsOneMicrowordAtTheAddressedLocation()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            const ushort Address = 0x0123;
            WriteOneMicroword_AsTheFirmwareDoes(link, Address, Microword);

            // Word 0 is the most significant of the 128 bits.
            ulong expectedHi = ((ulong)Microword[0] << 48) | ((ulong)Microword[1] << 32)
                             | ((ulong)Microword[2] << 16) | Microword[3];
            ulong expectedLo = ((ulong)Microword[4] << 48) | ((ulong)Microword[5] << 32)
                             | ((ulong)Microword[6] << 16) | Microword[7];

            Assert.That(sink.Writes.Count, Is.EqualTo(1),
                "WCS must commit exactly one microword - zero means 0x0006 is still unmodelled, "
                + "two means the old 0x0018 commit is still firing as well");

            Assert.Multiple(() =>
            {
                Assert.That(sink.Writes[0].Address, Is.EqualTo(Address),
                    "the address comes from ARMA in the address phase, not from the second 0x3010");
                Assert.That(sink.Writes[0].Hi, Is.EqualTo(expectedHi));
                Assert.That(sink.Writes[0].Lo, Is.EqualTo(expectedLo));
            });
        }

        /// <summary>
        /// The read routine's strobe must NOT create a control-store word.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>0x741E</c> reads. Its <c>0x0018</c> is AMIRCK, which loads the MIR FROM the addressed
        /// control-store word; the eight words then travel the other way through <c>0x77B6</c>. If
        /// the model commits on <c>0x0018</c>, every read of the store writes to it - and during a
        /// verified load that is one spurious write per word, immediately before the real one.
        /// </para>
        /// <para>
        /// That is precisely the shape measured on 2026-08-30 when WCS was ADDED rather than moved:
        /// <c>writes 20972 -&gt; 20974</c>, "two writes, the first misaligned". The first was this.
        /// </para>
        /// </remarks>
        [Test]
        public void AmirckRead_DoesNotWriteTheControlStore()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            // 0x741E, exactly: address phase, gate on, AMIRCK, gate off. No shift-out anywhere -
            // the read has nothing to shift OUT, which is itself a reason it cannot be a write.
            AddressPhase(link, 0x0456);
            link.WriteLatch(Nd5000ControlStoreLink.GateBit);
            link.WriteCommand(AconAmirck);
            link.WriteLatch(0);

            Assert.That(sink.Writes, Is.Empty,
                "AMIRCK (0x0018) is the READ strobe - reading the control store must not write it");
        }
    }
}
