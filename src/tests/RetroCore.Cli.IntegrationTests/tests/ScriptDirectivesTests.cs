//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Cli.IntegrationTests;

/// <summary>
/// End-to-end coverage for scripting directives not exercised by
/// ScriptIntegrationTests: INCLUDE, every IF comparison operator,
/// IF SKIP, MENUVAR, GOSUB stack overflow, RETURN without GOSUB.
/// </summary>
[TestFixture]
public sealed class ScriptDirectivesTests
{
    [TestCase("=", 1, 1, true)]
    [TestCase("=", 1, 2, false)]
    [TestCase("!=", 1, 2, true)]
    [TestCase("!=", 1, 1, false)]
    [TestCase("<", 1, 2, true)]
    [TestCase("<", 2, 1, false)]
    [TestCase("<=", 1, 1, true)]
    [TestCase("<=", 2, 1, false)]
    [TestCase(">", 2, 1, true)]
    [TestCase(">", 1, 2, false)]
    [TestCase(">=", 1, 1, true)]
    [TestCase(">=", 1, 2, false)]
    public void If_With_Every_Operator(string op, int a, int b, bool expectBranch)
    {
        var h = new IntegrationHarness();
        string script = $@"
VAR A={a}
VAR B={b}
IF %A% {op} %B% THEN GOTO yes
EOF
yes:
demo.ping
EOF
";
        h.RunScriptText(script);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(expectBranch ? 1 : 0),
            $"IF %A% {op} %B% ({a} {op} {b}) should branch={expectBranch}");
    }

    [Test]
    public void If_Skip_Skips_One_Line()
    {
        var h = new IntegrationHarness();
        string script = @"
VAR X=1
IF %X% = 1 THEN SKIP
demo.ping
demo.add 10 5
EOF
";
        h.RunScriptText(script);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(0), "SKIP should bypass demo.ping");
        Assert.That(h.DemoModule.LastSum, Is.EqualTo(15), "Line after SKIP target should run");
    }

    [Test]
    public void Gosub_Exceeding_Max_Depth_Aborts_With_Error()
    {
        var h = new IntegrationHarness();
        string script = @"
GOSUB infinite
EOF
infinite:
GOSUB infinite
RETURN
";
        bool ok = h.RunScriptText(script);
        Assert.That(ok, Is.False);
        bool sawOverflow = false;
        for (int i = 0; i < h.Sink.Errors.Count; i++)
        {
            if (h.Sink.Errors[i].Contains("stack overflow", System.StringComparison.OrdinalIgnoreCase))
            {
                sawOverflow = true; break;
            }
        }
        Assert.That(sawOverflow, Is.True, "expected stack overflow error in sink");
    }

    [Test]
    public void Return_Without_Gosub_Reports_Error_And_Aborts()
    {
        var h = new IntegrationHarness();
        bool ok = h.RunScriptText("RETURN\nEOF\n");
        Assert.That(ok, Is.False);
        bool saw = false;
        for (int i = 0; i < h.Sink.Errors.Count; i++)
        {
            if (h.Sink.Errors[i].Contains("RETURN", System.StringComparison.OrdinalIgnoreCase))
            {
                saw = true; break;
            }
        }
        Assert.That(saw, Is.True);
    }

    [Test]
    public void Include_Directive_Merges_Separate_File()
    {
        var h = new IntegrationHarness();
        string dir = Path.Combine(Path.GetTempPath(), "rc-inc-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string included = Path.Combine(dir, "sub.ini");
            File.WriteAllText(included, "sub:\ndemo.add 42 0\nRETURN\n");
            string main = Path.Combine(dir, "main.ini");
            File.WriteAllText(main, "INCLUDE sub.ini\nGOSUB sub\ndemo.ping\nEOF\n");

            bool ok = h.RunScriptFile(main);
            Assert.That(ok, Is.True);
            Assert.That(h.DemoModule.LastSum, Is.EqualTo(42), "included label reachable via GOSUB");
            Assert.That(h.DemoModule.PingCount, Is.EqualTo(1), "main script continues after GOSUB returns");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Test]
    public void Include_Cycle_Detected_And_Reported()
    {
        var h = new IntegrationHarness();
        string dir = Path.Combine(Path.GetTempPath(), "rc-cycle-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string a = Path.Combine(dir, "a.ini");
            string b = Path.Combine(dir, "b.ini");
            File.WriteAllText(a, "INCLUDE b.ini\n");
            File.WriteAllText(b, "INCLUDE a.ini\n");

            bool ok = h.RunScriptFile(a);
            Assert.That(ok, Is.False);
            bool saw = false;
            for (int i = 0; i < h.Sink.Errors.Count; i++)
            {
                if (h.Sink.Errors[i].Contains("circular", System.StringComparison.OrdinalIgnoreCase)
                    || h.Sink.Errors[i].Contains("cycle", System.StringComparison.OrdinalIgnoreCase))
                {
                    saw = true; break;
                }
            }
            Assert.That(saw, Is.True, "INCLUDE cycle must be reported");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Test]
    public void MenuVar_Sets_Variable_When_Menu_Shown()
    {
        var h = new IntegrationHarness();
        h.Prompter.ChooseQueue.Enqueue(0);   // pick first choice

        string script = @"
entry:
MENUSTART Choose;1;0
MENUVAR PICKED=hello
MENUCHOICE 1;target;First
MENUEND
SHOWMENU entry
EOF
target:
@%PICKED%
EOF
";
        h.RunScriptText(script);
        Assert.That(h.Sink.Lines, Does.Contain("hello"),
            "MENUVAR should be in scope after SHOWMENU routes to the chosen label");
    }

    [Test]
    public void Comments_And_Blank_Lines_Are_Skipped()
    {
        var h = new IntegrationHarness();
        string script = @"
# header comment

demo.ping     # inline comment
    # indented comment
demo.ping

EOF
";
        h.RunScriptText(script);
        Assert.That(h.DemoModule.PingCount, Is.EqualTo(2));
    }

    [Test]
    public void Var_Expansion_Applies_Inside_Quoted_String()
    {
        var h = new IntegrationHarness();
        string script = @"
VAR NAME=alice
echo ""hello %NAME%""
EOF
";
        h.RunScriptText(script);
        Assert.That(h.Sink.Lines, Does.Contain("hello alice"));
    }

    [Test]
    public void Unset_Removes_Variable()
    {
        var h = new IntegrationHarness();
        string script = @"
VAR X=first
UNSET X
@[%X%]
EOF
";
        h.RunScriptText(script);
        // After UNSET, %X% is unknown → the expander leaves it literal.
        Assert.That(h.Sink.Lines, Does.Contain("[%X%]"));
    }
}
