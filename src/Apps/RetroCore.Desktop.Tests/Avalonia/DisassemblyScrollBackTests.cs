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
using Avalonia.Threading;
using Avalonia.VisualTree;
using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;
using RetroCore.Desktop.Debugger.Views;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The disassembly view holds lines ABOVE the current instruction and shows the current one
    /// (Ronny, 2026-11-22: "when the cpu is stopped it shows the current instruction and its on
    /// top - i cannot go back to the previous and see what was above it").
    /// </summary>
    [TestFixture]
    public class DisassemblyScrollBackTests
    {
        /// <summary>
        /// With 200 lines above the current one, the view scrolls the current line into view
        /// after a rebuild, so it is not the top row and the lines above it can be scrolled to.
        /// </summary>
        [AvaloniaTest]
        public void CurrentLine_IsScrolledIntoView_WithLinesAboveIt()
        {
            DapSession dap = new DapSession();
            DisassemblyDocumentView view = new DisassemblyDocumentView { DataContext = new DisassemblyDocumentViewModel(dap) };
            Window window = new Window { Width = 400, Height = 300, Content = view };
            window.Show();

            List<DisasmLineItem> lines = new List<DisasmLineItem>();
            for (int i = 0; i < 260; i++)
            {
                lines.Add(new DisasmLineItem
                {
                    Addr = (uint)(0x1000 + i),
                    Address = "0x" + (0x1000 + i).ToString("X4", CultureInfo.InvariantCulture),
                    Text = "nop",
                    IsCurrent = i == 200,
                    Origin = i < 200 ? "x" : string.Empty,
                });
            }
            dap.Disassembly.ReplaceAll(lines);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            bool currentRealized = false;
            bool firstRealized = false;
            foreach (global::Avalonia.Visual v in window.GetVisualDescendants())
            {
                if (v is Border b && b.DataContext is DisasmLineItem item)
                {
                    if (item.IsCurrent) currentRealized = true;
                    if (item.Addr == 0x1000) firstRealized = true;
                }
            }
            Assert.That(currentRealized, Is.True, "the current line must be scrolled into view");
            Assert.That(firstRealized, Is.False, "the view must not sit at the first line with the current one off screen");
            window.Close();
        }

        /// <summary>"Show earlier code" asks for more lines above, up to the cap.</summary>
        [AvaloniaTest]
        public void ShowEarlier_GrowsTheLinesAbove_UpToTheCap()
        {
            DapSession dap = new DapSession();
            for (int i = 0; i < 100; i++) dap.ShowEarlierDisassembly();
            Assert.That(dap.DisassemblyLinesBefore, Is.EqualTo(DapSession.DisassemblyLinesBeforeMax));
        }
    }
}
