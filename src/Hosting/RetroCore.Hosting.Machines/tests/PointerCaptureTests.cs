//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Input;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Input;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The shared mouse capture both hosts use (Nuget/TODO.md item 16, Ronny's decisions of
    /// 2026-11-22 and 2026-12-29): captured on a click in the picture, or on moving into it when the
    /// user chose that, for every machine that
    /// takes a mouse unless its absolute pointer is on; the release key and losing focus release it;
    /// the <c>mouse.capture</c> command sets when, and turns it off and on.
    /// </summary>
    [TestFixture]
    public sealed class PointerCaptureTests
    {
        /// <summary>
        /// Without a choice only a click captures: one that begins and ends in the picture, when no
        /// other button is down any more. Moving in does nothing, also after a release.
        /// </summary>
        [Test]
        public void WithoutAChoice_OnlyAClickCaptures()
        {
            FakeLock hostLock = new FakeLock();
            PointerCapture capture = new PointerCapture { HostLock = hostLock };
            RelativeMouse machine = new RelativeMouse();
            Assert.That(capture.Take, Is.EqualTo(MouseTake.Click));
            Assert.That(capture.PointerInPicture(machine), Is.False, "moving in");
            Assert.That(capture.WaitsForClick(machine), Is.True);

            capture.ButtonPressed(inPicture: false);
            Assert.That(capture.ButtonReleased(inPicture: true, buttonsStillDown: false), Is.False, "pressed outside");
            capture.ButtonPressed(inPicture: true);
            Assert.That(capture.ButtonReleased(inPicture: false, buttonsStillDown: false), Is.False, "let go outside");
            Assert.That(capture.ButtonReleased(inPicture: true, buttonsStillDown: false), Is.False, "that click is over");
            capture.ButtonPressed(inPicture: true);
            Assert.That(capture.ButtonReleased(inPicture: true, buttonsStillDown: true), Is.False, "another button is down");
            Assert.That(capture.ButtonReleased(inPicture: true, buttonsStillDown: false), Is.True, "the click");
            Assert.That(capture.ClickInPicture(machine), Is.True);
            Assert.That(hostLock.Locked, Is.True);
            Assert.That(capture.WaitsForClick(machine), Is.False, "taken");

            capture.ReleaseKeyPressed();
            capture.PointerLeftPicture();
            Assert.That(capture.PointerInPicture(machine), Is.False, "out and back in");
            Assert.That(capture.ClickInPicture(machine), Is.True, "a new click");
        }

        /// <summary>
        /// A click is waited for only when the machine can take the mouse: not without a mouse, with a
        /// working absolute pointer, with the mouse unplugged, turned off, or with another choice.
        /// </summary>
        [Test]
        public void NoClickIsWaitedFor_WhenTheMachineTakesNoMouse()
        {
            PointerCapture capture = new PointerCapture { HostLock = new FakeLock() };
            Assert.That(capture.WaitsForClick(new RelativeMouse()), Is.True, "precondition");
            Assert.That(capture.WaitsForClick(null), Is.False);
            Assert.That(capture.WaitsForClick(new object()), Is.False);
            Assert.That(capture.WaitsForClick(new AbsoluteMouse { Enabled = true }), Is.False);
            Assert.That(capture.WaitsForClick(new PluggableMouse { PointerPluggedIn = false }), Is.False);
            Assert.That(capture.ClickInPicture(new object()), Is.False);
            Assert.That(new PointerCapture().WaitsForClick(new RelativeMouse()), Is.False, "a host without a window");

            capture.Enabled = false;
            Assert.That(capture.WaitsForClick(new RelativeMouse()), Is.False, "mouse.capture off");
            capture.Enabled = true;
            capture.Take = MouseTake.Move;
            Assert.That(capture.WaitsForClick(new RelativeMouse()), Is.False);
            capture.Take = MouseTake.Never;
            Assert.That(capture.WaitsForClick(new RelativeMouse()), Is.False);
            Assert.That(capture.PointerInPicture(new RelativeMouse()), Is.False);
        }

        /// <summary>
        /// The three words of <c>mouse.capture</c>: the command sets the choice and shows what is in
        /// force; "never" frees a taken mouse and wins over on; "off" wins over the choice; another
        /// machine does not change the choice.
        /// </summary>
        [Test]
        public void MouseCaptureCommand_TakesTheThreeWords_AndNeverAndOffWin()
        {
            TestSink sink = new TestSink();
            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = sink, Prompter = new TestPrompter() });
            PointerCapture capture = boot.Services.Get<PointerCapture>()!;
            capture.HostLock = new FakeLock();
            RelativeMouse machine = new RelativeMouse();

            Assert.That(boot.Dispatcher.InvokeText("mouse.capture", boot.Context).Success, Is.True);
            Assert.That(sink.LastLine, Is.EqualTo("mouse.capture: click, on for this machine"));
            boot.Dispatcher.InvokeText("mouse.capture move", boot.Context);
            Assert.That(capture.PointerInPicture(machine), Is.True);
            boot.Dispatcher.InvokeText("mouse.capture", boot.Context);
            Assert.That(sink.LastLine, Is.EqualTo("mouse.capture: move, on for this machine (taken now; Ctrl+Alt+G releases the mouse)"));

            boot.Dispatcher.InvokeText("mouse.capture never", boot.Context);
            Assert.That(capture.IsCaptured, Is.False, "never frees it");
            boot.Dispatcher.InvokeText("mouse.capture on", boot.Context);
            Assert.That(capture.PointerInPicture(machine), Is.False, "never wins over on");
            Assert.That(capture.ClickInPicture(machine), Is.False);

            boot.Dispatcher.InvokeText("mouse.capture click", boot.Context);
            boot.Dispatcher.InvokeText("mouse.capture off", boot.Context);
            Assert.That(sink.LastLine, Is.EqualTo("mouse.capture: click, off for this machine"));
            Assert.That(capture.ClickInPicture(machine), Is.False, "off wins over click");
            capture.MachineChanged("macplus");
            Assert.That(capture.Take, Is.EqualTo(MouseTake.Click));
            Assert.That(capture.ClickInPicture(machine), Is.True);

            boot.Dispatcher.InvokeText("mouse.capture sometimes", boot.Context);
            Assert.That(sink.LastError, Does.Contain("click, move, never, on or off"));
        }

        /// <summary>The choice saved in preferences.txt, which both programs read.</summary>
        /// <param name="line">The saved line, or empty for none.</param>
        /// <param name="wanted">The choice.</param>
        [TestCase("", MouseTake.Click)]
        [TestCase("mouse-capture=click", MouseTake.Click)]
        [TestCase("mouse-capture=move", MouseTake.Move)]
        [TestCase("mouse-capture=never", MouseTake.Never)]
        [TestCase("mouse-capture=rubbish", MouseTake.Click)]
        public void TheSavedChoice(string line, MouseTake wanted)
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RetroCoreMouseTake-" + Guid.NewGuid().ToString("N"));
            try
            {
                Config.AppSettings settings = new Config.AppSettings(root);
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(settings.PreferencesPath)!);
                System.IO.File.WriteAllText(settings.PreferencesPath, "full-speed=False\n" + line + "\n");
                Assert.That(settings.SavedMouseTake(), Is.EqualTo(wanted));
            }
            finally
            {
                System.IO.Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>With the choice "move", moving into the picture captures a relative-mouse machine, with no click.</summary>
        [Test]
        public void MovingIntoThePicture_Captures_ARelativeMouseMachine()
        {
            FakeLock hostLock = new FakeLock();
            PointerCapture capture = new PointerCapture { Take = MouseTake.Move, HostLock = hostLock };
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
            PointerCapture capture = new PointerCapture { Take = MouseTake.Move, HostLock = new FakeLock() };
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
            PointerCapture capture = new PointerCapture { Take = MouseTake.Move, HostLock = new FakeLock() };
            PluggableMouse machine = new PluggableMouse { PointerPluggedIn = false };
            Assert.That(PointerCapture.AppliesTo(machine), Is.False);
            Assert.That(capture.PointerInPicture(machine), Is.False, "no mouse plugged in");

            machine.PointerPluggedIn = true;
            Assert.That(capture.PointerInPicture(machine), Is.True, "plugged in: captured");
        }

        /// <summary>
        /// Which keys release the mouse: Ctrl+Alt+G by its letter, or by its place on a keyboard whose
        /// key there gives no Latin letter; and Ctrl+Alt+End.
        /// </summary>
        /// <param name="key">The key by its letter.</param>
        /// <param name="placeOfG">Whether it is the key on the place of G.</param>
        /// <param name="control">Whether Ctrl is held.</param>
        /// <param name="alt">Whether Alt is held.</param>
        /// <param name="releases">Whether it releases the mouse.</param>
        [TestCase(HostKey.G, true, true, true, true)]
        [TestCase(HostKey.G, false, true, true, true)]      // the letter on another place
        [TestCase(HostKey.None, true, true, true, true)]    // a Greek or Russian keyboard
        [TestCase(HostKey.I, true, true, true, false)]      // another letter on the place of G
        [TestCase(HostKey.G, true, false, true, false)]
        [TestCase(HostKey.G, true, true, false, false)]
        [TestCase(HostKey.H, false, true, true, false)]
        [TestCase(HostKey.End, false, true, true, true)]
        [TestCase(HostKey.End, false, false, true, false)]
        public void ReleaseKey_IsG_ByLetterOrPlace_AndEnd(HostKey key, bool placeOfG, bool control, bool alt, bool releases)
        {
            Assert.That(PointerCapture.IsReleaseKey(key, placeOfG, control, alt), Is.EqualTo(releases));
        }

        /// <summary>The user is told Ctrl+Alt+G.</summary>
        [Test]
        public void TheHint_SaysCtrlAltG()
        {
            Assert.That(PointerCapture.ReleaseHint, Is.EqualTo("Ctrl+Alt+G releases the mouse"));
        }

        /// <summary>
        /// The release key releases; the pointer still in the picture does not capture again until it
        /// has left and come back.
        /// </summary>
        [Test]
        public void ReleaseKey_Releases_AndOnlyLeaveAndComeBackCapturesAgain()
        {
            FakeLock hostLock = new FakeLock();
            PointerCapture capture = new PointerCapture { Take = MouseTake.Move, HostLock = hostLock };
            RelativeMouse machine = new RelativeMouse();
            capture.PointerInPicture(machine);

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
            PointerCapture capture = new PointerCapture { Take = MouseTake.Move, HostLock = hostLock };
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
            capture.Take = MouseTake.Move;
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
            public string LastLine { get; private set; } = string.Empty;
            public string LastError { get; private set; } = string.Empty;
            public void WriteText(string text) { }
            public void WriteLine(string line) { LastLine = line; }
            public void WriteError(string message) { LastError = message; }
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
