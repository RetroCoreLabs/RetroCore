//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The bus windows that carry the firmware's ND-5000 accesses into
    /// <see cref="Nd5000ControlStoreLink"/>.
    /// <para>
    /// The point of these tests is the byte pairing. The firmware talks to these ports with
    /// <c>move.w</c> and the MC68000 is big-endian, so every 16-bit value arrives as two byte
    /// writes - high on the even address, low on the odd. A window that acted on the high byte
    /// alone would halve every command word and corrupt every microword, and it would do so
    /// silently.
    /// </para>
    /// </summary>
    [TestFixture]
    public class Nd5000LinkWindowTests
    {
        private sealed class RecordingSink : IControlStoreSink
        {
            public readonly List<(int Address, ulong Hi, ulong Lo)> Writes =
                new List<(int, ulong, ulong)>();

            public int WordCount => 16384;

            public void WriteWord(int address, ulong hi, ulong lo) => Writes.Add((address, hi, lo));

            /// <summary>Serves read-back from what was actually stored, newest write winning.</summary>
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

        private const uint CommandBase = 0x00220000;
        private const uint LatchBase = 0x00330000;
        private const uint DataHighBase = 0x00550000;

        /// <summary>Writes a 16-bit value the way a 68000 <c>move.w</c> does: high byte first.</summary>
        private static void MoveWord(Nd5000LinkWindow window, uint address, ushort value)
        {
            window.WriteByte(address, (byte)(value >> 8));
            window.WriteByte(address + 1, (byte)(value & 0xFF));
        }

        /// <summary>
        /// A 16-bit command must be acted on ONCE, when the pair completes - not twice, and not
        /// on the high byte alone.
        /// </summary>
        [Test]
        public void CommandWindow_AssemblesTheBigEndianBytePair()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);
            Nd5000LinkWindow command = new Nd5000LinkWindow(link, Nd5000WindowRole.Command, CommandBase);

            // One complete clock pair = two 16-bit writes = four byte writes.
            MoveWord(command, CommandBase, Nd5000ControlStoreLink.ClockA);
            MoveWord(command, CommandBase, Nd5000ControlStoreLink.ClockB);

            Assert.That(link.ClockPairs, Is.EqualTo(1),
                "the pair must be counted once - a half-assembled word would count zero or two");
        }

        /// <summary>
        /// The full write sequence driven entirely through the bus windows, as the firmware
        /// drives it. This is the end-to-end proof that the windows and the link agree.
        /// </summary>
        [Test]
        public void FullSequenceThroughWindows_WritesTheMicroword()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            Nd5000LinkWindow command = new Nd5000LinkWindow(link, Nd5000WindowRole.Command, CommandBase);
            Nd5000LinkWindow latch = new Nd5000LinkWindow(link, Nd5000WindowRole.Latch, LatchBase);
            Nd5000LinkWindow data = new Nd5000LinkWindow(link, Nd5000WindowRole.DataHigh, DataHighBase);

            ushort[] words = { 0x1122, 0x3344, 0x5566, 0x7788, 0x99AA, 0xBBCC, 0xDDEE, 0xF001 };

            // ROM 0x73B2, driven entirely through the windows. No gate: the gate belongs to
            // the READ at 0x741E, and welding it onto a write is what the old sequence did.
            AccpControlStoreSequences.WriteOneMicroword(
                v => MoveWord(command, CommandBase, v),
                v => MoveWord(data, DataHighBase, v),
                0x0055, words);

            Assert.That(sink.Writes.Count, Is.EqualTo(1), "one microword must reach the ND-5000");
            Assert.Multiple(() =>
            {
                Assert.That(sink.Writes[0].Address, Is.EqualTo(0x0055));
                Assert.That(sink.Writes[0].Hi, Is.EqualTo(0x1122334455667788UL));
                Assert.That(sink.Writes[0].Lo, Is.EqualTo(0x99AABBCCDDEEF001UL));
            });
        }

        /// <summary>
        /// Read-back through the data window returns the stored word in big-endian byte order,
        /// so the firmware's <c>move.w</c> read reassembles exactly what it wrote.
        /// </summary>
        [Test]
        public void DataWindow_ReadsBackBigEndian()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);
            Nd5000LinkWindow data = new Nd5000LinkWindow(link, Nd5000WindowRole.DataHigh, DataHighBase);
            Nd5000LinkWindow command = new Nd5000LinkWindow(link, Nd5000WindowRole.Command, CommandBase);
            Nd5000LinkWindow latch = new Nd5000LinkWindow(link, Nd5000WindowRole.Latch, LatchBase);

            ushort[] words = { 0xAABB, 0x1111, 0x2222, 0x3333, 0x4444, 0x5555, 0x6666, 0x7777 };

            // ROM 0x73B2, driven through the windows. A write opens no gate.
            AccpControlStoreSequences.WriteOneMicroword(
                v => MoveWord(command, CommandBase, v),
                v => MoveWord(data, DataHighBase, v),
                0x0001, words);

            MoveWord(command, CommandBase, Nd5000ControlStoreLink.CommandVerify);
            MoveWord(command, CommandBase, Nd5000ControlStoreLink.CommandShiftInWord);

            Assert.Multiple(() =>
            {
                Assert.That(data.ReadByte(DataHighBase), Is.EqualTo(0xAA), "high byte on the even address");
                Assert.That(data.ReadByte(DataHighBase + 1), Is.EqualTo(0xBB), "low byte on the odd address");
            });
        }

        /// <summary>
        /// The latch is a byte register, not a pair - the firmware writes it straight through
        /// from its RAM shadow. Treating it as a pair would swallow every gate change.
        /// </summary>
        [Test]
        public void LatchWindow_ActsOnASingleByte()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);
            Nd5000LinkWindow latch = new Nd5000LinkWindow(link, Nd5000WindowRole.Latch, LatchBase);

            latch.WriteByte(LatchBase, Nd5000ControlStoreLink.GateBit);

            Assert.That(link.Latch & Nd5000ControlStoreLink.GateBit, Is.Not.Zero,
                "one byte write must open the gate");
        }

        /// <summary>
        /// NEGATIVE: the low half of the 32-bit data pair must NOT be folded into the microword.
        /// The carved shift routine stages through 0x550000 only, and inventing a role for
        /// 0x440000 would corrupt every word.
        /// </summary>
        [Test]
        public void DataLowWindow_DoesNotContributeToTheMicroword()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            Nd5000LinkWindow command = new Nd5000LinkWindow(link, Nd5000WindowRole.Command, CommandBase);
            Nd5000LinkWindow latch = new Nd5000LinkWindow(link, Nd5000WindowRole.Latch, LatchBase);
            Nd5000LinkWindow high = new Nd5000LinkWindow(link, Nd5000WindowRole.DataHigh, DataHighBase);
            Nd5000LinkWindow low = new Nd5000LinkWindow(link, Nd5000WindowRole.DataLow, 0x00440000);

            ushort[] words = { 0x0101, 0x0202, 0x0303, 0x0404, 0x0505, 0x0606, 0x0707, 0x0808 };

            // ROM 0x73B2 through the windows, with noise driven onto the LOW half between the
            // shifted words - the whole point of the test is that the low window contributes
            // nothing to the microword.
            AccpControlStoreSequences.AddressPhase(
                v => MoveWord(command, CommandBase, v),
                v => MoveWord(high, DataHighBase, v),
                0x0002);
            for (int w = 0; w < words.Length; w++)
            {
                MoveWord(high, DataHighBase, words[w]);
                MoveWord(low, 0x00440000, 0xFFFF);       // noise on the low half
                for (int c = 0; c < 8; c++)
                {
                    MoveWord(command, CommandBase, AccpControlStoreSequences.AconMdclk);
                    MoveWord(command, CommandBase, AccpControlStoreSequences.AconAdclk);
                }
            }

            MoveWord(command, CommandBase, AccpControlStoreSequences.AconModeAsdiMdclk);
            MoveWord(command, CommandBase, AccpControlStoreSequences.AconWcs);
            MoveWord(command, CommandBase, AccpControlStoreSequences.AconMdclk);

            Assert.That(sink.Writes[0].Hi, Is.EqualTo(0x0101020203030404UL),
                "the low half must not have leaked into the microword");
        }

        /// <summary>
        /// The status contribution: bit 0 of 0x660000 is low until a microword really lands.
        /// This is the bit that a stub used to hold low on purpose so the card would not
        /// fabricate microprogram selftest passes.
        /// </summary>
        [Test]
        public void StatusBit_IsContributedOnlyAfterARealWrite()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);
            IAccpStatusBitSource source = link;

            Assert.That(source.HighBits & Nd5000ControlStoreLink.StatusOperationOkBit, Is.Zero,
                "nothing written yet - the card must report NOT OK");

            Nd5000LinkWindow command = new Nd5000LinkWindow(link, Nd5000WindowRole.Command, CommandBase);
            Nd5000LinkWindow latch = new Nd5000LinkWindow(link, Nd5000WindowRole.Latch, LatchBase);
            Nd5000LinkWindow data = new Nd5000LinkWindow(link, Nd5000WindowRole.DataHigh, DataHighBase);

            ushort[] statusWords = new ushort[8];
            for (int w = 0; w < 8; w++) { statusWords[w] = (ushort)(0x1000 + w); }
            AccpControlStoreSequences.WriteOneMicroword(
                v => MoveWord(command, CommandBase, v),
                v => MoveWord(data, DataHighBase, v),
                0x0003, statusWords);

            Assert.That(source.HighBits & Nd5000ControlStoreLink.StatusOperationOkBit, Is.Not.Zero,
                "after a real microword the operation-OK bit is earned");
        }

        /// <summary>
        /// With nothing attached the status source contributes no bits at all - an absent device
        /// does not drive the bus, so it cannot raise one.
        /// </summary>
        [Test]
        public void NoStatusBits_ContributesNothing()
        {
            Assert.That(AccpNoStatusBits.Instance.HighBits, Is.Zero);
        }
    }
}
