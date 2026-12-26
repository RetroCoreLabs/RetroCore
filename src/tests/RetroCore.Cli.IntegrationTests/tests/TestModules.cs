//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;

namespace RetroCore.Cli.IntegrationTests;

// Always-active demo commands used across every integration test.
[CommandModule(Name = "demo", Description = "Integration demo", Category = "Demo")]
internal sealed class DemoModule
{
    public int PingCount;
    public int LastSum;
    public int TableRenders;

    public string? LastController;
    public int LastDevice;
    public string? LastFile;
    public bool LastReadOnly;
    public int LastTimeout;
    public bool LastVerbose;
    public LogLevel LastLevel;

    [Command("demo.ping", Description = "Round-trip test", Aliases = new[] { "ping" })]
    public void Ping(ICommandContext ctx)
    {
        PingCount++;
        ctx.Output.WriteLine("pong");
    }

    [Command("demo.add", Description = "Add two integers")]
    public int Add([Arg(Name = "a")] int a, [Arg(Name = "b")] int b)
    {
        LastSum = a + b;
        return LastSum;
    }

    [Command("demo.table", Description = "Emit a small table")]
    public void Table(ICommandContext ctx)
    {
        TableRenders++;
        var t = new TableModel("Name", "Value");
        t.AddRow("alpha", "1");
        t.AddRow("bravo", "2");
        ctx.Output.WriteTable(t);
    }

    [Command("demo.throws", Description = "Always throws")]
    public void Throws() => throw new InvalidOperationException("boom");

    // Exercises [Opt] across every option shape the parser supports.
    [Command("demo.mount", Description = "Mount a disk image")]
    public void Mount(
        [Arg(Name = "controller")] string controller,
        [Arg(Name = "device")] int device,
        [Arg(Name = "file")] string file,
        [Opt(Name = "readonly", Aliases = new[] { "r" }, Description = "Mount read-only")] bool readOnly,
        [Opt(Name = "timeout", Aliases = new[] { "t" }, Description = "Timeout seconds")] int timeout,
        [Opt(Name = "verbose", Aliases = new[] { "v" }, Description = "Verbose mode")] bool verbose)
    {
        LastController = controller;
        LastDevice = device;
        LastFile = file;
        LastReadOnly = readOnly;
        LastTimeout = timeout;
        LastVerbose = verbose;
    }

    // Exercises enum argument binding end-to-end.
    [Command("demo.log", Description = "Set log level (enum arg)")]
    public void Log([Arg(Name = "level")] LogLevel level, ICommandContext ctx)
    {
        LastLevel = level;
        ctx.Output.WriteLine("level=" + level);
    }

    // Exercises FileInfo binding end-to-end.
    [Command("demo.fileinfo", Description = "Receive a FileInfo argument")]
    public string FileInfo([Arg(Name = "path")] FileInfo file) => file.FullName;

    // Exercises ParameterType.File — a plain-string arg that SEMANTICALLY expects a
    // path, so Tab completion should list files even though ClrType is string.
    [Command("demo.readfile", Description = "Read a file (File-typed string arg)")]
    public string ReadFile([Arg(Name = "path", Type = ParameterType.File)] string path) => path;

    // Exercises DirectoryInfo binding end-to-end.
    [Command("demo.dirinfo", Description = "Receive a DirectoryInfo argument")]
    public string DirInfo([Arg(Name = "path")] DirectoryInfo dir) => dir.FullName;

    // Required option — should fail when missing.
    [Command("demo.require-opt", Description = "Requires an explicit --mode")]
    public void RequireOpt(
        [Opt(Name = "mode", Required = true, Description = "Mandatory mode")] string mode,
        ICommandContext ctx)
    {
        ctx.Output.WriteLine("mode=" + mode);
    }

    [Command("demo.hidden", Description = "Reachable but not listed", Hidden = true)]
    public void Hidden(ICommandContext ctx) => ctx.Output.WriteLine("hidden-ran");
}

internal enum LogLevel { Trace, Debug, Info, Warn, Error }

// A "machine" tag that gates a machine-specific module.
internal sealed class FakeMachine
{
    public override string ToString() => "fake-machine";
}

[CommandModule(Name = "machine-only", Description = "Only with FakeMachine host",
               RequireContextType = typeof(FakeMachine))]
internal sealed class MachineOnlyModule
{
    public int CallCount;

    [Command("m.status", Description = "Machine status")]
    public void Status(ICommandContext ctx)
    {
        CallCount++;
        ctx.Output.WriteLine("machine up");
    }
}

// Exercises RequireCapabilities activation gating.
[CommandModule(Name = "cap-gated", Description = "Requires capability token",
               RequireCapabilities = new[] { "advanced-mode" })]
internal sealed class CapabilityGatedModule
{
    public int CallCount;

    [Command("cap.ping", Description = "Capability-gated ping")]
    public void CapPing(ICommandContext ctx) { CallCount++; ctx.Output.WriteLine("cap-pong"); }
}

[CommandModule(Name = "switcher", Description = "Flip the active host at runtime")]
internal sealed class SwitcherModule
{
    private readonly RecordingContext _ctx;

    public SwitcherModule(RecordingContext ctx) { _ctx = ctx; }
    public SwitcherModule() { _ctx = null!; }

    [Command("switch.on", Description = "Attach a fake machine")]
    public void On(ICommandContext ctx)
    {
        _ctx?.SetHost(new FakeMachine());
        ctx.Output.WriteLine("attached");
    }

    [Command("switch.off", Description = "Detach the machine")]
    public void Off(ICommandContext ctx)
    {
        _ctx?.SetHost(null);
        ctx.Output.WriteLine("detached");
    }
}
