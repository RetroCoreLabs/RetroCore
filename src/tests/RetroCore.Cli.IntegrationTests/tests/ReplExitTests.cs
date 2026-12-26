//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using SysConsole = System.Console;

namespace RetroCore.Cli.IntegrationTests;

[TestFixture]
[NonParallelizable]   // these rewrite Console.In globally
public sealed class ReplExitTests
{
    [Test]
    public void Exit_Command_Flips_Host_Exit_Flag()
    {
        var h = new IntegrationHarness();

        Assert.That(h.ReplHost.Exit, Is.False);
        h.Dispatch("exit");
        Assert.That(h.ReplHost.Exit, Is.True);
    }

    [Test]
    public void Run_Returns_When_Exit_Flag_Flips()
    {
        var h = new IntegrationHarness();
        h.ReplHost.Exit = true;

        using StringReader reader = new StringReader("never-read\n");
        TextReader prev = SysConsole.In;
        SysConsole.SetIn(reader);
        try
        {
            // Exit is already true → Run must return immediately without reading.
            h.ReplHost.Run();
        }
        finally { SysConsole.SetIn(prev); }
    }

    [Test]
    public void Piped_Commands_Dispatch_Then_Exit_Terminates()
    {
        var h = new IntegrationHarness();

        string input = "demo.ping\ndemo.add 10 20\nexit\nshould-not-dispatch\n";
        using StringReader reader = new StringReader(input);
        TextReader prev = SysConsole.In;
        SysConsole.SetIn(reader);
        try
        {
            h.ReplHost.Run();

            Assert.That(h.DemoModule.PingCount, Is.EqualTo(1));
            Assert.That(h.DemoModule.LastSum, Is.EqualTo(30));
            Assert.That(h.Sink.Errors, Is.Empty);
        }
        finally { SysConsole.SetIn(prev); }
    }

    [Test]
    public void Eof_On_Input_Terminates_Loop()
    {
        var h = new IntegrationHarness();

        using StringReader reader = new StringReader("demo.ping\n");  // no exit, just EOF
        TextReader prev = SysConsole.In;
        SysConsole.SetIn(reader);
        try
        {
            h.ReplHost.Run();

            Assert.That(h.DemoModule.PingCount, Is.EqualTo(1));
        }
        finally { SysConsole.SetIn(prev); }
    }
}
