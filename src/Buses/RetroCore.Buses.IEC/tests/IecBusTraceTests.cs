//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.IEC.Tests;

/// <summary>What the bus's trace keeps and how it reads, fed with recorded traffic.</summary>
[TestFixture]
public class IecBusTraceTests
{
    /// <summary>
    /// GEOS's own transfer code reads as one plain line saying it is not the byte protocol; the fast
    /// byte before the UNLISTEN reads as eight SRQ pulses.
    /// </summary>
    [Test]
    public void TrafficThatIsNoByte_IsSaidInWords()
    {
        IECBus bus = new IECBus();
        IecController controller = new IecController();
        bus.AddDevice(controller);
        IBusTraceSource trace = bus.GetBusTrace("IEC", null);
        Assert.That(trace.TrySetFilter("kind:bytes", out string error), Is.True, error);
        trace.SetTracing(true);

        IecRecording.Load("c128-geos-own-transfer").Drive(controller);

        List<string> lines = new List<string>();
        for (int i = 0; i < trace.Recorder.Count; i++)
        {
            lines.Add(trace.DescribeRecord(trace.Recorder.Get(i)));
        }
        Assert.That(lines, Is.EqualTo(new[]
        {
            "end of traffic that is not the standard byte protocol: 0 CLK and 8 SRQ pulses (SRQ clocks fast serial)",
            "under ATN: UNLISTEN ($3F)",
            "not the standard byte protocol from here: a program's own transfer code or fast serial, no bytes read",
        }));
    }

    /// <summary>
    /// A line record names who pulls, also when the line was low already; and the state of the lines
    /// says who holds each.
    /// </summary>
    [Test]
    public void ALineRecord_NamesWhoPulls()
    {
        IECBus bus = new IECBus();
        IecTraffic traffic = new IecTraffic(bus, 8);
        IBusTraceSource trace = bus.GetBusTrace("IEC", null);
        trace.SetTracing(true);

        traffic.Computer.SetDataOut(true);
        traffic.Device.Pull(IECLine.Data, true);
        traffic.Computer.SetDataOut(false);
        List<BusLineState> lines = new List<BusLineState>();
        ((IBusLineSource)trace).ReadLines(lines);
        traffic.Device.Pull(IECLine.Data, false);

        Assert.That(Words(trace, trace.LineRecorder!), Is.EqualTo(new[]
        {
            "DATA pulled low by the computer; lines now DATA low",
            "drive 8 pulls DATA too, it was low already; lines now DATA low",
            "the computer lets go of DATA, somebody else still holds it; lines now DATA low",
            "DATA released by drive 8; lines now all released",
        }));
        Assert.That(lines[2].Name, Is.EqualTo("DATA"));
        Assert.That(lines[2].Holders, Is.EqualTo(new[] { 8 }));
        Assert.That(trace.Recorder.Count, Is.Zero, "line changes have a store of their own");
    }

    /// <summary>
    /// Thousands of line changes push out none of the commands and bytes: each store drops its own
    /// oldest records.
    /// </summary>
    [Test]
    public void LineChanges_NeverPushOutBytes()
    {
        IECBus bus = new IECBus();
        IecTraffic traffic = new IecTraffic(bus, 8);
        IBusTraceSource trace = bus.GetBusTrace("IEC", null);
        BusTraceStores.SetUp(trace, 100, trace.Recorder.Mode);
        trace.SetTracing(true);

        traffic.Load("GAME", new byte[] { 1, 8, 0x55 });

        Assert.That(trace.Recorder.Mode, Is.EqualTo(BusTraceFullMode.KeepNewest));
        Assert.That(trace.LineRecorder!.Lost, Is.GreaterThan(0));
        Assert.That(trace.Recorder.Lost, Is.Zero);
        Assert.That(trace.DescribeRecord(trace.Recorder.Get(0)), Is.EqualTo("under ATN: LISTEN device 8 ($28)"));
        Assert.That(trace.LineRecorder.Get(99).Number, Is.GreaterThan(trace.Recorder.Get(0).Number), "one counter numbers both");
    }

    /// <summary>
    /// A fast byte that is handed over whole reads as the byte it is, and its SRQ pulses are then not
    /// said to be other traffic.
    /// </summary>
    [Test]
    public void AFastByteHandedOver_ReadsAsAByte_AndItsPulsesAreKnown()
    {
        IECBus bus = new IECBus();
        IecTraffic traffic = new IecTraffic(bus, 8);
        IBusTraceSource trace = bus.GetBusTrace("IEC", null);
        trace.SetTracing(true);

        traffic.Command(0x28, 0x61);
        bus.NoteFastByte(8, 0x41, false);
        for (int i = 0; i < 8; i++)
        {
            traffic.Computer.SetSrq(true);
            traffic.Computer.SetSrq(false);
        }
        traffic.Command(0x3F);

        Assert.That(Words(trace, trace.Recorder), Is.EqualTo(new[]
        {
            "under ATN: LISTEN device 8 ($28)",
            "under ATN: SECONDARY (re-open channel) 1 ($61)",
            "data: $41 'A' controller -> device, fast serial with drive 8, handed over whole",
            "under ATN: UNLISTEN ($3F)",
        }));
    }

    /// <summary>
    /// The events a user can wait for: the words, their values and what is refused.
    /// </summary>
    /// <param name="text">The event.</param>
    /// <param name="hits">How often it comes in a LOAD of "GAME" that works and one that finds no file.</param>
    [TestCase("transfer-end", 2)]
    [TestCase("error", 1)]
    [TestCase("error device:8", 1)]
    [TestCase("error device:9", 0)]
    [TestCase("command:open", 2)]
    [TestCase("command:talk,untalk", 4)]
    [TestCase("text:\"GAME\"", 1)]
    [TestCase("text:hello", 1)]
    [TestCase("dir:in", 5)]
    [TestCase("byte:4C dir:in", 2)]
    [TestCase("line:atn", 24)]
    public void AnEvent_IsFound(string text, int hits)
    {
        IECBus bus = new IECBus();
        IecTraffic traffic = new IecTraffic(bus, 8);
        IBusTraceSource trace = bus.GetBusTrace("IEC", null);
        trace.SetTracing(true);
        int found = 0;
        void Hit(BusTraceWatch w, in BusTraceRecord r) => found++;
        Assert.That(BusTraceWatch.TryCreate(trace, text, Hit, out BusTraceWatch? watch, out string error), Is.True, error);

        watch!.Start();
        traffic.Load("GAME", System.Text.Encoding.ASCII.GetBytes("HELLO"));
        traffic.Load("NONE", new byte[0]);
        watch.Stop();
        traffic.Load("GAME", new byte[] { 1 });

        Assert.That(found, Is.EqualTo(hits));
    }

    /// <summary>What an event cannot be is refused in plain words.</summary>
    /// <param name="text">The event.</param>
    /// <param name="filter">The filter in force.</param>
    /// <param name="expected">Words the refusal holds.</param>
    [TestCase("", "", "Say which event")]
    [TestCase("nonsense", "", "not an event")]
    [TestCase("device", "", "without a value")]
    [TestCase("device:99", "", "not a value for device")]
    [TestCase("text:\"open", "", "not closed")]
    [TestCase("error", "kind:lines", "leaves out the bytes")]
    [TestCase("line:atn", "kind:bytes", "leaves out the line changes")]
    public void AWrongEvent_IsRefused(string text, string filter, string expected)
    {
        IBusTraceSource trace = new IECBus().GetBusTrace("IEC", null);
        Assert.That(trace.TrySetFilter(filter, out string filterError), Is.True, filterError);

        Assert.That(BusTraceWatch.TryCreate(trace, text, IgnoreHit, out _, out string error), Is.False);

        Assert.That(error, Does.Contain(expected));
    }

    private static void IgnoreHit(BusTraceWatch watch, in BusTraceRecord record)
    {
    }

    private static List<string> Words(IBusTraceSource trace, BusTraceRecorder store)
    {
        List<string> words = new List<string>();
        for (int i = 0; i < store.Count; i++)
        {
            words.Add(trace.DescribeRecord(store.Get(i)));
        }
        return words;
    }
}
