//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Registry;
using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests;

[TestFixture]
public sealed class HelpIntegrationTests
{
    [Test]
    public void Help_With_No_Args_Falls_Back_To_FlatText_When_Interactive_Unavailable()
    {
        var h = new IntegrationHarness(attachInteractiveHelp: false);
        ICommandResult r = h.Dispatch("help");
        Assert.That(r.Success, Is.True);
        // Flat renderer writes via WriteText (the header plus commands).
        string all = string.Join('\n', h.Sink.Text);
        Assert.That(all, Does.Contain("Available commands"));
        Assert.That(all, Does.Contain("demo.ping"));
    }

    [Test]
    public void Help_Routes_To_InteractiveHelp_When_Available()
    {
        var h = new IntegrationHarness(attachInteractiveHelp: true);
        ICommandResult r = h.Dispatch("help");
        Assert.That(r.Success, Is.True);
        Assert.That(h.InteractiveHelp.OverviewCalls, Is.EqualTo(1));
        // No flat-text output expected when the interactive path is taken.
        Assert.That(h.Sink.Text, Is.Empty);
    }

    [Test]
    public void Help_For_Specific_Command_Routes_To_InteractiveHelp_ShowCommand()
    {
        var h = new IntegrationHarness(attachInteractiveHelp: true);
        ICommandResult r = h.Dispatch("help demo.ping");
        Assert.That(r.Success, Is.True);
        Assert.That(h.InteractiveHelp.DetailCalls, Is.EqualTo(1));
        Assert.That(h.InteractiveHelp.LastDetailDescriptor, Is.Not.Null);
        Assert.That(h.InteractiveHelp.LastDetailDescriptor!.Path, Is.EqualTo("demo.ping"));
    }

    [Test]
    public void Help_For_Unknown_Command_Falls_Back_To_Search_With_Query_Echoed()
    {
        var h = new IntegrationHarness(attachInteractiveHelp: true);
        ICommandResult r = h.Dispatch("help totally-nonexistent");
        Assert.That(r.Success, Is.True);
        Assert.That(h.InteractiveHelp.DetailCalls, Is.EqualTo(0));
        string all = string.Join('\n', h.Sink.Text);
        // Search renderer either echoes the query or reports "No commands matched".
        bool recognisable = all.Contains("totally-nonexistent", System.StringComparison.Ordinal)
            || all.Contains("No commands matched", System.StringComparison.Ordinal);
        Assert.That(recognisable, Is.True,
            "search output must reference the query or explicitly say no matches — was: " + all);
    }

    [Test]
    public void Interactive_Help_Auto_Degrades_When_IsAvailable_False()
    {
        var h = new IntegrationHarness(attachInteractiveHelp: true);
        h.InteractiveHelp.IsAvailable = false;    // simulate non-ANSI terminal

        ICommandResult r = h.Dispatch("help");
        Assert.That(r.Success, Is.True);
        Assert.That(h.InteractiveHelp.OverviewCalls, Is.EqualTo(0));
        Assert.That(h.Sink.Text, Is.Not.Empty, "should fall back to flat text when IsAvailable=false");
    }
}
