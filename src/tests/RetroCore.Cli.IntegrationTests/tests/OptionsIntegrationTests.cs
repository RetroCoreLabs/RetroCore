//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests;

/// <summary>
/// Covers the [Opt] binder pipeline — previously untested at integration
/// level because no demo command declared options.
/// </summary>
[TestFixture]
public sealed class OptionsIntegrationTests
{
    [Test]
    public void Positional_Args_Bind_When_No_Options_Supplied()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.mount scsi0 0 /tmp/image.img");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastController, Is.EqualTo("scsi0"));
        Assert.That(h.DemoModule.LastDevice, Is.EqualTo(0));
        Assert.That(h.DemoModule.LastFile, Is.EqualTo("/tmp/image.img"));
        Assert.That(h.DemoModule.LastReadOnly, Is.False);
        Assert.That(h.DemoModule.LastTimeout, Is.EqualTo(0));
        Assert.That(h.DemoModule.LastVerbose, Is.False);
    }

    [Test]
    public void Long_Boolean_Flag_Sets_True()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.mount scsi0 0 /tmp/x.img --readonly");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastReadOnly, Is.True);
        Assert.That(h.DemoModule.LastVerbose, Is.False);
    }

    [Test]
    public void Multiple_Flags_Set_Independently()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.mount scsi0 0 /tmp/x.img --readonly --verbose");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastReadOnly, Is.True);
        Assert.That(h.DemoModule.LastVerbose, Is.True);
    }

    [Test]
    public void Short_Option_Alias_Resolves()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.mount scsi0 0 /tmp/x.img -r");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastReadOnly, Is.True);
    }

    [Test]
    public void Option_With_Value_Via_Space_Binds()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.mount scsi0 0 /tmp/x.img --timeout 30");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastTimeout, Is.EqualTo(30));
    }

    [Test]
    public void Option_With_Value_Via_Equals_Binds()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.mount scsi0 0 /tmp/x.img --timeout=45");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastTimeout, Is.EqualTo(45));
    }

    [Test]
    public void Short_Option_With_Value_Via_Equals_Binds()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.mount scsi0 0 /tmp/x.img -t=12");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastTimeout, Is.EqualTo(12));
    }

    [Test]
    public void Option_Hex_Value_Parses_Through_NumericParser()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.mount scsi0 0 /tmp/x.img --timeout=0xFF");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.LastTimeout, Is.EqualTo(255));
    }

    [Test]
    public void Required_Option_Missing_Returns_BadInvocation()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.require-opt");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.BadInvocation));
        Assert.That(r.ErrorMessage, Does.Contain("mode"));
    }

    [Test]
    public void Required_Option_Supplied_Via_Equals_Succeeds()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.require-opt --mode=eager");
        Assert.That(r.Success, Is.True);
        Assert.That(h.Sink.Lines, Does.Contain("mode=eager"));
    }

    [Test]
    public void Aliased_Command_Resolves_To_Same_Handler()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("ping");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(1));
        Assert.That(h.Sink.Lines, Does.Contain("pong"));
    }

    [Test]
    public void Hidden_Command_Invocable_By_Exact_Path()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.hidden");
        Assert.That(r.Success, Is.True);
        Assert.That(h.Sink.Lines, Does.Contain("hidden-ran"));
    }
}
