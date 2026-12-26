//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Common.Memory;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The memory limit as both hosts use it, through the shared bootstrap: the warning, the pause
    /// of the running machine, carrying on, and the <c>memory.limit</c> command. The memory in use
    /// is a number the test sets.
    /// </summary>
    [TestFixture]
    public sealed class MemoryLimitGuardTests
    {
        private const long Mb = 1024 * 1024;
        private long _used;
        private FakeRunControl _run = null!;
        private TestSink _sink = null!;
        private MachineSession _session = null!;
        private CliBootstrapResult _boot = null!;
        private MemoryLimitGuard _guard = null!;

        [SetUp]
        public void MakeHost()
        {
            _used = 100 * Mb;
            _run = new FakeRunControl();
            _sink = new TestSink();
            _session = new MachineSession(factory: _ => new object());
            _boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = _sink,
                Prompter = new TestPrompter(),
                Session = _session,
                ExtraServices = new object[] { _run, new MemoryLimitMonitor(() => _used) },
            });
            _guard = _boot.Services.Get<MemoryLimitGuard>()!;
            _session.Attach(new MachineCatalogueEntry
            {
                Id = "fake",
                DisplayName = "Fake machine",
                AssemblyPath = "fake.dll",
                MachineTypeFullName = "Fake.Machine",
            });
            _run.SetAutoRun(true);
        }

        [TearDown]
        public void DropHost()
        {
            _guard.Monitor.Dispose();
        }

        [Test]
        public void At75Percent_ThereIsAWarningAndTheMachineRunsOn()
        {
            At(3072);

            Assert.That(_run.IsAutoRunning, Is.True);
            Assert.That(_sink.Errors.Count, Is.EqualTo(1));
            Assert.That(_sink.Errors[0], Does.Contain("3072 MB").And.Contain("4096 MB").And.Contain("75 %"));
        }

        [Test]
        public void AtTheLimit_TheMachineIsPausedWithAMessage()
        {
            At(4100);

            Assert.That(_run.IsAutoRunning, Is.False);
            Assert.That(_session.IsAttached, Is.True, "the machine stays, nothing is lost");
            Assert.That(_sink.Errors[0], Does.Contain("4100 MB").And.Contain("4096 MB").And.Contain("machine.run"));
            Assert.That(_guard.PausedMessage, Is.Not.Empty);
        }

        [Test]
        public void NothingHappensUntilTheHostDelivers()
        {
            int due = 0;
            _guard.OnDue += () => due++;
            _used = 4100 * Mb;
            _guard.Monitor.Check();

            Assert.That(due, Is.EqualTo(1));
            Assert.That(_run.IsAutoRunning, Is.True, "paused only on the host's own thread");
            Assert.That(_guard.DeliverIfDue(), Is.Not.Null);
            Assert.That(_run.IsAutoRunning, Is.False);
            Assert.That(_guard.DeliverIfDue(), Is.Null, "once only");
        }

        [Test]
        public void CarryingOn_IsNotPausedAgainAtOnce()
        {
            At(4100);
            _run.SetAutoRun(true);
            At(4100);
            At(5000);
            Assert.That(_run.IsAutoRunning, Is.True);
            Assert.That(_guard.PausedMessage, Is.Empty);

            At(5130);
            Assert.That(_run.IsAutoRunning, Is.False, "1 GB more than when the user carried on");
        }

        [Test]
        public void NoMachineRunning_IsSaidAndNothingIsPaused()
        {
            _run.SetAutoRun(false);
            At(4100);

            Assert.That(_sink.Errors[0], Does.Contain("No machine is running"));
            Assert.That(_guard.PausedMessage, Is.Empty);
        }

        [Test]
        public void TheHostsOwnPause_IsUsedWhenItHasOne()
        {
            IReadOnlyList<string>? shown = null;
            string? title = null;
            _guard.Pause = (t, lines) =>
            {
                title = t;
                shown = lines;
                _run.SetAutoRun(false);
            };
            At(4100);

            Assert.That(title, Is.EqualTo(MemoryLimitGuard.PauseTitle));
            Assert.That(string.Join("\n", shown!), Does.Contain("4100 MB").And.Contain("Continue"));
        }

        [Test]
        public void MemoryLimitCommand_ShowsAndSetsTheLimit()
        {
            _boot.Dispatcher.InvokeText("memory.limit", _boot.Context);
            Assert.That(_sink.Lines[_sink.Lines.Count - 1], Is.EqualTo("memory.limit: 4096 MB, 100 MB in use."));

            _boot.Dispatcher.InvokeText("memory.limit 8192", _boot.Context);
            Assert.That(_guard.Monitor.LimitMegabytes, Is.EqualTo(8192));

            _boot.Dispatcher.InvokeText("memory.limit lots", _boot.Context);
            Assert.That(_sink.Errors[0], Does.Contain("lots"));
            Assert.That(_guard.Monitor.LimitMegabytes, Is.EqualTo(8192));

            At(4100);
            Assert.That(_run.IsAutoRunning, Is.True, "the new limit counts");
        }

        // One check and the host's delivery, as one frame of a host does.
        private void At(long megabytes)
        {
            _used = megabytes * Mb;
            _guard.Monitor.Check();
            _guard.DeliverIfDue();
        }

        /// <summary>Keeps what the commands write.</summary>
        private sealed class TestSink : ICommandOutputSink
        {
            public List<string> Lines { get; } = new List<string>();

            public List<string> Errors { get; } = new List<string>();

            public void WriteText(string text) { }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        /// <summary>Answers every question with its default.</summary>
        private sealed class TestPrompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }

        /// <summary>The run loop's on/off switch.</summary>
        private sealed class FakeRunControl : IMachineRunControl
        {
            public bool IsAutoRunning { get; private set; }

            public void SetAutoRun(bool enabled)
            {
                IsAutoRunning = enabled;
            }
        }
    }
}
