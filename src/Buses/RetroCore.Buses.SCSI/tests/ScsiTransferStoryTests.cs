//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// The story of the SCSI bus: what goes over the lines, told as transfers. A computer and a device pull the
    /// lines of a real bus as SCSI-2 (X3T9.2/375R revision 10L) section 6.1 says, and the sentences are compared with it.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class ScsiTransferStoryTests
    {
        private const int Computer = 7;

        private const SCSIControl DataOut = 0;
        private const SCSIControl DataIn = SCSIControl.Input;
        private const SCSIControl Command = SCSIControl.Control;
        private const SCSIControl Status = SCSIControl.Control | SCSIControl.Input;
        private const SCSIControl MessageOut = SCSIControl.Message | SCSIControl.Control;
        private const SCSIControl MessageIn = SCSIControl.Message | SCSIControl.Control | SCSIControl.Input;
        private const SCSIControl PhaseLines = SCSIControl.Message | SCSIControl.Control | SCSIControl.Input;

        private static readonly byte[] s_diskAnswer = Answer(0x00, "ACME", "FAST DISK");

        private SCSIBus _bus = null!;
        private ScsiLineHost _computer = null!;
        private ScsiLineHost _device = null!;
        private ScsiBusActivitySource _trace = null!;
        private ulong _now;

        /// <summary>
        /// A bus with two that pull its lines, and its recording on.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _bus = new SCSIBus();
            _computer = new ScsiLineHost(_bus, Computer, "COMPUTER");
            _device = new ScsiLineHost(_bus, 3, "DEVICE");
            _trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", () => _now += 10);
            _trace.SetTracing(true);
        }

        /// <summary>
        /// A read of two blocks: every sentence, in order, and the bytes of each step.
        /// </summary>
        [Test]
        public void ARead_IsToldStepByStep()
        {
            Learn(s_diskAnswer);
            byte[] data = new byte[1024];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 7);
            Select();
            Bytes(MessageOut, 0xC0);
            Bytes(Command, 0x28, 0, 0, 0, 0x08, 0x00, 0, 0, 2, 0);
            Bytes(DataIn, data);
            Finish(0x00);

            IReadOnlyList<BusTransfer> all = _trace.Transfers;
            BusTransfer read = all[all.Count - 1];
            Assert.That(read.What, Is.EqualTo("Disk 3: read 2 blocks from block 2,048"));
            Assert.That(read.Result, Is.EqualTo("OK"));
            Assert.That(read.IsFinished, Is.True);
            Assert.That(read.IsFailed || read.IsNote, Is.False);
            Assert.That(read.Block, Is.EqualTo(2048));
            Assert.That(read.Blocks, Is.EqualTo(2));
            Assert.That(read.DataFromDevice, Is.EqualTo(data));
            Assert.That(read.BytesToDevice, Is.Zero, "a command block is no data");
            Assert.That(Steps(read), Is.EqualTo(new[]
            {
                "computer calls number 3 (selection)",
                "disk 3 answers",
                "computer says which part of the device it is about (IDENTIFY, LUN 0, may disconnect)",
                "computer gives the command: read 2 blocks from block 2,048 (READ(10))",
                "disk 3 sends 1,024 bytes of data",
                "disk 3 says how it went: well (GOOD)",
                "disk 3 says that it is done (COMMAND COMPLETE)",
            }));
            Assert.That(read.Steps[3].Raw, Is.EqualTo(new byte[] { 0x28, 0, 0, 0, 0x08, 0x00, 0, 0, 2, 0 }));
            Assert.That(read.Steps[4].LastRecord, Is.GreaterThan(read.Steps[4].Record), "the step ends with its last byte");

            List<BusMember> members = new List<BusMember>();
            _trace.ReadMembers(members);
            Assert.That(members[1].Name + ", " + members[1].Detail + ", " + members[1].Kind, Is.EqualTo("Disk 3, ACME FAST DISK, Disk"));
        }

        /// <summary>
        /// A failed read is a note until the computer has asked why, and a problem when the answer is a
        /// fault.
        /// </summary>
        [Test]
        public void AFault_IsExplainedByTheSenseData()
        {
            Learn(s_diskAnswer);
            Select();
            Bytes(Command, 0x08, 0, 0, 5, 1, 0);
            Finish(0x02);
            IReadOnlyList<BusTransfer> all = _trace.Transfers;
            int failed = all.Count - 1;
            Assert.That(all[failed].IsFailed, Is.False, "not known yet");
            Assert.That(all[failed].IsNote, Is.True);
            Assert.That(all[failed].Cause, Does.Contain("has not asked for the reason"));

            byte[] sense = new byte[18];
            sense[0] = 0x70;
            sense[2] = 0x03;        // MEDIUM ERROR, table 69
            sense[7] = 10;
            sense[12] = 0x11;       // UNRECOVERED READ ERROR, table 71
            Select();
            Bytes(Command, 0x03, 0, 0, 0, 18, 0);
            Bytes(DataIn, sense);
            Finish(0x00);

            all = _trace.Transfers;
            Assert.That(all[failed].IsFailed, Is.True);
            Assert.That(all[failed].IsNote, Is.False);
            Assert.That(all[failed].Cause, Does.Not.Contain("has not asked"));
            Assert.That(all[failed].Cause, Is.EqualTo(ScsiPlainWords.Cause(0x31100)));
        }

        /// <summary>
        /// A number nobody has: the computer gives up, which is worth a note and no fault.
        /// </summary>
        [Test]
        public void ACallNobodyAnswers_IsANote()
        {
            _computer.SetData(0x80);
            _computer.SetControl(SCSIControl.Busy, SCSIControl.Busy);
            _computer.SetControl(SCSIControl.Select, SCSIControl.Select);
            _computer.SetData(0x82);
            _computer.SetControl(0, SCSIControl.Busy);
            Assert.That(_trace.Transfers[0].What, Is.EqualTo("The computer calls number 1"), "while it waits");
            List<BusMember> members = new List<BusMember>();
            _trace.ReadMembers(members);
            Assert.That(members[0].State, Is.EqualTo("calls device 1"), "nobody answered yet, so it talks with nobody");
            _computer.ReleaseAll();

            BusTransfer call = _trace.Transfers[0];
            Assert.That(call.What, Is.EqualTo("The computer calls number 1"));
            Assert.That(call.Result, Is.EqualTo("nobody answers"));
            Assert.That(call.Cause, Is.EqualTo("No device answered to number 1."));
            Assert.That(call.IsNote, Is.True);
            Assert.That(call.IsFailed, Is.False);
        }

        /// <summary>
        /// A device that lets go of the bus and calls back is one transfer, not two.
        /// </summary>
        [Test]
        public void ADeviceThatLetsGo_GoesOnWithTheSameTransfer()
        {
            Learn(s_diskAnswer);
            int before = _trace.Transfers.Count;
            Select();
            Bytes(MessageOut, 0xC0);
            Bytes(Command, 0x08, 0, 0, 9, 1, 0);
            Bytes(MessageIn, 0x04);
            _device.ReleaseAll();
            Assert.That(_trace.Transfers, Has.Count.EqualTo(before + 1));
            Assert.That(_trace.Transfers[before].IsFinished, Is.False);

            // Reselection, 6.1.4.1: the device wins the bus and calls the computer with I/O.
            _device.SetData(0x08);
            _device.SetControl(SCSIControl.Busy, SCSIControl.Busy);
            _device.SetControl(SCSIControl.Select | SCSIControl.Input, SCSIControl.Select | SCSIControl.Input);
            _device.SetData(0x88);
            _device.SetControl(0, SCSIControl.Busy);
            _computer.SetControl(SCSIControl.Busy, SCSIControl.Busy);
            _device.SetControl(SCSIControl.Busy, SCSIControl.Busy);
            _device.SetControl(0, SCSIControl.Select);
            _device.SetData(0);
            _computer.SetControl(0, SCSIControl.Busy);
            Bytes(MessageIn, 0x80);
            Bytes(DataIn, new byte[512]);
            Finish(0x00);

            Assert.That(_trace.Transfers, Has.Count.EqualTo(before + 1));
            BusTransfer read = _trace.Transfers[before];
            Assert.That(read.Result, Is.EqualTo("OK"));
            Assert.That(read.BytesFromDevice, Is.EqualTo(512));
            Assert.That(read.How, Is.EqualTo("the bus was free once while it worked"));
            Assert.That(string.Join("|", Steps(read)), Does.Contain("disk 3 lets go of the bus").And.Contain("disk 3 calls the computer back"));
        }

        /// <summary>
        /// A reset in the middle of a transfer breaks it off.
        /// </summary>
        [Test]
        public void AResetBreaksOffWhatGoesOn()
        {
            Select();
            Bytes(Command, 0x08, 0, 0, 9, 1, 0);
            _computer.SetControl(SCSIControl.Reset, SCSIControl.Reset);

            IReadOnlyList<BusTransfer> all = _trace.Transfers;
            Assert.That(all, Has.Count.EqualTo(2));
            Assert.That(all[0].IsFailed, Is.True);
            Assert.That(all[0].Cause, Is.EqualTo("The bus was reset before the work was done."));
            Assert.That(all[1].What, Does.StartWith("The bus is reset"));
        }

        /// <summary>
        /// Forgetting the recording forgets the story, and the events name how a transfer ended.
        /// </summary>
        [Test]
        public void ClearAndEvents()
        {
            Learn(s_diskAnswer);
            _trace.Recorder.Clear();
            Assert.That(_trace.Transfers, Is.Empty);

            BusTraceFilterTerm error = new BusTraceFilterTerm("error", new string[0]);
            BusTraceFilterTerm end = new BusTraceFilterTerm("transfer-end", new string[0]);
            Assert.That(_trace.CheckEventTerm(in end, out string why), Is.True, why);
            Select();
            Bytes(Command, 0x00, 0, 0, 0, 0, 0);
            BusTraceRecord last = _trace.Recorder.Get(_trace.Recorder.Count - 1);
            Assert.That(_trace.EventMatches(new[] { end }, in last), Is.False);
            int ended = 0;
            _trace.Recorder.Recorded = (in BusTraceRecord record) =>
            {
                if (_trace.EventMatches(new[] { end }, in record)) ended++;
                Assert.That(_trace.EventMatches(new[] { error }, in record), Is.False);
            };
            Finish(0x00);
            Assert.That(ended, Is.EqualTo(1));
        }

        private static byte[] Answer(byte type, string maker, string name)
        {
            byte[] answer = new byte[36];
            answer[0] = type;
            answer[4] = 31;
            System.Text.Encoding.ASCII.GetBytes(maker.PadRight(8)).CopyTo(answer, 8);
            System.Text.Encoding.ASCII.GetBytes(name.PadRight(16)).CopyTo(answer, 16);
            return answer;
        }

        // INQUIRY, so the story knows what number 3 is.
        private void Learn(byte[] answer)
        {
            Select();
            Bytes(Command, 0x12, 0, 0, 0, 36, 0);
            Bytes(DataIn, answer);
            Finish(0x00);
        }

        // Arbitration and selection, 6.1.2 and 6.1.3.
        private void Select()
        {
            _computer.SetData(1 << Computer);
            _computer.SetControl(SCSIControl.Busy, SCSIControl.Busy);
            _computer.SetControl(SCSIControl.Select, SCSIControl.Select);
            _computer.SetData((1 << Computer) | (1 << 3));
            _computer.SetControl(0, SCSIControl.Busy);
            _device.SetControl(SCSIControl.Busy, SCSIControl.Busy);
            _computer.SetControl(0, SCSIControl.Select);
            _computer.SetData(0);
        }

        // Bytes with REQ and ACK, 6.1.5.1.
        private void Bytes(SCSIControl phase, params byte[] bytes)
        {
            _device.SetControl(phase, PhaseLines);
            ScsiLineHost sender = (phase & SCSIControl.Input) != 0 ? _device : _computer;
            for (int i = 0; i < bytes.Length; i++)
            {
                if (sender == _device) _device.SetData(bytes[i]);
                _device.SetControl(SCSIControl.Request, SCSIControl.Request);
                if (sender == _computer) _computer.SetData(bytes[i]);
                _computer.SetControl(SCSIControl.Acknowledge, SCSIControl.Acknowledge);
                _device.SetControl(0, SCSIControl.Request);
                sender.SetData(0);
                _computer.SetControl(0, SCSIControl.Acknowledge);
            }
        }

        private void Finish(byte status)
        {
            Bytes(Status, status);
            Bytes(MessageIn, 0x00);
            _device.ReleaseAll();
        }

        private string[] Steps(BusTransfer transfer)
        {
            string[] steps = new string[transfer.Steps.Count];
            for (int i = 0; i < steps.Length; i++) steps[i] = _trace.MemberName(transfer.Steps[i].Member) + " " + transfer.Steps[i].Text;
            return steps;
        }
    }
}
