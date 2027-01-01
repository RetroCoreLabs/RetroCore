//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Buses.IEC.Tests;

/// <summary>
/// The bus's trace groups its bytes into what a user calls them: a LOAD, a SAVE, a disk command.
/// </summary>
[TestFixture]
public class IecTransferTests
{
    private IECBus _bus = null!;
    private IBusTraceSource _trace = null!;
    private IBusTransferSource _source = null!;
    private IecTraffic _traffic = null!;

    /// <summary>A bus with a computer and a drive 8, its trace on.</summary>
    [SetUp]
    public void SetUp()
    {
        _bus = new IECBus();
        _traffic = new IecTraffic(_bus, 8);
        _trace = _bus.GetBusTrace("IEC", null);
        _source = (IBusTransferSource)_trace;
        _trace.SetTracing(true);
    }

    /// <summary>A LOAD is one transfer with its name, its bytes, its result and its steps.</summary>
    [Test]
    public void ALoad_IsOneTransfer()
    {
        _traffic.Load("GAME", new byte[] { 0x01, 0x08, 0x41, 0x42 });

        Assert.That(_source.Transfers, Has.Count.EqualTo(1));
        BusTransfer load = _source.Transfers[0];
        Assert.That(load.What, Is.EqualTo("LOAD \"GAME\" from drive 8"));
        Assert.That(load.DataFromDevice, Is.EqualTo(new byte[] { 0x01, 0x08, 0x41, 0x42 }));
        Assert.That((load.Member, load.Channel, load.BytesFromDevice, load.BytesToDevice), Is.EqualTo((8, 0, 4L, 0L)));
        Assert.That((load.How, load.Result, load.IsFinished, load.IsFailed), Is.EqualTo(("normal", "OK", true, false)));
        Assert.That(Steps(load), Is.EqualTo(new[]
        {
            "computer opens channel 0 with the name \"GAME\"",
            "drive 8 sends 4 bytes",
            "computer closes the channel",
        }));
    }

    /// <summary>Its records read as line changes and bytes, for the picture of the lines.</summary>
    [Test]
    public void ItsRecords_ReadAsLineChangesAndBytes()
    {
        IBusLineSource lines = (IBusLineSource)_trace;
        _traffic.Command(0x28, 0xF0);
        _bus.NoteFastByte(8, 0x02, true);

        BusTraceRecord first = _trace.LineRecorder!.Get(0);
        Assert.That(lines.TryReadByte(in first, out _), Is.False);
        Assert.That(lines.TryReadChange(in first, out BusLineChange change), Is.True);
        Assert.That((lines.LineNames[change.Line], change.Member, change.Pulls, change.LinesLow), Is.EqualTo(("DATA", 8, true, 4u)));

        List<string> bytes = new List<string>();
        for (int i = 0; i < _trace.Recorder.Count; i++)
        {
            BusTraceRecord record = _trace.Recorder.Get(i);
            Assert.That(lines.TryReadChange(in record, out _), Is.False);
            if (lines.TryReadByte(in record, out BusByteMark mark)) bytes.Add(mark.Value.ToString("X2") + " " + mark.Name + " " + mark.Member + " " + mark.LinesNotMoved);
        }
        Assert.That(bytes, Is.EqualTo(new[] { "28 LISTEN 8 -1 0", "F0 OPEN 0 -1 0", "02  8 12" }));
    }

    /// <summary>LOAD"$" is called what it is.</summary>
    [Test]
    public void ADollarSign_IsADirectory()
    {
        _traffic.Load("$", new byte[] { 0x01, 0x04 });

        Assert.That(_source.Transfers[0].What, Is.EqualTo("Directory of drive 8"));
    }

    /// <summary>A drive that is told to talk and sends nothing has no such file.</summary>
    [Test]
    public void ALoadWithNoBytes_FailsWithFileNotFound()
    {
        _traffic.Load("NONE", new byte[0]);

        BusTransfer load = _source.Transfers[0];
        Assert.That(load.IsFailed, Is.True);
        Assert.That(load.Result, Is.EqualTo("nothing came: file not found"));
    }

    /// <summary>
    /// A LOAD of a file a 1541 does not have, as recorded from a C64: the drive lets go of CLK and sends
    /// nothing, the C64 answers once and gives up, and nothing more moves on the bus. The LOAD ends when
    /// the time the computer waits has passed, not when the bus is next used.
    /// </summary>
    [Test]
    public void ALoadTheDriveAnswersWithNothing_EndsWhenTheComputerHasGivenUp()
    {
        _bus.AttachWake(NoWake, 985248);
        IecRecording.Load("c64-1541-file-not-found").Drive(_traffic.Computer);

        Assert.That(_source.Transfers, Has.Count.EqualTo(1));
        Assert.That(_source.Transfers[0].IsFinished, Is.False, "the computer still waits");
        _bus.Clock(new SchedulerTick(0, 0, 400));
        Assert.That(_source.Transfers[0].IsFinished, Is.False, "0.4 ms: the computer may still wait");
        _bus.Clock(new SchedulerTick(0, 0, 700));

        BusTransfer load = _source.Transfers[0];
        Assert.That((load.What, load.IsFinished, load.IsFailed, load.Result),
            Is.EqualTo(("LOAD \"NOTHING\" from drive 8", true, true, "nothing came: file not found")));
    }

    /// <summary>A LOAD whose bytes came is not ended by the wait: its last byte followed the computer's answer.</summary>
    [Test]
    public void ALoadWithBytes_IsNotEndedByTheWait()
    {
        _bus.AttachWake(NoWake, 985248);
        _traffic.Load("A", new byte[] { 0x01, 0x08, 0x00 });
        BusTransfer load = _source.Transfers[0];
        string result = load.Result;
        int count = _trace.Recorder.Count;

        _bus.Clock(new SchedulerTick(0, 0, 5000));

        Assert.That((load.IsFailed, load.Result, _trace.Recorder.Count), Is.EqualTo((false, result, count)));
    }

    /// <summary>A SAVE counts the bytes that go to the drive, not its name.</summary>
    [Test]
    public void ASave_CountsTheBytesToTheDrive()
    {
        _traffic.Command(0x28, 0xF1);
        _traffic.Send("MINE");
        _traffic.Command(0x3F);
        _traffic.Command(0x28, 0x61);
        _traffic.Send(new byte[] { 1, 8, 0x99 });
        _traffic.Command(0x3F);
        _traffic.Command(0x28, 0xE1);
        _traffic.Command(0x3F);

        BusTransfer save = _source.Transfers[0];
        Assert.That(save.What, Is.EqualTo("SAVE \"MINE\" to drive 8"));
        Assert.That(save.DataToDevice, Is.EqualTo(new byte[] { 1, 8, 0x99 }));
        Assert.That((save.IsFinished, save.IsFailed, save.Result), Is.EqualTo((true, false, "sent")));
    }

    /// <summary>The error channel: a number from 20 on is an error, 73 (the version text) and 00 are not.</summary>
    /// <param name="text">What the drive sends.</param>
    /// <param name="failed">Whether it is an error.</param>
    [TestCase("21,READ ERROR,18,00", true)]
    [TestCase("73,CBM DOS V2.6 1541,00,00", false)]
    [TestCase("00, OK,00,00", false)]
    public void AStatus_IsReadAsText(string text, bool failed)
    {
        _traffic.Command(0x48, 0x6F);
        _traffic.Receive(Encoding.ASCII.GetBytes(text + "\r"));
        _traffic.Command(0x5F);

        BusTransfer status = _source.Transfers[0];
        Assert.That((status.What, status.Result, status.IsFailed), Is.EqualTo(("Status of drive 8", text, failed)));
    }

    /// <summary>Memory writes that follow each other in the drive's memory are one transfer.</summary>
    [Test]
    public void MemoryWritesInARow_AreOneTransfer()
    {
        MemoryWrite(0x0300, 1, 2, 3);
        MemoryWrite(0x0303, 4, 5);
        MemoryWrite(0x0500, 6);

        Assert.That(_source.Transfers, Has.Count.EqualTo(2));
        Assert.That(_source.Transfers[0].What, Is.EqualTo("Write $0300 to $0304 in the memory of drive 8"));
        Assert.That(_source.Transfers[0].DataToDevice, Is.EqualTo(new byte[] { 1, 2, 3, 4, 5 }));
        Assert.That(_source.Transfers[1].What, Is.EqualTo("Write $0500 to $0500 in the memory of drive 8"));
        Assert.That(_source.Transfers[1].Id, Is.EqualTo(2));
    }

    /// <summary>A call to a device that is not there is a transfer that failed.</summary>
    [Test]
    public void ACallNobodyAnswers_IsAnError()
    {
        _bus = new IECBus();
        IecController controller = new IecController();
        _bus.AddDevice(controller);
        _trace = _bus.GetBusTrace("IEC", null);
        _trace.SetTracing(true);

        IecRecording.Load("c64-no-device-12").Drive(controller);

        IReadOnlyList<BusTransfer> transfers = ((IBusTransferSource)_trace).Transfers;
        Assert.That(transfers, Has.Count.EqualTo(1));
        Assert.That((transfers[0].Member, transfers[0].Result, transfers[0].IsFailed), Is.EqualTo((12, "nobody answered", true)));
    }

    /// <summary>
    /// The C128's fast LOAD: U0 with $1F and the name, then blocks with a status byte in front, each
    /// byte handed over whole. The status bytes and the count are not counted as data.
    /// </summary>
    [Test]
    public void AFastLoad_IsReadFromTheBytesHandedOver()
    {
        FastLoadCommand("GAME");
        FastBytes(0);
        for (int i = 0; i < 254; i++)
        {
            FastBytes((byte)i);
        }
        FastBytes(0x1F, 3, 0xA1, 0xA2, 0xA3);

        BusTransfer load = _source.Transfers[0];
        Assert.That(load.What, Is.EqualTo("LOAD \"GAME\" from drive 8"));
        Assert.That((load.How, load.Result, load.IsFinished, load.BytesFromDevice), Is.EqualTo(("fast serial", "OK", true, 257L)));
        Assert.That(load.DataFromDevice![254], Is.EqualTo(0xA1));
    }

    /// <summary>A block status of 2 in front of the first block is a file that is not there.</summary>
    [Test]
    public void AFastLoad_WithStatus2First_IsFileNotFound()
    {
        FastLoadCommand("NONE");
        FastBytes(2);

        BusTransfer load = _source.Transfers[0];
        Assert.That((load.Result, load.IsFailed, load.BytesFromDevice), Is.EqualTo(("file not found", true, 0L)));
    }

    /// <summary>A drive without fast serial lets the question for a fast LOAD pass: no error.</summary>
    [Test]
    public void AFastLoadTheDriveCannotDo_IsNoError()
    {
        FastLoadCommand("GAME");
        _traffic.Load("GAME", new byte[] { 1, 8, 2 });

        Assert.That((_source.Transfers[0].What, _source.Transfers[0].IsFailed), Is.EqualTo(("Ask drive 8 for a fast LOAD", false)));
        Assert.That(_source.Transfers[1].Result, Is.EqualTo("OK"));
    }

    /// <summary>
    /// The fast byte the C128 sends just before ATN, and the one the drive answers with when it is
    /// told to listen, say that both can go fast; they are no data.
    /// </summary>
    [Test]
    public void TheFastBytesThatAnnounceFastSerial_AreNoData()
    {
        _traffic.Command(0x28, 0xF1);
        _bus.NoteFastByte(8, 0x00, true);
        _traffic.Send("F");
        _bus.NoteFastByte(8, 0xFF, false);
        _traffic.Command(0x3F);
        _traffic.Command(0x28, 0x61);
        _bus.NoteFastByte(8, 0x00, true);
        _bus.NoteFastByte(8, 0x11, false);
        _bus.NoteFastByte(8, 0x22, false);
        _bus.NoteFastByte(8, 0xFF, false);
        _traffic.Command(0x3F);

        BusTransfer save = _source.Transfers[0];
        Assert.That(save.What, Is.EqualTo("SAVE \"F\" to drive 8"));
        Assert.That(save.DataToDevice, Is.EqualTo(new byte[] { 0x11, 0x22 }));
        Assert.That((save.How, save.BytesFromDevice), Is.EqualTo(("fast serial", 0L)));
    }

    /// <summary>A file moved without the bus is a transfer that says so, also when it went wrong.</summary>
    [Test]
    public void AShortcut_IsATransfer_AndSoIsAFailedOne()
    {
        _bus.NoteShortcut(IecShortcut.Load, 8, "GAME", 6002, string.Empty);
        _bus.NoteShortcut(IecShortcut.Load, 8, "NONE", 0, "FILE NOT FOUND");
        _bus.NoteShortcut(IecShortcut.Save, 9, "MINE", 0, "WRITE ERROR");

        IReadOnlyList<BusTransfer> all = _source.Transfers;
        Assert.That((all[0].What, all[0].BytesFromDevice, all[0].Result, all[0].How),
            Is.EqualTo(("LOAD \"GAME\" from drive 8", 6002L, "OK", "shortcut, not on the bus")));
        Assert.That((all[1].FirstRecord, all[1].LastRecord), Is.EqualTo((2L, 2L)));
        Assert.That((all[1].Result, all[1].IsFailed), Is.EqualTo(("FILE NOT FOUND", true)));
        Assert.That((all[2].What, all[2].Result, all[2].IsFailed), Is.EqualTo(("SAVE \"MINE\" to drive 9", "WRITE ERROR", true)));
        Assert.That(_trace.DescribeRecord(_trace.Recorder.Get(1)),
            Is.EqualTo("LOAD \"NONE\" from device 8 did NOT use the bus and failed: FILE NOT FOUND"));
    }

    /// <summary>Clearing the trace clears the transfers and their numbers.</summary>
    [Test]
    public void AfterClear_TheTransfersStartAgain()
    {
        _traffic.Load("A", new byte[] { 1 });
        BusTraceStores.Clear(_trace);
        Assert.That(_source.Transfers, Is.Empty);

        _traffic.Load("B", new byte[] { 1 });

        Assert.That(_source.Transfers, Has.Count.EqualTo(1));
        Assert.That((_source.Transfers[0].Id, _source.Transfers[0].What), Is.EqualTo((1, "LOAD \"B\" from drive 8")));
    }

    /// <summary>A store far too small for a LOAD still gives its transfer whole.</summary>
    [Test]
    public void ATransfer_StaysWhole_WhenTheStoreHasDroppedItsStart()
    {
        BusTraceStores.SetUp(_trace, 5, BusTraceFullMode.KeepNewest);

        _traffic.Load("GAME", new byte[40]);

        Assert.That(_trace.Recorder.Lost, Is.GreaterThan(0));
        Assert.That((_source.Transfers[0].What, _source.Transfers[0].BytesFromDevice), Is.EqualTo(("LOAD \"GAME\" from drive 8", 40L)));
    }

    /// <summary>Only the newest thousand transfers are kept; the numbers go on.</summary>
    [Test]
    public void OnlyTheNewestThousandTransfersStay()
    {
        for (int i = 0; i < 1005; i++)
        {
            _bus.NoteShortcut(IecShortcut.Load, 8, "F", 1, string.Empty);
        }

        Assert.That(_source.Transfers, Has.Count.EqualTo(1000));
        Assert.That((_source.Transfers[0].Id, _source.Transfers[999].Id), Is.EqualTo((6, 1005)));
    }

    private void MemoryWrite(int address, params byte[] data)
    {
        List<byte> command = new List<byte> { (byte)'M', (byte)'-', (byte)'W', (byte)address, (byte)(address >> 8), (byte)data.Length };
        command.AddRange(data);
        _traffic.Command(0x28, 0x6F);
        _traffic.Send(command);
        _traffic.Command(0x3F);
    }

    private void FastLoadCommand(string name)
    {
        List<byte> command = new List<byte> { (byte)'U', (byte)'0', 0x1F };
        command.AddRange(Encoding.ASCII.GetBytes(name));
        _traffic.Command(0x28, 0x6F);
        _traffic.Send(command);
        _traffic.Command(0x3F);
    }

    private void FastBytes(params byte[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            _bus.NoteFastByte(8, values[i], true);
        }
    }

    private static void NoWake()
    {
    }

    private List<string> Steps(BusTransfer transfer)
    {
        List<string> steps = new List<string>();
        for (int i = 0; i < transfer.Steps.Count; i++)
        {
            steps.Add(_source.MemberName(transfer.Steps[i].Member) + " " + transfer.Steps[i].Text);
        }
        return steps;
    }
}
