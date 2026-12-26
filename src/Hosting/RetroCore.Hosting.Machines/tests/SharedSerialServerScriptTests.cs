//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base.Console;
using RetroCore.Transports.Tcp;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The shared serial server's settings as <c>console.mux</c> lines of a machine's startup
    /// script (<see cref="SharedSerialServerScript"/>): read, checked, and written back in place
    /// of the old lines with every other line kept; and <c>console.mux.save</c>, which writes the
    /// running settings through the same code. Added 2026-11-18.
    /// </summary>
    /// <remarks>
    /// The save tests give RetroCorePaths a temporary folder for their duration
    /// (<c>RetroCorePaths.UseFoldersUntilDisposed</c>), so no test writes into the user's own
    /// machine folders.
    /// </remarks>
    [TestFixture]
    public sealed class SharedSerialServerScriptTests
    {
        // The folders in use before this test gave its own (RetroCorePaths.UseFoldersUntilDisposed).
        private RetroCorePaths.FoldersScope? _savedRoot;
        private string _root = string.Empty;

        [SetUp]
        public void PointTheRootAtATempFolder()
        {
            _root = Path.Combine(Path.GetTempPath(), "retrocore-muxscript-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _savedRoot = RetroCorePaths.UseFoldersUntilDisposed(_root, _root);
        }

        [TearDown]
        public void RestoreTheRoot()
        {
            _savedRoot?.Dispose();
            _savedRoot = null;
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }

        /// <summary>
        /// Every setting goes into lines the console commands read, in the order they need
        /// (settings before the lines that start the servers), and reads back the same.
        /// </summary>
        [Test]
        public void Lines_AreTheConsoleCommands_InTheOrderTheyNeed_AndReadBackTheSame()
        {
            SharedSerialServerScript s = new SharedSerialServerScript
            {
                TelnetOn = true,
                TelnetPort = 2400,
                TelnetAnyAddress = true,
                SshOn = true,
                SshPort = 2422,
                MenuKey = 0x02,
                Banner = "Lab serial lines",
                SshUser = "lab",
                SshPassword = "s3cret word",
                SshKeyFile = "keys/authorized_keys",
            };
            Assert.That(s.Problem(), Is.Null);
            List<string> lines = s.Lines();
            Assert.That(lines, Is.EqualTo(new[]
            {
                "console.mux.key ctrl-B",
                "console.mux.banner Lab serial lines",
                "console.mux.ssh.user lab",
                "console.mux.ssh.password s3cret word",
                "console.mux.ssh.keys keys/authorized_keys",
                "console.mux 2400 telnet all",
                "console.mux 2422 ssh",
            }));

            SharedSerialServerScript back = SharedSerialServerScript.Read(string.Join("\n", lines));
            Assert.That(back.TelnetOn && back.TelnetAnyAddress && back.SshOn, Is.True);
            Assert.That(back.TelnetPort, Is.EqualTo(2400));
            Assert.That(back.SshPort, Is.EqualTo(2422));
            Assert.That(back.MenuKey, Is.EqualTo((byte)0x02));
            Assert.That(back.Banner, Is.EqualTo("Lab serial lines"));
            Assert.That(back.SshUser, Is.EqualTo("lab"));
            Assert.That(back.SshPassword, Is.EqualTo("s3cret word"));
            Assert.That(back.SshKeyFile, Is.EqualTo("keys/authorized_keys"));

            // Defaults write no line: nothing on, default key, default top line.
            Assert.That(new SharedSerialServerScript { Banner = SharedSerialServerOptions.DefaultBanner }.Lines(), Is.Empty);
            Assert.That(new SharedSerialServerScript { TelnetOn = true }.Lines(), Is.EqualTo(new[] { "console.mux 2300 telnet local" }));
        }

        /// <summary>
        /// Writing replaces the old console.mux lines where the first of them was, keeps every
        /// other line (comments too) and the file's line breaks; a script without such lines gets
        /// them at the end under a comment; turning everything off takes them all out.
        /// </summary>
        [Test]
        public void WriteInto_ReplacesTheOldLinesInPlace_AndKeepsEverythingElse()
        {
            string old = "# my script\r\nmachine.mount floppy0 a.img\r\nconsole.mux.banner Old\r\nconsole.mux 2300\r\n# console.mux 9999 (a comment)\r\necho done\r\nconsole.mux.key ctrl-B\r\n";
            SharedSerialServerScript s = new SharedSerialServerScript { SshOn = true, SshPort = 2422, SshUser = "lab", SshPassword = "pw" };
            string written = s.WriteInto(old);
            Assert.That(written, Is.EqualTo(
                "# my script\r\nmachine.mount floppy0 a.img\r\nconsole.mux.ssh.user lab\r\nconsole.mux.ssh.password pw\r\nconsole.mux 2422 ssh\r\n# console.mux 9999 (a comment)\r\necho done\r\n"));

            string fresh = new SharedSerialServerScript { TelnetOn = true }.WriteInto("echo hi\n");
            Assert.That(fresh, Does.StartWith("echo hi\n\n# The shared serial server"));
            Assert.That(fresh, Does.EndWith("\nconsole.mux 2300 telnet local\n"));

            Assert.That(new SharedSerialServerScript().WriteInto(written), Is.EqualTo("# my script\r\nmachine.mount floppy0 a.img\r\n# console.mux 9999 (a comment)\r\necho done\r\n"),
                "everything off: no console.mux line is left");
        }

        /// <summary>
        /// Settings that would not work, or that the script line would read differently, are
        /// refused with a sentence saying why.
        /// </summary>
        [Test]
        public void Problem_RefusesWhatWouldNotWork()
        {
            Assert.That(new SharedSerialServerScript { TelnetOn = true, TelnetPort = 0 }.Problem(), Does.Contain("telnet port"));
            Assert.That(new SharedSerialServerScript { TelnetOn = true, SshOn = true, SshPort = 2300, SshUser = "a", SshPassword = "b" }.Problem(), Does.Contain("two different ports"));
            Assert.That(new SharedSerialServerScript { SshOn = true }.Problem(), Does.Contain("user name"));
            Assert.That(new SharedSerialServerScript { SshOn = true, SshUser = "lab" }.Problem(), Does.Contain("password or a key file"));
            Assert.That(new SharedSerialServerScript { SshUser = "two words" }.Problem(), Does.Contain("space"));
            Assert.That(new SharedSerialServerScript { SshPassword = "-x" }.Problem(), Does.Contain("cannot start with '-'"));
            Assert.That(new SharedSerialServerScript { SshPassword = "off" }.Problem(), Does.Contain("'off'"));
            Assert.That(new SharedSerialServerScript { Banner = "two\nlines" }.Problem(), Does.Contain("line break"));
            Assert.That(new SharedSerialServerScript { MenuKey = 0x1D }.Problem(), Does.Contain("ctrl-]"));
            Assert.That(new SharedSerialServerScript { SshOn = true, SshUser = "lab", SshKeyFile = "k" }.Problem(), Is.Null, "a key file alone is a login");
        }

        /// <summary>
        /// Save makes the script from the template when the machine has none yet, and writes
        /// nothing when the settings have a problem.
        /// </summary>
        [Test]
        public void Save_MakesTheScriptFromTheTemplate_AndRefusesAProblem()
        {
            string path = Path.Combine(_root, "Machines", "Test", "startup-test.cli");
            Assert.That(new SharedSerialServerScript { SshOn = true }.Save(path, "Test machine", out string? problem), Is.False);
            Assert.That(problem, Does.Contain("user name"));
            Assert.That(File.Exists(path), Is.False, "nothing written");

            Assert.That(new SharedSerialServerScript { TelnetOn = true, TelnetPort = 2333 }.Save(path, "Test machine", out problem), Is.True, problem);
            string text = File.ReadAllText(path);
            Assert.That(text, Does.StartWith("# Startup script for Test machine"));
            Assert.That(text, Does.Contain("console.mux 2333 telnet local"));
            Assert.That(SharedSerialServerScript.Load(path).TelnetPort, Is.EqualTo(2333));
        }

        /// <summary>
        /// console.mux.save writes the settings the console commands set into the attached
        /// machine's startup script, through the same code as the settings window.
        /// </summary>
        [Test]
        public void ConsoleMuxSave_WritesTheSettings_IntoTheMachinesStartupScript()
        {
            ConsoleAutoAttach attach = new ConsoleAutoAttach();
            ConsoleCommandModule module = new ConsoleCommandModule(attach, new NoClipboard(), new ConsoleTransportRegistry());
            Context ctx = new Context();

            module.MuxSave(ctx);
            Assert.That(ctx.Errors, Has.Count.EqualTo(1).And.Some.Contains("No machine"));

            attach.OnMachineAttached(new SerialMachine());
            module.MuxKey("ctrl-B", ctx);
            module.MuxBanner("Lab lines", ctx);
            module.MuxSshUser("lab", ctx);
            module.MuxSshPassword("pw", ctx);
            module.MuxSave(ctx);

            string path = MachineStartupScript.PathFor(typeof(SerialMachine));
            Assert.That(path, Does.StartWith(_root), "the script is in the test's own folder");
            Assert.That(File.Exists(path), Is.True, string.Join(" | ", ctx.Errors));
            SharedSerialServerScript saved = SharedSerialServerScript.Load(path);
            Assert.That(saved.MenuKey, Is.EqualTo((byte)0x02));
            Assert.That(saved.Banner, Is.EqualTo("Lab lines"));
            Assert.That(saved.SshUser, Is.EqualTo("lab"));
            Assert.That(saved.SshPassword, Is.EqualTo("pw"));
            Assert.That(saved.TelnetOn || saved.SshOn, Is.False, "no side was running, so none is started");
        }

        /// <summary>
        /// console.mux.save writes the 3270 settings the console commands set (only those that
        /// differ from their defaults) into the startup script, and they read back the same.
        /// Added 2026-12-02.
        /// </summary>
        [Test]
        public void ConsoleMuxSave_WritesThe3270Settings()
        {
            ConsoleAutoAttach attach = new ConsoleAutoAttach();
            ConsoleCommandModule module = new ConsoleCommandModule(attach, new NoClipboard(), new ConsoleTransportRegistry());
            Context ctx = new Context();
            attach.OnMachineAttached(new SerialMachine());
            module.Mux3270("off", ctx);
            module.Mux3270Wait("4000", ctx);
            module.Mux3270Assign("named", ctx);
            module.MuxSave(ctx);
            Assert.That(ctx.Errors, Is.Empty, string.Join(" | ", ctx.Errors));

            SharedSerialServerScript saved = SharedSerialServerScript.Load(MachineStartupScript.PathFor(typeof(SerialMachine)));
            Assert.That(saved.Options3270.Block3270Mode, Is.EqualTo(SharedServer3270Mode.Off));
            Assert.That(saved.Options3270.TerminalTypeWaitMilliseconds, Is.EqualTo(4000));
            Assert.That(saved.Options3270.Assign3270, Is.EqualTo(SharedServer3270Assign.NamedOnly));
            Assert.That(saved.Lines(), Is.EqualTo(new[] { "console.mux.3270 off", "console.mux.3270.wait 4000", "console.mux.3270.assign named" }));
        }

        // A machine with one serial port and no framebuffer.
        private sealed class SerialMachine : IConsoleHost
        {
            private readonly MachineConsole _console = new MachineConsole("tty0", ConsoleKind.Serial);

            public IMachineConsole PrimaryConsole => _console;

            public IReadOnlyList<IMachineConsole> Consoles => new IMachineConsole[] { _console };
        }

        private sealed class NoClipboard : IClipboardSource
        {
            public bool HasText => false;

            public string GetText() => string.Empty;

            public void SetText(string text) { }
        }

        private sealed class Context : ICommandContext, ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public event ContextChanged? HostChanged { add { } remove { } }

            public object? Host => null;

            public ICommandOutputSink Output => this;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NoServices();

            public bool IsOnMachineThread => true;

            public void InvokeOnMachineThread(MachineThreadAction action) => action();

            public void WriteText(string text) => Lines.Add(text);

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => Errors.Add(message);

            public void WriteTable(ITableModel table) { }

            public void WriteTree(ITreeModel tree) { }

            public void WriteProgress(IProgressModel progress) { }

            private sealed class NoServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }
        [Test]
        public void ListenLine_IsLeftOutForAll_WrittenOtherwise_AndReadsBack()
        {
            SharedSerialServerScript s = new SharedSerialServerScript { TelnetOn = true };
            Assert.That(string.Join("|", s.Lines()), Does.Not.Contain("console.mux.listen"));
            s.ListenAddress = "local";
            List<string> lines = s.Lines();
            Assert.That(lines, Does.Contain("console.mux.listen local"));
            Assert.That(lines.IndexOf("console.mux.listen local"), Is.LessThan(lines.Count - 1), "the listen line comes before the line that starts the server: " + string.Join(" | ", lines));
            Assert.That(SharedSerialServerScript.Read(string.Join("\n", lines)).ListenAddress, Is.EqualTo("local"));
            Assert.That(s.Problem(), Is.Null);
            s.ListenAddress = "no-such-card-xyz";
            Assert.That(s.Problem(), Does.Contain("no-such-card-xyz"));
        }
    }
}
