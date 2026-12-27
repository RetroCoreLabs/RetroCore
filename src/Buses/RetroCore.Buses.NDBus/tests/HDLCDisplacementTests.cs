//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus.HDLC;

namespace RetroCore.Buses.NDBus.Tests
{
    /// <summary>
    /// Which receive displacement the HDLC DMA card uses for a buffer.
    ///
    /// The INITIALIZE parameter buffer holds Displacement 1 ("No. of bytes, first block in frame")
    /// and Displacement 2 ("No. of bytes, other blocks in frame"): free bytes the card leaves at the
    /// start of a receive buffer before it writes data. The choice depends on where the block falls
    /// in the FRAME. Until 2026-11-16 the card used Displacement 1 only for the buffer at list
    /// offset 0, so a frame received into any other buffer started Displacement1 bytes too early.
    /// The SINTRAN K COSMOS X.25 link (X25-LINK-C00) sets Displacement 1 = 1 and Displacement 2 = 0
    /// and logged "Rcvd Illegal address A,C=000020" for every such frame, so its link never came up.
    /// </summary>
    [TestFixture]
    public class HDLCDisplacementTests
    {
        // Word addresses in the small test memory.
        private const uint ListPointer = 0x0100;   // receive list: 4 words per entry
        private const uint FirstBuffer = 0x1000;   // buffer N lives at FirstBuffer + N * 0x100

        private ushort[] _memory = null!;
        private DMAControlBlocks _blocks = null!;

        [SetUp]
        public void Setup()
        {
            _memory = new ushort[0x10000];
            _blocks = new DMAControlBlocks();
            _blocks.OnReadDMA += (uint address, out int data) => data = _memory[address & 0xFFFF];
            _blocks.OnWriteDMA += (address, data) => _memory[address & 0xFFFF] = data;

            // The values the X.25 link writes in its INITIALIZE parameter buffer.
            _blocks.Parameters.Displacement1 = 1;
            _blocks.Parameters.Displacement2 = 0;

            // Four empty receive buffers: key, byte count, address high, address low.
            for (uint i = 0; i < 4; i++)
            {
                uint entry = ListPointer + (i * 4);
                _memory[entry + 0] = (ushort)KeyFlags.EmptyReceiverBlock;
                _memory[entry + 1] = 0;
                _memory[entry + 2] = 0;
                _memory[entry + 3] = (ushort)(FirstBuffer + (i * 0x100));
            }

            // RECEIVER START on offset 0.
            _blocks.SetRXPointer(ListPointer, 0);
        }

        /// <summary>
        /// Write one block the way the receiver does: data bytes, mark the buffer received with the
        /// given status (bit 0 RSOM, bit 1 REOM), then move on to the next buffer.
        /// </summary>
        private void ReceiveBlock(byte[] data, byte status)
        {
            for (int i = 0; i < data.Length; i++)
            {
                _blocks.WriteNextByteDMA(data[i], true);
            }
            _blocks.MarkBufferReceived(status);
            _blocks.LoadNextRXBuffer();
        }

        /// <summary>Byte <paramref name="index"/> of buffer <paramref name="buffer"/> (big-endian words).</summary>
        private byte BufferByte(int buffer, int index)
        {
            ushort word = _memory[FirstBuffer + (uint)(buffer * 0x100) + (uint)(index / 2)];
            return (index % 2) == 0 ? (byte)(word >> 8) : (byte)(word & 0xFF);
        }

        private ushort ByteCount(int buffer) => _memory[ListPointer + (uint)(buffer * 4) + 1];

        [Test]
        public void EveryFrameStart_GetsDisplacement1_NotOnlyListOffsetZero()
        {
            // Two short frames, each in one block: the UA and the RR seen on the wire.
            ReceiveBlock(new byte[] { 0x01, 0x73 }, 0x03);
            ReceiveBlock(new byte[] { 0x03, 0x01 }, 0x03);

            // Buffer 0: one free byte, then the frame. The byte count is the bytes RECEIVED, without
            // the free byte: SINTRAN adds Displacement 1 back itself (MP-P2-HDLC-DRIV.NPL, 104615,
            // "A:=LIINT.LBYTC+DISP1=:T % RECEIVED MESSAGE SIZE").
            Assert.That(BufferByte(0, 1), Is.EqualTo(0x01), "buffer 0 address byte");
            Assert.That(BufferByte(0, 2), Is.EqualTo(0x73), "buffer 0 control byte");
            Assert.That(ByteCount(0), Is.EqualTo(2), "buffer 0 byte count: the 2 frame bytes, not the free byte");

            // Buffer 1 also starts a frame, so it must ALSO get the one free byte.
            Assert.That(BufferByte(1, 1), Is.EqualTo(0x03), "buffer 1 address byte");
            Assert.That(BufferByte(1, 2), Is.EqualTo(0x01), "buffer 1 control byte");
            Assert.That(ByteCount(1), Is.EqualTo(2), "buffer 1 byte count");
        }

        [Test]
        public void ContinuationBlock_GetsDisplacement2()
        {
            // A long frame split over two blocks: the first ends without REOM (status RSOM only),
            // the second carries the end of the frame.
            ReceiveBlock(new byte[] { 0x03, 0x00, 0x10 }, 0x01);
            ReceiveBlock(new byte[] { 0x00, 0xFB }, 0x02);

            // First block: frame start, one free byte.
            Assert.That(BufferByte(0, 1), Is.EqualTo(0x03));
            Assert.That(BufferByte(0, 3), Is.EqualTo(0x10));
            Assert.That(ByteCount(0), Is.EqualTo(3), "3 bytes received, the free byte not counted");

            // Second block continues the frame: Displacement 2 = 0, data from byte 0.
            Assert.That(BufferByte(1, 0), Is.EqualTo(0x00));
            Assert.That(BufferByte(1, 1), Is.EqualTo(0xFB));
            Assert.That(ByteCount(1), Is.EqualTo(2));

            // The block after a frame end starts a new frame again.
            ReceiveBlock(new byte[] { 0x01, 0x73 }, 0x03);
            Assert.That(BufferByte(2, 1), Is.EqualTo(0x01));
            Assert.That(BufferByte(2, 2), Is.EqualTo(0x73));
        }

        /// <summary>
        /// RECEIVER CONTINUE (a new list after "list empty") does NOT select Displacement 1: the manual
        /// says only RECEIVER START does. A frame that runs on into the new list keeps Displacement 2.
        /// The engine's RECEIVER START sets <c>RX_NextBlockStartsFrame</c>; CONTINUE only calls
        /// <c>SetRXPointer</c>, which is what this test does.
        /// </summary>
        [Test]
        public void ReceiverContinue_InTheMiddleOfAFrame_KeepsDisplacement2()
        {
            // The first block fills up without REOM: the frame goes on.
            ReceiveBlock(new byte[] { 0x03, 0x00, 0x10 }, 0x01);

            // CONTINUE with a new list that starts at list entry 2.
            _blocks.SetRXPointer(ListPointer + 8, 0);
            ReceiveBlock(new byte[] { 0x00, 0xFB }, 0x02);

            Assert.That(BufferByte(2, 0), Is.EqualTo(0x00), "continuation data starts at byte 0");
            Assert.That(BufferByte(2, 1), Is.EqualTo(0xFB));
            Assert.That(ByteCount(2), Is.EqualTo(2));
        }
    }
}
