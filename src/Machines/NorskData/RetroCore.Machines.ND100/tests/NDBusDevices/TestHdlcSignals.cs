//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.NDBus.HDLC;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// The HDLC card's own signal block (<see cref="HdlcSignals"/>), which does the work the COM5025 chip's pins and
    /// registers did for the card. Each rule here is the one the chip model followed
    /// (Emulated.HW/SMC/COM/COM5025/COM5025.cs: Reset, SetInputPinValue, SetReceiverStatus, Read, Write).
    /// </summary>
    [TestFixture]
    public class TestHdlcSignals
    {
        private HdlcSignals signals = null!;
        private List<(HdlcSignalOut Signal, bool Value)> reports = null!;

        [SetUp]
        public void SetUp()
        {
            signals = new HdlcSignals();
            reports = new List<(HdlcSignalOut, bool)>();
            signals.OnSignalChanged += (s, v) => reports.Add((s, v));
        }

        [Test]
        public void Reset_RaisesTbmt_AndClearsTheRegistersWithoutAnEdge()
        {
            signals.WriteMode(0x12);
            signals.WriteSync(0x34);
            signals.WriteLength(0x56);
            signals.WriteTxControl(0x05);
            signals.SetRXE(true);
            signals.SetRXA(true);
            signals.SetTXE(true);
            signals.SetRxStatus(HdlcSignals.RxStatusRSOM | HdlcSignals.RxStatusREOM);
            reports.Clear();

            signals.Reset();

            Assert.That(reports, Is.EqualTo(new[] { (HdlcSignalOut.TBMT, true) }), "only TBMT is reported");
            Assert.That(signals.TBMT, Is.True);
            Assert.That(signals.Mode, Is.EqualTo(0));
            Assert.That(signals.Sync, Is.EqualTo(0));
            Assert.That(signals.Length, Is.EqualTo(0));
            Assert.That(signals.TxControl, Is.EqualTo(0));
            Assert.That(signals.RxStatus, Is.EqualTo(0));
            Assert.That(signals.RXE, Is.False);
            Assert.That(signals.TXE, Is.False);
            // The inputs drop without an edge, so the outputs they drive keep their state.
            Assert.That(signals.RXA, Is.True, "RXA kept");
            Assert.That(signals.RSA, Is.True, "RSA kept");
            Assert.That(signals.TXA, Is.True, "TXA kept");
        }

        [Test]
        public void ReceiverEnableLow_ResetsRdaRsaRxa_OnEveryLowWrite()
        {
            signals.SetRXE(false);
            Assert.That(reports, Is.EqualTo(new[]
            {
                (HdlcSignalOut.RDA, false),
                (HdlcSignalOut.RSA, false),
                (HdlcSignalOut.RXA, false),
            }), "a low write with receive enable already low still resets the three");

            reports.Clear();
            signals.SetRXE(true);
            Assert.That(reports, Is.Empty, "a high write reports nothing");
        }

        [Test]
        public void ReceiverEnableLow_ClearsTheEndOfMessageGroup_KeepsRsomAndRerr()
        {
            signals.SetRxStatus(0xFF);
            signals.SetRXE(false);
            Assert.That(signals.RxStatus, Is.EqualTo(HdlcSignals.RxStatusRSOM | HdlcSignals.RxStatusRERR));
        }

        [Test]
        public void RxStatus_RsaRisesOnlyWhenABitOtherThanRsomRises()
        {
            signals.SetRxStatus(HdlcSignals.RxStatusRSOM);
            Assert.That(reports, Is.Empty, "RSOM alone does not raise RSA");

            signals.SetRxStatus(HdlcSignals.RxStatusRSOM | HdlcSignals.RxStatusREOM);
            Assert.That(reports, Is.EqualTo(new[] { (HdlcSignalOut.RSA, true) }));

            reports.Clear();
            signals.SetRxStatus(HdlcSignals.RxStatusRSOM | HdlcSignals.RxStatusREOM);
            Assert.That(reports, Is.Empty, "the same status again: no bit rises, no RSA");
        }

        [Test]
        public void ReadRxStatus_ReturnsTheByte_ThenClearsTheGroupAndDropsRsa()
        {
            signals.SetRxStatus(HdlcSignals.RxStatusRSOM | HdlcSignals.RxStatusREOM);
            reports.Clear();

            Assert.That(signals.ReadRxStatus(), Is.EqualTo(3));
            Assert.That(signals.RxStatus, Is.EqualTo(HdlcSignals.RxStatusRSOM));
            Assert.That(reports, Is.EqualTo(new[] { (HdlcSignalOut.RSA, false) }));
            Assert.That(signals.ReadRxStatus(), Is.EqualTo(1));
        }

        [Test]
        public void ReadRxData_IsZero_AndDropsRda()
        {
            Assert.That(signals.ReadRxData(), Is.EqualTo(0));
            Assert.That(reports, Is.EqualTo(new[] { (HdlcSignalOut.RDA, false) }));
        }

        [Test]
        public void TxData_DropsTbmt_AndNothingRaisesItAgain()
        {
            signals.Reset();
            reports.Clear();

            signals.WriteTxData();

            Assert.That(signals.TBMT, Is.False);
            Assert.That(reports, Is.EqualTo(new[] { (HdlcSignalOut.TBMT, false) }));
        }

        [Test]
        public void TxControl_Bit7ReadsBack0_AndStartOfMessageClearsUnderrun()
        {
            signals.WriteTxControl(0xFE);
            Assert.That(signals.TxControl, Is.EqualTo(0x7E));
            Assert.That(reports, Is.Empty, "no start of message: underrun not touched");

            signals.WriteTxControl(HdlcSignals.TxControlTSOM);
            Assert.That(reports, Is.EqualTo(new[] { (HdlcSignalOut.TXU, false) }));
        }

        [Test]
        public void TransmitterActive_FollowsTransmitterEnable()
        {
            signals.SetTXE(true);
            Assert.That(signals.TXA, Is.True);
            signals.SetTXE(false);
            Assert.That(signals.TXA, Is.False);
            Assert.That(reports, Is.EqualTo(new[] { (HdlcSignalOut.TXA, true), (HdlcSignalOut.TXA, false) }));
        }

        [Test]
        public void TwoBlocks_AreIndependent()
        {
            var other = new HdlcSignals();
            other.Reset();
            other.WriteMode(0x77);
            Assert.That(signals.TBMT, Is.False);
            Assert.That(signals.Mode, Is.EqualTo(0));
        }
    }
}
