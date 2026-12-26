//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Commands.Scripting.Interpreter;
using NUnit.Framework;

namespace RetroCore.Commands.Scripting.Tests
{
    /// <summary>
    /// Script menus as the old RetroCore ran them (Emulated.Debugger DebugCommands.Scripts.cs): the
    /// named MENUSTART form, a choice that leads to another menu, Esc back to the menu before,
    /// GOTO to a menu's label, and MENUVAR choices that cycle a variable.
    /// </summary>
    [TestFixture]
    public sealed class MenuChainTests
    {
        [Test]
        public void Named_MENUSTART_needs_no_label_above_it()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, ScriptedPrompter prompter) = Setup.Build();
            prompter.Answers.Enqueue(1);
            host.ExecuteText("MENUSTART main;Main menu;1;0\nMENUCHOICE 1;one;One\nMENUCHOICE 2;two;Two\nMENUEND\nSHOWMENU main\nEOF\none:\nrecord one\nEOF\ntwo:\nrecord two\nEOF\n", ctx);

            Assert.That(prompter.Titles, Is.EqualTo(new[] { "Main menu" }));
            Assert.That(module.Calls, Is.EqualTo(new[] { "two" }));
        }

        [Test]
        public void A_choice_naming_a_menu_shows_it_and_Esc_goes_back_to_the_menu_before()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, ScriptedPrompter prompter) = Setup.Build();
            prompter.Answers.Enqueue(1);      // main: "Disks" leads to the disks menu
            prompter.Answers.Enqueue(null);   // disks: Esc, back to main
            prompter.Answers.Enqueue(0);      // main: "Boot"
            host.ExecuteText(
                "MENUSTART main;Main;1;0\nMENUCHOICE 1;boot;Boot\nMENUCHOICE 2;disks;Disks\nMENUEND\n" +
                "MENUSTART disks;Disks;1;0\nMENUCHOICE 1;disk1;Disk 1\nMENUEND\n" +
                "SHOWMENU main\nEOF\nboot:\nrecord boot\nEOF\ndisk1:\nrecord disk1\nEOF\n",
                ctx);

            Assert.That(prompter.Titles, Is.EqualTo(new[] { "Main", "Disks", "Main" }));
            Assert.That(module.Calls, Is.EqualTo(new[] { "boot" }));
        }

        [Test]
        public void GOTO_to_a_menus_label_shows_the_menu_and_Esc_there_ends_the_script()
        {
            // Running into a menu block only defines the menu (as in the old runner); a GOTO to its
            // label shows it.
            (RecordingTestModule module2, ScriptHost host2, RecordingContext ctx2, ScriptedPrompter prompter2) = Setup.Build();
            prompter2.Answers.Enqueue(null);
            host2.ExecuteText("GOTO start\nrecord after\nEOF\nstart:\nMENUSTART Start;1;0\nMENUCHOICE 1;go;Go\nMENUEND\nrecord fell-through\nEOF\ngo:\nrecord go\nEOF\n", ctx2);
            Assert.That(prompter2.Titles, Is.EqualTo(new[] { "Start" }));
            Assert.That(module2.Calls, Is.Empty, "Esc on a menu reached by GOTO ends the script");
        }

        [Test]
        public void A_MENUVAR_choice_cycles_its_variable_and_the_menu_stays_with_it_highlighted()
        {
            (RecordingTestModule module, ScriptHost host, RecordingContext ctx, ScriptedPrompter prompter) = Setup.Build();
            prompter.Answers.Enqueue(1);   // "S. Speed" - cycles slow -> fast, menu again
            prompter.Answers.Enqueue(0);   // "G. Go"
            host.ExecuteText(
                "MENUSTART main;Main;G;0\nMENUCHOICE G;go;Go\nMENUVAR S;SPEED;Speed;slow:Slow,fast:Fast\nMENUEND\n" +
                "SHOWMENU main\nEOF\ngo:\nrecord %SPEED%\nEOF\n",
                ctx);

            Assert.That(prompter.Titles.Count, Is.EqualTo(2), "the menu is shown again after cycling");
            Assert.That(prompter.ChoseFrom, Does.Contain("S. Speed: Slow").And.Contain("S. Speed: Fast"));
            Assert.That(prompter.Defaults, Is.EqualTo(new List<int> { 0, 1 }), "the highlight stays on the cycled choice");
            Assert.That(module.Calls, Is.EqualTo(new[] { "fast" }));
        }
    }
}
