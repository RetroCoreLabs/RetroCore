//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Commands.Scripting.Interpreter;
using NUnit.Framework;

namespace RetroCore.Commands.Scripting.Tests
{
    [TestFixture]
    public sealed class ScriptHostTests
    {
        [Test]
        public void Plain_Commands_Dispatch_In_Order()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
record one
record two
record three
EOF
";
            bool ok = host.ExecuteText(script, ctx);
            Assert.That(ok, Is.True);
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "one", "two", "three" }));
        }

        [Test]
        public void Goto_Skips_Lines()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
GOTO end
record one
end:
record two
EOF
";
            host.ExecuteText(script, ctx);
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "two" }));
        }

        [Test]
        public void Gosub_Returns_To_Next_Line()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
GOSUB sub
record after
EOF
sub:
record insub
RETURN
";
            host.ExecuteText(script, ctx);
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "insub", "after" }));
        }

        [Test]
        public void Var_Expansion_Works_In_Command_Lines()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
VAR NAME=hello
record %NAME%
EOF
";
            host.ExecuteText(script, ctx);
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "hello" }));
        }

        [Test]
        public void If_Equals_True_Goto_Works()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
VAR X=1
IF %X% = 1 THEN GOTO yes
record no
EOF
yes:
record yes
EOF
";
            host.ExecuteText(script, ctx);
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "yes" }));
        }

        [Test]
        public void If_Condition_False_Falls_Through()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
VAR X=2
IF %X% = 1 THEN GOTO yes
record no
EOF
yes:
record yes
EOF
";
            host.ExecuteText(script, ctx);
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "no" }));
        }

        // The IF line of the older script files has no THEN: IF left = right SKIP|GOTO label|GOSUB label.
        // "IF %TRACE% = NONE SKIP" is such a line in a real start-up file.
        [TestCase("NONE", "after")]
        [TestCase("2", "skipped,after")]
        public void If_WithoutThen_Skip_SkipsTheNextLine_WhenTheTwoAreEqual(string trace, string expected)
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
VAR TRACE=" + trace + @"
IF %TRACE% = NONE SKIP
record skipped
record after
";
            host.ExecuteText(script, ctx);
            Assert.That(string.Join(",", module.Calls), Is.EqualTo(expected));
        }

        [TestCase("GOTO", "yes")]
        [TestCase("GOSUB", "yes,no")]
        public void If_WithoutThen_GotoAndGosub_GoToTheLabel(string word, string expected)
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
VAR X=1
IF %X% = 1 " + word + @" yes
record no
EOF
yes:
record yes
RETURN
";
            host.ExecuteText(script, ctx);
            Assert.That(string.Join(",", module.Calls), Is.EqualTo(expected));
        }

        // "<>" is "not equal" in the older script files.
        [TestCase("IF %X% <> 1 SKIP", "2", "after")]
        [TestCase("IF %X% <> 1 SKIP", "1", "skipped,after")]
        [TestCase("IF %X% <> ONE SKIP", "one", "skipped,after")]
        [TestCase("IF %X% <> 1 THEN SKIP", "2", "after")]
        [TestCase("IF %X% <> 1 THEN SKIP", "1", "skipped,after")]
        [TestCase("IF %X%<>1 THEN SKIP", "2", "after")]
        public void If_NotEqualWrittenAsLessGreater_IsTrueWhenTheTwoDiffer(string line, string x, string expected)
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
VAR X=" + x + @"
" + line + @"
record skipped
record after
";
            host.ExecuteText(script, ctx);
            Assert.That(string.Join(",", module.Calls), Is.EqualTo(expected));
        }

        [Test]
        public void Gosub_Depth_Enforced()
        {
            (_, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
GOSUB loop
EOF
loop:
GOSUB loop
RETURN
";
            bool ok = host.ExecuteText(script, ctx);
            Assert.That(ok, Is.False);
            Assert.That(ctx.Sink.Errors, Has.Some.Contains("stack overflow"));
        }

        [Test]
        public void Echo_Directive_Writes_To_Output()
        {
            (_, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = "@hello world\nEOF\n";
            host.ExecuteText(script, ctx);
            Assert.That(ctx.Sink.Lines, Has.Some.EqualTo("hello world"));
        }

        [Test]
        public void Menu_Invokes_Prompter_And_Jumps_To_Selected_Label()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, ScriptedPrompter prompter) = Setup.Build();
            prompter.ChooseDefaultIndex = 1;
            string script = @"
mymenu:
MENUSTART Pick one;2;0
MENUCHOICE 1;first;First option
MENUCHOICE 2;second;Second option
MENUEND
GOTO showit
first:
record first
EOF
second:
record second
EOF
showit:
SHOWMENU mymenu
EOF
";
            host.ExecuteText(script, ctx);
            // Default key is "2", which maps to the "second" choice.
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "second" }));
        }

        [Test]
        public void Unknown_Label_Reports_Error()
        {
            (_, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = "GOTO nope\nEOF\n";
            bool ok = host.ExecuteText(script, ctx);
            Assert.That(ok, Is.False);
            Assert.That(ctx.Sink.Errors, Has.Some.Contains("nope"));
        }

        [Test]
        public void Eof_Stops_Execution()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
record one
EOF
record two
";
            host.ExecuteText(script, ctx);
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "one" }));
        }

        [Test]
        public void Failed_Command_Continues_Script_Execution()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
fail
record after-failure
EOF
";
            host.ExecuteText(script, ctx);
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "after-failure" }));
            Assert.That(ctx.Sink.Errors, Has.Some.Contains("deliberate failure"));
        }

        /// <summary>A command of a machine that is not there is reported, and the script goes on.</summary>
        [Test]
        public void ACommandThatCannotRunNow_IsReported()
        {
            RecordingTestModule module = new RecordingTestModule();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(module);
            registry.AddModule(new OneMachineModule());
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            ScriptHost host = new ScriptHost(new CommandDispatcher(registry), new ScriptedPrompter());

            host.ExecuteText("card.add SMD\nrecord after\nEOF\n", ctx);

            Assert.That(ctx.Sink.Errors, Has.Some.StartsWith("card.add:"));
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "after" }));
        }

        [CommandModule(Name = "one-machine", Description = "Commands of one machine", RequireContextType = typeof(ScriptHostTests))]
        private sealed class OneMachineModule
        {
            [Command("card.add", Description = "Adds a card")]
            public void Add([Arg(Name = "type")] string type, ICommandContext ctx) => ctx.Output.WriteLine(type);
        }

        [Test]
        public void Comment_Lines_Are_Skipped()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, _) = Setup.Build();
            string script = @"
# This is a comment
record one     # inline comment
# Another comment
record two
EOF
";
            host.ExecuteText(script, ctx);
            Assert.That(module.Calls, Is.EquivalentTo(new[] { "one", "two" }));
        }
    }
}
