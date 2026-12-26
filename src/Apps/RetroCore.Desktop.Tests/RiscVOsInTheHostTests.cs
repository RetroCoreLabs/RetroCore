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
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Hosting;
using RetroCore.Machines.RiscV;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Each RISC-V operating system through the RetroCore app: the host starts the machine, the
    /// picture the app draws shows the console, and a login or a command typed the way the
    /// display control types it gets its answer on that picture.
    /// </summary>
    /// <remarks>
    /// The picture is the host's published frame, which is what the window draws. Every check
    /// saves it as a PNG in the test's work folder (<c>machine-id-step.png</c>) and fails when it
    /// is one colour, so a black window fails. A picture that passes is also written to the
    /// machine package's <c>screenshots</c> folder, which the package README shows, so each run
    /// keeps those pictures current. Keys go in as <see cref="HostInputEvent.Text"/>
    /// and Enter as a key press, which the engine sends to the serial console as CR, as when a
    /// person types in the window. The boot gates in the machine package check the same systems
    /// through the serial port alone; these check that a person in the app sees and reaches them.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    [Explicit("Boots each RISC-V operating system through the Avalonia host: minutes for xv6, NuttX and FreeRTOS, an hour or more for Linux and Debian. Run by name: dotnet test --filter FullyQualifiedName~RiscVOsInTheHostTests")]
    public class RiscVOsInTheHostTests
    {
        // The package whose screenshots folder gets the pictures.
        private const string MachinePackage = "RetroCore.Machines.RiscV";

        // The root password the Debian test gives the machine through its root-password option.
        private const string RootPassword = "retrocore";

        [Test]
        public void Xv6_ShowsItsShell_AndAnswersLs()
        {
            using Session s = Session.Start("riscv64-xv6", null);
            s.WaitFor("init: starting sh\n$ ", TimeSpan.FromMinutes(20));
            s.CheckScreen("1-shell");
            s.TypeLine("ls");
            s.WaitFor("README", TimeSpan.FromMinutes(5));
            s.WaitFor("$ ", TimeSpan.FromMinutes(5));
            s.CheckScreenChanged("2-ls");
        }

        [Test]
        public void NuttX_ShowsNsh_AndAnswersUname()
        {
            using Session s = Session.Start("riscv64-nuttx", null);
            s.WaitFor("nsh> ", TimeSpan.FromMinutes(10));
            s.CheckScreen("1-nsh");
            s.TypeLine("uname -a");
            s.WaitFor(" risc-v rv-virt\r\n", TimeSpan.FromMinutes(5));
            s.CheckScreenChanged("2-uname");
        }

        [Test]
        public void FreeRtos_ShowsItsOutput()
        {
            using Session s = Session.Start("riscv32-rtos", null);
            s.WaitFor("Hello FreeRTOS!\n", TimeSpan.FromMinutes(10));
            s.WaitFor("Rx: ", TimeSpan.FromMinutes(5));
            s.CheckScreen("1-output");
        }

        [Test]
        public void Linux_LogsRootIn_AndAnswersUname()
        {
            using Session s = Session.Start("riscv64-linux", null);
            s.WaitFor("retrocore login: ", TimeSpan.FromHours(1));
            s.CheckScreen("1-login");
            s.TypeLine("root");
            s.WaitFor("# ", TimeSpan.FromMinutes(10));
            s.TypeLine("uname -m");
            s.WaitFor("riscv64\r\n", TimeSpan.FromMinutes(10));
            s.WaitFor("# ", TimeSpan.FromMinutes(5));
            s.CheckScreenChanged("2-uname");
        }

        /// <summary>
        /// The quick check that a guest's virtio-gpu screen reaches the app's picture: Linux's
        /// virtio-gpu driver sets a scanout and its framebuffer console draws the kernel log on
        /// it, in the minutes Linux takes to reach its login, not the hour the XFCE desktop takes.
        /// </summary>
        [Test]
        public void LinuxScreen_DrawsTheKernelLog_OnTheVirtioGpuScreen()
        {
            using Session s = Session.Start("riscv64-linux-screen", null);
            s.WaitFor("retrocore login: ", TimeSpan.FromHours(1));
            s.CheckScanoutSet();
            s.CheckScreen("1-kernel-log");
        }

        [Test]
        public void Debian_LogsRootIn_WithTheRootPasswordOption_AndAnswersUname()
        {
            Dictionary<string, string> saved = new Dictionary<string, string>
            {
                { RiscV64DebianMachine.RootPasswordOption, RootPassword },
            };
            using Session s = Session.Start("riscv64-debian", saved);
            s.WaitFor("localhost login: ", TimeSpan.FromHours(4));
            s.CheckScreen("1-login");
            s.TypeLine("root");
            s.WaitFor("Password: ", TimeSpan.FromMinutes(20));
            s.TypeLine(RootPassword);
            s.WaitFor("root@localhost:~# ", TimeSpan.FromMinutes(30));
            s.TypeLine("uname -m");
            s.WaitFor("riscv64\r\n", TimeSpan.FromMinutes(20));
            s.WaitFor("root@localhost:~# ", TimeSpan.FromMinutes(10));
            s.CheckScreenChanged("2-uname");
        }

        /// <summary>
        /// One machine started through the host, with its console text and the last frame the
        /// host published.
        /// </summary>
        private sealed class Session : IDisposable
        {
            private readonly RetroCoreHost _host;
            private readonly string _id;
            private readonly StringBuilder _text = new StringBuilder();
            private readonly object _gate = new object();
            private uint[]? _frame;
            private int _width;
            private int _height;
            private uint[]? _checked;
            private int _searchFrom;

            private Session(RetroCoreHost host, string id)
            {
                _host = host;
                _id = id;
            }

            // Attaches the machine stopped, applies the saved options as the app does, listens to
            // its primary console, then runs it: a fast guest prints before a listener added to a
            // running machine would hear it.
            public static Session Start(string id, Dictionary<string, string>? saved)
            {
                // No MCP listener, no background services: a test must not bind a port.
                RetroCoreHost.SuppressBackgroundServices = true;
                RetroCoreHost host = new RetroCoreHost();
                Session s = new Session(host, id);
                try
                {
                    host.RunCommand("machine.create " + id);
                    Assert.That(host.Session.CurrentEntry?.Id, Is.EqualTo(id), id + " did not attach");
                    if (saved != null)
                    {
                        Type machineType = host.Engine.CurrentMachine!.GetType();
                        string[] args = MachineOptionParser.BuildArgs(machineType, saved, out IReadOnlyList<string> errors);
                        Assert.That(errors, Is.Empty);
                        Assert.That(host.ConfigureCurrentMachine(args), Is.True);
                    }
                    host.Engine.Invoke(() =>
                    {
                        IMachineConsole console = ((IConsoleHost)host.Engine.CurrentMachine!).PrimaryConsole;
                        console.OnByteOutput += s.OnByte;
                    });
                    host.RunCommand("machine.start");
                }
                catch
                {
                    host.Shutdown();
                    throw;
                }
                return s;
            }

            public void Dispose()
            {
                lock (_gate)
                {
                    File.WriteAllText(Path.Combine(TestContext.CurrentContext.WorkDirectory, _id + "-console.txt"), _text.ToString());
                }
                _host.Shutdown();
            }

            // Waits until the console has printed the text after the last match, keeping the
            // newest frame the host published.
            public void WaitFor(string expected, TimeSpan limit)
            {
                Stopwatch clock = Stopwatch.StartNew();
                while (clock.Elapsed < limit)
                {
                    Assert.That(_host.Engine.HasNotice, Is.False, _id + ": " + _host.Engine.NoticeText);
                    Pump();
                    lock (_gate)
                    {
                        int at = _text.ToString().IndexOf(expected, _searchFrom, StringComparison.Ordinal);
                        if (at >= 0)
                        {
                            _searchFrom = at + expected.Length;
                            return;
                        }
                    }
                    Thread.Sleep(20);
                }
                string tail;
                lock (_gate)
                {
                    string all = _text.ToString();
                    tail = all.Length <= 3000 ? all : all.Substring(all.Length - 3000);
                }
                SaveFrame("timeout");
                Assert.Fail(_id + ": \"" + Escape(expected) + "\" not seen in " + limit + ". Console so far (end):\n" + tail);
            }

            // Types a line as a person does in the window: the characters, then Enter.
            public void TypeLine(string line)
            {
                for (int i = 0; i < line.Length; i++)
                {
                    Assert.That(_host.Engine.Input.TryEnqueue(HostInputEvent.Text(line[i])), Is.True);
                }
                Assert.That(_host.Engine.Input.TryEnqueue(HostInputEvent.KeyDown(HostKey.Enter)), Is.True);
                Assert.That(_host.Engine.Input.TryEnqueue(HostInputEvent.KeyUp(HostKey.Enter)), Is.True);
            }

            // Saves the newest picture and fails when it is one colour or has almost nothing on it.
            public void CheckScreen(string step)
            {
                uint[] frame = SettledFrame();
                string path = SaveFrame(step);
                int background = CountOf(frame, frame[0]);
                int drawn = frame.Length - background;
                TestContext.Out.WriteLine(_id + " " + step + ": " + _width + "x" + _height + ", " + drawn + " pixels differ from the background, saved to " + path);
                Assert.That(drawn, Is.GreaterThanOrEqualTo(500), _id + " " + step + ": the app's picture is blank (" + drawn + " pixels drawn); see " + path);
                _checked = (uint[])frame.Clone();
                // Only a picture that passed reaches the README.
                ScreenPng.WriteToMachineScreenshots(MachinePackage, _id + "-" + step + ".png", frame, _width, _height);
            }

            // Fails unless the guest has given the virtio-gpu display a scanout: before that the
            // picture is the device's own blank frame, not anything the guest drew.
            public void CheckScanoutSet()
            {
                uint scanout = 0;
                _host.Engine.Invoke(() => scanout = ((RiscVVirt)_host.Engine.CurrentMachine!).Gpu!.ScanoutResource);
                Assert.That(scanout, Is.Not.EqualTo(0u), _id + ": the guest set no virtio-gpu scanout");
            }

            // As CheckScreen, and the picture must differ from the one checked before: the answer
            // reached the screen.
            public void CheckScreenChanged(string step)
            {
                uint[]? before = _checked;
                CheckScreen(step);
                Assert.That(before, Is.Not.Null);
                int differ = 0;
                int n = Math.Min(before!.Length, _checked!.Length);
                for (int i = 0; i < n; i++)
                {
                    if (before[i] != _checked[i]) differ++;
                }
                Assert.That(differ, Is.GreaterThan(0), _id + " " + step + ": the picture did not change after typing");
            }

            private void OnByte(byte b)
            {
                lock (_gate)
                {
                    _text.Append((char)b);
                }
            }

            // Keeps the newest frame; the buffer is copied because the host reuses it.
            private void Pump()
            {
                while (_host.Engine.Frames.TryConsume(out uint[]? buffer, out int w, out int h))
                {
                    if (buffer == null) continue;
                    int pixels = Math.Min(w * h, buffer.Length);
                    if (_frame == null || _frame.Length != pixels) _frame = new uint[pixels];
                    Array.Copy(buffer, _frame, pixels);
                    _width = w;
                    _height = h;
                }
            }

            // The newest frame after the screen has had a second to draw what was printed.
            private uint[] SettledFrame()
            {
                Stopwatch clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 1000 || _frame == null)
                {
                    Pump();
                    Thread.Sleep(20);
                    Assert.That(clock.ElapsedMilliseconds, Is.LessThan(30000), _id + ": the host published no frame");
                }
                return _frame;
            }

            private string SaveFrame(string step)
            {
                string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, _id + "-" + step + ".png");
                if (_frame != null) ScreenPng.Write(path, _frame, _width, _height);
                return path;
            }

            private static int CountOf(uint[] frame, uint value)
            {
                int count = 0;
                for (int i = 0; i < frame.Length; i++)
                {
                    if (frame[i] == value) count++;
                }
                return count;
            }

            private static string Escape(string s)
            {
                return s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\u001b", "\\e");
            }
        }
    }
}
