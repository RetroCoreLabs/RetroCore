//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// The read-only diagnostic values of the HDLC card that D100's debugger shows in its
    /// "HDLC" section (ND100Machine.Dap.cs).
    /// </summary>
    /// <remarks>
    /// Added 2026-12-06 for BUGS.md "D100's HDLC line 2 goes silent until RetroCore is restarted":
    /// when the line hangs, these values must tell whether the card's receiver, receive DMA and
    /// receive interrupt are on, so they have to follow what the CPU wrote to the card.
    /// The card is made with an empty proxy string, so no TCP port is opened.
    /// </remarks>
    public class TestNDHDLCDiagnostics
    {
        // Register 9 = write receiver transfer control (see TestNDHDLC registerMap).
        private const int WriteReceiverTransferControl = 9;

        // Bits of the receiver transfer control register (HDLC\Enums.cs RTCBits).
        private const int EnableReceiver = 1 << 2;
        private const int EnableReceiverDMA = 1 << 3;
        private const int DMAModuleIE = 1 << 4;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
        }

        [Test]
        public void NewCard_HasNoReceiveBlock_AndNothingWaiting()
        {
            NDBusHDLC hdlc = new NDBusHDLC(1, "");

            Assert.That(hdlc.DiagRxBlockKey, Is.EqualTo(-1), "a new card holds no receive block");
            Assert.That(hdlc.DiagRxBlockByteCount, Is.EqualTo(-1), "a new card holds no receive block");
            Assert.That(hdlc.DiagTcpBytesWaiting, Is.EqualTo(0), "nothing has arrived on the line");
            Assert.That(hdlc.DiagRxListPointer, Is.EqualTo(0u), "the CPU has given no receive list yet");
        }

        [Test]
        public void NewCard_AllFrameCountersZero_AndNoSendBlock()
        {
            // Added 2026-12-08: the counters that tell, in a live stall, where incoming frames went
            // and whether the card still sends. A new card has seen and sent nothing.
            NDBusHDLC hdlc = new NDBusHDLC(1, "");

            Assert.That(hdlc.DiagFramesCompleted, Is.EqualTo(0));
            Assert.That(hdlc.DiagFramesDelivered, Is.EqualTo(0));
            Assert.That(hdlc.DiagFramesBadFcs, Is.EqualTo(0));
            Assert.That(hdlc.DiagFramesNoBuffer, Is.EqualTo(0));
            Assert.That(hdlc.DiagDropsReceiverInactive, Is.EqualTo(0));
            Assert.That(hdlc.DiagBytesDroppedReceiverInactive, Is.EqualTo(0));
            Assert.That(hdlc.DiagFramesSent, Is.EqualTo(0));
            Assert.That(hdlc.DiagTxListPointer, Is.EqualTo(0u), "the CPU has given no transmit list yet");
            Assert.That(hdlc.DiagTxBlockKey, Is.EqualTo(-1), "a new card holds no transmit block");
            Assert.That(hdlc.DiagSenderState, Is.Not.EqualTo("none"), "the send engine exists from the start");
        }

        [Test]
        public void ReceiverControl_ShowsWhatTheCpuWrote()
        {
            NDBusHDLC hdlc = new NDBusHDLC(1, "");

            hdlc.Write(WriteReceiverTransferControl, (ushort)(EnableReceiver | EnableReceiverDMA | DMAModuleIE));

            int rxCtl = hdlc.DiagReceiverControl;
            Assert.That(rxCtl & EnableReceiver, Is.EqualTo(EnableReceiver), "receiver on");
            Assert.That(rxCtl & EnableReceiverDMA, Is.EqualTo(EnableReceiverDMA), "receive DMA on");
            Assert.That(rxCtl & DMAModuleIE, Is.EqualTo(DMAModuleIE), "DMA module interrupt enabled");

            hdlc.Write(WriteReceiverTransferControl, 0);

            Assert.That(hdlc.DiagReceiverControl & (EnableReceiver | EnableReceiverDMA | DMAModuleIE), Is.EqualTo(0),
                "receiver, receive DMA and its interrupt all off after writing 0");
        }
    }
}
