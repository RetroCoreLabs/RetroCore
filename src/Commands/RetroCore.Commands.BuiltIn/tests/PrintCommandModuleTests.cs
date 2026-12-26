//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Covers the transport-neutral <c>machine.print.*</c> verbs (list / save / clear)
    /// against a fake <see cref="IPrinterMachine"/>.
    /// </summary>
    [TestFixture]
    public sealed class PrintCommandModuleTests
    {
        private static (CommandDispatcher, RecordingContext, FakeSession) Setup(object? machine)
        {
            FakeCatalogue cat = new FakeCatalogue();
            FakeSession session = new FakeSession { MachineToAttach = machine };
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, cat));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);

            if (machine != null)
            {
                cat.Add(new MachineCatalogueEntry
                {
                    Id = "p",
                    DisplayName = "Printer machine",
                    AssemblyPath = @"C:\fake\p.dll",
                    MachineTypeFullName = "Fake.p",
                    FilesPresent = true,
                });
                dispatcher.InvokeText("machine.start p", ctx);
                ctx.Sink.Lines.Clear();
                ctx.Sink.Errors.Clear();
                ctx.Sink.Tables.Clear();
            }
            return (dispatcher, ctx, session);
        }

        [Test]
        public void List_Without_Printer_Machine_Errors()
        {
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(machine: null);

            ICommandResult r = d.InvokeText("machine.print.list", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("no printers"));
        }

        [Test]
        public void List_With_Printers_Emits_Table()
        {
            FakePrinterMachine pm = new FakePrinterMachine();
            pm.Add(new FakePrinterDevice("IEC printer (device 4)", "HELLO", "WORLD"));
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(pm);

            ICommandResult r = d.InvokeText("machine.print.list", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Tables[0].RowCount, Is.EqualTo(1));
        }

        [Test]
        public void Save_As_Text_Writes_Captured_Text()
        {
            FakePrinterMachine pm = new FakePrinterMachine();
            pm.Add(new FakePrinterDevice("LPT1", "LINE ONE", "LINE TWO"));
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(pm);

            string file = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "print_" + System.Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                ICommandResult r = d.InvokeText("machine.print.save 0 \"" + file + "\"", ctx);

                Assert.That(r.Success, Is.True);
                Assert.That(System.IO.File.Exists(file), Is.True);
                string text = System.IO.File.ReadAllText(file);
                Assert.That(text, Does.Contain("LINE ONE"));
                Assert.That(text, Does.Contain("LINE TWO"));
            }
            finally
            {
                if (System.IO.File.Exists(file)) System.IO.File.Delete(file);
            }
        }

        [Test]
        public void Save_As_Pdf_Writes_Pdf_Bytes()
        {
            FakePrinterMachine pm = new FakePrinterMachine();
            pm.Add(new FakePrinterDevice("LPT1", "X"));
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(pm);

            string file = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "print_" + System.Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                ICommandResult r = d.InvokeText("machine.print.save 0 \"" + file + "\"", ctx);

                Assert.That(r.Success, Is.True);
                byte[] bytes = System.IO.File.ReadAllBytes(file);
                // The fake's ToPdf() returns the "%PDF" magic.
                Assert.That(bytes.Length, Is.GreaterThanOrEqualTo(4));
                Assert.That(bytes[0], Is.EqualTo((byte)'%'));
                Assert.That(bytes[1], Is.EqualTo((byte)'P'));
            }
            finally
            {
                if (System.IO.File.Exists(file)) System.IO.File.Delete(file);
            }
        }

        [Test]
        public void Save_Bad_Index_Errors_With_Range()
        {
            FakePrinterMachine pm = new FakePrinterMachine();
            pm.Add(new FakePrinterDevice("LPT1", "X"));
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(pm);

            ICommandResult r = d.InvokeText("machine.print.save 9 out.txt", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("0..0"));
        }

        [Test]
        public void Clear_Clears_The_Printer()
        {
            FakePrinterMachine pm = new FakePrinterMachine();
            FakePrinterDevice dev = new FakePrinterDevice("LPT1", "A", "B");
            pm.Add(dev);
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(pm);

            ICommandResult r = d.InvokeText("machine.print.clear 0", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(dev.ClearCount, Is.EqualTo(1));
            Assert.That(dev.Lines, Is.Empty);
        }

        [Test]
        public void Setup_Without_Settings_Shows_Each_Port_As_An_Ini_Line()
        {
            FakePortMachine pm = new FakePortMachine();
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(pm);

            ICommandResult r = d.InvokeText("machine.print.setup", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Lines[0], Does.StartWith("machine.print.setup lpt1 model=text raw=off pdf=off"));
        }

        [Test]
        public void Setup_Sets_The_Outputs_And_A_Job_Writes_Its_Files()
        {
            FakePortMachine pm = new FakePortMachine();
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(pm);
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "print_" + System.Guid.NewGuid().ToString("N"));
            string raw = System.IO.Path.Combine(folder, "out.prn");
            try
            {
                ICommandResult r = d.InvokeText("machine.print.setup lpt1 raw=\"" + raw + "\" pdf=\"" + folder + "\"", ctx);

                Assert.That(r.Success, Is.True);
                Assert.That(ctx.Sink.Errors, Is.Empty);
                Assert.That(pm.Port.Outputs, Has.Count.EqualTo(2));
                byte[] job = System.Text.Encoding.ASCII.GetBytes("HI\r\n\f");
                for (int i = 0; i < job.Length; i++) pm.Port.Receive(job[i]);
                Assert.That(System.IO.File.ReadAllBytes(raw), Is.EqualTo(job));
                Assert.That(System.IO.Directory.GetFiles(folder, "*-lpt1-0001.pdf"), Has.Length.EqualTo(1));
            }
            finally
            {
                if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true);
            }
        }

        [Test]
        public void Setup_Unknown_Port_Or_Setting_Errors()
        {
            FakePortMachine pm = new FakePortMachine();
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(pm);

            d.InvokeText("machine.print.setup lpt9 pdf=on", ctx);
            d.InvokeText("machine.print.setup lpt1 colour=red", ctx);
            d.InvokeText("machine.print.setup lpt1 model=nosuchprinter", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(3));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("lpt1"), "the error names the ports there are");
            Assert.That(pm.Port.Outputs, Is.Empty);
        }

        [Test]
        public void Models_Lists_The_Plain_Text_Printer()
        {
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(new FakePortMachine());

            ICommandResult r = d.InvokeText("machine.print.models", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Tables[0].RowCount, Is.GreaterThanOrEqualTo(1));
        }

        // ── Fakes ────────────────────────────────────────────────────────────

        private sealed class FakePrinterDevice : IPrinterDevice
        {
            private readonly List<string> _lines = new List<string>();

            public FakePrinterDevice(string name, params string[] lines)
            {
                Name = name;
                for (int i = 0; i < lines.Length; i++) _lines.Add(lines[i]);
            }

            public int ClearCount;

            public string Name { get; }
            public IReadOnlyList<string> Lines => _lines;

            public event PrinterLineHandler? LinePrinted;

            public string GetText() => string.Join("\n", _lines);
            public byte[] ToPdf() => new byte[] { 0x25, 0x50, 0x44, 0x46 }; // "%PDF"
            public void Clear() { ClearCount++; _lines.Clear(); _ = LinePrinted; }
        }

        private sealed class FakePrinterMachine : IPrinterMachine
        {
            private readonly List<IPrinterDevice> _printers = new List<IPrinterDevice>();

            public IReadOnlyList<IPrinterDevice> Printers => _printers;
            public event PrinterListChangedHandler? PrintersChanged;

            public void Add(IPrinterDevice device) { _printers.Add(device); _ = PrintersChanged; }
        }
        private sealed class FakePortMachine : IPrinterPortMachine
        {
            public readonly PortPrinter Port = new PortPrinter("lpt1", "Line printer", PrinterConnection.Parallel, new TextPrinterCapture("Line printer"));

            public IReadOnlyList<PortPrinter> PrinterPorts => new PortPrinter[] { Port };
        }
    }
}
