//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Shell;
using RetroCore.Hosting.Machines.Tests.Samples;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The shared machine list and the <c>ui.*</c> commands, through the whole command stack both
    /// hosts build.
    /// </summary>
    [TestFixture]
    public sealed class UiCommandModuleTests
    {
        // Keeps the sample machines loaded so the catalogue scan finds fakez80.
        private static readonly Type PinZ80 = typeof(FakeZ80Machine);

        private static readonly MachineCatalogueEntry[] Machines =
        {
            new MachineCatalogueEntry { Id = "zeta", DisplayName = "Zeta", Family = "Z80", Vendor = "Acorn" },
            new MachineCatalogueEntry { Id = "alpha", DisplayName = "Alpha", Family = "Z80", Vendor = "Sinclair" },
            new MachineCatalogueEntry { Id = "mid", DisplayName = "Mid", Family = "6502", Vendor = "acorn" },
            new MachineCatalogueEntry { Id = "bare", DisplayName = "Bare" },
        };

        [Test]
        public void Favourites_then_recent_then_all_by_CPU()
        {
            IReadOnlyList<MachineListRow> rows = MachineList.Build(Machines, new[] { "ZETA", "gone" }, new[] { "mid", "zeta" }, MachineListGrouping.Cpu);

            Assert.That(Print(rows), Is.EqualTo(
                "# Favourites|Zeta|# Recent|Mid|Zeta|# All machines|## 6502|Mid|## Z80|Alpha|Zeta|## Other|Bare"),
                "the machines that state no CPU come last, under a plain heading; a favourite that no longer exists is left out");
        }

        [Test]
        public void All_by_brand_ignores_capitals_and_alphabetical_has_no_headings()
        {
            Assert.That(Print(MachineList.Build(Machines, Array.Empty<string>(), Array.Empty<string>(), MachineListGrouping.Brand)),
                Is.EqualTo("# All machines|## acorn|Mid|Zeta|## Sinclair|Alpha|## Other|Bare"));
            Assert.That(Print(MachineList.Build(Machines, Array.Empty<string>(), Array.Empty<string>(), MachineListGrouping.Alphabetical)),
                Is.EqualTo("# All machines|Alpha|Bare|Mid|Zeta"));
        }

        [Test]
        public void Without_a_window_the_list_is_printed_and_the_rest_says_there_is_none()
        {
            CliBootstrapResult r = Boot(null, out TestSink sink);

            r.Dispatcher.InvokeText("ui.machines.list brand", r.Context);
            Assert.That(sink.Lines, Does.Contain("All machines"));
            Assert.That(sink.Lines.Exists(l => l.EndsWith("(fakez80)", StringComparison.Ordinal)), Is.True, string.Join("\n", sink.Lines));

            r.Dispatcher.InvokeText("ui.sidepanel.set narrow", r.Context);
            Assert.That(sink.Errors[sink.Errors.Count - 1], Does.Contain("no window"));
        }

        [Test]
        public void With_a_window_each_command_reaches_it()
        {
            FakeWindow window = new FakeWindow();
            CliBootstrapResult r = Boot(window, out TestSink sink);

            string[] lines =
            {
                "ui.sidepanel.set NARROW", "ui.sidepanel.cycle", "ui.machines.group az", "ui.machines.select FAKEZ80",
                "ui.machines.start fakez80", "ui.settings.open About", "ui.settings.open", "ui.theme.set Light", "ui.icons.coloured off",
            };
            for (int i = 0; i < lines.Length; i++) r.Dispatcher.InvokeText(lines[i], r.Context);

            Assert.That(sink.Errors, Is.Empty);
            Assert.That(string.Join("|", window.Calls), Is.EqualTo(
                "panel narrow|cycle|group Alphabetical|select fakez80|start fakez80|settings About|settings |theme Light|icons False"));
        }

        [Test]
        public void Wrong_words_are_refused_and_change_nothing()
        {
            FakeWindow window = new FakeWindow();
            CliBootstrapResult r = Boot(window, out TestSink sink);

            string[] lines = { "ui.sidepanel.set wide", "ui.machines.group colour", "ui.machines.start nosuch", "ui.icons.coloured maybe", "ui.theme.set nosuch" };
            for (int i = 0; i < lines.Length; i++)
            {
                int before = sink.Errors.Count;
                r.Dispatcher.InvokeText(lines[i], r.Context);
                Assert.That(sink.Errors.Count, Is.EqualTo(before + 1), lines[i]);
            }
            Assert.That(window.Calls, Is.EqualTo(new[] { "theme nosuch" }), "only the theme list is the window's own");
        }

        /// <summary>The help window's commands reach the window, with the machine and the chapter checked first.</summary>
        [Test]
        public void Help_commands_reach_the_window()
        {
            FakeWindow window = new FakeWindow();
            CliBootstrapResult r = Boot(window, out TestSink sink);

            string[] lines = { "ui.help.open", "ui.help.open FAKEZ80", "ui.help.open fakez80 install", "ui.help.close", "ui.help.atstart off", "ui.help.atstart on" };
            for (int i = 0; i < lines.Length; i++) r.Dispatcher.InvokeText(lines[i], r.Context);
            Assert.That(sink.Errors, Is.Empty);
            Assert.That(string.Join("|", window.Calls), Is.EqualTo("help  |help fakez80 |help fakez80 install|help close|help at start False|help at start True"));

            string[] wrong = { "ui.help.open nosuch", "ui.help.open fakez80 nosuch", "ui.help.atstart maybe" };
            for (int i = 0; i < wrong.Length; i++)
            {
                int before = sink.Errors.Count;
                r.Dispatcher.InvokeText(wrong[i], r.Context);
                Assert.That(sink.Errors.Count, Is.EqualTo(before + 1), wrong[i]);
            }
        }

        /// <summary>The Settings buttons, the favourite star and the question windows reach the window; a wrong word reaches nothing.</summary>
        [Test]
        public void Settings_favourites_and_dialogs_reach_the_window()
        {
            FakeWindow window = new FakeWindow();
            CliBootstrapResult r = Boot(window, out TestSink sink);

            string[] lines = { "ui.settings.save", "ui.settings.cancel", "ui.machines.favourite FAKEZ80 on", "ui.machines.favourite fakez80 off", "ui.dialog.list", "ui.dialog.press \"Stop and close\"" };
            for (int i = 0; i < lines.Length; i++) r.Dispatcher.InvokeText(lines[i], r.Context);
            Assert.That(sink.Errors, Is.Empty);
            Assert.That(string.Join("|", window.Calls), Is.EqualTo("save|cancel|favourite fakez80 True|favourite fakez80 False|dialogs|press Stop and close"));
            Assert.That(sink.Lines, Does.Contain("Stop Fake and close? [Stop and close] [Cancel]"));

            string[] wrong = { "ui.machines.favourite fakez80 maybe", "ui.machines.favourite nosuch on", "ui.dialog.press Maybe" };
            for (int i = 0; i < wrong.Length; i++)
            {
                int before = sink.Errors.Count;
                r.Dispatcher.InvokeText(wrong[i], r.Context);
                Assert.That(sink.Errors.Count, Is.EqualTo(before + 1), wrong[i]);
            }
        }

        /// <summary>
        /// The button's words may be typed with or without quotes, and with an apostrophe: each way
        /// presses the whole words. A word that matches no button is an error, never a quiet "pressed".
        /// </summary>
        [Test]
        public void Dialog_press_takes_the_whole_words_with_or_without_quotes()
        {
            FakeWindow window = new FakeWindow();
            CliBootstrapResult r = Boot(window, out TestSink sink);

            string[] lines = { "ui.dialog.press Don't save", "ui.dialog.press \"Don't save\"", "ui.dialog.press Stop and close", "ui.dialog.press 'Stop and close'" };
            for (int i = 0; i < lines.Length; i++)
            {
                r.Dispatcher.InvokeText(lines[i], r.Context);
                Assert.That(sink.Errors, Is.Empty, lines[i]);
            }
            Assert.That(string.Join("|", window.Calls), Is.EqualTo("press Don't save|press Don't save|press Stop and close|press Stop and close"));

            r.Dispatcher.InvokeText("ui.dialog.press Don't", r.Context);
            Assert.That(sink.Errors.Count, Is.EqualTo(1), "part of the words presses nothing");
            Assert.That(sink.Errors[0], Does.Contain("no open question window has a button 'Don't'"));
        }

        /// <summary>The commands of the bus window reach the window, and wrong words do not.</summary>
        [Test]
        public void The_bus_window_commands_reach_the_window()
        {
            FakeWindow window = new FakeWindow();
            CliBootstrapResult r = Boot(window, out TestSink sink);
            string[] good =
            {
                "ui.bus.open", "ui.bus.select iec", "ui.bus.view timeline", "ui.bus.view activity", "ui.bus.close",
                "ui.iec.open", "ui.iec.transfer 3", "ui.iec.transfer newest", "ui.iec.show --device 8 --errors", "ui.iec.show",
                "ui.iec.bytes commands", "ui.iec.bytes data", "ui.iec.lines in", "ui.iec.lines later", "ui.iec.close",
                "ui.bus.view records", "ui.bus.view story", "ui.bus.freeze on", "ui.bus.transfer 12", "ui.bus.transfer newest", "ui.bus.problem",
                "ui.bus.detail LINES", "ui.bus.time whole", "ui.bus.show --device 3 --errors --find READ", "ui.bus.show",
                "ui.bus.filter kind:bytes -command:unlisten text:\"READ ERROR\"", "ui.bus.filter", "ui.bus.filter --story device:8 -result:ok", "ui.bus.filter --story -result:ok", "ui.bus.filter -kind:lines",
            };
            for (int i = 0; i < good.Length; i++) r.Dispatcher.InvokeText(good[i], r.Context);
            Assert.That(sink.Errors, Is.Empty);
            Assert.That(window.Calls, Is.EqualTo(new[]
            {
                "bus Open ", "bus Select iec", "bus ShowTimeline ", "bus ShowSelectedBus ", "bus Close ",
                "iec Open 0", "iec Choose 3", "iec Choose 0", "show 8 -1 True", "show -1 -1 False",
                "iec ShowCommands 0", "iec ShowData 0", "iec ZoomIn 0", "iec Later 0", "iec Close 0",
                "bus ShowRecords ", "bus ShowStory ", "bus Freeze on", "bus Transfer 12", "bus Transfer 0", "bus NextProblem ",
                "bus Detail lines", "bus Time whole", "bus show 3 True READ", "bus show -1 False ",
                "bus filter records [kind:bytes -command:unlisten text:\"READ ERROR\"]", "bus filter records []", "bus filter story [device:8 -result:ok]", "bus filter story [-result:ok]", "bus filter records [-kind:lines]",
            }));

            string[] wrong = { "ui.bus.view both", "ui.iec.transfer 0", "ui.iec.transfer x", "ui.iec.show --device 31", "ui.iec.show --channel 16", "ui.iec.bytes all", "ui.iec.lines up", "ui.bus.freeze maybe", "ui.bus.transfer 0", "ui.bus.detail all", "ui.bus.time back", "ui.bus.show --device -2" };
            for (int i = 0; i < wrong.Length; i++)
            {
                r.Dispatcher.InvokeText(wrong[i], r.Context);
                Assert.That(sink.Errors, Has.Count.EqualTo(i + 1), wrong[i]);
            }
            Assert.That(window.Calls, Has.Count.EqualTo(good.Length));
        }

        /// <summary>Every action of the debugger window is a command, and a wrong word never reaches the window.</summary>
        [Test]
        public void The_debugger_window_is_driven_by_commands()
        {
            FakeWindow window = new FakeWindow();
            CliBootstrapResult r = Boot(window, out TestSink sink);
            string[] good =
            {
                "ui.debugger.open", "ui.debugger.panel breakpoints", "ui.debugger.layout My own", "ui.debugger.run OVER", "ui.debugger.connect localhost:4712",
                "ui.debugger.attach", "ui.debugger.launch game.prg", "ui.debugger.launch game.prg --stop", "ui.debugger.disconnect", "ui.debugger.trace on",
                "ui.debugger.watch A + 1", "ui.debugger.unwatch all", "ui.debugger.eval X", "ui.debugger.memory 0400", "ui.debugger.terminal off", "ui.debugger.type DIR A", "ui.debugger.close",
            };
            for (int i = 0; i < good.Length; i++) r.Dispatcher.InvokeText(good[i], r.Context);
            Assert.That(sink.Errors, Is.Empty);
            Assert.That(window.Calls, Is.EqualTo(new[]
            {
                "debugger Open ", "debugger Panel Breakpoints", "debugger Layout My own", "debugger Run over", "debugger Connect localhost:4712",
                "debugger Attach ", "debugger Launch game.prg", "debugger LaunchStopped game.prg", "debugger Disconnect ", "debugger Trace on",
                "debugger Watch A + 1", "debugger Unwatch all", "debugger Evaluate X", "debugger Memory 0400", "debugger Terminal off", "debugger Type DIR A", "debugger Close ",
            }));

            string[] wrong = { "ui.debugger.panel Nothing", "ui.debugger.run fast", "ui.debugger.trace maybe", "ui.debugger.terminal open" };
            for (int i = 0; i < wrong.Length; i++)
            {
                r.Dispatcher.InvokeText(wrong[i], r.Context);
                Assert.That(sink.Errors, Has.Count.EqualTo(i + 1), wrong[i]);
            }
            Assert.That(window.Calls, Has.Count.EqualTo(good.Length));
        }

        /// <summary>Without a window the new window commands say so; the kinds list works in both programs.</summary>
        [Test]
        public void Without_a_window_the_kinds_are_printed_and_the_window_commands_say_there_is_none()
        {
            CliBootstrapResult r = Boot(null, out TestSink sink);
            r.Dispatcher.InvokeText("ui.machines.kinds", r.Context);
            Assert.That(sink.Lines, Does.Contain("fakez80: home computer"), string.Join("|", sink.Lines));

            string[] lines = { "ui.settings.save", "ui.settings.cancel", "ui.dialog.list", "ui.dialog.press Cancel" };
            for (int i = 0; i < lines.Length; i++)
            {
                int before = sink.Errors.Count;
                r.Dispatcher.InvokeText(lines[i], r.Context);
                Assert.That(sink.Errors.Count, Is.EqualTo(before + 1), lines[i]);
                Assert.That(sink.Errors[sink.Errors.Count - 1], Does.Contain("no window"), lines[i]);
            }
        }

        private static string Print(IReadOnlyList<MachineListRow> rows)
        {
            string[] text = new string[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                text[i] = (rows[i].Kind == MachineListRowKind.Section ? "# " : rows[i].Kind == MachineListRowKind.Group ? "## " : string.Empty) + rows[i].Text;
            }
            return string.Join("|", text);
        }

        private static CliBootstrapResult Boot(IShellWindow? window, out TestSink sink)
        {
            sink = new TestSink();
            return CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = new TestPrompter(),
                ExtraServices = window == null ? null : new object[] { new ShellWindowSource { Window = window } },
            });
        }

        /// <summary>A window that writes down what it was asked to do.</summary>
        private sealed class FakeWindow : IShellWindow
        {
            public List<string> Calls { get; } = new List<string>();

            public string? SetSidePanel(string state) => Note("panel " + state);

            public string? CycleSidePanel() => Note("cycle");

            public string? SetGrouping(MachineListGrouping grouping) => Note("group " + grouping);

            public string? SelectMachine(string machineId) => Note("select " + machineId);

            public string? StartMachine(string machineId) => Note("start " + machineId);

            public string? OpenSettings(string section) => Note("settings " + section);

            public string? SetTheme(string themeId)
            {
                Note("theme " + themeId);
                return themeId == "nosuch" ? null : "ok";
            }

            public string? SetColouredIcons(bool coloured) => Note("icons " + coloured);

            public string? SaveSettings() => Note("save");

            public string? CancelSettings() => Note("cancel");

            public string? SetFavourite(string machineId, bool favourite) => Note("favourite " + machineId + " " + favourite);

            public string? OpenHelp(string machineId, string chapterKey) => Note("help " + machineId + " " + chapterKey);

            public string? OpenCommandHelp(string command) => Note("command help " + command);

            public string? CloseHelp() => Note("help close");
            public string? OpenRomWindow() => Note("roms open");

            public string? SetHelpAtStart(bool on) => Note("help at start " + on);

            public IReadOnlyList<string> OpenDialogs()
            {
                Calls.Add("dialogs");
                return new[] { "Stop Fake and close? [Stop and close] [Cancel]" };
            }

            public string? PressDialog(string words, out bool pressed)
            {
                Calls.Add("press " + words);
                pressed = string.Equals(words, "Stop and close", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(words, "Don't save", StringComparison.OrdinalIgnoreCase);
                return "ok";
            }

            public string? BusActivity(BusActivityAction action, string value) => Note("bus " + action + " " + value);

            public string? FilterBusLists(string filter, bool story) => Note("bus filter " + (story ? "story" : "records") + " [" + filter + "]");

            public string? ShowBusTransfers(RetroCore.Machines.Base.BusTransferFilter filter, string find) => Note("bus show " + filter.Device + " " + filter.ErrorsOnly + " " + find);

            public string? Debugger(DebuggerWindowAction action, string value) => Note("debugger " + action + " " + value);

            public string? IecBus(IecBusAction action, int number) => Note("iec " + action + " " + number);

            public string? ShowTransfers(RetroCore.Machines.Base.BusTransferFilter filter) => Note("show " + filter.Device + " " + filter.Channel + " " + filter.ErrorsOnly);

            public IReadOnlyList<string> State() => Array.Empty<string>();

            public IReadOnlyList<string> Favourites() => Array.Empty<string>();

            public IReadOnlyList<string> Recent() => Array.Empty<string>();

            public MachineListGrouping Grouping() => MachineListGrouping.Cpu;

            private string Note(string call)
            {
                Calls.Add(call);
                return "ok";
            }
        }

        private sealed class TestSink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        private sealed class TestPrompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }
    }
}
