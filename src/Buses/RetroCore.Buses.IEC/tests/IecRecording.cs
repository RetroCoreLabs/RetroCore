//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Buses.IEC.Tests;

/// <summary>
/// Line changes of a serial bus recorded from a running machine (the text files in the folder
/// Recordings), and what a sniffer makes of them. Each file says at its top what was recorded.
/// </summary>
internal sealed class IecRecording
{
    private readonly List<IECLine> _states = new List<IECLine>();

    private IecRecording()
    {
    }

    /// <summary>Gets what the sniffer reported, in order: "cmd 28", "in 41", "out 45 eoi", "other starts", "other ends, CLK 12 SRQ 8".</summary>
    public List<string> Events { get; } = new List<string>();

    /// <summary>Reads a recording.</summary>
    /// <param name="name">The file name without .txt.</param>
    /// <returns>The recording.</returns>
    public static IecRecording Load(string name)
    {
        IecRecording recording = new IecRecording();
        using Stream? stream = typeof(IecRecording).Assembly.GetManifestResourceStream(name);
        Assert.That(stream, Is.Not.Null, "the recording " + name + " is in the test assembly");
        using StreamReader reader = new StreamReader(stream!);
        for (string? line = reader.ReadLine(); line != null; line = reader.ReadLine())
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            recording._states.Add((IECLine)int.Parse(line.AsSpan(space + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }
        return recording;
    }

    /// <summary>Feeds every change to a new sniffer and collects what it reports in <see cref="Events"/>.</summary>
    public void Play()
    {
        IecBusSniffer sniffer = new IecBusSniffer();
        sniffer.OnCommand += OnCommand;
        sniffer.OnData += OnData;
        sniffer.OnOtherTraffic += OnOther;
        IECLine previous = IECLine.None;
        for (int i = 0; i < _states.Count; i++)
        {
            sniffer.OnBusEdge(previous, _states[i]);
            previous = _states[i];
        }
    }

    /// <summary>Puts every change on a bus, all of them pulled by one device.</summary>
    /// <param name="controller">The device, already on the bus.</param>
    public void Drive(IecController controller)
    {
        for (int i = 0; i < _states.Count; i++)
        {
            // SRQ never changes together with another line in the recordings.
            controller.SetLines((_states[i] & IECLine.Atn) != 0, (_states[i] & IECLine.Clk) != 0, (_states[i] & IECLine.Data) != 0);
            controller.SetSrq((_states[i] & IECLine.Srq) != 0);
        }
    }

    private void OnCommand(IECCommandInfo command, byte rawByte)
    {
        Events.Add("cmd " + rawByte.ToString("X2", CultureInfo.InvariantCulture));
    }

    private void OnData(byte data, IecByteDirection direction, bool eoi)
    {
        Events.Add((direction == IecByteDirection.DeviceToController ? "in " : "out ")
            + data.ToString("X2", CultureInfo.InvariantCulture) + (eoi ? " eoi" : string.Empty));
    }

    private void OnOther(bool ended, int clockPulses, int srqPulses)
    {
        Events.Add(!ended ? "other starts" : "other ends, CLK "
            + clockPulses.ToString(CultureInfo.InvariantCulture) + " SRQ " + srqPulses.ToString(CultureInfo.InvariantCulture));
    }
}
