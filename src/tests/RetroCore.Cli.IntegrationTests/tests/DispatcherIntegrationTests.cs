//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests;

[TestFixture]
public sealed class DispatcherIntegrationTests
{
    [Test]
    public void Plain_Command_Dispatches_Through_Stack()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.ping");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(1));
        Assert.That(h.Sink.Lines, Does.Contain("pong"));
    }

    [Test]
    public void Space_Separated_CommandPath_Resolves()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo ping");
        Assert.That(r.Success, Is.True);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(1));
    }

    [Test]
    public void Integer_Arguments_Convert_From_Decimal_And_Hex()
    {
        var h = new IntegrationHarness();
        Assert.That(h.Dispatch("demo.add 5 7").ReturnValue, Is.EqualTo(12));
        Assert.That(h.Dispatch("demo.add 0x10 0x20").ReturnValue, Is.EqualTo(48));
        Assert.That(h.Dispatch("demo.add 0b1010 0b0001").ReturnValue, Is.EqualTo(11));
    }

    [Test]
    public void Missing_Required_Argument_Returns_BadInvocation()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.add 5");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.BadInvocation));
        Assert.That(r.ErrorMessage, Does.Contain("b"));
    }

    [Test]
    public void Unknown_Command_Returns_NotFound()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("totally-bogus");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.NotFound));
        Assert.That(r.ErrorMessage, Does.Contain("totally-bogus"));
    }

    [Test]
    public void Unknown_Command_With_Prefix_Match_Offers_Suggestion()
    {
        var h = new IntegrationHarness();
        // Prefix "demo.p" matches demo.ping (and nothing else starting with that).
        ICommandResult r = h.Dispatch("demo.p");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.NotFound));
        Assert.That(r.ErrorMessage, Does.Contain("did you mean"));
        Assert.That(r.ErrorMessage, Does.Contain("demo.ping"));
    }

    [Test]
    public void Handler_Exception_Captured_End_To_End()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("demo.throws");
        Assert.That(r.Success, Is.False);
        Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Exception));
        Assert.That(r.Exception, Is.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void Quoted_String_Argument_Preserves_Spaces()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("echo \"one two three\"");
        Assert.That(r.Success, Is.True);
        Assert.That(h.Sink.Lines, Does.Contain("one two three"));
    }

    [Test]
    public void Structured_Invocation_Bypasses_Parser()
    {
        var h = new IntegrationHarness();
        ICommandInvocation inv = new RetroCore.Commands.Abstractions.Models.CommandInvocation(
            "demo.add",
            new object?[] { 40, 2 },
            null,
            CommandInvocationSource.Ui);
        ICommandResult r = h.Dispatcher.Invoke(inv, h.Context);
        Assert.That(r.Success, Is.True);
        Assert.That(r.ReturnValue, Is.EqualTo(42));
    }
}
