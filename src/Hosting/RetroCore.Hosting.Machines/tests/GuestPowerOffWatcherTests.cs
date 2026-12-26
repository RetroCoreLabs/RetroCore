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
using RetroCore.Abstractions.Machines;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The shared "the guest switched the machine off" path (Nuget/TODO.md item 21): a machine
    /// raising <see cref="IGuestPowerOff.OnGuestPoweredOff"/> ends powered off the way
    /// <c>machine.poweroff</c> leaves it (run stopped, still selected, built again, nothing
    /// restarts), through the watcher both hosts use. retrocore-cli calls
    /// <see cref="GuestPowerOffWatcher.PowerOffIfDue"/> after each frame, as here.
    /// </summary>
    [TestFixture]
    public sealed class GuestPowerOffWatcherTests
    {
        /// <summary>
        /// The guest's power-off stops the run and builds the machine again switched off, still
        /// selected; once only; the old machine is no longer listened to.
        /// </summary>
        [Test]
        public void GuestPowerOff_EndsPoweredOff_StillSelected_AndNothingRestarts()
        {
            List<FakeSwitchingOffMachine> built = new List<FakeSwitchingOffMachine>();
            MachineSession session = new MachineSession(factory: _ =>
            {
                FakeSwitchingOffMachine m = new FakeSwitchingOffMachine();
                built.Add(m);
                return m;
            });
            FakeRunControl run = new FakeRunControl();
            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = new TestSink(),
                Prompter = new TestPrompter(),
                Session = session,
                ExtraServices = new object[] { run },
            });
            GuestPowerOffWatcher? watcher = boot.Services.Get<GuestPowerOffWatcher>();
            Assert.That(watcher, Is.Not.Null, "the bootstrap makes the watcher for every host");

            MachineCatalogueEntry entry = new MachineCatalogueEntry
            {
                Id = "fakeoff",
                DisplayName = "Fake switching-off machine",
                AssemblyPath = "fake.dll",
                MachineTypeFullName = "Fake.Off",
            };
            session.Attach(entry);
            run.SetAutoRun(true);
            Assert.That(watcher!.PowerOffIfDue(boot.Dispatcher, boot.Context), Is.False, "nothing asked yet");

            built[0].SwitchOff("test");
            Assert.That(watcher.PowerOffIfDue(boot.Dispatcher, boot.Context), Is.True, "the guest's power-off is carried out");

            Assert.That(run.IsAutoRunning, Is.False, "the run loop stops");
            Assert.That(session.IsAttached, Is.True, "the machine stays selected");
            Assert.That(session.CurrentEntry!.Id, Is.EqualTo("fakeoff"));
            Assert.That(built.Count, Is.EqualTo(2), "built again switched off, as machine.poweroff does");
            Assert.That(session.Current, Is.SameAs(built[1]));
            Assert.That(watcher.PowerOffIfDue(boot.Dispatcher, boot.Context), Is.False, "once only; nothing restarts by itself");

            built[0].SwitchOff("late");
            Assert.That(watcher.TakePending(), Is.False, "the old machine is no longer listened to");
            built[1].SwitchOff("again");
            Assert.That(watcher.TakePending(), Is.True, "the new machine is");
        }

        /// <summary>A machine whose software can switch it off.</summary>
        private sealed class FakeSwitchingOffMachine : IGuestPowerOff
        {
            public event GuestPoweredOffHandler? OnGuestPoweredOff;

            public bool GuestPoweredOff { get; private set; }

            public void SwitchOff(string reason)
            {
                GuestPoweredOff = true;
                OnGuestPoweredOff?.Invoke(this, reason);
            }
        }

        /// <summary>Takes what the commands write.</summary>
        private sealed class TestSink : ICommandOutputSink
        {
            public void WriteText(string text) { }
            public void WriteLine(string line) { }
            public void WriteError(string message) { }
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
