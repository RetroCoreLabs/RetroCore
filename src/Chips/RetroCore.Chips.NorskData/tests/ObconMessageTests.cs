//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.NorskData.OBCON;
using NUnit.Framework;

namespace RetroCore.Chips.NorskData.Tests
{
    /// <summary>
    /// Tests for the OCTObus frame / multibyte encode-decode layer.
    /// </summary>
    /// <remarks>
    /// The centrepiece is <see cref="CapturedMfBusScan_DecodesToTheDocumentedMessage"/>,
    /// which replays the six frames actually captured off the emulated ACCP's MFbus
    /// presence scan. That is the one test here anchored to observed hardware
    /// behaviour rather than to the manuals - if the decode ever drifts from what
    /// the firmware really puts on the wire, it fails.
    /// </remarks>
    [TestFixture]
    public sealed class ObconMessageTests
    {
        // The ACCP's own station in the capture. Configured, not firmware-derived.
        private const int CapturedOwnStation = 1;

        // The station being probed in the capture shown below.
        private const int CapturedTargetStation = 2;

        /// <summary>
        /// The exact six frames the ACCP emits per station during its MFbus scan,
        /// as recorded from the emulator on 2026-07-28.
        /// </summary>
        private static readonly ushort[] CapturedScanFrames =
        {
            0x8235, // C=1, dest 2, info 0x35 -> M+S, CMD 5   : start of multibyte
            0x0205, // C=0, data 0x05                          : own cmd
            0x0202, // C=0, data 0x02                          : length
            0x0203, // C=0, data 0x03                          : content[0] - meaning still unknown
            0x0201, // C=0, data 0x01                          : content[1] = own station
            0x8225, // C=1, dest 2, info 0x25 -> M,   CMD 5   : end of multibyte
        };

        // ── Frame field decode ────────────────────────────────────────────────

        /// <summary>The C/B bits and the station field sit where ND-14001 Figure 30 says.</summary>
        [Test]
        public void ComposeTransmit_PlacesFieldsPerNd14001Figure30()
        {
            ushort frame = ObconFrame.ComposeTransmit(destination: 0x2A, information: 0x5C,
                                                      control: true, broadcast: true);

            Assert.That(frame, Is.EqualTo((ushort)0xEA5C), "C=1, B=1, dest=0x2A at bits 13..8, info=0x5C");
            Assert.That(ObconFrame.DecodeDestination(frame), Is.EqualTo(0x2A));
            Assert.That(ObconFrame.DecodeInformation(frame), Is.EqualTo((byte)0x5C));
            Assert.That(ObconFrame.IsControl(frame), Is.True);
            Assert.That(ObconFrame.IsBroadcast(frame), Is.True);
        }

        /// <summary>A station number wider than 6 bits is truncated, not allowed to corrupt C/B.</summary>
        [Test]
        public void ComposeTransmit_StationFieldIsSixBits()
        {
            ushort frame = ObconFrame.ComposeTransmit(destination: 0xFF, information: 0x00, control: false);

            Assert.That(ObconFrame.DecodeDestination(frame), Is.EqualTo(0x3F));
            Assert.That(ObconFrame.IsControl(frame), Is.False, "overflow must not leak into the C bit");
            Assert.That(ObconFrame.IsBroadcast(frame), Is.False, "overflow must not leak into the B bit");
        }

        // ── Message-type ladder ───────────────────────────────────────────────

        /// <summary>C=0 is always Data, whatever the information byte happens to look like.</summary>
        [Test]
        public void DecodeMessageType_ControlClearIsAlwaysData()
        {
            // 0xFF as a data byte has every E/K/M/S bit set. It is still just data.
            ushort frame = ObconFrame.ComposeData(destination: 5, value: 0xFF);

            Assert.That(ObconFrame.DecodeMessageType(frame), Is.EqualTo(ObconMessageType.Data));
        }

        /// <summary>
        /// E outranks K outranks M. A frame with several flags set must decode by
        /// priority, which is what stops a naive HasFlag test from misreading it.
        /// </summary>
        [Test]
        public void DecodeMessageType_IsAPriorityLadderNotIndependentFlags()
        {
            ObconInformationBits all = ObconInformationBits.Emergency | ObconInformationBits.Kick
                                     | ObconInformationBits.Multibyte | ObconInformationBits.Start;

            Assert.That(ObconFrame.DecodeMessageType(ObconFrame.ComposeControl(2, all, 1)),
                        Is.EqualTo(ObconMessageType.Emergency), "E must win over K and M");

            ObconInformationBits kickAndMulti = ObconInformationBits.Kick
                                              | ObconInformationBits.Multibyte | ObconInformationBits.Start;
            Assert.That(ObconFrame.DecodeMessageType(ObconFrame.ComposeControl(2, kickAndMulti, 1)),
                        Is.EqualTo(ObconMessageType.Kick), "K must win over M");
        }

        /// <summary>Each composer produces a frame that decodes back to its own type.</summary>
        [Test]
        public void ComposeThenDecode_RoundTripsEveryMessageType()
        {
            Assert.That(ObconFrame.DecodeMessageType(ObconFrame.ComposeMultibyteStart(2, 5)),
                        Is.EqualTo(ObconMessageType.MultibyteStart));
            Assert.That(ObconFrame.DecodeMessageType(ObconFrame.ComposeMultibyteEnd(2, 5)),
                        Is.EqualTo(ObconMessageType.MultibyteEnd));
            Assert.That(ObconFrame.DecodeMessageType(ObconFrame.ComposeKick(2, 1)),
                        Is.EqualTo(ObconMessageType.Kick));
            Assert.That(ObconFrame.DecodeMessageType(ObconFrame.ComposeIdent(2, 7)),
                        Is.EqualTo(ObconMessageType.Ident));

            Assert.That(ObconFrame.DecodeCode(ObconFrame.ComposeMultibyteStart(2, 5)), Is.EqualTo(5));
            Assert.That(ObconFrame.DecodeCode(ObconFrame.ComposeIdent(2, 7)), Is.EqualTo(7));
        }

        // ── The capture ───────────────────────────────────────────────────────

        /// <summary>
        /// Frame-by-frame decode of the captured MFbus scan, checked against
        /// ND-05.017.01 section 3.3.1.
        /// </summary>
        [Test]
        public void CapturedMfBusScan_DecodesFrameByFrame()
        {
            Assert.That(ObconFrame.DecodeMessageType(CapturedScanFrames[0]),
                        Is.EqualTo(ObconMessageType.MultibyteStart), "0x8235 opens the message");
            Assert.That(ObconFrame.DecodeCode(CapturedScanFrames[0]), Is.EqualTo(5), "CMD 5");
            Assert.That(ObconFrame.DecodeDestination(CapturedScanFrames[0]), Is.EqualTo(CapturedTargetStation));

            for (int i = 1; i <= 4; i++)
            {
                Assert.That(ObconFrame.DecodeMessageType(CapturedScanFrames[i]),
                            Is.EqualTo(ObconMessageType.Data), $"frame {i} carries a data byte");
            }

            Assert.That(ObconFrame.DecodeMessageType(CapturedScanFrames[5]),
                        Is.EqualTo(ObconMessageType.MultibyteEnd), "0x8225 closes the message");
            Assert.That(ObconFrame.DecodeCode(CapturedScanFrames[5]), Is.EqualTo(5),
                        "the END frame must carry the same CMD as the START frame");
        }

        /// <summary>
        /// The captured frames reassemble into the message section 4y carved from
        /// the firmware: own-cmd 5, two content bytes {0x03, own station}.
        /// </summary>
        /// <remarks>
        /// This is the point where two independent derivations meet - the wire
        /// capture and the static carve of the ACCP driver. They were produced
        /// separately and agree, which is the whole reason this decode is trusted.
        /// </remarks>
        [Test]
        public void CapturedMfBusScan_DecodesToTheDocumentedMessage()
        {
            bool ok = ObconMultibyte.TryDecode(CapturedScanFrames, out int station, out int cmd,
                                               out int ownCmd, out ReadOnlySpan<byte> content);

            Assert.That(ok, Is.True, "the captured scan must be a well-formed multibyte message");
            Assert.That(station, Is.EqualTo(CapturedTargetStation));
            Assert.That(cmd, Is.EqualTo(ObconReceiveBuffer.MfBusDiscoveryCmd), "addressed to CMD 5");
            Assert.That(ownCmd, Is.EqualTo(5), "the ACCP replies on CMD 5 too");
            Assert.That(content.Length, Is.EqualTo(2), "section 4y: the descriptor yields exactly two bytes");
            Assert.That(content[0], Is.EqualTo((byte)0x03), "content[0] - the request; meaning still undecoded");
            Assert.That(content[1], Is.EqualTo((byte)CapturedOwnStation), "content[1] announces who is calling");
        }

        /// <summary>Re-encoding the decoded message reproduces the captured frames exactly.</summary>
        [Test]
        public void Encode_ReproducesTheCapturedScanBitForBit()
        {
            Span<ushort> frames = stackalloc ushort[ObconMultibyte.FrameCount(2)];
            ReadOnlySpan<byte> content = stackalloc byte[] { 0x03, CapturedOwnStation };

            int written = ObconMultibyte.Encode(CapturedTargetStation,
                                                destinationCmd: ObconReceiveBuffer.MfBusDiscoveryCmd,
                                                ownCmd: 5, content: content, destinationFrames: frames);

            Assert.That(written, Is.EqualTo(CapturedScanFrames.Length));
            for (int i = 0; i < written; i++)
            {
                Assert.That(frames[i], Is.EqualTo(CapturedScanFrames[i]),
                            $"frame {i}: {ObconFrame.Describe(frames[i])} != captured {CapturedScanFrames[i]:X4}");
            }
        }

        // ── Multibyte framing rules ───────────────────────────────────────────

        /// <summary>A message costs two delimiter frames plus two header bytes plus its content.</summary>
        [Test]
        public void FrameCount_AccountsForDelimitersAndHeader()
        {
            Assert.That(ObconMultibyte.FrameCount(0), Is.EqualTo(4));
            Assert.That(ObconMultibyte.FrameCount(2), Is.EqualTo(6), "matches the captured scan");
        }

        /// <summary>An arbitrary payload survives an encode-decode round trip.</summary>
        [Test]
        public void EncodeThenDecode_RoundTripsArbitraryContent()
        {
            ReadOnlySpan<byte> original = stackalloc byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x7F };
            Span<ushort> frames = stackalloc ushort[ObconMultibyte.FrameCount(original.Length)];

            int written = ObconMultibyte.Encode(9, destinationCmd: 3, ownCmd: 5,
                                                content: original, destinationFrames: frames);

            bool ok = ObconMultibyte.TryDecode(frames.Slice(0, written), out int station, out int cmd,
                                               out int ownCmd, out ReadOnlySpan<byte> content);

            Assert.That(ok, Is.True);
            Assert.That(station, Is.EqualTo(9));
            Assert.That(cmd, Is.EqualTo(3));
            Assert.That(ownCmd, Is.EqualTo(5));
            Assert.That(content.Length, Is.EqualTo(original.Length));
            for (int i = 0; i < original.Length; i++)
                Assert.That(content[i], Is.EqualTo(original[i]), $"content byte {i}");
        }

        /// <summary>A START/END pair carrying different CMD numbers is rejected.</summary>
        [Test]
        public void TryDecode_RejectsMismatchedCmdNumbers()
        {
            ushort[] frames =
            {
                ObconFrame.ComposeMultibyteStart(2, 5),
                ObconFrame.ComposeData(2, 5),
                ObconFrame.ComposeData(2, 0),
                ObconFrame.ComposeMultibyteEnd(2, 6),   // wrong CMD
            };

            Assert.That(ObconMultibyte.TryDecode(frames, out _, out _, out _, out _), Is.False);
        }

        /// <summary>A length byte that disagrees with the frames present is rejected.</summary>
        [Test]
        public void TryDecode_RejectsLengthByteThatDisagreesWithFrameCount()
        {
            ushort[] frames =
            {
                ObconFrame.ComposeMultibyteStart(2, 5),
                ObconFrame.ComposeData(2, 5),
                ObconFrame.ComposeData(2, 9),   // claims 9 content bytes...
                ObconFrame.ComposeData(2, 1),   // ...but only 1 is present
                ObconFrame.ComposeMultibyteEnd(2, 5),
            };

            Assert.That(ObconMultibyte.TryDecode(frames, out _, out _, out _, out _), Is.False);
        }

        /// <summary>A run that never opens with a START frame is rejected.</summary>
        [Test]
        public void TryDecode_RejectsMissingStartFrame()
        {
            ushort[] frames =
            {
                ObconFrame.ComposeData(2, 5),
                ObconFrame.ComposeData(2, 0),
                ObconFrame.ComposeData(2, 0),
                ObconFrame.ComposeMultibyteEnd(2, 5),
            };

            Assert.That(ObconMultibyte.TryDecode(frames, out _, out _, out _, out _), Is.False);
        }

        /// <summary>Content longer than the in-band length byte can express is refused outright.</summary>
        [Test]
        public void Encode_RefusesContentLongerThan255Bytes()
        {
            byte[] tooLong = new byte[256];
            ushort[] frames = new ushort[ObconMultibyte.FrameCount(256)];

            Assert.Throws<ArgumentException>(() =>
                ObconMultibyte.Encode(2, 5, 5, tooLong, frames));
        }

        /// <summary>An undersized destination buffer is refused rather than silently truncated.</summary>
        [Test]
        public void Encode_RefusesUndersizedDestination()
        {
            byte[] content = { 1, 2, 3 };
            ushort[] tooSmall = new ushort[ObconMultibyte.FrameCount(3) - 1];

            Assert.Throws<ArgumentException>(() =>
                ObconMultibyte.Encode(2, 5, 5, content, tooSmall));
        }

        // ── Station numbering ─────────────────────────────────────────────────

        /// <summary>
        /// Station 0 and 77 octal are illegal addresses (ND-14001-1-EN chapter 4).
        /// Station 0 in particular is the stub-returns-zero bug that had the ACCP
        /// announcing an invalid identity in its first transmission.
        /// </summary>
        [Test]
        public void IsLegalStation_RejectsZeroAnd77Octal()
        {
            Assert.That(ObconFrame.IsLegalStation(0), Is.False, "station 0 is illegal");
            Assert.That(ObconFrame.IsLegalStation(63), Is.False, "77 octal is illegal");
            Assert.That(ObconFrame.IsLegalStation(1), Is.True, "1 is the lowest legal global-bus station");
            Assert.That(ObconFrame.IsLegalStation(62), Is.True, "76 octal is the highest legal station");
        }

        // ── Receive-buffer layout ─────────────────────────────────────────────

        /// <summary>
        /// The registration-table stride is derived from the two entry offsets the
        /// firmware uses, not assumed: entry 3 at 0x24 and entry 5 at 0x3C.
        /// </summary>
        [Test]
        public void RegistrationTable_IsIndexedByCmdNumber()
        {
            Assert.That(ObconReceiveBuffer.AccessProcessorCmd * ObconReceiveBuffer.RegistrationEntrySize,
                        Is.EqualTo(0x24), "the unexpected-message printer reads entry 3 at +0x24");
            Assert.That(ObconReceiveBuffer.MfBusDiscoveryCmd * ObconReceiveBuffer.RegistrationEntrySize,
                        Is.EqualTo(0x3C), "MFCRECEIVE reads entry 5 at +0x3C");
        }

        /// <summary>
        /// The buffer offsets are exactly the byte indices the two firmware
        /// consumers gate on, and the source station sits at byte 1 because the
        /// driver stores the START frame information-byte-first.
        /// </summary>
        [Test]
        public void ReceiveBufferLayout_MatchesTheFirmwareByteIndices()
        {
            Assert.That(ObconReceiveBuffer.SourceStationOffset, Is.EqualTo(1),
                        "MFCRECEIVE @0x1570 masks byte 1 with 0x3F to get the source");
            Assert.That(ObconReceiveBuffer.OwnCmdOffset, Is.EqualTo(3),
                        "MFCRECEIVE @0x1582 requires byte 3 == 5");
            Assert.That(ObconReceiveBuffer.LengthOffset, Is.EqualTo(4),
                        "MFCRECEIVE @0x158E reads the length from byte 4");
            Assert.That(ObconReceiveBuffer.ContentOffset, Is.EqualTo(5),
                        "the copy descriptor's lower limit is 5");

            // The two header bytes of the data stream land back-to-back at 3 and 4,
            // so the driver's own prefix is exactly the 3 bytes before them.
            Assert.That(ObconReceiveBuffer.LengthOffset - ObconReceiveBuffer.OwnCmdOffset,
                        Is.EqualTo(1), "own-cmd and length are adjacent data bytes");
            Assert.That(ObconReceiveBuffer.OwnCmdOffset, Is.EqualTo(ObconReceiveBuffer.FlagsOffset + 1),
                        "the data stream starts immediately after the driver's flags byte");

            // Bytes 0-1 are one 16-bit field, not two independent ones - which is the
            // whole reason the source ends up at byte 1 rather than byte 0.
            Assert.That(ObconReceiveBuffer.SourceStationOffset,
                        Is.EqualTo(ObconReceiveBuffer.SourceStationWordOffset + 1),
                        "the source station is the LOW half of the word at offset 0");
        }

        /// <summary>
        /// Locks the carve that flags bit 5 is the START frame's broadcast bit.
        /// </summary>
        /// <remarks>
        /// The chain is: frame bit 14 (B) -> per-station record +0x00 (0x1098E-0x1099A)
        /// -> flags bit 5 on completion (0x106AE-0x106B8). This test pins the two ends,
        /// so if either constant is edited the link is re-examined rather than silently
        /// broken.
        /// </remarks>
        [Test]
        public void ReceiveFlags_Bit5IsTheBroadcastBitOfTheStartFrame()
        {
            // The flag itself is bit 5 of the driver's flags byte.
            Assert.That((byte)ObconReceiveFlags.Broadcast, Is.EqualTo(1 << 5),
                        "bset/bclr #5 at 0x106AA / 0x106B4");

            // The source of that bit is frame bit 14 - the broadcast bit that
            // ComposeTransmit sets. Build one of each and prove only the broadcast
            // frame carries it.
            ushort plain = ObconFrame.ComposeTransmit(2, 0x35, control: false, broadcast: false);
            ushort cast = ObconFrame.ComposeTransmit(2, 0x35, control: false, broadcast: true);

            Assert.That(plain & (1 << 14), Is.Zero, "a non-broadcast frame must not set bit 14");
            Assert.That(cast & (1 << 14), Is.EqualTo(1 << 14), "a broadcast frame must set bit 14");

            // The firmware tests it as bit 6 of the frame's HIGH byte (btst #6 at
            // 0x1098E), which must be the same bit.
            Assert.That((cast >> 8) & (1 << 6), Is.EqualTo(1 << 6),
                        "frame bit 14 is bit 6 of the high byte - the bit btst #6 reads");

            // Everything else about the two frames must be identical, or the test
            // would not be isolating the broadcast bit.
            Assert.That(cast & ~(1 << 14), Is.EqualTo(plain),
                        "broadcast must change exactly one bit and nothing else");
        }

        /// <summary>
        /// The per-station reassembly record layout carved from the START handler.
        /// </summary>
        [Test]
        public void StationRecord_LayoutMatchesTheStartHandler()
        {
            // asl.l #5 at 0x10912 scales the station index by 0x20.
            Assert.That(ObconReceiveBuffer.StationRecordSize, Is.EqualTo(1 << 5),
                        "0x10912 scales the station by asl.l #5");

            Assert.That(ObconReceiveBuffer.StationRecordBroadcastOffset, Is.Zero,
                        "move.w D2w,(A1) at 0x1099A writes offset 0");
            Assert.That(ObconReceiveBuffer.StationRecordInformationOffset, Is.EqualTo(6),
                        "move.b (0x1,A0),(0x6,A1) at 0x1099C");
            Assert.That(ObconReceiveBuffer.StationRecordOwnCmdOffset, Is.EqualTo(7),
                        "move.b #-1,(0x7,A1) at 0x109AE");
            Assert.That(ObconReceiveBuffer.StationRecordWritePointerOffset, Is.EqualTo(8),
                        "clr.l (0x8,A1) at 0x109A2");

            // The information byte's low nibble is the CMD, so the record's
            // information offset must decode with the same mask as a live frame.
            Assert.That((int)ObconInformationBits.CodeMask, Is.EqualTo(0x0F),
                        "and.b with moveq #0xf at 0x1092A recovers the CMD nibble");
        }
    }
}
