//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using NUnit.Framework;

using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Help;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Machines.Console;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The help menu as text: what stands on the screen after each key, and that only a typed help is a menu.
    /// </summary>
    [TestFixture]
    public sealed class TextHelpMenuTests
    {
        private const int Columns = 60;

        // 5 lines of the list and 4 others.
        private const int Lines = 11;

        [Test]
        public void ItDrawsInItsOwnLines_AndNothingIsWiderThanTheScreen()
        {
            Screen screen = new Screen();
            ICommandDescriptor? wanted = Run(screen, Key(ConsoleKey.DownArrow), Key(ConsoleKey.DownArrow), Key(ConsoleKey.UpArrow), Key(ConsoleKey.Escape));

            Assert.That(wanted, Is.Null);
            Assert.That(screen.Rows.Count, Is.EqualTo(9), "drawn four times in the same nine lines");
            Assert.That(screen.Rows[0], Is.EqualTo("Help"));
            Assert.That(screen.Marked(), Does.Contain(CommandCategories.Media));
            for (int i = 0; i < screen.Rows.Count; i++) Assert.That(screen.Rows[i].Length, Is.LessThan(Columns), screen.Rows[i]);
        }

        [Test]
        public void ALongList_MovesWithTheMark_AndSaysWhereItIs()
        {
            Screen screen = new Screen();
            Run(screen, Typed('1'), Key(ConsoleKey.End), Key(TextConsoleSession.SwitchKey));

            Assert.That(screen.Rows[0], Does.EndWith("(4-8 of 8)"));
            Assert.That(screen.Marked(), Does.Contain("machine.c8"));
            Assert.That(screen.Text, Does.Not.Contain("machine.c3 "));
        }

        [Test]
        public void TheCommandChosen_ComesBack_AndItsTextStaysOnTheScreen()
        {
            Screen screen = new Screen();
            ICommandDescriptor? wanted = Run(screen, Typed('1'), Typed('3'), Key(ConsoleKey.Enter));

            Assert.That(wanted!.Path, Is.EqualTo("machine.c3"));
            Assert.That(screen.Text, Does.Contain("Command: machine.c3"));
        }

        [Test]
        public void ALongText_MovesWithTheArrows()
        {
            Screen screen = new Screen();
            Run(screen, Typed('1'), Typed('1'), Key(ConsoleKey.DownArrow), Key(TextConsoleSession.SwitchKey));

            Assert.That(screen.Rows[2], Does.Not.Contain("Command: machine.c1"), "one line up");
            Assert.That(screen.Rows[0], Does.Contain("(2-6 of "));
        }

        [Test]
        public void ArrowsSentAsThreeBytes_FromATelnetTerminal_Work()
        {
            Screen screen = new Screen();
            Run(screen, Typed('\u001b'), Typed('['), Typed('B'), Key(TextConsoleSession.SwitchKey));
            Assert.That(screen.Marked(), Does.Contain(CommandCategories.Media));
        }

        [Test]
        public void InputThatEnds_LeavesTheHelp()
        {
            Assert.That(Run(new Screen()), Is.Null);
        }

        [Test]
        public void HelpIsAMenu_OnlyForTheLineAPersonTyped()
        {
            CommandRegistry registry = Registry();
            int shown = 0;
            string start = string.Empty;
            TypedHelp help = new TypedHelp(menu =>
            {
                shown++;
                start = menu.Title;
                return null;
            }, alsoForOneCommand: true);
            help.Index = new HelpIndex(registry);
            registry.AddModule(new RetroCore.Commands.BuiltIn.Modules.CoreCommandModule(registry, null, help));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            HelpContext context = new HelpContext();
            registry.BindContext(context);

            dispatcher.InvokeText("help", context);
            Assert.That(shown, Is.Zero, "a script or the MCP port");
            Assert.That(context.Sink.Text, Does.Contain("Available commands"));

            help.RunTyped("help", line => dispatcher.InvokeText(line, context));
            Assert.That(shown, Is.EqualTo(1));
            help.RunTyped("help machine.c3", line => dispatcher.InvokeText(line, context));
            Assert.That(start, Does.EndWith("> machine.c3"));
            Assert.That(shown, Is.EqualTo(2));

            TypedHelp textForOne = new TypedHelp(menu => null, alsoForOneCommand: false) { Index = help.Index };
            textForOne.RunTyped("help machine.c3", line => Assert.That(textForOne.IsAvailable, Is.False));
            textForOne.RunTyped("help", line => Assert.That(textForOne.IsAvailable, Is.True));

            help.RunTyped("script.run a-script-that-runs-help", line => dispatcher.InvokeText("help", context));
            Assert.That(shown, Is.EqualTo(2), "help inside a script a person started");

            // The typed lines are kept for the history command; what a script or the MCP port runs is not.
            help.History = new RetroCore.Commands.History.TypedCommandHistory();
            help.RunTyped("script.run a-script-that-runs-help", line => dispatcher.InvokeText("help", context));
            Assert.That(help.History.Copy(out _), Is.EqualTo(new[] { "script.run a-script-that-runs-help" }));
        }

        [Test]
        public void TheCommandChosen_StandsOnTheNextCommandLine_AndCanBeFinished()
        {
            using StringWriter terminal = new StringWriter();
            List<string> ran = new List<string>();
            TextConsoleSession? session = null;
            session = new TextConsoleSession(
                terminal,
                () => null,
                (console, character) => { },
                line =>
                {
                    ran.Add(line);
                    if (line == "help") session!.FillNextLine("device.boot ");
                },
                lines => { });
            session.OpenCommandLine();
            Type(session, "help\r");
            Assert.That(terminal.ToString(), Does.EndWith("cli> device.boot "));
            Type(session, "BD0\r");
            Type(session, "x\r");

            Assert.That(ran, Is.EqualTo(new[] { "help", "device.boot BD0", "x" }));
        }

        [Test]
        [Timeout(10000)]
        public void OverThePicture_TheMenuTakesEveryKey_UntilItIsLeft()
        {
            Screen screen = new Screen();
            OverlayChooser chooser = new OverlayChooser(() => { }, screen.Add, screen.Replace);
            HelpMenu menu = new HelpMenu(new HelpIndex(Registry()));
            System.Threading.Tasks.Task<ICommandDescriptor?> shown = System.Threading.Tasks.Task.Run(() => chooser.ShowHelp(menu, Columns, Lines));
            while (!chooser.Waiting) System.Threading.Thread.Sleep(1);

            Assert.That(chooser.TryText("1"), Is.True);
            Assert.That(chooser.TryKey(HostKey.End), Is.True);
            Assert.That(chooser.TryKey(HostKey.Return), Is.True);
            Assert.That(chooser.TryKey(HostKey.Return), Is.True);

            Assert.That(shown.Result!.Path, Is.EqualTo("machine.c8"));
            Assert.That(screen.Rows.Count, Is.EqualTo(9), "drawn over its own lines");
            Assert.That(chooser.TryKey(HostKey.Down), Is.False, "the keys are the command line's again");
        }

        private static void Type(TextConsoleSession session, string text)
        {
            for (int i = 0; i < text.Length; i++) session.KeyPressed(Typed(text[i]));
            session.Pump();
        }

        private static ConsoleKeyInfo Key(ConsoleKey key) => new ConsoleKeyInfo('\0', key, false, false, false);

        private static ConsoleKeyInfo Typed(char character) => new ConsoleKeyInfo(character, (ConsoleKey)0, false, false, false);

        private static ICommandDescriptor? Run(Screen screen, params ConsoleKeyInfo[] keys)
        {
            int next = 0;
            TextHelpMenu text = new TextHelpMenu(timeout => next < keys.Length ? keys[next++] : null, screen.Write, Columns, Lines);
            return text.Run(new HelpMenu(new HelpIndex(Registry())));
        }

        private static CommandRegistry Registry()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineModule());
            registry.AddModule(new MediaModule());
            registry.AddModule(new NetModule());
            registry.BindContext(new HelpContext());
            return registry;
        }

        // A terminal that knows what the menu uses: line end, cursor up, erase line, reverse.
        private sealed class Screen
        {
            private readonly List<bool> _reverse = new List<bool>();
            private int _row;

            public List<string> Rows { get; } = new List<string>();

            public string Text => string.Join("\n", Rows);

            public void Add(string line, bool marked)
            {
                Rows.Add(line);
                _reverse.Add(marked);
            }

            public void Replace(int linesFromEnd, string line, bool marked)
            {
                Rows[Rows.Count - 1 - linesFromEnd] = line;
                _reverse[_reverse.Count - 1 - linesFromEnd] = marked;
            }

            public string Marked()
            {
                int at = _reverse.IndexOf(true);
                Assert.That(at, Is.GreaterThanOrEqualTo(0), "a line is marked");
                Assert.That(_reverse.LastIndexOf(true), Is.EqualTo(at), "only one line is marked");
                return Rows[at];
            }

            public void Write(string text)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (c == '\r') continue;
                    if (c == '\n')
                    {
                        _row++;
                        continue;
                    }

                    if (c == '\u001b')
                    {
                        int end = i + 2;
                        while (!char.IsLetter(text[end])) end++;
                        Code(text.Substring(i + 2, end - i - 2), text[end]);
                        i = end;
                        continue;
                    }

                    Grow();
                    Rows[_row] += c;
                }
            }

            private void Code(string number, char final)
            {
                if (final == 'A')
                {
                    _row -= int.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
                    Assert.That(_row, Is.GreaterThanOrEqualTo(0), "never above its own lines");
                    return;
                }

                Grow();
                if (final == 'K')
                {
                    Rows[_row] = string.Empty;
                    _reverse[_row] = false;
                }
                else if (number == "7")
                {
                    _reverse[_row] = true;
                }
            }

            private void Grow()
            {
                while (Rows.Count <= _row) Add(string.Empty, false);
            }
        }

        private sealed class HelpContext : ICommandContext
        {
            public TextSink Sink { get; } = new TextSink();

            public object? Host => null;

            public ICommandOutputSink Output => Sink;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NoServices();

            public bool IsOnMachineThread => true;

            public event ContextChanged? HostChanged
            {
                add { }
                remove { }
            }

            public void InvokeOnMachineThread(MachineThreadAction action) => action();
        }

        private sealed class NoServices : IServiceProvider
        {
            public object? GetService(Type serviceType) => null;
        }

        private sealed class TextSink : ICommandOutputSink
        {
            private readonly StringBuilder _all = new StringBuilder();

            public string Text => _all.ToString();

            public void WriteText(string text) => _all.Append(text);

            public void WriteLine(string line) => _all.AppendLine(line);

            public void WriteError(string message) => _all.AppendLine(message);

            public void WriteTable(ITableModel table) => _all.AppendLine("table");

            public void WriteTree(ITreeModel tree) => _all.AppendLine("tree");

            public void WriteProgress(IProgressModel progress) => _all.AppendLine("progress");
        }

        [CommandModule(Name = "machine", Category = CommandCategories.Machine)]
        private sealed class MachineModule
        {
            [Command("machine.c1", Description = "The first one, with a text so long that it does not fit in a line, nor in two, and not even in the five lines the small screen of this test has for it, so that a person has to move it up with the arrows to read how it ends, and it does end here, after all of these words, at last, on another line than the one it started on.")] public void C1() { }

            [Command("machine.c2", Description = "Two.")] public void C2() { }

            [Command("machine.c3", Description = "Three.")] public void C3() { }

            [Command("machine.c4", Description = "Four.")] public void C4() { }

            [Command("machine.c5", Description = "Five.")] public void C5() { }

            [Command("machine.c6", Description = "Six.")] public void C6() { }

            [Command("machine.c7", Description = "Seven.")] public void C7() { }

            [Command("machine.c8", Description = "Eight.")] public void C8() { }
        }

        [CommandModule(Name = "media", Category = CommandCategories.Media)]
        private sealed class MediaModule
        {
            [Command("media.search", Description = "Search.")] public void Search() { }
        }

        [CommandModule(Name = "net", Category = CommandCategories.Network)]
        private sealed class NetModule
        {
            [Command("net.show", Description = "Show.")] public void Show() { }
        }
    }
}
