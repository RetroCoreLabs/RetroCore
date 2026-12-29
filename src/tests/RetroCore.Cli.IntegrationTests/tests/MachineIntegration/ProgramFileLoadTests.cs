//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Machines.Base;
using RetroCore.Machines.PCXT;

namespace RetroCore.Cli.IntegrationTests.MachineIntegration;

/// <summary>
/// <c>machine.load</c> on a real machine with files the machine has no loader of its own for: Intel HEX, Motorola
/// S-record and plain bytes.
/// </summary>
/// <remarks>
/// Settings go to a temporary folder for the fixture, so starting the machine writes nothing in the user's folder.
/// </remarks>
[TestFixture]
[Category("CliIntegration")]
[NonParallelizable]
public sealed class ProgramFileLoadTests
{
    // Pin the machine type so its assembly is loaded when the bootstrap scans for machines.
    private static readonly Type Pin = typeof(PcXtMachine);

    private RecordingSink _sink = null!;
    private CliBootstrapResult _boot = null!;
    private string _file = null!;
    private Numeric.NumericPresentation _baseBefore;

    [SetUp]
    public void StartTheMachine()
    {
        RetroCore.Testing.TestSettingsFolder.UseNew(nameof(ProgramFileLoadTests));
        _ = Pin;
        _file = Path.Combine(Path.GetTempPath(), "machine-load-" + Guid.NewGuid().ToString("N") + ".bin");
        _sink = new RecordingSink();
        _boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = _sink, Prompter = new ScriptedPrompter() });
        _boot.Dispatcher.InvokeText("machine.start pcxt", _boot.Context);
        Assert.That(_boot.Session.IsAttached, Is.True, string.Join(" | ", _sink.Errors));
        // Another test may have left another number base; numbers here are hexadecimal or marked.
        _baseBefore = Numeric.currentNumericPresentation;
        Numeric.currentNumericPresentation = Numeric.NumericPresentation.Hex;
        _sink.Errors.Clear();
        _sink.Lines.Clear();
    }

    [TearDown]
    public void StopTheMachine()
    {
        if (_boot.Session.IsAttached) _boot.Dispatcher.InvokeText("machine.stop", _boot.Context);
        Numeric.currentNumericPresentation = _baseBefore;
        File.Delete(_file);
        RetroCore.Testing.TestSettingsFolder.PutBack();
    }

    private CpuBase Cpu => ((MachineBase)_boot.Session.Current!).Cpu!;

    private void Load(string options) => _boot.Dispatcher.InvokeText("machine.load \"" + _file + "\" " + options, _boot.Context);

    /// <summary>
    /// The file says where it goes and where it starts.
    /// </summary>
    /// <param name="content">
    /// Bytes 12 34 at 1000 hex.
    /// </param>
    [TestCase(":021000001234A8\n:0400000300001001E8\n:00000001FF\n")]
    public void IntelHex_GoesWhereItSays(string content)
    {
        File.WriteAllText(_file, content);
        Load("");

        Assert.That(_sink.Errors, Is.Empty);
        Assert.That(Cpu.ReadByteForDebugger(0x1000), Is.EqualTo(0x12));
        Assert.That(Cpu.ReadByteForDebugger(0x1001), Is.EqualTo(0x34));
        Assert.That(Cpu.BreakpointAddress, Is.EqualTo(0x1001u));
        Assert.That(_sink.Lines[_sink.Lines.Count - 1], Does.Contain("loaded by pcxt"));
    }

    /// <summary>
    /// A file with bytes for the ROM is refused, and what already went into RAM is taken back.
    /// </summary>
    [Test]
    public void AFileThatNeedsRom_IsRefused_AndMemoryIsAsBefore()
    {
        Cpu.WriteByteForDebugger(0x1000, 0x55);
        byte rom = Cpu.ReadByteForDebugger(0xFFFF0);
        uint start = Cpu.BreakpointAddress;
        // Two bytes at 1000 hex, then two at FFFF0 hex, start at 1000 hex.
        File.WriteAllText(_file, "S10510001234A4\nS2060FFFF00102F8\nS9031000EC\n");
        Load("");

        Assert.That(_sink.Errors, Has.Count.EqualTo(1));
        Assert.That(_sink.Errors[0], Does.Contain("0xFFFF0"));
        Assert.That(Cpu.ReadByteForDebugger(0x1000), Is.EqualTo(0x55));
        Assert.That(Cpu.ReadByteForDebugger(0xFFFF0), Is.EqualTo(rom));
        Assert.That(Cpu.BreakpointAddress, Is.EqualTo(start));
    }

    /// <summary>
    /// Plain bytes: a part of the file, at the address given, and the program counter only when asked.
    /// </summary>
    [Test]
    public void PlainBytes_GoToTheAddressGiven()
    {
        File.WriteAllBytes(_file, new byte[] { 1, 2, 3, 4, 5 });
        Cpu.WriteByteForDebugger(0x3002, 0x77);
        uint start = Cpu.BreakpointAddress;
        Load("--address 0x3000 --offset 1 --length 2");

        Assert.That(_sink.Errors, Is.Empty);
        Assert.That(Cpu.ReadByteForDebugger(0x3000), Is.EqualTo(2));
        Assert.That(Cpu.ReadByteForDebugger(0x3001), Is.EqualTo(3));
        Assert.That(Cpu.ReadByteForDebugger(0x3002), Is.EqualTo(0x77));
        Assert.That(Cpu.BreakpointAddress, Is.EqualTo(start), "nothing was said about the start");

        // As a boot sector is started: 0000:7C00, wherever the CPU stood.
        Load("--address 0x7C00 --start 0x7C00");
        Assert.That(_sink.Errors, Is.Empty);
        Assert.That(Cpu.BreakpointAddress, Is.EqualTo(0x7C00u));
        Assert.That(Cpu.CpuRegisters!.PC, Is.EqualTo(0x7C00u), "IP, so CS is 0");
    }

    /// <summary>
    /// What cannot be meant is refused with a reason.
    /// </summary>
    /// <param name="options">
    /// The options typed.
    /// </param>
    /// <param name="reason">
    /// What the message says.
    /// </param>
    [TestCase("--address here", "'here'")]
    [TestCase("--address 0x3000 --offset 9", "5 bytes")]
    [TestCase("--address 0x3000 --offset 4 --length 2", "5 bytes")]
    [TestCase("--start 0x3000", "--address")]
    [TestCase("--address 0xFFFFFFFE", "above 0x")]
    [TestCase("", "does not load this kind of file")]
    public void WhatCannotBeMeant_IsRefused(string options, string reason)
    {
        File.WriteAllBytes(_file, new byte[] { 1, 2, 3, 4, 5 });
        Load(options);

        Assert.That(_sink.Errors, Has.Count.EqualTo(1));
        Assert.That(_sink.Errors[0], Does.Contain(reason));
    }
}
