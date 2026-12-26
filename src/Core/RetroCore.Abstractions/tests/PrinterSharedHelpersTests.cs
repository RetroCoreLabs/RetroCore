//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers the printer port code every machine shares: the Centronics strobe, the serial line
    /// printer, the port list, keeping the settings of ports not shown on Save, and giving saved
    /// settings to ports that come after the machine started.
    /// </summary>
    [TestFixture]
    public sealed class PrinterSharedHelpersTests
    {
        // ── CentronicsPort ──

        /// <summary>
        /// Taken when the strobe starts: the byte on the lines at that moment, once per pulse, and
        /// the printer acknowledges it.
        /// </summary>
        [Test]
        public void Centronics_TakenOnTheStart_TakesTheByteOnTheLinesOncePerPulse_AndAcknowledges()
        {
            CentronicsPort port = new CentronicsPort("p", "P", CentronicsStrobeEdge.Start, strobeActiveFromReset: false, dataFromReset: 0);
            RecordingOutput output = new RecordingOutput();
            port.Printer.AddOutput(output);
            int acks = 0;
            port.Acknowledged += () => acks++;

            port.Data = 0x41;
            port.SetStrobe(true);
            port.Data = 0x42;
            port.SetStrobe(true);
            port.SetStrobe(false);
            port.SetStrobe(true);
            port.SetStrobe(false);

            Assert.That(output.Bytes, Is.EqualTo(new byte[] { 0x41, 0x42 }), "one byte per pulse, the one on the lines when it starts");
            Assert.That(acks, Is.EqualTo(2));
            Assert.That(port.Busy, Is.False);
        }

        /// <summary>
        /// Taken when the strobe ends: nothing on the start, the byte on the lines at the end, and
        /// nothing for an end with no start seen (the reset level of an active strobe).
        /// </summary>
        [Test]
        public void Centronics_TakenOnTheEnd_TakesTheByteAtTheEnd_AndNotForAnEndWithNoStart()
        {
            CentronicsPort port = new CentronicsPort("p", "P", CentronicsStrobeEdge.End, strobeActiveFromReset: true, dataFromReset: 0xFF);
            RecordingOutput output = new RecordingOutput();
            port.Printer.AddOutput(output);

            Assert.That(port.StrobeActive, Is.True);
            Assert.That(port.Data, Is.EqualTo((byte)0xFF));
            port.SetStrobe(false);
            Assert.That(output.Bytes, Is.Empty, "an end with no start seen is not a pulse");

            port.Data = 0x41;
            port.SetStrobe(true);
            Assert.That(output.Bytes, Is.Empty, "not on the start");
            port.Data = 0x42;
            port.SetStrobe(false);

            Assert.That(output.Bytes, Is.EqualTo(new byte[] { 0x42 }));
        }

        /// <summary>
        /// Reset puts the lines back to their power-on levels and ends the job in progress.
        /// </summary>
        [Test]
        public void Centronics_Reset_RestoresTheLines_AndEndsTheJob()
        {
            CentronicsPort port = new CentronicsPort("p", "P", CentronicsStrobeEdge.End, strobeActiveFromReset: true, dataFromReset: 0xFF);
            RecordingOutput output = new RecordingOutput();
            port.Printer.AddOutput(output);
            port.SetStrobe(false);
            port.SetStrobe(true);
            port.Data = 0x41;
            port.SetStrobe(false);
            port.Data = 0x10;
            port.SetStrobe(true);

            port.Reset();

            Assert.That(port.StrobeActive, Is.True);
            Assert.That(port.Data, Is.EqualTo((byte)0xFF));
            Assert.That(output.JobsDone, Is.EqualTo(1), "the job in progress ended");
            port.SetStrobe(false);
            Assert.That(output.Bytes, Is.EqualTo(new byte[] { 0x41 }), "the pulse started before the reset does not print");
        }

        // ── SerialLinePrinter ──

        /// <summary>
        /// Only the data bits the guest programmed reach the printer; 5 to 8 bits only.
        /// </summary>
        [Test]
        public void SerialLine_SendsOnlyTheProgrammedDataBits()
        {
            SerialLinePrinter line = new SerialLinePrinter("s", "S", attached: true);
            RecordingOutput output = new RecordingOutput();
            line.Printer.AddOutput(output);

            line.Send(0xC1, 8);
            line.Send(0xC1, 7);
            line.Send(0xFF, 5);

            Assert.That(output.Bytes, Is.EqualTo(new byte[] { 0xC1, 0x41, 0x1F }));
            Assert.Throws<ArgumentOutOfRangeException>(() => line.Send(0x41, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => line.Send(0x41, 9));
        }

        /// <summary>
        /// Taking the printer off the line ends its job; a second call with the same value changes
        /// nothing.
        /// </summary>
        [Test]
        public void SerialLine_Detach_EndsTheJob_AndSaysWhetherItChanged()
        {
            SerialLinePrinter line = new SerialLinePrinter("s", "S", attached: false);
            RecordingOutput output = new RecordingOutput();
            line.Printer.AddOutput(output);

            Assert.That(line.Attach(true), Is.True);
            Assert.That(line.Attach(true), Is.False);
            line.Send(0x41, 8);
            Assert.That(line.Attach(false), Is.True);
            Assert.That(line.Attached, Is.False);
            Assert.That(output.JobsDone, Is.EqualTo(1));
        }

        // ── PrinterPortList ──

        /// <summary>
        /// A fixed list hands out the same port objects in both lists.
        /// </summary>
        [Test]
        public void PortList_Fixed_HandsOutTheSamePortsInBothLists()
        {
            PortPrinter a = PortPrinter.WithTextPrinter("a", "A", PrinterConnection.Parallel);
            PrinterPortList list = new PrinterPortList(a);

            Assert.That(list.PrinterPorts.Count, Is.EqualTo(1));
            Assert.That(list.PrinterPorts[0], Is.SameAs(a));
            Assert.That(list.Printers[0], Is.SameAs(a));
            Assert.That(new PrinterPortList().PrinterPorts, Is.Empty);
        }

        /// <summary>
        /// A collected list is built again only after Changed, which also tells the listeners.
        /// </summary>
        [Test]
        public void PortList_Collected_IsBuiltAgainAfterChanged_AndTellsTheListeners()
        {
            PortPrinter a = PortPrinter.WithTextPrinter("a", "A", PrinterConnection.Serial);
            bool attached = false;
            int collects = 0;
            PrinterPortList list = new PrinterPortList(into =>
            {
                collects++;
                if (attached) into.Add(a);
            });
            int changes = 0;
            list.PrintersChanged += () => changes++;

            Assert.That(list.PrinterPorts, Is.Empty);
            Assert.That(list.Printers, Is.Empty);
            int before = collects;
            attached = true;
            Assert.That(list.PrinterPorts, Is.Empty, "kept until Changed");
            Assert.That(collects, Is.EqualTo(before));

            list.Changed();

            Assert.That(changes, Is.EqualTo(1));
            Assert.That(list.PrinterPorts.Count, Is.EqualTo(1));
            Assert.That(list.Printers[0], Is.SameAs(a));
        }

        // ── Merge ──

        /// <summary>
        /// Save keeps the settings of a port the window does not show now, and the shown ones
        /// replace what was saved for the same port.
        /// </summary>
        [Test]
        public void Merge_KeepsSavedPortsNotShown_AndTheShownOnesWin()
        {
            List<PrinterPortSettings> saved = new List<PrinterPortSettings>
            {
                new PrinterPortSettings { Port = "parallel1", Model = "text" },
                new PrinterPortSettings { Port = "ttyb", Model = "fx80", Raw = true },
            };
            List<PrinterPortSettings> shown = new List<PrinterPortSettings>
            {
                new PrinterPortSettings { Port = "parallel1", Model = "laserjet2", Pdf = true },
            };

            List<PrinterPortSettings> merged = PrinterPortSettings.Merge(saved, shown);

            Assert.That(merged.Count, Is.EqualTo(2));
            Assert.That(merged[0].ToIniLine(), Is.EqualTo("machine.print.setup parallel1 model=laserjet2 raw=off pdf=on"));
            Assert.That(merged[1].ToIniLine(), Is.EqualTo("machine.print.setup ttyb model=fx80 raw=on pdf=off"));
            Assert.That(PrinterPortSettings.Merge(null, shown).Count, Is.EqualTo(1));
        }

        // ── ApplyToNewPorts and PrinterSettingsKeeper ──

        /// <summary>
        /// Only ports never set up get the saved settings, and a saved port the machine does not
        /// have is no problem.
        /// </summary>
        [Test]
        public void ApplyToNewPorts_SetsUpOnlyPortsNeverSetUp_AndAMissingPortIsNoProblem()
        {
            FakeMachine machine = new FakeMachine();
            PortPrinter typed = machine.Add("a");
            PortPrinter fresh = machine.Add("b");
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            Assert.That(new PrinterPortSettings { Port = "a", Model = "fx80" }.ApplyTo(typed, Path.GetTempPath(), "m", catalogue, out string problem), Is.True, problem);
            List<PrinterPortSettings> saved = new List<PrinterPortSettings>
            {
                new PrinterPortSettings { Port = "a", Model = "laserjet2" },
                new PrinterPortSettings { Port = "b", Model = "laserjet2" },
                new PrinterPortSettings { Port = "c", Model = "laserjet2" },
            };
            List<string> problems = new List<string>();

            PrinterPortSettings.ApplyToNewPorts(machine, saved, Path.GetTempPath(), "m", catalogue, problems);

            Assert.That(problems, Is.Empty);
            Assert.That(typed.Settings!.Model, Is.EqualTo("fx80"), "a port already set up keeps what it has");
            Assert.That(fresh.Settings!.Model, Is.EqualTo("laserjet2"));
        }

        /// <summary>
        /// The keeper sets up the ports there at the start, then each port that comes later, says a
        /// problem with a later port, and after Detach ends the jobs and listens no more.
        /// </summary>
        [Test]
        public void Keeper_SetsUpPortsNowAndLater_SaysProblems_AndLetsGo()
        {
            FakeMachine machine = new FakeMachine();
            PortPrinter first = machine.Add("a");
            List<PrinterPortSettings> saved = new List<PrinterPortSettings>
            {
                new PrinterPortSettings { Port = "a", Model = "fx80" },
                new PrinterPortSettings { Port = "b", Model = "laserjet2" },
                new PrinterPortSettings { Port = "c", Model = "mps803" },
            };
            PrinterSettingsKeeper keeper = new PrinterSettingsKeeper();
            List<string> said = new List<string>();
            keeper.Problem += said.Add;
            List<string> problems = new List<string>();

            keeper.Attach(machine, saved, PrinterModelCatalogue.FromLoadedAssemblies(), problems);
            Assert.That(problems, Is.Empty);
            Assert.That(keeper.Machine, Is.SameAs(machine));
            Assert.That(first.Settings!.Model, Is.EqualTo("fx80"));
            // Applying settings sets the port's outputs, so the recorder goes on after.
            RecordingOutput output = new RecordingOutput();
            first.AddOutput(output);

            PortPrinter later = machine.Add("b");
            machine.Changed();
            Assert.That(later.Settings!.Model, Is.EqualTo("laserjet2"), "a port that came later got its saved settings");

            machine.Add("c");
            machine.Changed();
            Assert.That(said.Count, Is.EqualTo(1), "an IEC model on a parallel cable is a problem, said");

            first.Receive(0x41);
            keeper.Detach();
            Assert.That(output.JobsDone, Is.EqualTo(1), "Detach ended the job in progress");
            Assert.That(keeper.Machine, Is.Null);
            PortPrinter afterDetach = machine.Add("d");
            machine.Changed();
            Assert.That(afterDetach.Settings, Is.Null, "no more listening");
        }

        // ── Nested types ──

        // A machine whose ports the test adds, on the shared port list.
        private sealed class FakeMachine : IPrinterPortMachine, IPrinterMachine
        {
            private readonly List<PortPrinter> _ports = new List<PortPrinter>();
            private readonly PrinterPortList _list;

            public FakeMachine()
            {
                _list = new PrinterPortList(into => into.AddRange(_ports));
            }

            public event PrinterListChangedHandler PrintersChanged
            {
                add => _list.PrintersChanged += value;
                remove => _list.PrintersChanged -= value;
            }

            public IReadOnlyList<PortPrinter> PrinterPorts => _list.PrinterPorts;

            public IReadOnlyList<IPrinterDevice> Printers => _list.Printers;

            public PortPrinter Add(string id)
            {
                PortPrinter port = PortPrinter.WithTextPrinter(id, id.ToUpperInvariant(), PrinterConnection.Parallel);
                _ports.Add(port);
                return port;
            }

            public void Changed() => _list.Changed();
        }

        // An output that keeps every byte and counts the jobs that ended.
        private sealed class RecordingOutput : IPrintOutput
        {
            public readonly List<byte> Bytes = new List<byte>();
            public int JobsDone;

            public string Description => "recorder";

            public void JobStarted(PrintJob job)
            {
            }

            public void ByteReceived(byte value)
            {
                Bytes.Add(value);
            }

            public void PageDone(PrinterPage page)
            {
            }

            public void JobDone(PrintJob job)
            {
                JobsDone++;
            }
        }
    }
}
