// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;

namespace RetroCore.Tools.ConsoleCliDemo;

/// <summary>Always-available demo commands.</summary>
[CommandModule(Name = "demo", Description = "Baseline demo commands", Category = "Demo")]
internal sealed class DemoCoreModule
{
    [Command("demo.ping", Description = "Simple round-trip test")]
    public void Ping(ICommandContext ctx) => ctx.Output.WriteLine("pong");

    [Command("demo.add", Description = "Add two integers and return the sum")]
    public int Add([Arg(Name = "a")] int a, [Arg(Name = "b")] int b) => a + b;

    [Command("demo.table", Description = "Emit a small table through the sink")]
    public void Table(ICommandContext ctx)
    {
        var t = new TableModel("Name", "Value", "Note");
        t.AddRow("alpha", "42", "the answer");
        t.AddRow("bravo", "7", "lucky");
        t.AddRow("charlie", "128", "rounded");
        ctx.Output.WriteTable(t);
    }
}

// A "machine" that unlocks an extra module when switched to.
internal sealed class FakeNd500Machine
{
    public override string ToString() => "ND-500 simulator";
}

[CommandModule(Name = "nd500", Description = "ND500-only commands",
               RequireContextType = typeof(FakeNd500Machine))]
internal sealed class FakeNd500Module
{
    [Command("nd500.status", Description = "Show ND500 status")]
    public void Status(ICommandContext ctx) => ctx.Output.WriteLine("ND500 is online.");

    [Command("nd500.domload", Description = "Pretend to load a domain file")]
    public void DomLoad([Arg(Name = "file")] string file, ICommandContext ctx)
        => ctx.Output.WriteLine($"Loaded domain from '{file}'.");
}

// Machine-switch control — lets the demo flip between hosts at runtime.
[CommandModule(Name = "machine", Description = "Switch the active host at runtime")]
internal sealed class MachineSwitchModule
{
    private readonly DemoContext _ctx;

    public MachineSwitchModule(DemoContext ctx) { _ctx = ctx; }
    public MachineSwitchModule() { _ctx = null!; }

    [Command("machine.select", Description = "Select a machine: nd500 | none")]
    public void Select([Arg(Name = "name")] string name, ICommandContext ctx)
    {
        if (_ctx == null) return;
        if (name.Equals("nd500", StringComparison.OrdinalIgnoreCase))
        {
            _ctx.SetHost(new FakeNd500Machine());
            ctx.Output.WriteLine("Machine = ND-500 (nd500.* commands now active).");
        }
        else if (name.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            _ctx.SetHost(null);
            ctx.Output.WriteLine("Machine = none.");
        }
        else
        {
            ctx.Output.WriteError($"Unknown machine '{name}'. Try: nd500, none");
        }
    }
}
