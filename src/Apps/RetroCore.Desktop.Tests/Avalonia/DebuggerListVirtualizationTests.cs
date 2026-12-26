//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;
using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;
using RetroCore.Desktop.Debugger.Views;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Every debugger list must build rows only for what is on screen, however long the list is.
    /// </summary>
    /// <remarks>
    /// <para>Opening the debugger on a Dragon 32 running Chuckie Egg hung the app for over a minute
    /// and grew it to 15 GB. A heap dump of the hung process held 67,876 call-stack rows and 57,608
    /// row containers: the call-stack tracker had kept every frame the game left without RTS, and
    /// the Stack and Location panels used a plain items panel that builds a container, bindings
    /// and styles for every row, then rebuilt them on every 150 ms refresh.</para>
    /// <para>This test fills every session list with that many rows, shows each panel in a small
    /// window, and counts the containers each list actually made. Counting containers rather than
    /// timing the layout keeps the result the same on a slow or busy machine.</para>
    /// </remarks>
    [TestFixture]
    public class DebuggerListVirtualizationTests
    {
        /// <summary>The call-stack depth measured in the hung process.</summary>
        private const int MeasuredRows = 67_876;

        /// <summary>
        /// The most containers a list may make in a 400 x 300 window: the rows that fit (about 20)
        /// plus the panel's look-ahead. A list that builds every row makes tens of thousands.
        /// </summary>
        private const int MaxContainers = 100;

        /// <summary>
        /// Each list panel shows the measured row count with a bounded number of containers, both
        /// when it first opens and after a refresh replaces all rows.
        /// </summary>
        [AvaloniaTest]
        public void EveryListPanel_BuildsOnlyVisibleRows()
        {
            DapSession dap = new DapSession();
            Fill(dap);

            List<(string Name, Control View)> panels = new List<(string, Control)>
            {
                ("Stack", new StackToolView { DataContext = new StackToolViewModel(dap) }),
                ("Location", new LocationDocumentView { DataContext = new LocationDocumentViewModel(dap) }),
                ("Disassembly", new DisassemblyDocumentView { DataContext = new DisassemblyDocumentViewModel(dap) }),
                ("Memory", new MemoryFullToolView { DataContext = new MemoryFullToolViewModel(dap) }),
                ("CpuTrace", new CpuTraceToolView { DataContext = new CpuTraceToolViewModel(dap) }),
                ("Breakpoints", new BreakpointsToolView { DataContext = new BreakpointsToolViewModel(dap) }),
                ("Variables", new VariablesToolView { DataContext = new VariablesToolViewModel(dap) }),
                ("Console", new ConsoleToolView { DataContext = new ConsoleToolViewModel(dap) }),
                ("DapLog", new DapLogToolView { DataContext = new DapLogToolViewModel(dap) }),
                ("Source", new SourceDocumentView { DataContext = new SourceDocumentViewModel(dap) }),
            };

            List<string> failures = new List<string>();
            for (int p = 0; p < panels.Count; p++)
            {
                Window window = new Window { Width = 400, Height = 300, Content = panels[p].View };
                window.Show();
                window.UpdateLayout();
                Check(panels[p].Name + " (open)", window, failures);

                // A refresh swaps every row; the list must stay bounded through that too.
                Refill(dap);
                window.UpdateLayout();
                Check(panels[p].Name + " (after refresh)", window, failures);

                window.Close();
            }

            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        /// <summary>
        /// Count the containers of every list in <paramref name="window"/> and record any list that
        /// built too many containers, or a panel where no list carries the rows.
        /// </summary>
        /// <param name="label">
        /// The panel and phase, for the failure text.
        /// </param>
        /// <param name="window">
        /// The window holding the panel.
        /// </param>
        /// <param name="failures">
        /// Where failures are collected.
        /// </param>
        private static void Check(string label, Window window, List<string> failures)
        {
            int lists = 0;
            int longLists = 0;
            foreach (global::Avalonia.Visual v in window.GetVisualDescendants())
            {
                if (v is not ItemsControl list)
                {
                    continue;
                }

                // A dropdown is an ItemsControl too, but a closed one has no realized rows by
                // design. The Memory panel's option dropdowns (rows, bytes per row, width, base,
                // search kind) are not the row lists this test guards. Decided 2026-10-31.
                if (v is ComboBox)
                {
                    continue;
                }

                lists++;
                int items = list.ItemCount;
                int containers = 0;
                foreach (Control unused in list.GetRealizedContainers())
                {
                    containers++;
                }

                TestContext.Out.WriteLine(label + ": " + items.ToString(CultureInfo.InvariantCulture)
                    + " rows, " + containers.ToString(CultureInfo.InvariantCulture) + " containers");

                if (items >= MeasuredRows)
                {
                    longLists++;
                }

                if (containers == 0 || containers > MaxContainers)
                {
                    failures.Add(label + ": " + containers.ToString(CultureInfo.InvariantCulture)
                        + " containers for " + items.ToString(CultureInfo.InvariantCulture) + " rows (allowed 1.."
                        + MaxContainers.ToString(CultureInfo.InvariantCulture) + ")");
                }
            }

            // A panel may also hold a short fixed list (Breakpoints has one), but the list under
            // test must really carry all the rows, or a bounded count would prove nothing.
            if (longLists == 0)
            {
                failures.Add(label + ": " + lists.ToString(CultureInfo.InvariantCulture) + " list(s) found, none holds "
                    + MeasuredRows.ToString(CultureInfo.InvariantCulture) + " rows");
            }
        }

        /// <summary>
        /// Fill every list a panel shows with <see cref="MeasuredRows"/> rows.
        /// </summary>
        /// <param name="dap">
        /// The session to fill.
        /// </param>
        private static void Fill(DapSession dap)
        {
            Refill(dap);

            dap.ConsoleLog.Clear();
            dap.ProtocolLog.Clear();
            dap.SourceLines.Clear();
            for (int i = 0; i < MeasuredRows; i++)
            {
                dap.ConsoleLog.Add(new LogLineItem { Text = "line " + i.ToString(CultureInfo.InvariantCulture), Category = "info" });
                dap.ProtocolLog.Add(new LogLineItem { Text = "event: " + i.ToString(CultureInfo.InvariantCulture), Category = "dap" });
                dap.SourceLines.Add(new SourceLineItem { LineNumber = i + 1, Text = "source line" });
            }
        }

        /// <summary>
        /// Replace every refreshed list with a new snapshot of <see cref="MeasuredRows"/> rows,
        /// the way the 150 ms refresh does.
        /// </summary>
        /// <param name="dap">
        /// The session to refill.
        /// </param>
        private static void Refill(DapSession dap)
        {
            List<StackFrameItem> frames = new List<StackFrameItem>(MeasuredRows);
            List<DisasmLineItem> disasm = new List<DisasmLineItem>(MeasuredRows);
            List<MemoryRowItem> memory = new List<MemoryRowItem>(MeasuredRows);
            List<TraceItem> trace = new List<TraceItem>(MeasuredRows);
            List<BreakpointItem> breakpoints = new List<BreakpointItem>(MeasuredRows);
            List<RegisterItem> registers = new List<RegisterItem>(MeasuredRows);
            for (int i = 0; i < MeasuredRows; i++)
            {
                string addr = "0x" + (i & 0xFFFF).ToString("X4", CultureInfo.InvariantCulture);
                frames.Add(new StackFrameItem { Index = i, Function = "(" + addr + ")", Address = addr, Location = string.Empty });
                disasm.Add(new DisasmLineItem { Addr = (uint)i, Address = addr, Text = "NOP" });
                memory.Add(new MemoryRowItem { Address = addr, Hex = "00 00 00 00", Ascii = "...." });
                trace.Add(new TraceItem { Pc = addr, OpCode = "0x12", Mnemonic = "NOP", Text = "NOP" });
                breakpoints.Add(new BreakpointItem { Id = i, Location = addr, Status = "OK", Verified = true });
                registers.Add(new RegisterItem { Name = "R" + i.ToString(CultureInfo.InvariantCulture), Value = addr, Width = "16-bit" });
            }

            dap.StackFrames.ReplaceAll(frames);
            dap.Disassembly.ReplaceAll(disasm);
            dap.MemoryRows.ReplaceAll(memory);
            dap.TraceEntries.ReplaceAll(trace);
            dap.SourceBreakpoints.ReplaceAll(breakpoints);
            dap.Registers.ReplaceAll(registers);
        }
    }
}
