//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Input;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The shared mouse capture both hosts use (Nuget/TODO.md item 16, Ronny's decisions of
    /// 2026-11-22): captured on moving into the picture with no click, for every machine that
    /// takes a mouse unless its absolute pointer is on; Ctrl+Alt+End and losing focus release it;
    /// after a release only leaving the picture and coming back captures again; the
    /// <c>mouse.capture</c> command turns it off and on.
    /// </summary>
    [TestFixture]
    public sealed class PointerCaptureTests
    {
        /// <summary>Moving into the picture captures a relative-mouse machine, with no click.</summary>
        [Test]
        public void MovingIntoThePicture_Captures_ARelativeMouseMachine()
        {
            FakeLock hostLock = new FakeLock();
            PointerCapture capture = new PointerCapture { HostLock = hostLock };
            List<bool> changes = new List<bool>();
            capture.OnCaptureChanged += captured => changes.Add(captured);

            Assert.That(capture.PointerInPicture(new RelativeMouse()), Is.True);
            Assert.That(capture.IsCaptured, Is.True);
            Assert.That(hostLock.Locked, Is.True, "the host holds and hides its pointer");
            Assert.That(changes, Is.EqualTo(new[] { true }), "the host is told, so it can show how to release");
            Assert.That(capture.PointerInPicture(new RelativeMouse()), Is.False, "once");
        }

        /// <summary>A machine with a working absolute pointer, or no mouse, keeps the free host pointer.</summary>
        [Test]
        public void AbsolutePointerOn_OrNoMouse_KeepsTheFreePointer()
        {
            PointerCapture capture = new PointerCapture { HostLock = new FakeLock() };
            Assert.That(capture.PointerInPicture(new AbsoluteMouse { Enabled = true }), Is.False, "absolute pointer working");
            Assert.That(capture.PointerInPicture(new object()), Is.False, "no mouse");
            Assert.That(capture.PointerInPicture(null), Is.False, "no machine");
            Assert.That(capture.PointerInPicture(new AbsoluteMouse { Enabled = false }), Is.True, "absolute pointer turned off: relative, captured");
        }

        /// <summary>
        /// A machine whose mouse is unplugged by a setting (a C64 with the mouse option at none)
        /// keeps the free host pointer; plugging the mouse in while the machine runs captures on
        /// the next move.
        /// </summary>
        [Test]
        public void MouseUnplugged_KeepsTheFreePointer_UntilItIsPluggedIn()
        {
            PointerCapture capture = new PointerCapture { HostLock = new FakeLock() };
            PluggableMouse machine = new PluggableMouse { PointerPluggedIn = false };
            Assert.That(PointerCapture.AppliesTo(machine), Is.False);
            Assert.That(capture.PointerInPicture(machine), Is.False, "no mouse plugged in");

            machine.PointerPluggedIn = true;
            Assert.That(capture.PointerInPicture(machine), Is.True, "plugged in: captured");
        }

        /// <summary>
        /// Ctrl+Alt+End releases; the pointer still in the picture does not capture again until it
        /// has left and come back.
        /// </summary>
        [Test]
        public void ReleaseKey_Releases_AndOnlyLeaveAndComeBackCapturesAgain()
        {
            FakeLock hostLock = new FakeLock();
            PointerCapture capture = new PointerCapture { HostLock = hostLock };
            RelativeMouse machine = new RelativeMouse();
            capture.PointerInPicture(machine);

            Assert.That(PointerCapture.IsReleaseKey(true, true, true), Is.True);
            Assert.That(PointerCapture.IsReleaseKey(true, false, true), Is.False, "End without Ctrl stays the machine's");
            Assert.That(PointerCapture.IsReleaseKey(false, true, true), Is.False);
            Assert.That(capture.ReleaseKeyPressed(), Is.True);
            Assert.That(capture.IsCaptured, Is.False);
            Assert.That(hostLock.Locked, Is.False, "the host pointer is given back");

            Assert.That(capture.PointerInPicture(machine), Is.False, "still in the picture: not captured again at once");
            capture.PointerLeftPicture();
            Assert.That(capture.PointerInPicture(machine), Is.True, "out and back in: captured again");
        }

        /// <summary>Losing focus releases the mouse.</summary>
        [Test]
        public void FocusLost_Releases()
        {
            FakeLock hostLock = new FakeLock();
            PointerCapture capture = new PointerCapture { HostLock = hostLock };
            capture.PointerInPicture(new RelativeMouse());
            capture.FocusLost();
            Assert.That(capture.IsCaptured, Is.False);
            Assert.That(hostLock.Locked, Is.False);
        }

        /// <summary>
        /// The <c>mouse.capture</c> command, in both hosts through the bootstrap: off releases and
        /// stops capturing, on captures again, no value shows the setting; another machine sets it
        /// back to on, the same machine built again keeps it.
        /// </summary>
        [Test]
        public void MouseCaptureCommand_TurnsItOffAndOn()
        {
            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = new TestSink(),
                Prompter = new TestPrompter(),
            });
            PointerCapture? capture = boot.Services.Get<PointerCapture>();
            Assert.That(capture, Is.Not.Null, "the bootstrap makes the capture for every host");
            capture!.HostLock = new FakeLock();
            capture.MachineChanged("pcat386");
            capture.PointerInPicture(new RelativeMouse());

            Assert.That(boot.Dispatcher.InvokeText("mouse.capture off", boot.Context).Success, Is.True);
            Assert.That(capture.Enabled, Is.False);
            Assert.That(capture.IsCaptured, Is.False, "off releases");
            capture.PointerLeftPicture();
            Assert.That(capture.PointerInPicture(new RelativeMouse()), Is.False, "off: never captured");

            capture.MachineChanged("pcat386");
            Assert.That(capture.Enabled, Is.False, "the same machine built again keeps its setting");
            capture.MachineChanged("macplus");
            Assert.That(capture.Enabled, Is.True, "another machine starts with on, for its own .ini");

            Assert.That(boot.Dispatcher.InvokeText("mouse.capture off", boot.Context).Success, Is.True);
            Assert.That(boot.Dispatcher.InvokeText("mouse.capture on", boot.Context).Success, Is.True);
            Assert.That(capture.Enabled, Is.True);
            Assert.That(boot.Dispatcher.InvokeText("mouse.capture", boot.Context).Success, Is.True, "no value shows it");
        }

        /// <summary>The host's lock, recording what it was asked.</summary>
        private sealed class FakeLock : IHostPointerLock
        {
            public bool Locked { get; private set; }

            public void Lock() { Locked = true; }

            public void Unlock() { Locked = false; }
        }

        /// <summary>A machine with a relative mouse only (a PC with a serial mouse).</summary>
        private sealed class RelativeMouse : IPointerInputMachine
        {
            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2) { }
        }

        /// <summary>A machine whose mouse a setting can unplug (a C64 or C128).</summary>
        private sealed class PluggableMouse : IPluggablePointerMachine
        {
            public bool PointerPluggedIn { get; set; }

            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2) { }
        }

        /// <summary>A machine that can place its pointer at the host position (a Mac).</summary>
        private sealed class AbsoluteMouse : IPointerInputMachine, IAbsolutePointerMachine
        {
            public bool Enabled { get; set; }

            public bool AbsolutePointerSupported => true;

            public bool AbsolutePointerEnabled { get => Enabled; set => Enabled = value; }

            public int PointerScreenWidth => 512;

            public int PointerScreenHeight => 342;

            public bool ShowHostCursor => false;

            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2) { }

            public bool MovePointerAbsolute(int x, int y, bool button1, bool button2) => true;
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
    }
}
