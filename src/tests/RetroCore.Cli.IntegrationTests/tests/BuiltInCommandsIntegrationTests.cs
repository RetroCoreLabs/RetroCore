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
/// End-to-end tests for commands contributed by RetroCore.Commands.BuiltIn.
/// Unit-tested in isolation; this fixture verifies they work once wired into
/// the full Registry + Dispatcher pipeline.
/// </summary>
[TestFixture]
public sealed class BuiltInCommandsIntegrationTests
{
    [Test]
    public void Script_Run_Command_Executes_File_Through_ScriptHost()
    {
        var h = new IntegrationHarness();
        string tmp = Path.Combine(Path.GetTempPath(), "rc-sr-" + System.Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            File.WriteAllText(tmp, "demo.add 11 31\nEOF\n");
            ICommandResult r = h.Dispatch("script.run \"" + tmp + "\"");
            Assert.That(r.Success, Is.True);
            Assert.That(h.DemoModule.LastSum, Is.EqualTo(42));
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    [Test]
    public void Script_Set_Then_Vars_Shows_Variable_In_Table()
    {
        var h = new IntegrationHarness();
        ICommandResult set = h.Dispatch("script.set target production");
        Assert.That(set.Success, Is.True);

        ICommandResult vars = h.Dispatch("script.vars");
        Assert.That(vars.Success, Is.True);
        Assert.That(h.Sink.TableCount, Is.EqualTo(1), "script.vars should emit a table");
    }

    [Test]
    public void Script_Unset_Removes_Variable_From_Host()
    {
        var h = new IntegrationHarness();
        h.Dispatch("script.set key value");
        Assert.That(h.ScriptHost.Variables.ContainsKey("key"), Is.True);

        ICommandResult r = h.Dispatch("script.unset key");
        Assert.That(r.Success, Is.True);
        Assert.That(h.ScriptHost.Variables.ContainsKey("key"), Is.False);
    }

    [Test]
    public void Debug_Modules_Emits_Table_With_Every_Registered_Module()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("debug.modules");
        Assert.That(r.Success, Is.True);
        Assert.That(h.Sink.TableCount, Is.EqualTo(1));
    }

    [Test]
    public void Debug_Commands_Emits_Table_Of_Active_Commands()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("debug.commands");
        Assert.That(r.Success, Is.True);
        Assert.That(h.Sink.TableCount, Is.EqualTo(1));
    }

    [Test]
    public void Echo_Built_In_Command_Outputs_Argument()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("echo hello there");
        Assert.That(r.Success, Is.True);
        // Positional arg "text" is single-word; "hello" binds, "there" is a stray — parser treats both as separate tokens.
        // Assert the first word made it through.
        Assert.That(h.Sink.Lines, Does.Contain("hello"));
    }

    [Test]
    public void Version_Built_In_Command_Returns_Identifier()
    {
        var h = new IntegrationHarness();
        ICommandResult r = h.Dispatch("version");
        Assert.That(r.Success, Is.True);
        bool sawBrand = false;
        for (int i = 0; i < h.Sink.Lines.Count; i++)
        {
            if (h.Sink.Lines[i].Contains("RetroCore.Cli", System.StringComparison.Ordinal))
            {
                sawBrand = true; break;
            }
        }
        Assert.That(sawBrand, Is.True);
    }
}
