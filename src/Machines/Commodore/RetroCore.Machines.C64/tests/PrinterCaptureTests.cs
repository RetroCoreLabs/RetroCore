//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Printing;
using RetroCore.Devices.IEC;

using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Deterministic, ROM-free tests for the IEC printer path that the Avalonia
    /// Printer window renders: attach an MPS-803 printer via <see cref="IIecBusMachine"/>,
    /// confirm it surfaces through <see cref="IPrinterMachine"/>, feed it a guest
    /// CHROUT byte stream, and assert both the captured text and the rendered PDF —
    /// the exact <see cref="IPrinterDevice.ToPdf"/> the window's "Save as PDF" calls.
    /// </summary>
    [TestFixture]
    public class PrinterCaptureTests
    {
        private const int PrinterDevice = 4;

        /// <summary>Attaching an MPS-803 makes it appear through the machine's printer surface.</summary>
        [Test]
        public void AttachPrinter_SurfacesThroughIPrinterMachine()
        {
            C64Machine c64 = new C64Machine();   // no ROMs needed for the bus wiring
            IIecBusMachine iec = c64;

            Assert.That(iec.AttachIecDevice(PrinterDevice, IecDeviceFactory.KindPrinterMps803), Is.True);

            IPrinterMachine printers = c64;
            Assert.That(printers.Printers.Count, Is.EqualTo(1));
            Assert.That(printers.Printers[0].Name, Does.Contain("device 4"));
        }

        /// <summary>A printer cannot be attached at a drive address (8-11) — the range guard rejects it.</summary>
        [Test]
        public void AttachPrinter_AtDriveAddress_IsRejected()
        {
            C64Machine c64 = new C64Machine();
            IIecBusMachine iec = c64;

            Assert.That(iec.AttachIecDevice(8, IecDeviceFactory.KindPrinterMps803), Is.False);
        }

        /// <summary>Captured CHROUT text renders to plain text and a valid PDF containing the printed lines.</summary>
        [Test]
        public void Printer_CapturesText_AndRendersPdf()
        {
            C64Machine c64 = new C64Machine();
            IIecBusMachine iec = c64;
            iec.AttachIecDevice(PrinterDevice, IecDeviceFactory.KindPrinterMps803);

            IPrinterMachine printers = c64;
            IPrinterDevice device = printers.Printers[0];

            // Feed the byte stream the serial FSM would deliver from a
            //   OPEN 4,4 : PRINT#4,"..." : PRINT#4,"..." : CLOSE 4
            // session. A carriage return ($0D) finishes each printed line.
            // Changed 2026-11-17: the printer list hands out the printer behind the IEC device (the
            // PortPrinter, as on every other machine, so the printer window can draw its pages),
            // not the IECPrinter itself, so the bytes go in where IECPrinter.AcceptByte puts them.
            PortPrinter printer = (PortPrinter)device;
            byte[] bytes = Encoding.ASCII.GetBytes("HELLO FROM RETROCORE\rIEC PRINTER TEST 123\r");
            for (int i = 0; i < bytes.Length; i++)
            {
                printer.Receive(bytes[i]);
            }

            // 1) Text capture — exactly what the Printer window's text view shows.
            IReadOnlyList<string> lines = device.Lines;
            Assert.That(lines.Count, Is.EqualTo(2));
            Assert.That(lines[0], Is.EqualTo("HELLO FROM RETROCORE"));
            Assert.That(lines[1], Is.EqualTo("IEC PRINTER TEST 123"));
            Assert.That(device.GetText(), Does.Contain("HELLO FROM RETROCORE"));

            // 2) PDF render — the exact bytes "Save as PDF" writes. Must be a valid
            //    PDF document that embeds the printed text.
            byte[] pdf = device.ToPdf();
            Assert.That(pdf.Length, Is.GreaterThan(200));
            Assert.That(Encoding.ASCII.GetString(pdf, 0, 5), Is.EqualTo("%PDF-"));
            string body = Encoding.ASCII.GetString(pdf);
            Assert.That(body, Does.Contain("HELLO FROM RETROCORE"));
            Assert.That(body, Does.Contain("IEC PRINTER TEST 123"));
            Assert.That(body, Does.Contain("%%EOF"));

            // Drop the PDF next to the test output so it can be opened / inspected.
            string outDir = Path.Combine(Path.GetTempPath(), "retrocore-printer-demo");
            Directory.CreateDirectory(outDir);
            string outPath = Path.Combine(outDir, "c64-print.pdf");
            File.WriteAllBytes(outPath, pdf);
            TestContext.Out.WriteLine("Wrote printer PDF: " + outPath + " (" + pdf.Length + " bytes)");
        }

        /// <summary>Detaching the printer removes it from the printer surface again.</summary>
        [Test]
        public void DetachPrinter_RemovesItFromPrinters()
        {
            C64Machine c64 = new C64Machine();
            IIecBusMachine iec = c64;
            iec.AttachIecDevice(PrinterDevice, IecDeviceFactory.KindPrinterMps803);

            IPrinterMachine printers = c64;
            Assert.That(printers.Printers.Count, Is.EqualTo(1));

            Assert.That(iec.DetachIecDevice(PrinterDevice), Is.True);
            Assert.That(printers.Printers.Count, Is.EqualTo(0));
        }
    }
}
