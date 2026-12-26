//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Printing;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Run by name: Windows 3.11 on the 486 CS4031 board installs the HP LaserJet Series II and
    /// Epson FX-80 drivers from its own disk 6, prints from Write and Paintbrush to LPT1, and the
    /// parallel printer card's raw-file output keeps every byte the drivers sent.
    /// </summary>
    /// <remarks>
    /// <para>The machine is driven only through its keyboard, as a person without a mouse would:
    /// menus by Alt and their underlined letters, dialog fields by Tab and the underlined
    /// letters. A frame is saved after each step to the folder named in <see cref="OutputFolder"/>
    /// so a run can be followed afterwards.</para>
    /// <para>A copy of the installed disk is booted, so the kept image is never written.</para>
    /// <para>The run writes laserjet2-write.prn, laserjet2-paintbrush.prn, fx80-write.prn and
    /// fx80-paintbrush.prn to the same folder: the bytes of each print, cut from what the port
    /// received. Win311PrintCaptureTests (the Abstractions tests) reads them under the names
    /// win311-hppcl-laserjet2-write.pcl, win311-hppcl-laserjet2-paintbrush.pcl,
    /// win311-epson9-fx80-write.prn and win311-epson9-fx80-paintbrush.prn from the data folder
    /// (TestData/Win311Printer); they are not kept in the source code.
    /// Two runs on 2026-11-17 gave the same LaserJet bytes.</para>
    /// <para>The capture is taken with the plain text printer model on the port, so a printer
    /// model that stops on a command it does not have cannot cut the job short.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtWin311PrintCaptureTests
    {
        // ── Fields ──

        private readonly ByteRecorder _recorder = new ByteRecorder();
        private PcAt486Cs4031Machine _machine = null!;
        private PortPrinter _printer = null!;
        private int _captured;
        private string _folder = string.Empty;

        // The keyboard and mouse of the run, and its frames (also documentation pictures in
        // docs/images/windows-3.11/printer when the docs switch is on).
        private GuestDesktopDriver _keys = null!;

        // ── Properties ──

        /// <summary>
        /// Gets the folder the frames and captured print files of a run go to (under
        /// <c>Screenshots</c> in the PC/AT machine folder, where they survive the run).
        /// </summary>
        public static string OutputFolder => Path.Combine(RetroCorePaths.GetMachineHome(typeof(PcAt386Machine)), "Screenshots", "win311-print");

        // ── Public methods ──

        /// <summary>
        /// Lets go of the machine of the run.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _machine?.Dispose();
        }

        /// <summary>
        /// Installs both printers from disk 6 and prints the test documents on each.
        /// </summary>
        [Test]
        [Explicit("OS run of several minutes; needs unittest-msdos-6.22-windows-3.11-ami486.img in the PC/AT HardDisks folder and windows-3.11-disk6.img in its Disks folder")]
        public void Windows311_InstallsPrinters_AndPrints_ToTheRawFile()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disk = Path.Combine(media, "HardDisks", "unittest-msdos-6.22-windows-3.11-ami486.img");
            string disk6 = Path.Combine(media, "Disks", "windows-3.11-disk6.img");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);
            Assert.That(File.Exists(disk6), Is.True, "missing " + disk6);

            _folder = OutputFolder;
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
            Directory.CreateDirectory(_folder);

            _machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            _keys = new GuestDesktopDriver(_machine, _folder, "windows-3.11/printer");
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-win311-print-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);
            try
            {
                Assert.That(_machine.MountHardDiskFile(0, copy), Is.True);
                Assert.That(_machine.MountFloppy(0, File.ReadAllBytes(disk6), "windows-3.11-disk6.img", true), Is.True);

                IPrinterPortMachine ports = _machine;
                Assert.That(ports.PrinterPorts.Count, Is.GreaterThanOrEqualTo(1), "the board has LPT1");
                List<PrinterPortSettings> settings = new List<PrinterPortSettings>
                {
                    new PrinterPortSettings { Port = "parallel1", Model = "text", Raw = true },
                };
                List<string> problems = new List<string>();
                PrinterModelCatalogue catalogue = new PrinterModelCatalogue();
                catalogue.Scan(typeof(TextPrinterCapture).Assembly);
                PrinterPortSettings.ApplyAll(ports, settings, _folder, "pcat486-cs4031", catalogue, problems);
                Assert.That(problems, Is.Empty);
                _printer = ports.PrinterPorts[0];
                _printer.AddOutput(_recorder);

                _machine.Reset();
                string screen = AmiCs4031Setup.RunUntil(_machine, "C:\\>", 400);
                Assert.That(screen.Contains("C:\\>"), Is.True, "DOS prompt. Screen:\n" + screen);
                _keys.Type("win\r");
                _keys.Settle(40, 200);
                _keys.Shot("progman");

                // File > Run, "control": Control Panel.
                _keys.Alt('f');
                _keys.Settle(2, 20);
                _keys.Type("r");
                _keys.Settle(4, 30);
                _keys.Shot("run");
                _keys.Type("control\r");
                _keys.Settle(10, 100);
                _keys.Shot("control");

                // Settings > Printers.
                _keys.Alt('s');
                _keys.Settle(2, 20);
                _keys.Shot("settings-menu");
                _keys.Type("p");
                _keys.Settle(10, 100);
                _keys.Shot("printers");

                // Add >>: the list of printers Windows knows.
                _keys.Alt('a');
                _keys.Settle(5, 60);
                _keys.Shot("add");
                // The list is in CONTROL.INF's own order: "e" selects Epson DFX-5000, and Epson
                // FX-80 is six rows below it.
                _keys.Type("e");
                _keys.Repeat(HostKey.Down, 6);
                _keys.Settle(2, 20);
                _keys.Shot("epson-selected");
                _keys.Alt('i');
                _keys.Settle(30, 300);
                _keys.Shot("epson-installed");

                // "h" selects the first HP row; HP LaserJet Series II is 23 rows below it (counted on the screen).
                _keys.Type("h");
                _keys.Repeat(HostKey.Down, 23);
                _keys.Settle(2, 20);
                _keys.Shot("laserjet-selected");
                _keys.Alt('i');
                _keys.Settle(30, 300);
                _keys.Shot("laserjet-installed");

                // The installed printers are listed by name: Epson FX-80, HP LaserJet IIP,
                // HP LaserJet Series II.
                SetDefaultAndClose(2, "laserjet2");
                RunProgram("write");
                WriteTestDocument(new[] { "Courier", "LinePrinter" }, new[] { "12", "8" });
                PrintFrom("laserjet2-write");
                CloseWithoutSaving();
                RunProgram("pbrush c:\\windows\\winlogo.bmp");
                PrintFrom("laserjet2-paintbrush");
                CloseWithoutSaving();

                OpenPrinters();
                SetDefaultAndClose(0, "fx80");
                RunProgram("write");
                WriteTestDocument(new[] { "Roman 10cpi", "Roman 17cpi", "Roman 5cpi" }, new string?[] { "10", "10", "10" });
                PrintFrom("fx80-write");
                CloseWithoutSaving();
                RunProgram("pbrush c:\\windows\\winlogo.bmp");
                PrintFrom("fx80-paintbrush");
                CloseWithoutSaving();
            }
            finally
            {
                _machine.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        // ── Private methods ──

        // From Program Manager: File > Run, "control", then Settings > Printers.
        private void OpenPrinters()
        {
            RunProgram("control");
            _keys.Alt('s');
            _keys.Settle(2, 20);
            _keys.Type("p");
            _keys.Settle(10, 100);
            _keys.Shot("printers");
        }

        // In the Printers dialog: the given row of Installed Printers (counted from the top), Set
        // As Default Printer (the next button after the list), then Close (Escape) and Control
        // Panel's Settings > Exit.
        private void SetDefaultAndClose(int row, string name)
        {
            _keys.Alt('p');
            _keys.Settle(2, 20);
            _keys.Key(HostKey.Home);
            _keys.Repeat(HostKey.Down, row);
            _keys.Key(HostKey.Tab);
            _keys.Settle(2, 20);
            _keys.Key(HostKey.Space);
            _keys.Settle(5, 60);
            _keys.Shot("default-" + name);
            _keys.Key(HostKey.Escape);
            _keys.Settle(10, 100);
            _keys.Alt('s');
            _keys.Settle(2, 20);
            _keys.Type("x");
            _keys.Settle(10, 100);
        }

        // From Program Manager: File > Run with the command line.
        private void RunProgram(string commandLine)
        {
            _keys.Alt('f');
            _keys.Settle(2, 20);
            _keys.Type("r");
            _keys.Settle(4, 30);
            _keys.Type(commandLine + "\r");
            _keys.Settle(20, 200);
            _keys.Shot("run-" + commandLine.Split(' ')[0]);
        }

        // Alt+F4 on the program, and N at its "save changes?" question when it asks one.
        private void CloseWithoutSaving()
        {
            _keys.AltKey(HostKey.F4);
            _keys.Settle(6, 60);
            _keys.Shot("closing");
            _keys.Type("n");
            _keys.Settle(10, 100);
            _keys.Shot("closed");
        }

        // Types the three-page test document into an empty Write window: a title, several
        // TrueType fonts and sizes, bold, italic and underline, the fonts of the printer itself
        // (printerFonts, each in the size beside it, or in whatever size the dialog offers when
        // that is null), a page break, a table on tab stops whose rows are underlined, a page
        // break and a last line.
        private void WriteTestDocument(string[] printerFonts, string?[] sizes)
        {
            SetFont("Times New Roman", "Bold", "24");
            _keys.Type("Windows 3.11 print test\r");
            SetFont("Arial", "Regular", "12");
            // Write's Character menu: Ctrl+B bold, Ctrl+I italic, Ctrl+U underline, each a
            // switch.
            _keys.Type("Arial 12: regular, ");
            Ctrl('b');
            _keys.Type("bold");
            Ctrl('b');
            _keys.Type(", ");
            Ctrl('i');
            _keys.Type("italic");
            Ctrl('i');
            _keys.Type(", ");
            Ctrl('u');
            _keys.Type("underlined");
            Ctrl('u');
            _keys.Type(".\r");
            SetFont("Times New Roman", "Regular", "10");
            _keys.Type("Times New Roman 10 point, the quick brown fox jumps over the lazy dog.\r");
            SetFont("Courier New", "Italic", "14");
            _keys.Type("Courier New 14 italic.\r");
            for (int i = 0; i < printerFonts.Length; i++)
            {
                SetFont(printerFonts[i], "Regular", sizes[i]);
                _keys.Type(printerFonts[i] + " is a font of the printer itself.\r");
            }
            _keys.Shot("write-page1");
            _keys.CtrlKey(HostKey.Return);

            SetFont("Arial", "Bold", "11");
            Ctrl('u');
            _keys.Type("Item\tCount\tPrice");
            Ctrl('u');
            _keys.Type("\r");
            SetFont("Arial", "Regular", "11");
            TableRow("Paper\t500\t4.50");
            TableRow("Toner\t1\t89.00");
            TableRow("Ribbon\t3\t12.75");
            _keys.Shot("write-page2");
            _keys.CtrlKey(HostKey.Return);

            SetFont("Times New Roman", "Regular", "12");
            _keys.Type("This is page three.\r");
            _keys.Shot("write-page3");
        }

        // One table row, underlined, ended by Enter.
        private void TableRow(string text)
        {
            Ctrl('u');
            _keys.Type(text);
            Ctrl('u');
            _keys.Type("\r");
        }

        // Holds Ctrl over one letter, as Ctrl+B.
        private void Ctrl(char letter)
        {
            IInputMachine input = _machine;
            input.KeyDown(HostKey.LeftCtrl);
            _machine.Run(100_000);
            input.TextInput(letter);
            _machine.Run(100_000);
            input.KeyUp(HostKey.LeftCtrl);
            _machine.Run(300_000);
        }

        // Character > Fonts..., then the font name, style and size typed into its three fields
        // (the size left as the dialog sets it when size is null).
        private void SetFont(string name, string style, string? size)
        {
            _keys.Alt('c');
            _keys.Settle(2, 20);
            _keys.Type("f");
            _keys.Settle(6, 60);
            _keys.Alt('f');
            _keys.Type(name);
            _keys.Alt('y');
            _keys.Type(style);
            if (size != null)
            {
                _keys.Alt('s');
                _keys.Type(size);
            }
            _keys.Settle(2, 20);
            _keys.Shot("font-" + name.Replace(' ', '-') + "-" + style + "-" + (size ?? "any"));
            _keys.Key(HostKey.Return);
            _keys.Settle(4, 40);
        }

        // File > Print in the program, OK on its dialog, and waits for the job to reach LPT1.
        private void PrintFrom(string name)
        {
            _keys.Alt('f');
            _keys.Settle(2, 20);
            _keys.Type("p");
            _keys.Settle(6, 60);
            _keys.Shot(name + "-print-dialog");
            _keys.Key(HostKey.Return);
            WaitForPrinting(name);
        }

        // Runs until bytes have reached the printer and none came for 200 million instructions,
        // then ends the job and keeps the bytes of this print as NN-name.prn.
        private void WaitForPrinting(string name)
        {
            int quiet = 0;
            int last = _recorder.Count;
            for (int step = 0; step < 600 && quiet < 20; step++)
            {
                _machine.Run(10_000_000);
                if (_recorder.Count != last)
                {
                    last = _recorder.Count;
                    quiet = 0;
                }
                else if (last > _captured)
                {
                    quiet++;
                }
                if (step % 20 == 19)
                {
                    TestContext.Progress.WriteLine(name + ": " + (last - _captured) + " bytes after " + (step + 1) + "0 million");
                }
            }
            _keys.Shot(name + "-printed");
            _printer.Flush();
            int count = _recorder.Count - _captured;
            Assert.That(count, Is.GreaterThan(0), name + ": no byte reached LPT1");
            byte[] bytes = new byte[count];
            _recorder.CopyTo(_captured, bytes);
            _captured = _recorder.Count;
            string file = Path.Combine(_folder, name + ".prn");
            File.WriteAllBytes(file, bytes);
            TestContext.Progress.WriteLine("capture " + file + ": " + count + " bytes");
        }

        // ── Nested types ──

        // A print output that keeps every byte the printer port received, across jobs, so a run
        // can cut out the bytes of each print.
        private sealed class ByteRecorder : IPrintOutput
        {
            private readonly List<byte> _bytes = new List<byte>();

            public string Description => "Byte recorder";

            public int Count => _bytes.Count;

            public void JobStarted(PrintJob job)
            {
            }

            public void ByteReceived(byte value)
            {
                _bytes.Add(value);
            }

            public void PageDone(PrinterPage page)
            {
            }

            public void JobDone(PrintJob job)
            {
            }

            public void CopyTo(int start, byte[] into)
            {
                _bytes.CopyTo(start, into, 0, into.Length);
            }
        }
    }
}
