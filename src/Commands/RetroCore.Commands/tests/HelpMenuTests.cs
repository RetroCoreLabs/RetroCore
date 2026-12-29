//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using NUnit.Framework;

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Help;
using RetroCore.Commands.Registry;

namespace RetroCore.Commands.Tests
{
    /// <summary>
    /// The help: its groups, the menu's keys and numbers, and the short lines of the lists.
    /// </summary>
    [TestFixture]
    public sealed class HelpMenuTests
    {
        private const int Screen = 5;

        [Test]
        public void TheGroups_StandInTheirOwnOrder_NotInTheAlphabet_AndACommandCanNameAnother()
        {
            List<HelpGroup> groups = Index().Groups();

            Assert.That(Titles(groups), Is.EqualTo(new[] { CommandCategories.Machine, CommandCategories.Media, CommandCategories.Network, "A plug-in", CommandCategories.Other }));
            Assert.That(groups[0].Commands[0].Path, Is.EqualTo("machine.c01"));
            Assert.That(groups[1].Commands[0].Path, Is.EqualTo("machine.mount"), "the command names a group other than its module's");
            Assert.That(groups[0].Words, Is.EqualTo("machine"));
        }

        [Test]
        public void EnterOpensTheGroup_ThenTheCommand_ThenTakesIt_AndBackMarksWhereItCameFrom()
        {
            HelpMenu menu = new HelpMenu(Index());
            Assert.That(menu.Handle(HelpMenuKey.Down, Screen), Is.EqualTo(HelpMenuStep.Changed));
            Assert.That(menu.Handle(HelpMenuKey.Enter, Screen), Is.EqualTo(HelpMenuStep.Changed));
            Assert.That(menu.Page, Is.EqualTo(HelpMenuPage.Commands));
            Assert.That(menu.Title, Is.EqualTo("Help > " + CommandCategories.Media));

            Assert.That(menu.Handle(HelpMenuKey.Enter, Screen), Is.EqualTo(HelpMenuStep.Changed));
            Assert.That(menu.Command!.Path, Is.EqualTo("machine.mount"));
            Assert.That(menu.Text, Does.Contain("Usage: machine.mount"));
            Assert.That(menu.Handle(HelpMenuKey.Enter, Screen), Is.EqualTo(HelpMenuStep.Taken));

            Assert.That(menu.Handle(HelpMenuKey.Back, Screen), Is.EqualTo(HelpMenuStep.Changed));
            Assert.That(menu.Handle(HelpMenuKey.Back, Screen), Is.EqualTo(HelpMenuStep.Changed));
            Assert.That(menu.Page, Is.EqualTo(HelpMenuPage.Groups));
            Assert.That(menu.Selected, Is.EqualTo(1), "the group it came from");
            Assert.That(menu.Handle(HelpMenuKey.Back, Screen), Is.EqualTo(HelpMenuStep.Closed));
        }

        [Test]
        public void ANumber_OpensItsLineAtOnce_UnlessALongerNumberCanStartWithIt()
        {
            HelpMenu menu = new HelpMenu(Index());
            Assert.That(menu.HandleDigit(1), Is.EqualTo(HelpMenuStep.Changed));
            Assert.That(menu.Page, Is.EqualTo(HelpMenuPage.Commands), "5 groups: 1 can only be the first");

            Assert.That(menu.Items.Count, Is.EqualTo(12), "precondition: 1 can also be the start of 10, 11 and 12");
            Assert.That(menu.HandleDigit(1), Is.EqualTo(HelpMenuStep.Changed));
            Assert.That(menu.Page, Is.EqualTo(HelpMenuPage.Commands), "only marked");
            Assert.That(menu.Selected, Is.EqualTo(0));
            menu.HandleDigit(2);
            Assert.That(menu.Command!.Path, Is.EqualTo("machine.c12"));

            menu.Handle(HelpMenuKey.Back, Screen);
            menu.HandleDigit(2);
            Assert.That(menu.Command!.Path, Is.EqualTo("machine.c02"), "20 is no line, so 2 is opened at once");

            menu.Handle(HelpMenuKey.Back, Screen);
            menu.HandleDigit(1);
            menu.Handle(HelpMenuKey.Enter, Screen);
            Assert.That(menu.Command!.Path, Is.EqualTo("machine.c01"));
        }

        [Test]
        public void TheArrows_GoRoundAtTheEnds_AndAKeyInBetweenEndsTheNumber()
        {
            HelpMenu menu = new HelpMenu(Index());
            menu.HandleDigit(1);
            menu.Handle(HelpMenuKey.Up, Screen);
            Assert.That(menu.Selected, Is.EqualTo(11));
            menu.Handle(HelpMenuKey.Down, Screen);
            Assert.That(menu.Selected, Is.EqualTo(0));
            menu.Handle(HelpMenuKey.PageDown, Screen);
            Assert.That(menu.Selected, Is.EqualTo(5));

            menu.HandleDigit(1);
            menu.Handle(HelpMenuKey.Down, Screen);
            menu.HandleDigit(1);
            Assert.That(menu.Page, Is.EqualTo(HelpMenuPage.Commands), "1, down, 1 is not 11");
            Assert.That(menu.HandleDigit(0), Is.EqualTo(HelpMenuStep.Changed));
            Assert.That(menu.Command!.Path, Is.EqualTo("machine.c10"));
        }

        [Test]
        public void ShowCommand_GoesStraightToOneCommand_AndBackLeadsToItsGroup()
        {
            HelpMenu menu = new HelpMenu(Index());
            Assert.That(menu.ShowCommand("machine.nothing"), Is.False);
            Assert.That(menu.Page, Is.EqualTo(HelpMenuPage.Groups));
            Assert.That(menu.ShowCommand("machine.c07"), Is.True);
            menu.Handle(HelpMenuKey.Back, Screen);
            Assert.That(menu.Title, Is.EqualTo("Help > " + CommandCategories.Machine));
            Assert.That(menu.Selected, Is.EqualTo(6));
        }

        [Test]
        public void TheTextOverview_OfManyCommands_HasOneLineForEachGroup_AndAGroupCanBeAskedFor()
        {
            HelpRenderer renderer = new HelpRenderer(Index(many: true));
            string overview = renderer.RenderOverview();

            Assert.That(overview, Does.Contain("Available commands: 27, in these groups:"));
            Assert.That(overview, Does.Not.Contain("machine.c01"));
            Assert.That(overview.Split('\n').Length, Is.LessThan(15));
            Assert.That(renderer.RenderGroup(2), Does.Contain("machine.mount").And.Not.Contain("machine.c01"));
            Assert.That(renderer.RenderGroup(0), Is.Null);
            Assert.That(renderer.RenderGroup(6), Is.Null);
        }

        [Test]
        public void TheTextOverview_OfFewCommands_NamesThemAll()
        {
            Assert.That(new HelpRenderer(Index()).RenderOverview(), Does.Contain("machine.c01").And.Contain("machine.mount"));
        }

        [TestCase("Start the machine from a drive: device.boot BD0 | HD0. The card must be there.", 60, "Start the machine from a drive")]
        [TestCase("Show or set the speed (e.g. 150 per cent). Saved.", 60, "Show or set the speed (e.g. 150 per cent)")]
        [TestCase("Tape: start the motor.", 60, "Tape: start the motor")]
        [TestCase("Put a file in a drive by its name", 20, "Put a file in a...")]
        [TestCase("Copy a file onto an image (8.3 names; no folders). Then more.", 60, "Copy a file onto an image (8.3 names; no folders)")]
        [TestCase("Stop it.", 60, "Stop it")]
        [TestCase(null, 60, "")]
        public void Short_IsTheFirstSentence_CutAtAWordWhenTooLong(string? description, int width, string expected)
        {
            Assert.That(HelpText.Short(description, width), Is.EqualTo(expected));
        }

        [Test]
        public void Wrap_BreaksAtSpaces_KeepsTheIndent_AndLosesNothing()
        {
            List<string> lines = HelpText.Wrap("one two three four\r\n\r\n    aaa bbb ccc ddd\n0123456789ABCDEFGH", 12);
            Assert.That(lines, Is.EqualTo(new[] { "one two", "three four", string.Empty, "    aaa bbb", "    ccc ddd", "0123456789AB", "CDEFGH" }));
        }

        private static string[] Titles(List<HelpGroup> groups)
        {
            string[] titles = new string[groups.Count];
            for (int i = 0; i < titles.Length; i++) titles[i] = groups[i].Title;
            return titles;
        }

        private static HelpIndex Index(bool many = false)
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new PlugInModule());
            registry.AddModule(new NoGroupModule());
            registry.AddModule(new NetModule());
            registry.AddModule(new MachineModule());
            if (many) registry.AddModule(new MoreMachineModule());
            registry.BindContext(new TestContext());
            return new HelpIndex(registry);
        }

        [CommandModule(Name = "machine", Category = CommandCategories.Machine)]
        private sealed class MachineModule
        {
            [Command("machine.mount", Category = CommandCategories.Media, Description = "Put a file in a drive.")] public void Mount() { }
            [Command("machine.c01", Description = "Command 1.")] public void C01() { }
            [Command("machine.c02", Description = "Command 2.")] public void C02() { }
            [Command("machine.c03", Description = "Command 3.")] public void C03() { }
            [Command("machine.c04", Description = "Command 4.")] public void C04() { }
            [Command("machine.c05", Description = "Command 5.")] public void C05() { }
            [Command("machine.c06", Description = "Command 6.")] public void C06() { }
            [Command("machine.c07", Description = "Command 7.")] public void C07() { }
            [Command("machine.c08", Description = "Command 8.")] public void C08() { }
            [Command("machine.c09", Description = "Command 9.")] public void C09() { }
            [Command("machine.c10", Description = "Command 10.")] public void C10() { }
            [Command("machine.c11", Description = "Command 11.")] public void C11() { }
            [Command("machine.c12", Description = "Command 12.")] public void C12() { }
        }

        [CommandModule(Name = "more", Category = CommandCategories.Machine)]
        private sealed class MoreMachineModule
        {
            [Command("more.m01", Description = "Command 1.")] public void C01() { }
            [Command("more.m02", Description = "Command 2.")] public void C02() { }
            [Command("more.m03", Description = "Command 3.")] public void C03() { }
            [Command("more.m04", Description = "Command 4.")] public void C04() { }
            [Command("more.m05", Description = "Command 5.")] public void C05() { }
            [Command("more.m06", Description = "Command 6.")] public void C06() { }
            [Command("more.m07", Description = "Command 7.")] public void C07() { }
            [Command("more.m08", Description = "Command 8.")] public void C08() { }
            [Command("more.m09", Description = "Command 9.")] public void C09() { }
            [Command("more.m10", Description = "Command 10.")] public void C10() { }
            [Command("more.m11", Description = "Command 11.")] public void C11() { }
        }

        [CommandModule(Name = "net", Category = CommandCategories.Network)]
        private sealed class NetModule
        {
            [Command("net.show")] public void Show() { }
        }

        [CommandModule(Name = "plug", Category = "A plug-in")]
        private sealed class PlugInModule
        {
            [Command("plug.run")] public void Run() { }
        }

        [CommandModule(Name = "none")]
        private sealed class NoGroupModule
        {
            [Command("alone")] public void Alone() { }
        }
    }
}
