//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Buses.ATA.Tests
{
    /// <summary>The story of an ATA channel: what a program does with the registers, told as transfers.</summary>
    [TestFixture]
    [Category("ATA")]
    public class AtaTransferStoryTests
    {
        private AtaBus _bus = null!;
        private RamAtaDevice _drive = null!;
        private AtaBusActivitySource _trace = null!;
        private ulong _now;

        /// <summary>A channel with one drive, and its recording on.</summary>
        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _bus = new AtaBus();
            _drive = new RamAtaDevice(new TestAtaConfig(), 0);
            _bus.AttachDevice(_drive, 0);
            _bus.Reset();
            for (int i = 0; i < 512; i++) _drive.Storage[(5 * 512) + i] = (byte)(i ^ 0x5A);
            _trace = (AtaBusActivitySource)_bus.GetBusTrace("IDE", () => _now += 10);
            _trace.SetTracing(true);
        }

        /// <summary>A read of one sector: what is said, in order, and the bytes of the drive's store.</summary>
        [Test]
        public void ARead_IsToldStepByStep()
        {
            Command(0x40, 5, 1, AtaCommand.ReadSectors);
            byte[] data = new byte[512];
            for (int i = 0; i < 512; i += 2)
            {
                ushort word = _bus.ReadData();
                data[i] = (byte)word;
                data[i + 1] = (byte)(word >> 8);
            }

            Assert.That(_trace.Transfers, Has.Count.EqualTo(1));
            BusTransfer read = _trace.Transfers[0];
            Assert.That(read.What, Does.EndWith(" 0: read 1 block from block 5").IgnoreCase);
            Assert.That(read.Result, Is.EqualTo("OK"));
            Assert.That(read.IsFinished, Is.True);
            Assert.That(read.IsFailed, Is.False);
            Assert.That(read.Block, Is.EqualTo(5));
            Assert.That(read.DataFromDevice, Is.EqualTo(data));
            Assert.That(data[1], Is.EqualTo(1 ^ 0x5A));
            string who = _trace.MemberName(0);
            Assert.That(Steps(read), Is.EqualTo(new[]
            {
                "computer says where and how much: 1 block from block 5",
                "computer gives the command: read 1 block from block 5 (READ SECTORS)",
                who + " sends 512 bytes of data",
            }));
        }

        /// <summary>Registers a program writes to find out who is there are no part of the next command.</summary>
        [Test]
        public void ALookForDrives_IsNoPartOfTheCommandAfterIt()
        {
            _bus.WriteRegister(AtaRegister.SectorCount, 0x55);
            _bus.WriteRegister(AtaRegister.LbaLow, 0xAA);
            _bus.ReadRegister(AtaRegister.SectorCount);
            Command(0x40, 5, 1, AtaCommand.ReadSectors);

            BusTransfer read = _trace.Transfers[0];
            Assert.That(read.Steps[0].Record, Is.EqualTo(4), "the write of the count, after two writes and a read");
            Assert.That(read.Steps[0].Text, Is.EqualTo("says where and how much: 1 block from block 5"));
        }

        /// <summary>
        /// Patterns written to a second drive that is not there, as a PC's start-up program does, are no part of the
        /// command that comes long after them: it begins with the registers written for it.
        /// </summary>
        [Test]
        public void ALookForADriveThatIsNotThere_IsNoPartOfTheCommandAfterIt()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0xB0);
            _bus.WriteRegister(AtaRegister.SectorCount, 0x55);
            _bus.WriteRegister(AtaRegister.LbaLow, 0xAA);
            long before = _trace.Recorder.Get(_trace.Recorder.Count - 1).Number;
            Command(0xE0, 5, 1, AtaCommand.ReadSectors);
            Assert.That(_trace.Transfers[0].FirstRecord, Is.EqualTo(before + 1), string.Join(" | ", Steps(_trace.Transfers[0])));
            Assert.That(_trace.Transfers[0].What, Does.Contain("block 5"));
        }

        /// <summary>A command the drive does not know ends as a problem, with the reason of the Error register.</summary>
        [Test]
        public void ACommandThatIsRefused_IsAProblem()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0xA0);
            _bus.WriteRegister(AtaRegister.Command, 0x9F);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            byte status = _bus.ReadRegister(AtaRegister.Status);
            Assert.That(status & 1, Is.EqualTo(1), "the drive says ERR");
            byte error = _bus.ReadRegister(AtaRegister.Error);

            BusTransfer refused = _trace.Transfers[0];
            Assert.That(refused.IsFailed, Is.True, refused.Result);
            Assert.That(error & 4, Is.EqualTo(4), "ABRT");
            Assert.That(refused.Cause, Is.Not.Empty);
            TestContext.Out.WriteLine(refused.What + ": " + refused.Cause);
        }

        /// <summary>Who is on the cable.</summary>
        [Test]
        public void TheMembers_AreTheComputerAndTheDrive()
        {
            List<BusMember> members = new List<BusMember>();
            _trace.ReadMembers(members);
            Assert.That(members, Has.Count.EqualTo(2));
            Assert.That(members[0].Kind, Is.EqualTo(BusMemberKind.Computer));
            Assert.That(members[1].Number, Is.Zero);
        }

        private void Command(byte head, byte block, byte count, AtaCommand command)
        {
            _bus.WriteRegister(AtaRegister.SectorCount, count);
            _bus.WriteRegister(AtaRegister.LbaLow, block);
            _bus.WriteRegister(AtaRegister.LbaMid, 0);
            _bus.WriteRegister(AtaRegister.LbaHigh, 0);
            _bus.WriteRegister(AtaRegister.DriveHead, head);
            _bus.WriteRegister(AtaRegister.Command, (byte)command);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
        }

        private string[] Steps(BusTransfer transfer)
        {
            string[] steps = new string[transfer.Steps.Count];
            for (int i = 0; i < steps.Length; i++) steps[i] = _trace.MemberName(transfer.Steps[i].Member) + " " + transfer.Steps[i].Text;
            return steps;
        }
    }
}
