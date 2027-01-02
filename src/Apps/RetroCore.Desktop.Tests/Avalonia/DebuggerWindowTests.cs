//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;

using Dock.Avalonia.Controls;

using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Requests;

using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;
using RetroCore.Desktop.Debugger.Views;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.Themes;
using RetroCore.Hosting.Machines.Shell;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The debugger window over real machines: it stops them, says why they stand still, marks what changed, and its
    /// menus and panels do what they say.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class DebuggerWindowTests
    {
        private const string Folder = "RetroCoreDebuggerWindow";

        /// <summary>
        /// On four processors: a pause, a breakpoint, a condition, a watchpoint, a stop on a register, the trace and
        /// a step each do what they are for, and the window says which it was.
        /// </summary>
        /// <param name="id">The machine.</param>
        /// <param name="type">Its class, for its ROM files.</param>
        /// <param name="stack">The register that holds the stack address.</param>
        /// <param name="stackBase">What is added to it.</param>
        /// <param name="written">An address the machine writes by itself, or 0 to use its stack.</param>
        /// <param name="started">After how many instructions its start-up is over, and it goes round in one loop.</param>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [TestCase("c64", typeof(RetroCore.Machines.C64.C64Machine), "SP", 0x100u, 0xA2u, 1_200_000)]
        [TestCase("zxspectrum", typeof(RetroCore.Machines.ZXSpectrum.ZXSpectrumMachine), "SP", 0u, 0x5C78u, 1_500_000)]
        [TestCase("tinybasic68k", typeof(RetroCore.Machines.M68000.Machine68000), "SSP", 0u, 0u, 200_000)]
        [TestCase("pcat386", typeof(RetroCore.Machines.PCAT.PcAt386Machine), "ESP", 0u, 0x46Cu, 1_000_000)]
        public Task Stops_say_why(string id, Type type, string stack, uint stackBase, uint written, int started)
        {
            return DebuggerStage.WithMachine(Folder, type, async host =>
            {
                DebuggerStage.Command(host, "machine.start " + id);
                await DebuggerStage.Until(() => host.Engine.CurrentMachine!.Cpu.TotalInstructionsExecuted > started, "the machine has started", 120);
                DapSession session = new DapSession(host.Engine);
                try
                {
                    // The button alone turns the trace on.
                    session.EnableTrace();
                    Assert.That(session.TraceProblem, Is.Empty);
                    await Seen(session, () => session.TraceEnabled, "the trace is on");
                    long before = host.Engine.CurrentMachine!.Cpu.TotalInstructionsExecuted;
                    await DebuggerStage.Until(() => host.Engine.CurrentMachine!.Cpu.TotalInstructionsExecuted > before + 5000, "the trace fills");
                    await Pause(session);
                    Assert.That(session.TraceEntries.Count, Is.GreaterThan(20), "the lines come with the stop");
                    string traced = session.TraceStatus;
                    Assert.That(session.StopReason, Is.EqualTo("paused"));
                    // A start-up has loops of its own, which end: this one is found twice, three seconds apart.
                    string hot = MostFrequent(session);
                    string earlier = string.Empty;
                    for (int i = 0; hot != earlier && i < 20; i++)
                    {
                        earlier = hot;
                        session.Continue();
                        await DebuggerStage.PumpFor(3000);
                        await Pause(session);
                        hot = MostFrequent(session);
                    }
                    string second = Another(session, hot);
                    session.DisableTrace();
                    await Seen(session, () => !session.TraceEnabled && session.TraceEntries.Count == 0, "the trace is off");
                    TestContext.Out.WriteLine(traced + "; the loop is at " + hot + " and " + second);

                    // A breakpoint.
                    Assert.That(await Set(session, new BreakpointWish { Place = hot }), Is.Empty);
                    await GoOn(session);
                    BreakpointItem point = session.SourceBreakpoints[0];
                    Assert.That(session.StopReason, Is.EqualTo("breakpoint " + point.Id + " at " + point.Location));
                    Assert.That(point.Hits, Is.Not.Empty);

                    // The marks stay until the next step, however often the window is drawn.
                    session.AddWatch(stack);
                    session.StepIn();
                    await Seen(session, () => session.StopReason == "step", "a step");
                    string marked = Marked(session);
                    Assert.That(marked, Is.Not.Empty);
                    for (int i = 0; i < 5; i++) session.Refresh();
                    Assert.That(Marked(session), Is.EqualTo(marked));

                    // A condition that is never met does not stop it; the same breakpoint with one that is does.
                    string value = Register(session, stack);
                    uint number = ParseHex(value);
                    Assert.That(await Set(session, new BreakpointWish { Place = hot, Condition = stack + " == 0x" + (number ^ 0x55u).ToString("X"), Replaces = point }), Is.Empty);
                    Assert.That(session.SourceBreakpoints, Has.Count.EqualTo(1));
                    session.Continue();
                    for (int i = 0; i < 20; i++)
                    {
                        await DebuggerStage.PumpFor(10);
                        session.Refresh();
                        Assert.That(session.IsRunning, Is.True, session.StopReason);
                    }
                    Assert.That(session.StopReason, Is.Empty);
                    Assert.That(Marked(session), Is.Empty, "nothing is marked while it runs");
                    string condition = stack + " != 0x" + (number ^ 0x55u).ToString("X");
                    Assert.That(await Set(session, new BreakpointWish { Place = hot, Condition = condition, Replaces = session.SourceBreakpoints[0] }), Is.Empty);
                    await Seen(session, () => session.IsStopped, "the condition is met");
                    Assert.That(session.StopReason, Does.EndWith(", when " + condition));
                    Assert.That(session.SourceBreakpoints[0].Details, Does.Contain(condition));

                    // Switched off it is passed, and is still in the list.
                    session.SwitchBreakpoint(session.SourceBreakpoints[0], false);
                    session.Continue();
                    await DebuggerStage.PumpFor(200);
                    await Seen(session, () => !session.SourceBreakpoints[0].Enabled, "the list shows it switched off");
                    Assert.That(session.IsRunning, Is.True, session.StopReason);
                    await Pause(session);
                    session.RemoveAllBreakpoints(BreakpointKind.Instruction);
                    Assert.That(session.SourceBreakpoints, Is.Empty);

                    // A watchpoint.
                    uint address = written != 0 ? written : stackBase + await LowestValue(session, stack);
                    Assert.That(await Set(session, new BreakpointWish { Kind = BreakpointKind.Data, Place = address.ToString("X"), Access = DapDataAccessType.Write }), Is.Empty);
                    await GoOn(session);
                    TestContext.Out.WriteLine(session.StopReason);
                    Assert.That(session.StopReason, Does.StartWith("watchpoint at 0x").And.Contain("write"));
                    session.RemoveBreakpoint(session.Watchpoints[0]);
                    Assert.That(session.Watchpoints, Is.Empty);

                    // A stop on a register.
                    string refused = "not answered";
                    session.CanWatchRegister(stack, problem => refused = problem);
                    Assert.That(refused, Is.Empty);
                    Assert.That(await Set(session, new BreakpointWish { Kind = BreakpointKind.Data, Place = "reg:" + stack }), Is.Empty);
                    await GoOn(session);
                    TestContext.Out.WriteLine(session.StopReason);
                    Assert.That(session.StopReason, Does.StartWith("register " + stack + " is ").And.EndWith("it changed"));
                    Assert.That(session.Watchpoints[0].CanSwitch, Is.False);
                    session.RemoveAllBreakpoints(BreakpointKind.Data);
                    Assert.That(session.Watchpoints, Is.Empty);
                }
                finally
                {
                    session.Shutdown();
                }
            });
        }

        /// <summary>The Watch list marks a value that changed since the previous stop, and keeps the mark.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task A_watch_is_marked_until_the_next_stop()
        {
            return WithC64(async (host, session) =>
            {
                session.AddWatch("X");
                session.AddWatch("X + 1");
                // SEI, LDX #1, LDX #2, NOP: with interrupts off, a step is always the next instruction here.
                string file = WriteProgram(0x78, 0xA2, 0x01, 0xA2, 0x02, 0xEA);
                await LaunchTo(session, file, "080E");
                session.StepIn();
                await Seen(session, () => session.Location.EndsWith("0810", StringComparison.Ordinal), "the second");
                session.StepIn();
                await Seen(session, () => session.Location.EndsWith("0812", StringComparison.Ordinal), "the third");
                Assert.That(session.Watches[0].Changed, Is.True);
                Assert.That(session.Watches[1].Changed, Is.True);
                for (int i = 0; i < 5; i++) session.Refresh();
                Assert.That(session.Watches[0].Changed, Is.True);
                session.StepIn();
                await Seen(session, () => session.Location.EndsWith("0813", StringComparison.Ordinal), "the fourth");
                Assert.That(session.Watches[0].Changed, Is.False);
            });
        }

        /// <summary>A breakpoint the debugger refuses is named, and the one it was to replace is still there.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task A_refused_change_keeps_the_breakpoint()
        {
            return WithC64(async (host, session) =>
            {
                Assert.That(await Set(session, new BreakpointWish { Place = "E5CD", Condition = "A == 1" }), Is.Empty);
                string problem = await Set(session, new BreakpointWish { Place = "E5CD", Condition = "A == ==", Replaces = session.SourceBreakpoints[0] });
                TestContext.Out.WriteLine(problem);
                Assert.That(problem, Is.Not.Empty);
                Assert.That(session.SourceBreakpoints, Has.Count.EqualTo(1));
                Assert.That(session.SourceBreakpoints[0].Condition, Is.EqualTo("A == 1"));

                // The same list as the commands use.
                Assert.That(DebuggerStage.Command(host, "break.list").ToUpperInvariant(), Does.Contain("E5CD"));
            });
        }

        /// <summary>
        /// Connect looks at a machine through the network, the panels and buttons work there, a lost connection is
        /// told, and Attach comes back to the machine of this program.
        /// </summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task Connect_attach_and_disconnect()
        {
            return WithC64(async (host, session) =>
            {
                int port = FreePort();
                host.Engine.Debug.EnableTcp(port);
                string answer = "none";
                session.Connect(new DebuggerPlace { Port = FreePort() }, problem => answer = problem);
                await DebuggerStage.Until(() => answer != "none", "a port where nobody listens is answered");
                TestContext.Out.WriteLine(answer);
                Assert.That(answer, Is.Not.Empty);
                Assert.That(session.IsAttachedHere, Is.True, "a failed connection leaves the window where it was");

                answer = "none";
                session.Connect(new DebuggerPlace { Port = port }, problem => answer = problem);
                await DebuggerStage.Until(() => answer != "none", "the connection is made");
                Assert.That(answer, Is.Empty);
                Assert.That(session.IsRemote, Is.True);
                await Seen(session, () => session.IsRunning || session.IsStopped, "the state arrives");
                if (session.IsRunning) session.Break();
                await Seen(session, () => session.IsStopped && session.Registers.Count > 0 && session.Disassembly.Count > 0 && session.MemoryRows.Count > 0, "the panels are filled");
                Assert.That(session.ConnectionLabel, Does.Contain("localhost:" + port));

                Assert.That(await Set(session, new BreakpointWish { Place = "E5CD" }), Is.Empty);
                // The machine comes back to the breakpoint a few instructions later, often while the panels are still
                // being read: whatever is shown with the breakpoint as the reason is from that stop and no other.
                for (int i = 0; i < 20; i++)
                {
                    session.Continue();
                    await Seen(session, () => session.IsStopped && session.StopReason.StartsWith("breakpoint ", StringComparison.Ordinal), "the breakpoint stops it");
                    Assert.That(session.Location, Does.EndWith("E5CD"), "round " + i);
                    Assert.That(Register(session, "PC"), Does.EndWith("E5CD"), "round " + i);
                    Assert.That(session.StackFrames[0].Address, Does.EndWith("E5CD"), "round " + i);
                    session.StepIn();
                    await Seen(session, () => session.IsStopped && session.StopReason == "step", "a step");
                    Assert.That(session.Location, Does.Not.EndWith("E5CD"), "round " + i);
                    Assert.That(Marked(session), Does.Contain("PC"), "round " + i);
                }
                session.EnableTrace();
                await Seen(session, () => session.TraceEnabled, "the trace is on");
                session.DisableTrace();
                session.RemoveAllBreakpoints(BreakpointKind.Instruction);
                await Seen(session, () => session.SourceBreakpoints.Count == 0, "no breakpoints");

                // The other side goes away.
                host.Engine.Debug.DisableTcp();
                await Seen(session, () => !session.IsConnected, "the loss is seen");
                Assert.That(session.ConnectionLabel, Is.EqualTo("Connection lost"));
                Assert.That(session.Registers, Is.Empty);

                Assert.That(session.CanAttachHere, Is.True);
                session.AttachHere();
                await Seen(session, () => session.IsConnected && session.Registers.Count > 0, "the machine here again");
                await Pause(session);

                // Leaving lets it run on.
                session.Disconnect();
                Assert.That(session.IsConnected, Is.False);
                Assert.That(session.CanDisconnect, Is.False);
                Assert.That(host.Engine.AutoRun, Is.True);
            });
        }

        /// <summary>Launch loads a program file and stops at its first instruction, or lets it run.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task Launch_starts_a_program()
        {
            return WithC64(async (host, session) =>
            {
                // INC $D020, JMP $080D.
                string file = WriteProgram(0xEE, 0x20, 0xD0, 0x4C, 0x0D, 0x08);
                string answer = "none";
                session.Launch(new LaunchRequest { Program = file + ".none" }, problem => answer = problem);
                TestContext.Out.WriteLine(answer);
                Assert.That(answer, Is.Not.Empty.And.Not.EqualTo("none"));
                session.Launch(new LaunchRequest { Program = file, StopOnEntry = true }, problem => answer = problem);
                Assert.That(answer, Is.Empty);
                await Seen(session, () => session.IsStopped && session.StopReason == "stopped at entry", "it stands still");
                session.Launch(new LaunchRequest { Program = file }, problem => answer = problem);
                Assert.That(answer, Is.Empty);
                await Seen(session, () => session.IsRunning, "it runs");
                await Pause(session);
                await LaunchTo(session, file, "080D");
            });
        }

        /// <summary>The Terminal panel types at the serial console of a machine and shows what it answers; a machine without one says so.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task The_terminal_talks_to_the_serial_console()
        {
            return DebuggerStage.WithMachine(Folder, typeof(RetroCore.Machines.M68000.Machine68000), async host =>
            {
                DebuggerStage.Command(host, "machine.start tinybasic68k");
                await DebuggerStage.Until(() => host.Engine.CurrentMachine!.Cpu.TotalInstructionsExecuted > 200_000, "BASIC waits for a line", 120);
                DapSession session = new DapSession(host.Engine);
                try
                {
                    session.SetTerminalCapture(true);
                    Assert.That(session.TerminalCapture, Is.True, session.TerminalStatus);
                    session.SendToTerminal("PRINT 1200+34", carriageReturn: true);
                    await Seen(session, () => session.TerminalText.Contains("1234", StringComparison.Ordinal), "the answer: " + session.TerminalText);
                    session.SetTerminalCapture(false);
                    Assert.That(session.TerminalCapture, Is.False);
                }
                finally
                {
                    session.Shutdown();
                }
            });
        }

        /// <summary>A closed window, and one that left the machine, costs the processor nothing.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task Nothing_listens_after_the_window_has_gone()
        {
            return DebuggerStage.WithMachine(Folder, typeof(RetroCore.Machines.C64.C64Machine), async host =>
            {
                DebuggerStage.Command(host, "machine.start c64");
                host.Engine.Debug.EnableTcp(FreePort());
                try
                {
                    DapSession session = new DapSession(host.Engine);
                    Assert.That(host.Engine.Debug.Session!.HasClient, Is.True);
                    session.Shutdown();
                    Assert.That(host.Engine.Debug.Session!.HasClient, Is.False);
                }
                finally
                {
                    host.Engine.Debug.DisableTcp();
                }
                Assert.That(host.Engine.Debug.Session, Is.Null);
                await Task.CompletedTask;
            });
        }

        /// <summary>At the smallest size no button of the toolbar and no word of the status bar is cut off.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task Everything_fits_at_800_by_480()
        {
            return DebuggerStage.WithStyles(() => WithWindow(async (host, window, debugger) =>
            {
                window.Width = 800;
                window.Height = 480;
                debugger.BreakCommand.Execute(null);
                debugger.Session.SetBreakpoint(new BreakpointWish { Place = "E5CD", Condition = "A != 0x1234 && X != 0x4321" }, _ => { });
                debugger.ContinueCommand.Execute(null);
                await DebuggerStage.Until(() => debugger.Session.IsStopped, "the breakpoint");
                await DebuggerStage.PumpFor(400);
                CheckInside(window, "Toolbar", 11);
                CheckInside(window, "StatusWords", 4);

                debugger.ShowPanel("CpuTrace");
                await DebuggerStage.Until(() => Children<CpuTraceToolView>(window).Count > 0, "the trace panel is there");
                debugger.Session.EnableTrace();
                await DebuggerStage.Until(() => debugger.Session.TraceStatus.Contains("have run", StringComparison.Ordinal), "the long status text");
                window.UpdateLayout();
                CpuTraceToolView trace = Child<CpuTraceToolView>(window);
                List<TextBlock> texts = Children<TextBlock>(trace);
                bool seen = false;
                for (int i = 0; i < texts.Count; i++)
                {
                    if (texts[i].Text != debugger.Session.TraceStatus) continue;
                    seen = true;
                    Assert.That(texts[i].TranslatePoint(new Point(texts[i].Bounds.Width, 0), trace)!.Value.X, Is.LessThanOrEqualTo(trace.Bounds.Width));
                    Assert.That(texts[i].TextLayout.Height, Is.LessThanOrEqualTo(texts[i].Bounds.Height + 0.5));
                    // A text with too little height lays out only the lines there is room for, so its height says nothing.
                    IReadOnlyList<global::Avalonia.Media.TextFormatting.TextLine> lines = texts[i].TextLayout.TextLines;
                    global::Avalonia.Media.TextFormatting.TextLine last = lines[lines.Count - 1];
                    Assert.That(last.FirstTextSourceIndex + last.Length, Is.GreaterThanOrEqualTo(texts[i].Text!.Length), "every line of the status text is shown");
                }
                Assert.That(seen, Is.True, "the status text is there");

                string[] layouts = { "source", "disasm", "triage" };
                for (int i = 0; i < layouts.Length; i++)
                {
                    debugger.SwitchPresetCommand.Execute(layouts[i]);
                    await DebuggerStage.Until(() => CurrentLineIsShown(window), "the current instruction is in view in layout " + layouts[i]);
                }
            }));
        }

        /// <summary>In the smallest window every box of the Memory panel's top row can be reached, and the memory itself still has room.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task The_memory_panel_shows_all_its_boxes_at_800_by_480()
        {
            return DebuggerStage.WithStyles(() => WithWindow(async (host, window, debugger) =>
            {
                window.Width = 800;
                window.Height = 480;
                debugger.SwitchPresetCommand.Execute("memory");
                await DebuggerStage.Until(() => Children<MemoryFullToolView>(window).Count > 0, "the memory panel is there");
                await DebuggerStage.PumpFor(200);
                window.UpdateLayout();
                MemoryFullToolView memory = Child<MemoryFullToolView>(window);
                List<ComboBox> boxes = Children<ComboBox>(memory);
                Assert.That(boxes.Count, Is.EqualTo(5), "rows, bytes per row, width, base and the kind of search");
                for (int i = 0; i < boxes.Count; i++)
                {
                    Point end = boxes[i].TranslatePoint(new Point(boxes[i].Bounds.Width, boxes[i].Bounds.Height), memory)!.Value;
                    Assert.That(end.X, Is.LessThanOrEqualTo(memory.Bounds.Width + 0.5), "box " + i + " ends inside the panel");
                    Assert.That(end.Y, Is.LessThanOrEqualTo(memory.Bounds.Height + 0.5), "box " + i + " is not below the panel");
                }

                ScrollViewer dump = Child<ScrollViewer>(memory);
                Assert.That(dump.Bounds.Height, Is.GreaterThanOrEqualTo(80), "room for rows of memory below the boxes");
            }));
        }

        /// <summary>
        /// The Memory panel in the strip at the bottom of the smallest window is lower than its two rows of boxes: the rows
        /// stay apart, and the panel scrolls to the memory below them.
        /// </summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task The_low_memory_panel_scrolls_and_its_rows_stay_apart()
        {
            return DebuggerStage.WithStyles(() => WithWindow(async (host, window, debugger) =>
            {
                window.Width = 800;
                window.Height = 480;
                debugger.SwitchPresetCommand.Execute("disasm");
                debugger.ShowPanel("Memory.Full");
                await DebuggerStage.Until(() => Children<MemoryFullToolView>(window).Count > 0 && Child<MemoryFullToolView>(window).Bounds.Height > 0, "the memory panel is there");
                window.UpdateLayout();
                MemoryFullToolView memory = Child<MemoryFullToolView>(window);
                Assert.That(memory.Bounds.Height, Is.LessThan(100), "the panel is low, or this test shows nothing");

                List<ComboBox> boxes = Children<ComboBox>(memory);
                Assert.That(boxes.Count, Is.EqualTo(5), "rows, bytes per row, width, base and the kind of search");
                double findTop = boxes[4].TranslatePoint(default, memory)!.Value.Y;
                for (int i = 0; i < 4; i++)
                {
                    double end = boxes[i].TranslatePoint(new Point(0, boxes[i].Bounds.Height), memory)!.Value.Y;
                    Assert.That(end, Is.LessThanOrEqualTo(findTop + 0.5), "box " + i + " ends above the row with Find");
                }

                ScrollViewer whole = memory.FindControl<ScrollViewer>("Whole")!;
                ScrollViewer dump = memory.FindControl<ScrollViewer>("Dump")!;
                Assert.That(dump.Bounds.Height, Is.GreaterThanOrEqualTo(40), "room for rows of memory");
                whole.ScrollToEnd();
                window.UpdateLayout();
                double dumpEnd = dump.TranslatePoint(new Point(0, dump.Bounds.Height), memory)!.Value.Y;
                Assert.That(dumpEnd, Is.LessThanOrEqualTo(memory.Bounds.Height + 0.5), "the memory can be scrolled to");
            }));
        }

        /// <summary>
        /// In the smallest window the header of every panel has its whole title, and buttons with room for their signs.
        /// </summary>
        /// <param name="preset">The layout.</param>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [TestCase("source")]
        [TestCase("disasm")]
        public Task A_panel_header_shows_its_whole_title_and_its_buttons(string preset)
        {
            return DebuggerStage.WithStyles(() => WithWindow(async (host, window, debugger) =>
            {
                window.Width = 800;
                window.Height = 480;
                debugger.SwitchPresetCommand.Execute(preset);
                await DebuggerStage.Until(() => Children<ToolChromeControl>(window).Count == 3, "a header below, at the top right and at the bottom right");
                window.UpdateLayout();
                List<ToolChromeControl> headers = Children<ToolChromeControl>(window);
                int buttonsSeen = 0;
                for (int i = 0; i < headers.Count; i++)
                {
                    List<TextBlock> texts = Children<TextBlock>(headers[i]);
                    for (int k = 0; k < texts.Count; k++)
                    {
                        if (texts[k].Name != "PART_Title") continue;
                        double room = texts[k].Bounds.Width + texts[k].Margin.Left + texts[k].Margin.Right;
                        texts[k].Measure(Size.Infinity);
                        Assert.That(room, Is.GreaterThanOrEqualTo(texts[k].DesiredSize.Width - 0.5), texts[k].Text);
                    }
                    List<Button> buttons = Children<Button>(headers[i]);
                    for (int k = 0; k < buttons.Count; k++)
                    {
                        if (buttons[k].TemplatedParent != headers[i] || !buttons[k].IsEffectivelyVisible) continue;
                        buttonsSeen++;
                        Assert.That(buttons[k].Bounds.Width, Is.LessThanOrEqualTo(24), buttons[k].Name);
                        Control sign = Child<ContentPresenter>(buttons[k]).Child!;
                        Assert.That(sign.Bounds.Width, Is.GreaterThanOrEqualTo(6), "the sign on " + buttons[k].Name);
                    }
                }
                Assert.That(buttonsSeen, Is.GreaterThan(0), "a header has buttons");
            }));
        }

        /// <summary>The status bar names the layout and the theme that are shown.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task The_status_bar_names_layout_and_theme()
        {
            return DebuggerStage.WithStyles(() => WithWindow(async (host, window, debugger) =>
            {
                try
                {
                    ThemeManager.Instance.ApplyTheme(BuiltInThemes.Light, persist: false);
                    debugger.SwitchPresetCommand.Execute("triage");
                    Assert.That(window.FindControl<TextBlock>("LayoutText")!.Text, Is.EqualTo("After a crash · " + BuiltInThemes.Light.DisplayName));
                }
                finally
                {
                    ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
                }
                Assert.That(window.FindControl<TextBlock>("LayoutText")!.Text, Does.EndWith(BuiltInThemes.Dark.DisplayName));
                await Task.CompletedTask;
            }));
        }

        /// <summary>Every panel can be brought to the front from the View menu, also one that was closed, and shows a view.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task The_view_menu_shows_every_panel()
        {
            return DebuggerStage.WithStyles(() => WithWindow(async (host, window, debugger) =>
            {
                MenuItem menu = window.FindControl<MenuItem>("ViewMenu")!;
                Assert.That(menu.Items, Has.Count.EqualTo(17));
                for (int i = 0; i < menu.Items.Count; i++)
                {
                    string id = (string)((MenuItem)menu.Items[i]!).Tag!;
                    Dock.Model.Core.IDockable panel = DebuggerStage.Find(debugger.Layout!, id)!;
                    Assert.That(panel, Is.Not.Null, id);
                    Dock.Model.Core.IDock home = (Dock.Model.Core.IDock)panel.Owner!;
                    home.Factory!.RemoveDockable(panel, collapse: false);
                    Assert.That(DebuggerStage.Find(debugger.Layout!, id), Is.Null, id);
                    ((MenuItem)menu.Items[i]!).RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.That(DebuggerStage.Find(debugger.Layout!, id), Is.SameAs(panel), id);
                    Assert.That(((Dock.Model.Core.IDock)panel.Owner!).ActiveDockable, Is.SameAs(panel), id);
                }
                await DebuggerStage.PumpFor(200);
            }));
        }

        /// <summary>The window for a breakpoint shows what is wrong, sets what is right, and changes what is there.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task The_breakpoint_window_sets_and_changes()
        {
            return DebuggerStage.WithStyles(() => WithWindow(async (host, window, debugger) =>
            {
                DapSession session = debugger.Session;
                BreakpointDialog dialog = new BreakpointDialog(session, BreakpointKind.Data, null);
                _ = dialog.ShowDialog(window);
                Press(dialog.MainButton);
                Assert.That(dialog.Problem.IsVisible, Is.True);
                Assert.That(dialog.IsVisible, Is.True);
                dialog.PlaceBox.Text = "0400";
                dialog.AccessBox.SelectedIndex = 1;
                dialog.CountBox.Text = "3";
                Press(dialog.MainButton);
                Assert.That(dialog.IsVisible, Is.False, dialog.Problem.Text);
                Assert.That(session.Watchpoints, Has.Count.EqualTo(1));
                Assert.That(session.Watchpoints[0].Access, Is.EqualTo("read"));
                Assert.That(session.Watchpoints[0].HitCondition, Is.EqualTo("3"));

                BreakpointDialog change = new BreakpointDialog(session, BreakpointKind.Data, session.Watchpoints[0]);
                _ = change.ShowDialog(window);
                Assert.That(change.CountBox.Text, Is.EqualTo("3"));
                Assert.That(change.AccessBox.SelectedIndex, Is.EqualTo(1));
                change.ConditionBox.Text = "A == 1";
                Press(change.MainButton);
                Assert.That(change.IsVisible, Is.False, change.Problem.Text);
                Assert.That(session.Watchpoints, Has.Count.EqualTo(1));
                Assert.That(session.Watchpoints[0].Condition, Is.EqualTo("A == 1"));

                RegisterWatchDialog register = new RegisterWatchDialog(session, null);
                _ = register.ShowDialog(window);
                Assert.That(register.Problem.IsVisible, Is.False, register.Problem.Text);
                register.FindControl<RadioButton>("ValueRadio")!.IsChecked = true;
                register.FindControl<TextBox>("ValueBox")!.Text = "0x05";
                Press(register.FindControl<Button>("OkButton")!);
                Assert.That(register.IsVisible, Is.False, register.Problem.Text);
                Assert.That(session.Watchpoints, Has.Count.EqualTo(2));
                Assert.That(session.Watchpoints[1].Condition, Is.EqualTo("== 0x05"));
                await Task.CompletedTask;
            }));
        }

        /// <summary>The commands do what the buttons do, and say what they cannot.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        public Task Commands_drive_the_window()
        {
            return DebuggerStage.WithStyles(() => WithWindow(async (host, window, debugger) =>
            {
                List<string> problems = new List<string>();
                DebuggerAnswered note = problems.Add;
                window.Carry(DebuggerWindowAction.Run, "break", note);
                Assert.That(debugger.Session.IsStopped, Is.True);
                window.Carry(DebuggerWindowAction.Run, "in", note);
                window.Carry(DebuggerWindowAction.Trace, "on", note);
                window.Carry(DebuggerWindowAction.Watch, "A", note);
                window.Carry(DebuggerWindowAction.Evaluate, "1 + 2", note);
                window.Carry(DebuggerWindowAction.Layout, "memory", note);
                // The memory layout shows memory once, above, and the terminal below it.
                Dock.Model.Core.IDockable terminal = DebuggerStage.Find(debugger.Layout!, "Terminal")!;
                Assert.That(((Dock.Model.Core.IDock)terminal.Owner!).ActiveDockable, Is.SameAs(terminal), "the terminal is in front below");
                Dock.Model.Core.IDockable memoryAbove = DebuggerStage.Find(debugger.Layout!, "Memory")!;
                Assert.That(((Dock.Model.Core.IDock)memoryAbove.Owner!).ActiveDockable, Is.SameAs(memoryAbove), "memory is in front above");
                window.Carry(DebuggerWindowAction.Memory, "D000", note);
                debugger.Session.Refresh();
                Assert.That(problems, Is.Empty);
                Assert.That(window.StateText, Does.Contain("Stopped").And.Contain("layout Memory and terminal").And.Contain("trace on"));
                Assert.That(debugger.Session.ConsoleLog[debugger.Session.ConsoleLog.Count - 1].Text, Does.Contain("3"));
                Assert.That(debugger.Session.MemoryRows[0].Address, Does.Contain("D000"));
                window.Carry(DebuggerWindowAction.Trace, "off", note);
                window.Carry(DebuggerWindowAction.Unwatch, "B", note);
                window.Carry(DebuggerWindowAction.Layout, "none", note);
                window.Carry(DebuggerWindowAction.Connect, "localhost:x", note);
                window.Carry(DebuggerWindowAction.Attach, string.Empty, note);
                window.Carry(DebuggerWindowAction.Run, "back", note);
                Assert.That(problems, Has.Count.EqualTo(5), string.Join(Environment.NewLine, problems));
                window.Carry(DebuggerWindowAction.Disconnect, string.Empty, note);
                Assert.That(debugger.Session.IsConnected, Is.False);
                Assert.That(window.FindControl<MenuItem>("LaunchItem")!.IsEnabled, Is.False);
                Assert.That(window.FindControl<MenuItem>("DisconnectItem")!.IsEnabled, Is.False);
                Assert.That(window.FindControl<MenuItem>("AttachItem")!.IsEnabled, Is.True);
                await Task.CompletedTask;
            }));
        }

        private delegate Task WithSession(RetroCoreHost host, DapSession session);

        private delegate Task InWindow(RetroCoreHost host, DebuggerWindow window, DebuggerWindowViewModel debugger);

        private static Task WithC64(WithSession act)
        {
            return DebuggerStage.WithMachine(Folder, typeof(RetroCore.Machines.C64.C64Machine), async host =>
            {
                DebuggerStage.Command(host, "machine.start c64");
                await DebuggerStage.PumpFor(3000);
                DapSession session = new DapSession(host.Engine);
                try
                {
                    await Pause(session);
                    await act(host, session);
                }
                finally
                {
                    session.Shutdown();
                    host.Engine.Debug.DisableTcp();
                }
            });
        }

        private static Task WithWindow(InWindow act)
        {
            return DebuggerStage.WithMachine(Folder, typeof(RetroCore.Machines.C64.C64Machine), async host =>
            {
                DebuggerStage.Command(host, "machine.start c64");
                await DebuggerStage.PumpFor(3000);
                DebuggerWindow window = new DebuggerWindow(host.Engine) { Width = 1200, Height = 720 };
                window.Show();
                try
                {
                    await DebuggerStage.Until(() => ((DebuggerWindowViewModel)window.DataContext!).Session.IsRunning, "the window sees the machine");
                    await act(host, window, (DebuggerWindowViewModel)window.DataContext!);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        // The window's timer does this; a session alone is refreshed here, as often as the timer would. More often
        // leaves the machine, which waits for the same lock, hardly any time to run.
        private static async Task Seen(DapSession session, DebuggerStage.Condition met, string what)
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            session.Refresh();
            while (!met())
            {
                Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(30), what + "; the window shows " + session.StateText + " (" + session.StopReason + ") " + session.Location);
                await DebuggerStage.PumpFor(150);
                session.Refresh();
            }
            TestContext.Out.WriteLine(watch.ElapsedMilliseconds + " ms: " + what);
        }

        private static async Task Pause(DapSession session)
        {
            session.Break();
            await Seen(session, () => session.IsStopped, "Break stops it");
        }

        private static async Task GoOn(DapSession session)
        {
            // The window may still show the stop before this one: each stop writes its own line.
            int told = session.ConsoleLog.Count;
            session.Continue();
            await Seen(session, () => session.IsStopped && session.ConsoleLog.Count > told, "it stops again");
        }

        // Starts a program with a breakpoint on its first instruction, and waits until it stands there.
        private static async Task LaunchTo(DapSession session, string file, string address)
        {
            Assert.That(await Set(session, new BreakpointWish { Place = address }), Is.Empty);
            string answer = "none";
            session.Launch(new LaunchRequest { Program = file }, problem => answer = problem);
            Assert.That(answer, Is.Empty);
            await Seen(session, () => session.IsStopped && session.Location.EndsWith(address, StringComparison.Ordinal), "the program's first instruction");
        }

        private static bool CurrentLineIsShown(Window window)
        {
            List<DisassemblyDocumentView> views = Children<DisassemblyDocumentView>(window);
            if (views.Count == 0) return false;
            ScrollViewer list = views[0].FindControl<ScrollViewer>("DisasmScroll")!;
            List<Border> rows = Children<Border>(views[0]);
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].DataContext is not DisasmLineItem { IsCurrent: true }) continue;
                double top = rows[i].TranslatePoint(new Point(0, 0), list)!.Value.Y;
                return top >= 0 && top + rows[i].Bounds.Height <= list.Bounds.Height;
            }
            return false;
        }

        private static async Task<string> Set(DapSession session, BreakpointWish wish)
        {
            string answer = "none";
            session.SetBreakpoint(wish, problem => answer = problem);
            await DebuggerStage.Until(() => answer != "none", "the breakpoint is answered");
            await Seen(session, () => true, "the list");
            return answer;
        }

        private static string MostFrequent(DapSession session)
        {
            Dictionary<string, int> counts = new Dictionary<string, int>();
            string best = string.Empty;
            for (int i = 0; i < session.TraceEntries.Count; i++)
            {
                string address = session.TraceEntries[i].Pc;
                counts.TryGetValue(address, out int count);
                counts[address] = count + 1;
                if (best.Length == 0 || count + 1 > counts[best]) best = address;
            }
            return best;
        }

        private static string Another(DapSession session, string not)
        {
            for (int i = 0; i < session.TraceEntries.Count; i++)
            {
                if (session.TraceEntries[i].Pc != not) return session.TraceEntries[i].Pc;
            }
            return not;
        }

        private static string Marked(DapSession session)
        {
            string names = string.Empty;
            for (int i = 0; i < session.Registers.Count; i++)
            {
                if (session.Registers[i].Changed) names += session.Registers[i].Name + " ";
            }
            return names;
        }

        private static string Register(DapSession session, string name)
        {
            for (int i = 0; i < session.Registers.Count; i++)
            {
                if (session.Registers[i].Name == name) return session.Registers[i].Value;
            }
            Assert.Fail("no register " + name);
            return string.Empty;
        }

        // The lowest value a stack register has while the program goes round in its loop: a call writes there.
        private static async Task<uint> LowestValue(DapSession session, string register)
        {
            uint lowest = uint.MaxValue;
            for (int i = 0; i < 100; i++)
            {
                lowest = Math.Min(lowest, ParseHex(Register(session, register)));
                string before = session.Location;
                session.StepIn();
                await DebuggerStage.Until(() =>
                {
                    session.Refresh();
                    return session.Location != before;
                }, "a step");
            }
            return lowest;
        }

        private static uint ParseHex(string text)
        {
            return uint.Parse(text.Replace("0x", string.Empty), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }

        // A Commodore 64 program file: 10 SYS2061, and the code at that address, $080D.
        private static string WriteProgram(params byte[] code)
        {
            byte[] start = { 0x01, 0x08, 0x0B, 0x08, 0x0A, 0x00, 0x9E, 0x32, 0x30, 0x36, 0x31, 0x00, 0x00, 0x00 };
            byte[] all = new byte[start.Length + code.Length];
            start.CopyTo(all, 0);
            code.CopyTo(all, start.Length);
            string file = System.IO.Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetRoot(), "program.prg");
            System.IO.File.WriteAllBytes(file, all);
            return file;
        }

        private static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static void Press(Button button)
        {
            button.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }

        // Every button and every text of a part of the window lies inside the window with its whole width and height.
        private static void CheckInside(Window window, string part, int atLeast)
        {
            window.UpdateLayout();
            Control from = window.FindControl<Control>(part)!;
            List<Control> all = Children<Control>(from);
            int checkedOnes = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is not Button and not TextBlock || !all[i].IsEffectivelyVisible) continue;
                checkedOnes++;
                string name = part + ": " + (all[i] is TextBlock text ? text.Text : (all[i] as Button)!.Content?.ToString());
                Point end = all[i].TranslatePoint(new Point(all[i].Bounds.Width, all[i].Bounds.Height), window)!.Value;
                Assert.That(end.X, Is.LessThanOrEqualTo(window.ClientSize.Width), name);
                Point below = from.TranslatePoint(new Point(from.Bounds.Width, from.Bounds.Height), window)!.Value;
                Assert.That(end.Y, Is.LessThanOrEqualTo(below.Y + 0.5), name);
                if (all[i] is TextBlock words) Assert.That(words.TextLayout.Width, Is.LessThanOrEqualTo(words.Bounds.Width + 0.5), name);
            }
            Assert.That(checkedOnes, Is.GreaterThanOrEqualTo(atLeast));
        }

        private static T Child<T>(Visual from) where T : Visual
        {
            List<T> all = Children<T>(from);
            Assert.That(all, Is.Not.Empty, "no " + typeof(T).Name);
            return all[0];
        }

        private static List<T> Children<T>(Visual from) where T : Visual
        {
            List<T> found = new List<T>();
            Queue<Visual> open = new Queue<Visual>();
            open.Enqueue(from);
            while (open.Count != 0)
            {
                IReadOnlyList<Visual> below = new List<Visual>(open.Dequeue().GetVisualChildren());
                for (int i = 0; i < below.Count; i++)
                {
                    if (below[i] is T match) found.Add(match);
                    open.Enqueue(below[i]);
                }
            }
            return found;
        }
    }
}
