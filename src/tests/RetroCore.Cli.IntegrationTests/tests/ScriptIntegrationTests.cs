//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests;

[TestFixture]
public sealed class ScriptIntegrationTests
{
    [Test]
    public void HelloWorld_Script_Runs_End_To_End()
    {
        var h = new IntegrationHarness();
        string script = @"
VAR NAME=integration
@hello %NAME%
demo.ping
demo.add 2 3
demo.table
EOF
";
        bool ok = h.RunScriptText(script);
        Assert.That(ok, Is.True);
        Assert.That(h.Sink.Lines, Does.Contain("hello integration"));
        Assert.That(h.Sink.Lines, Does.Contain("pong"));
        Assert.That(h.DemoModule.LastSum, Is.EqualTo(5));
        Assert.That(h.Sink.TableCount, Is.EqualTo(1));
    }

    [Test]
    public void If_Then_Goto_Takes_True_Branch()
    {
        var h = new IntegrationHarness();
        string script = @"
VAR X=1
IF %X% = 1 THEN GOTO yes
demo.ping
EOF
yes:
demo.add 7 8
EOF
";
        h.RunScriptText(script);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(0));
        Assert.That(h.DemoModule.LastSum, Is.EqualTo(15));
    }

    [Test]
    public void Gosub_Return_Restores_Flow()
    {
        var h = new IntegrationHarness();
        string script = @"
GOSUB sub
demo.add 10 20
EOF
sub:
demo.ping
RETURN
";
        h.RunScriptText(script);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(1));
        Assert.That(h.DemoModule.LastSum, Is.EqualTo(30));
    }

    [Test]
    public void Menu_Script_Uses_Scripted_Prompter()
    {
        var h = new IntegrationHarness();
        h.Prompter.ChooseQueue.Enqueue(1);     // pick second choice (index 1) = target "second"

        string script = @"
entry:
MENUSTART Pick;1;0
MENUCHOICE 1;first;First
MENUCHOICE 2;second;Second
MENUEND
SHOWMENU entry
EOF
first:
demo.ping
EOF
second:
demo.add 3 4
EOF
";
        h.RunScriptText(script);
        Assert.That(h.Prompter.ChooseCalls, Is.EqualTo(1));
        Assert.That(h.Prompter.ChooseOptions[0].Count, Is.EqualTo(2));
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(0));
        Assert.That(h.DemoModule.LastSum, Is.EqualTo(7));
    }

    [Test]
    public void Esc_On_The_First_Menu_Ends_The_Script()
    {
        // Esc (a null from the chooser) on the first menu ends the script, as in the old RetroCore
        // (Ronny, 2026-12-11). Before, the script went on past SHOWMENU.
        var h = new IntegrationHarness();
        h.Prompter.ChooseQueue.Enqueue(null);

        string script = @"
entry:
MENUSTART Pick;1;0
MENUCHOICE 1;first;First
MENUCHOICE 2;second;Second
MENUEND
SHOWMENU entry
demo.add 100 1
EOF
";
        h.RunScriptText(script);
        // No branch taken and the line after SHOWMENU not run.
        Assert.That(h.DemoModule.LastSum, Is.EqualTo(0), "demo.add never ran");
    }

    [Test]
    public void Script_From_File_Runs_From_Disk()
    {
        var h = new IntegrationHarness();
        string tmp = Path.Combine(Path.GetTempPath(), "rc-integ-" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            File.WriteAllText(tmp, "@from-file\ndemo.ping\nEOF\n");
            bool ok = h.RunScriptFile(tmp);
            Assert.That(ok, Is.True);
            Assert.That(h.Sink.Lines, Does.Contain("from-file"));
            Assert.That(h.DemoModule.PingCount, Is.EqualTo(1));
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    [Test]
    public void Script_Errors_Continue_Execution()
    {
        var h = new IntegrationHarness();
        string script = @"
unknown.command
demo.ping
EOF
";
        h.RunScriptText(script);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(1));
        // Error appears on the sink but doesn't abort the script.
        bool anyError = h.Sink.Errors.Count > 0
            || h.Sink.Lines.Exists(l => l.Contains("Unknown", StringComparison.OrdinalIgnoreCase));
        Assert.That(anyError, Is.True);
    }
}
