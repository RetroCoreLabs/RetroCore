//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.Terminal;
using RetroCore.Hosting;
using RetroCore.Machines.PCAT;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.ViewModels;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// One PC/AT run of the desktop app's own host for the serial-login tests: a temporary copy
    /// of a <c>unittest-</c> disk image, the machine's VGA console, and its terminal tabs (one per
    /// COM port), each driven the way a person at the window would.
    /// </summary>
    /// <remarks>
    /// <para>Keys typed with no tab in front go to the PC keyboard; <see cref="ToTab"/> brings a
    /// tab to the front (<see cref="EmulationEngine.SetInputConsole"/>, what the window does when
    /// a terminal tab is clicked), and keys then go to that COM port. Text is read off the VGA
    /// text page at B8000h and off each tab's own terminal screen. Each wait has a deadline and
    /// fails with the screen it last saw.</para>
    /// <para>Every step, picture and screen goes into the run's Markdown report
    /// (<see cref="OsTestReport.Current"/>) when the test has one.</para>
    /// </remarks>
    internal sealed class PcAtSerialLoginSession : IDisposable
    {
        // ── Fields ──

        private readonly RetroCoreHost _host;
        private readonly PcAtMachineBase _machine;
        private readonly string _copy;
        private readonly StringBuilder _log = new StringBuilder();
        private readonly List<TerminalTabViewModel> _tabs;
        private readonly string _logFile;
        private bool _disposed;

        // The IDE channel's history, for a run that gets stuck: commands written, the last one,
        // and how often its interrupt line rose. Written on the emulation thread.
        private int _ataInterrupts;
        private int _pitOut0Rises;
        private int _picIntrRises;
        private readonly StringBuilder _kbdBytes = new StringBuilder();
        private readonly StringBuilder _com1Events = new StringBuilder();
        private int _com1State = -1;
        private RetroCore.Abstractions.Diagnostics.IBusTraceSource? _ideTrace;

        // ── Constructors ──

        private PcAtSerialLoginSession(RetroCoreHost host, PcAtMachineBase machine, string copy, string logName)
        {
            _host = host;
            _machine = machine;
            _copy = copy;
            _tabs = TerminalTabViewModel.ForHost(host);
            _logFile = Path.Combine(Path.GetTempPath(), "retrocore-" + logName + ".txt");
        }

        // ── Properties ──

        /// <summary>
        /// Gets the machine.
        /// </summary>
        public PcAtMachineBase Machine
        {
            get { return _machine; }
        }

        /// <summary>
        /// Gets the terminal tabs the window would show, one per COM port.
        /// </summary>
        public List<TerminalTabViewModel> Tabs
        {
            get { return _tabs; }
        }

        /// <summary>
        /// Gets the temporary copy of the hard disk the machine runs on.
        /// </summary>
        public string DiskCopy
        {
            get { return _copy; }
        }

        // ── Public methods ──

        /// <summary>
        /// Starts a board through the host with the given card options and the copy of a
        /// <c>unittest-</c> hard disk as unit 0, and resets it so it starts from that disk.
        /// </summary>
        /// <param name="board">The machine id, such as <c>pcat386</c>.</param>
        /// <param name="args">The machine options, or an empty string.</param>
        /// <param name="hardDiskName">The image in the PC/AT <c>HardDisks</c> folder.</param>
        /// <param name="logName">The name of the run log in the temp folder.</param>
        /// <returns>The running session.</returns>
        public static PcAtSerialLoginSession Start(string board, string args, string hardDiskName, string logName)
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", hardDiskName);
            return StartWith(board, args, image, logName, false, null);
        }

        /// <summary>
        /// The same, with the BIOS settings (the 128 CMOS bytes) of a checked-in setup put in the
        /// board's CMOS before it starts, for a board whose BIOS needs its setup program run for
        /// the disk, such as the CS4031 board's drive type 32. The test run has no coin cell, so
        /// nothing is written back.
        /// </summary>
        /// <param name="board">The machine id, such as <c>pcat486-cs4031</c>.</param>
        /// <param name="args">The machine options, or an empty string.</param>
        /// <param name="hardDiskName">The image in the PC/AT <c>HardDisks</c> folder.</param>
        /// <param name="cmosFile">The setup's <c>Nvram/cmos-&lt;board&gt;.bin</c>.</param>
        /// <param name="logName">The name of the run log in the temp folder.</param>
        /// <returns>The running session.</returns>
        public static PcAtSerialLoginSession StartWithCmos(string board, string args, string hardDiskName, string cmosFile, string logName)
        {
            Assert.That(File.Exists(cmosFile), Is.True, "The setup's CMOS must be at " + cmosFile);
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", hardDiskName);
            return StartWith(board, args, image, logName, false, File.ReadAllBytes(cmosFile));
        }

        /// <summary>
        /// Starts a board through the host with a floppy image in drive A:, read into memory and
        /// writable there (the file is only read), and resets it so it starts from that floppy.
        /// <see cref="SaveFloppy"/> writes what the guest left on it to a new file.
        /// </summary>
        /// <param name="board">The machine id, such as <c>pcat286</c>.</param>
        /// <param name="args">The machine options, or an empty string.</param>
        /// <param name="floppyName">The image in the PC/AT <c>Disks</c> folder.</param>
        /// <param name="logName">The name of the run log in the temp folder.</param>
        /// <returns>The running session.</returns>
        public static PcAtSerialLoginSession StartFromFloppy(string board, string args, string floppyName, string logName)
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", floppyName);
            return StartWith(board, args, image, logName, true, null);
        }

        /// <summary>
        /// Writes the floppy in drive A:, as the guest has left it, to a file.
        /// </summary>
        /// <param name="path">The file to write.</param>
        public void SaveFloppy(string path)
        {
            PcAtMachineBase machine = _machine;
            byte[] data = Array.Empty<byte>();
            _host.Engine.Invoke(() =>
            {
                // "pcat-fdc" is the controller id the PC/AT registers its floppy drives under
                // with the machine's storage manager (PcAtMachineBase.FdcControllerId).
                long size = machine.StorageManager!.GetDeviceSize("pcat-fdc", 0);
                data = machine.StorageManager.ReadBlock("pcat-fdc", 0, 0, (int)size);
            });
            Assert.That(data.Length, Is.GreaterThan(0), "drive A: must hold a floppy");
            File.WriteAllBytes(path, data);
            _log.Append("---- saved the floppy to ").Append(path).Append('\n');
        }

        private static PcAtSerialLoginSession StartWith(string board, string args, string image, string logName, bool floppy, byte[]? cmos)
        {
            Assert.That(File.Exists(image), Is.True, "The disk image must be at " + image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-" + logName + "-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            File.SetAttributes(copy, FileAttributes.Normal);

            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            string command = args.Length == 0 ? "machine.start " + board : "machine.start " + board + " --args \"" + args + "\"";
            bool started = host.RunCommand(command);
            PcAtMachineBase? machine = host.Engine.CurrentMachine as PcAtMachineBase;
            if (!started || machine == null)
            {
                host.Shutdown();
                File.Delete(copy);
                Assert.Fail(board + " must start (" + command + ")");
            }

            PcAtSerialLoginSession session = new PcAtSerialLoginSession(host, machine!, copy, logName);
            // The IDE channel's shared bus trace (the one the bus.* commands and the bus window
            // use), keeping the newest records, so a stuck run shows the disk's last activity.
            RetroCore.Abstractions.Diagnostics.IBusTraceSource ide = machine!.IdeChannel.GetBusTrace("IDE", null);
            ide.Recorder.Mode = RetroCore.Abstractions.Diagnostics.BusTraceFullMode.KeepNewest;
            ide.SetTracing(true);
            session._ideTrace = ide;
            machine.IdeChannel.OnInterruptChange += session.OnAtaInterrupt;
            machine.Pit.OnClockOut += session.OnPitOut;
            machine.MasterPic.OnIRQ += session.OnPicIntr;
            // COM1's line, in order: each byte the guest sends and each change of its interrupt
            // output, stamped with the CPU's cycle count.
            if (machine.SerialPortCount > 0)
            {
                machine.SerialLine(0).Uart.OnTransmit += session.OnCom1Transmit;
                machine.SerialLine(0).Uart.OnInterruptChanged += session.OnCom1Interrupt;
            }
            machine.KeyboardController.OnKeyboardIrq += session.OnKbdIrq;
            OsTestReport.Current?.Option("Board", board);
            OsTestReport.Current?.Option("Options", args.Length == 0 ? "the board's default cards" : args);
            OsTestReport.Current?.Media(floppy ? "floppy in A: (read into memory from)" : "hard disk (temporary copy of)", image);
            host.Engine.FullSpeed = true;
            bool mounted = false;
            host.Engine.Invoke(() =>
            {
                if (cmos != null)
                {
                    machine!.Rtc.LoadNvramSnapshot(cmos);
                }
                mounted = floppy
                    ? machine!.MountFloppy(0, File.ReadAllBytes(copy), Path.GetFileName(image))
                    : machine!.MountHardDiskFile(0, copy);
                machine.Reset();
            });
            if (!mounted)
            {
                session.Dispose();
                Assert.Fail(floppy ? "mount the floppy in A:" : "mount the hard disk copy on IDE unit 0");
            }
            return session;
        }

        /// <summary>
        /// Gives the keys back to the PC keyboard (no terminal tab in front).
        /// </summary>
        public void ToConsole()
        {
            _host.Engine.SetInputConsole(null);
            _log.Append("---- keys go to the PC keyboard\n");
        }

        /// <summary>
        /// Brings terminal tab <paramref name="index"/> to the front: keys go to its COM port.
        /// </summary>
        /// <param name="index">0 for COM1, 1 for COM2.</param>
        public void ToTab(int index)
        {
            _host.Engine.SetInputConsole(_tabs[index].Port);
            _log.Append("---- keys go to tab ").Append(index).Append(" (").Append(_host.Terminals.Title(index)).Append(")\n");
        }

        /// <summary>
        /// Types text, one key per character, through the engine's input queue (the window's path).
        /// </summary>
        /// <param name="text">The text; <c>\r</c> is Return.</param>
        public void Type(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                while (!_host.Engine.Input.TryEnqueue(HostInputEvent.Text(text[i])))
                {
                    Thread.Sleep(5);
                }
                Thread.Sleep(30);
            }
            Thread.Sleep(300);
            _log.Append("---- typed: ").Append(text.Replace("\r", "<CR>", StringComparison.Ordinal)).Append('\n');
        }

        /// <summary>
        /// Presses the machine's reset button (the same reset the start does), on the engine
        /// thread. The disk copy stays mounted; whatever the OS has not yet written to it is lost,
        /// as on the real machine.
        /// </summary>
        public void Reset()
        {
            PcAtMachineBase machine = _machine;
            _host.Engine.Invoke(() => machine.Reset());
            _log.Append("---- pressed reset\n");
        }

        /// <summary>
        /// Presses a key with Ctrl held, on the PC keyboard.
        /// </summary>
        /// <param name="key">The key, such as <see cref="HostKey.D"/>.</param>
        public void CtrlChord(HostKey key)
        {
            Enqueue(HostInputEvent.KeyDown(HostKey.LeftCtrl));
            Thread.Sleep(60);
            Enqueue(HostInputEvent.KeyDown(key));
            Thread.Sleep(60);
            Enqueue(HostInputEvent.KeyUp(key));
            Thread.Sleep(60);
            Enqueue(HostInputEvent.KeyUp(HostKey.LeftCtrl));
            Thread.Sleep(300);
            _log.Append("---- pressed Ctrl+").Append(key).Append('\n');
        }

        /// <summary>
        /// Waits for text on the VGA console and returns the screen.
        /// </summary>
        public string WaitConsole(string text, int seconds)
        {
            return WaitConsoleAny(new[] { text }, seconds);
        }

        /// <summary>
        /// Waits for any of the texts on the bottom two written lines of the VGA console (where a
        /// prompt is, the rule the PC/AT Xenix tests use) and returns the screen.
        /// </summary>
        public string WaitConsoleAny(string[] texts, int seconds)
        {
            Stopwatch clock = Stopwatch.StartNew();
            string screen = string.Empty;
            string previous = string.Empty;
            int sameLooks = 0;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                _host.Engine.TryInvoke(() => { screen = TextPage(); }, 2000);
                // A person answers a prompt once the screen has stopped changing: twenty looks in
                // a row (five seconds) with the same screen. Measured 2026-11-21: "root" typed one
                // second after SCO Xenix's getty wrote "xenix386!login:" reached the guest (each
                // scan code taken from port 60h) but was never echoed or answered; typed after
                // five seconds it was. The top line is left out: QNX 2's clock task writes the time
                // there every second (measured 2026-11-22 on the fully installed disk, whose
                // start-up file starts the clock), and the rest of the screen still holds.
                sameLooks = string.Equals(BelowTopLine(screen), BelowTopLine(previous), StringComparison.Ordinal) ? sameLooks + 1 : 0;
                previous = screen;
                for (int i = 0; i < texts.Length && sameLooks >= 20; i++)
                {
                    if (BottomLines(screen).Contains(texts[i], StringComparison.Ordinal))
                    {
                        _log.Append("---- console has \"").Append(texts[i]).Append("\":\n").Append(screen);
                        OsTestReport.Current?.Step("wait on the console", "\"" + texts[i] + "\" after " + (int)clock.Elapsed.TotalSeconds + " s", null);
                        return screen;
                    }
                }
                Thread.Sleep(250);
            }
            _log.Append("---- console never had \"").Append(string.Join("\" / \"", texts)).Append("\":\n").Append(screen);
            SampleCpu();
            PictureConsole("console when the wait ran out");
            Assert.Fail("the console did not show \"" + string.Join("\" or \"", texts) + "\" in " + seconds + " s. Screen:\n" + screen);
            return screen;
        }

        /// <summary>
        /// Waits for text on terminal tab <paramref name="index"/> and returns its screen.
        /// </summary>
        public string WaitTab(int index, string text, int seconds)
        {
            Stopwatch clock = Stopwatch.StartNew();
            string screen = string.Empty;
            string previous = string.Empty;
            int sameLooks = 0;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                _host.Engine.TryInvoke(() => { screen = TabText(index); }, 2000);
                // The same rule as on the console: answer once the tab has not changed for five
                // seconds. Measured 2026-11-21: "root" typed on the COM1 tab as soon as SCO Xenix's
                // getty showed "xenix386!login:" was dropped.
                sameLooks = string.Equals(screen, previous, StringComparison.Ordinal) ? sameLooks + 1 : 0;
                previous = screen;
                if (sameLooks >= 20 && screen.Contains(text, StringComparison.Ordinal))
                {
                    _log.Append("---- tab ").Append(index).Append(" has \"").Append(text).Append("\":\n").Append(screen);
                    OsTestReport.Current?.Step("wait on tab " + _host.Terminals.Title(index), "\"" + text + "\" after " + (int)clock.Elapsed.TotalSeconds + " s", null);
                    return screen;
                }
                Thread.Sleep(250);
            }
            _log.Append("---- tab ").Append(index).Append(" never had \"").Append(text).Append("\":\n").Append(screen);
            SampleCpu();
            OsTestReport.Current?.ScreenText("tab " + _host.Terminals.Title(index) + " when the wait ran out", screen);
            Assert.Fail("terminal tab " + index + " (" + _host.Terminals.Title(index) + ") did not show \"" + text + "\" in " + seconds + " s. Tab:\n" + screen);
            return screen;
        }

        /// <summary>
        /// Waits until terminal tab <paramref name="index"/> has not changed for five seconds, or
        /// at most <paramref name="seconds"/>, as a person watching a line that is still busy.
        /// </summary>
        /// <returns>The tab's screen.</returns>
        public string WaitTabQuiet(int index, int seconds)
        {
            Stopwatch clock = Stopwatch.StartNew();
            string screen = string.Empty;
            string previous = string.Empty;
            int sameLooks = 0;
            while (clock.Elapsed.TotalSeconds < seconds && sameLooks < 20)
            {
                _host.Engine.TryInvoke(() => { screen = TabText(index); }, 2000);
                sameLooks = string.Equals(screen, previous, StringComparison.Ordinal) ? sameLooks + 1 : 0;
                previous = screen;
                Thread.Sleep(250);
            }
            _log.Append("---- tab ").Append(index).Append(sameLooks >= 20 ? " quiet" : " still changing").Append(" after ")
                .Append((int)clock.Elapsed.TotalSeconds).Append(" s:\n").Append(screen);
            return screen;
        }

        /// <summary>
        /// Gets the text now on terminal tab <paramref name="index"/>.
        /// </summary>
        public string TabNow(int index)
        {
            string screen = string.Empty;
            _host.Engine.TryInvoke(() => { screen = TabText(index); }, 2000);
            return screen;
        }

        /// <summary>
        /// Saves a picture of terminal tab <paramref name="index"/> into the report.
        /// </summary>
        public void PictureTab(int index, string name)
        {
            OsTestReport? report = OsTestReport.Current;
            if (report == null)
            {
                return;
            }
            TerminalDisplay display = _host.Terminals.Display(index);
            string? path = null;
            _host.Engine.TryInvoke(() => { path = report.SaveScreen(display, name); }, 5000);
            if (path != null)
            {
                report.Picture(path, name);
            }
            report.ScreenText(name, TabNow(index));
        }

        /// <summary>
        /// Saves a picture of the VGA console into the report.
        /// </summary>
        public void PictureConsole(string name)
        {
            OsTestReport? report = OsTestReport.Current;
            if (report == null)
            {
                return;
            }
            string? path = null;
            string screen = string.Empty;
            _host.Engine.TryInvoke(() =>
            {
                path = report.SaveScreen(((RetroCore.Machines.Base.IGraphicsMachine)_machine).Display, name);
                screen = TextPage();
            }, 5000);
            if (path != null)
            {
                report.Picture(path, name);
            }
            report.ScreenText(name, screen);
        }

        /// <summary>
        /// Records a measured result in the report.
        /// </summary>
        public void Measure(string what, string expected, string actual, bool passed)
        {
            OsTestReport.Current?.Measure(what, expected, actual, passed);
        }

        /// <summary>
        /// Lets go of the disk, stops the host, writes the run log and deletes the disk copy.
        /// </summary>
        public void Dispose()
        {
            Stop();
            try { File.Delete(_copy); } catch (IOException) { }
        }

        /// <summary>
        /// Lets go of the disk and stops the host, keeping the disk copy (for a test that saves it).
        /// </summary>
        public void Stop()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            // The COM1 event log goes into every run's log, passed or failed, so a good run and a
            // bad one can be compared.
            string com1 = string.Empty;
            _host.Engine.TryInvoke(() => { com1 = _com1Events.ToString(); }, 2000);
            _log.Append("---- COM1 events at the end:\n").Append(com1);
            try { File.WriteAllText(_logFile, _log.ToString()); } catch (IOException) { }
            TestContext.Progress.WriteLine("log: " + _logFile);
            OsTestReport.Current?.Log(_logFile, "everything the test typed and saw, in order");
            // Let go of the disk copy before deleting it: measured 2026-11-06, a delete with the
            // disk still mounted failed and left the copy in the temp folder.
            PcAtMachineBase machine = _machine;
            _host.Engine.TryInvoke(() => machine.UnmountHardDisk(0), 5000);
            _host.Shutdown();
        }

        // ── Private methods ──

        // When a wait runs out: where the CPU is, whether it counts cycles, and which interrupt
        // lines the two PICs mask (IMR read at 21h and A1h), eight samples a quarter second apart,
        // so a stuck guest can be told from a slow one and its loop found.
        private void OnAtaInterrupt(bool asserted)
        {
            if (asserted)
            {
                _ataInterrupts++;
            }
        }

        // Timer channel 0's OUT rising (the IRQ0 request) and the master PIC's INTR to the CPU
        // rising: counted where they happen, not sampled.
        private void OnPitOut(byte counterId, bool state)
        {
            if (counterId == 0 && state)
            {
                _pitOut0Rises++;
                WatchCom1();
            }
        }

        // COM1's DTR/RTS (MCR), interrupt enables (IER) and speed (divisor), checked at each
        // timer tick (20 ms of guest time); a change goes into the COM1 event log.
        private void WatchCom1()
        {
            // global:: because this file is inside the namespace RetroCore.Desktop, where a
            // bare "RetroCore." is read as that namespace and not as the chip package's root.
            global::RetroCore.Chips.NationalSemi.Ns16550 uart = _machine.SerialLine(0).Uart;
            int state = (uart.PeekByte(uart.StartAddress + 4) << 24) | (uart.PeekByte(uart.StartAddress + 1) << 16) | uart.Divisor;
            if (state != _com1State)
            {
                _com1State = state;
                Com1Event("IER=" + uart.PeekByte(uart.StartAddress + 1).ToString("X2") + " divisor=" + uart.Divisor);
            }
        }

        // Each byte the keyboard controller hands the guest: port 60h read without side effect
        // when its IRQ1 line rises (a byte is in its output buffer).
        private void OnKbdIrq(bool asserted)
        {
            if (asserted)
            {
                if (_kbdBytes.Length > 600)
                {
                    _kbdBytes.Remove(0, 300);
                }
                _kbdBytes.Append(' ').Append(_machine.KeyboardController.PeekPort(0x60).ToString("X2"));
            }
        }

        private void OnPicIntr(bool asserted)
        {
            if (asserted)
            {
                _picIntrRises++;
            }
        }

        private void OnCom1Transmit(byte value)
        {
            Com1Event("TX " + value.ToString("X2"));
        }

        private void OnCom1Interrupt(bool asserted)
        {
            Com1Event(asserted ? "INT on" : "INT off");
        }

        private void Com1Event(string what)
        {
            if (_com1Events.Length > 20000)
            {
                _com1Events.Remove(0, 10000);
            }
            _com1Events.Append(_machine.Cpu!.TotalCycles).Append(' ').Append(what).Append(" MCR=")
                .Append(_machine.SerialLine(0).Uart.PeekByte(_machine.SerialLine(0).Uart.StartAddress + 4).ToString("X2")).Append(Environment.NewLine);
        }

        private void SampleCpu()
        {
            string com1 = string.Empty;
            _host.Engine.TryInvoke(() => { com1 = _com1Events.ToString(); }, 2000);
            _log.Append("---- COM1 events:\n").Append(com1);
            PcAtMachineBase machine = _machine;
            string uarts = string.Empty;
            _host.Engine.TryInvoke(() =>
            {
                // Each serial port's UART registers 1 to 7 (IER, IIR, LCR, MCR, LSR, MSR, SCR),
                // read with the chip's side-effect-free peek.
                StringBuilder text = new StringBuilder();
                for (int port = 0; port < machine.SerialPortCount; port++)
                {
                    global::RetroCore.Chips.NationalSemi.Ns16550 uart = machine.SerialLine(port).Uart;   // global:: as in WatchCom1
                    text.Append("---- COM").Append(port + 1).Append(" IER..SCR:");
                    for (uint r = 1; r < 8; r++)
                    {
                        text.Append(' ').Append(uart.PeekByte(uart.StartAddress + r).ToString("X2"));
                    }
                    text.Append('\n');
                }
                uarts = text.ToString();
            }, 2000);
            _log.Append(uarts);
            string ata = string.Empty;
            _host.Engine.TryInvoke(() =>
            {
                StringBuilder text = new StringBuilder();
                text.Append("---- IDE: interrupts raised=").Append(_ataInterrupts).Append(" line now=").Append(machine.IdeChannel.Interrupt)
                    .Append(" status=").Append(machine.IdeChannel.PeekRegister(RetroCore.Buses.ATA.AtaRegister.Status).ToString("X2")).Append('\n');
                RetroCore.Abstractions.Diagnostics.IBusTraceSource? trace = _ideTrace;
                if (trace != null)
                {
                    int count = trace.Recorder.Count;
                    text.Append("---- IDE trace: ").Append(trace.Recorder.Offered).Append(" records offered, last ").Append(count < 60 ? count : 60).Append(":\n");
                    for (int k = count < 60 ? 0 : count - 60; k < count; k++)
                    {
                        text.Append("  ").Append(trace.DescribeRecord(trace.Recorder.Get(k))).Append('\n');
                    }
                }
                ata = text.ToString();
            }, 2000);
            _log.Append(ata);
            int out0Before = 0;
            int intrBefore = 0;
            _host.Engine.TryInvoke(() => { out0Before = _pitOut0Rises; intrBefore = _picIntrRises; }, 2000);
            Thread.Sleep(2000);
            string rates = string.Empty;
            _host.Engine.TryInvoke(() =>
            {
                rates = "---- in 2 s wall time: PIT OUT0 rose " + (_pitOut0Rises - out0Before) + " times, PIC INTR rose " + (_picIntrRises - intrBefore)
                    + " times (whole run: " + _pitOut0Rises + " / " + _picIntrRises + ")\n";
            }, 2000);
            _log.Append(rates);
            _host.Engine.TryInvoke(() =>
            {
                rates = "---- keyboard bytes (port 60h at each IRQ1 rise), last 200:" + _kbdBytes
                + "\n---- keyboard controller now: status " + _machine.KeyboardController.PeekPort(0x64).ToString("X2")
                + " output buffer " + _machine.KeyboardController.PeekPort(0x60).ToString("X2") + "\n";
            }, 2000);
            _log.Append(rates);
            for (int i = 0; i < 8; i++)
            {
                string line = string.Empty;
                _host.Engine.TryInvoke(() =>
                {
                    RetroCore.CPU.Intelx86.Cpu8086 cpu = (RetroCore.CPU.Intelx86.Cpu8086)machine.Cpu!;
                    line = "CS:EIP=" + cpu.Registers.CS.ToString("X4") + ":" + cpu.Registers.EIP.ToString("X8")
                        + " EFLAGS=" + cpu.Registers.EFLAGS.ToString("X8")
                        + " cycles=" + cpu.TotalCycles
                        + " IMR master=" + machine.MasterPic.ReadPort(0x21).ToString("X2")
                        + " slave=" + machine.SlavePic.ReadPort(0xA1).ToString("X2")
                        + " halted=" + cpu.Registers.State.Halted
                        + " PIT0 count=" + machine.Pit.GetCounterValue(0) + " mode=" + machine.Pit.GetCounterModeNumber(0)
                        + " reload=" + machine.Pit.GetCounterReload(0) + " untilWork=" + machine.Pit.ClocksUntilWork()
                        + " CR0=" + cpu.Registers.CR0.ToString("X8")
                        + " CSbase=" + cpu.Registers.State.CsBase.ToString("X8")
                        + " run=" + machine.RunState;
                    if ((cpu.Registers.CR0 & 0x80000000u) == 0)
                    {
                        uint at = cpu.Registers.State.CsBase + cpu.Registers.EIP - 8;
                        StringBuilder bytes = new StringBuilder(" bytes from EIP-8:");
                        for (uint b = 0; b < 24; b++)
                        {
                            bytes.Append(' ').Append(machine.Bus.ReadMemory(at + b).ToString("X2"));
                        }
                        line += bytes.ToString();
                    }
                }, 2000);
                _log.Append("---- cpu sample ").Append(i).Append(": ").Append(line).Append('\n');
                Thread.Sleep(250);
            }
        }

        private void Enqueue(HostInputEvent e)
        {
            while (!_host.Engine.Input.TryEnqueue(e))
            {
                Thread.Sleep(5);
            }
        }

        // The tab's terminal screen, one line per row, trailing blanks removed.
        private string TabText(int index)
        {
            RetroCore.Chips.Terminal.Terminals.TerminalAnsi terminal = _host.Terminals.Display(index).Terminal;
            StringBuilder text = new StringBuilder();
            for (int y = 0; y < terminal.ScreenHeight; y++)
            {
                text.Append(terminal.GetViewLine(y).TrimEnd()).Append('\n');
            }
            return text.ToString();
        }

        // The screen without its first line (the text page's lines end in '\n').
        private static string BelowTopLine(string screen)
        {
            int end = screen.IndexOf('\n');
            return end < 0 ? string.Empty : screen.Substring(end + 1);
        }

        // The last two lines with text on them, the prompt line keeping one trailing blank so
        // "# " matches the root prompt and not a "#" inside other text.
        private static string BottomLines(string screen)
        {
            string[] lines = screen.Split('\n');
            StringBuilder bottom = new StringBuilder();
            int found = 0;
            for (int i = lines.Length - 1; i >= 0 && found < 2; i--)
            {
                string line = lines[i].TrimEnd();
                if (line.Length == 0)
                {
                    continue;
                }
                string kept = found == 0 && lines[i].Length > line.Length ? line + " " : line;
                bottom.Insert(0, kept + "\n");
                found++;
            }
            return bottom.ToString();
        }

        // The 80x25 text screen as the card shows it: from the CRTC start address, so a console
        // that scrolls by moving the start address (SCO Xenix does) is read where its text is.
        // Measured 2026-11-21: reading B8000h from its first byte showed Xenix "stuck" at the
        // kernel banner while its next lines were already on the screen further on.
        private string TextPage()
        {
            StringBuilder text = new StringBuilder(25 * 81);
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte c = _machine.Video.PeekTextCharacter(row, col);
                    text.Append(c >= 0x20 && c < 0x7F ? (char)c : ' ');
                }
                text.Append('\n');
            }
            return text.ToString();
        }
    }
}
