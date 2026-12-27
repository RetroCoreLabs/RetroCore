//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Buses.IEC.Tests;

/// <summary>
/// The sniffer on traffic recorded from running machines that is not, or not only, the standard byte
/// protocol: it may report only bytes the listener answered. What was really sent is known from the
/// two CIA serial registers and from the commands typed (recorded 2026-12-27).
/// </summary>
[TestFixture]
public class IecBusSnifferRecordingTests
{
    /// <summary>
    /// A 1571 fast load: the last letter of the file name goes the slow way after five fast bytes and
    /// is read right ($45, E), and the drive's fast bytes, one CLK change each, are no bytes here.
    /// </summary>
    [Test]
    public void FastLoad_OnlyTheSlowBytesAreBytes()
    {
        IecRecording recording = IecRecording.Load("c128-1571-fast-load");
        recording.Play();

        TestContext.Out.WriteLine(string.Join(", ", recording.Events));
        Assert.That(recording.Events, Is.EqualTo(new[]
        {
            "other ends, CLK 0 SRQ 8",      // the fast byte the C128 sends before the command, to say it can go fast
            "cmd 28", "cmd 6F",
            "other ends, CLK 6 SRQ 48",     // U0, $1F, G, A, M
            "out 45 eoi",
            "other ends, CLK 0 SRQ 8",      // the fast byte before the next command
            "cmd 3F",
            "other starts",                 // the file
        }));
    }

    /// <summary>A directory from a 1571: every byte that is not a command is fast, so only commands are read.</summary>
    [Test]
    public void FastDirectory_ReadsTheCommandsAndNoFalseBytes()
    {
        IecRecording recording = IecRecording.Load("c128-1571-directory");
        recording.Play();

        TestContext.Out.WriteLine(string.Join(", ", recording.Events));
        List<string> bytes = new List<string>();
        for (int i = 0; i < recording.Events.Count; i++)
        {
            if (!recording.Events[i].StartsWith("other", StringComparison.Ordinal)) bytes.Add(recording.Events[i]);
        }
        Assert.That(bytes, Is.EqualTo(new[]
        {
            "cmd 28", "cmd F0", "cmd 3F", "cmd 48", "cmd 60", "cmd 5F", "cmd 28", "cmd E0", "cmd 3F",
        }));
    }

    /// <summary>GEOS moves two bits at a time on CLK and DATA: reported as other traffic, no byte.
    /// The fast byte before the UNLISTEN is other traffic too.</summary>
    [Test]
    public void AProgramsOwnTransferCode_IsNotReadAsBytes()
    {
        IecRecording recording = IecRecording.Load("c128-geos-own-transfer");
        recording.Play();

        TestContext.Out.WriteLine(string.Join(", ", recording.Events));
        Assert.That(recording.Events, Is.EqualTo(new[] { "other ends, CLK 0 SRQ 8", "cmd 3F", "other starts" }));
    }

    /// <summary>The address of a device that is not there is read; nothing else is made up.</summary>
    [Test]
    public void NoDevice_ReadsTheOneCommand()
    {
        IecRecording recording = IecRecording.Load("c64-no-device-12");
        recording.Play();

        TestContext.Out.WriteLine(string.Join(", ", recording.Events));
        Assert.That(recording.Events, Is.EqualTo(new[] { "cmd 2C" }));
    }
}
