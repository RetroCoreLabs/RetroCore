//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;

using RetroCore.Abstractions;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Input;
using RetroCore.Hosting;
using RetroCore.Hosting.Machines.Input;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The picture's side of a lock that takes the real pointer over (<see cref="IRealPointerLock"/>,
    /// as on X11): the moves reach the machine, and the pointer is given back every time the user
    /// needs it.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class HeldPointerTests
    {
        private static readonly Point Inside = new Point(300, 200);
        private static readonly Point Outside = new Point(5, 5);

        private EmulationEngine _engine = null!;
        private EmulatorDisplayControl _display = null!;
        private PointerCapture _capture = null!;
        private FakeLock _lock = null!;
        private Window _window = null!;
        private IPointer? _pointer;

        /// <summary>
        /// The moves of the lock reach the machine in both directions without an end, and the parts
        /// of a dot are not lost.
        /// </summary>
        [AvaloniaTest]
        public void Moves_ReachTheMachine_WithoutAnEnd()
        {
            Open(reportsMoves: true);
            MoveIn();
            Assert.That(_lock.Held, Is.True, "precondition: the pointer is held");
            Total();

            for (int i = 0; i < 1000; i++) _lock.Move(30.25, -20.25, false, false, false);
            (int right, int up, _, _, _) = Total();
            for (int i = 0; i < 1000; i++) _lock.Move(-30.25, 20.25, false, false, false);
            (int left, int down, _, _, _) = Total();

            Assert.That(right, Is.GreaterThan(1000), "far more than the picture is wide");
            Assert.That(up, Is.LessThan(-1000));
            Assert.That(right + left, Is.EqualTo(0).Within(1), "the way back is as long");
            Assert.That(up + down, Is.EqualTo(0).Within(1));
        }

        /// <summary>
        /// A button held when the pointer is given back is let go for the machine, because its
        /// release goes to the window.
        /// </summary>
        [AvaloniaTest]
        public void AHeldButton_ReachesTheMachine_AndIsLetGoWithThePointer()
        {
            Open(reportsMoves: true);
            MoveIn();
            Total();
            _lock.Move(0, 0, true, false, false);
            Assert.That(Total(), Is.EqualTo((0, 0, true, false, false)));
            _lock.Move(0, 0, false, false, true);
            Assert.That(Total(), Is.EqualTo((0, 0, false, false, true)));
            _lock.Move(0, 0, false, true, false);
            Assert.That(Total(), Is.EqualTo((0, 0, false, true, false)));

            _capture.ReleaseKeyPressed();

            Assert.That(_lock.Held, Is.False);
            Assert.That(Total(), Is.EqualTo((0, 0, false, false, false)));
        }

        /// <summary>
        /// The release key gives the pointer back, and it is not taken again until it has been
        /// outside, though the first move after the release looks like a move into the picture.
        /// </summary>
        [AvaloniaTest]
        public void AfterARelease_ThePointerIsNotTakenAgain_UntilItWasOutside()
        {
            Open(reportsMoves: true);
            MoveIn();

            // What the window sees when the pointer is taken over: it goes away.
            _window.MouseMove(Outside);
            Assert.That(_lock.Held, Is.True, "precondition: still held");
            _capture.ReleaseKeyPressed();
            Assert.That(_lock.Held, Is.False);

            // The user moves on, still inside.
            _window.MouseMove(Inside);
            _window.MouseMove(Inside + new Point(2, 2));
            _window.MouseMove(Inside);
            Assert.That(_lock.Held, Is.False, "not taken again at once");

            _window.MouseMove(Outside);
            _window.MouseMove(Inside);
            Assert.That(_lock.Held, Is.True, "out and in: taken again");
        }

        /// <summary>
        /// The keys that release the mouse: the machine lets go of the Ctrl and Alt it saw go down,
        /// and gets nothing more of them; the next press of each is the machine's again.
        /// </summary>
        /// <param name="key">
        /// The release key.
        /// </param>
        /// <param name="physical">
        /// Its place.
        /// </param>
        [AvaloniaTest]
        [TestCase(Key.G, PhysicalKey.G)]
        [TestCase(Key.End, PhysicalKey.End)]
        public void TheReleaseKeys_LeaveNothingDownInTheMachine(Key key, PhysicalKey physical)
        {
            Open(reportsMoves: true);
            KeyModifiers both = KeyModifiers.Control | KeyModifiers.Alt;
            Assert.That(_display.TryReleaseMouseWithKey(key, physical, both), Is.False, "not captured: the machine's key");
            MoveIn();
            Keys();
            _display.SubmitKeyDown(Key.LeftCtrl, false, true, PhysicalKey.ControlLeft);
            _display.SubmitKeyDown(Key.LeftAlt, false, false, PhysicalKey.AltLeft);
            Assert.That(Keys(), Is.EqualTo("LeftCtrl down, LeftAlt down, "), "precondition");

            Assert.That(_display.TryReleaseMouseWithKey(key, physical, both), Is.True);
            Assert.That(_lock.Held, Is.False);
            Assert.That(Keys(), Is.EqualTo("LeftCtrl up, LeftAlt up, "));

            // The user holds the keys a moment and lets go, Ctrl first.
            _display.SubmitKeyDown(key, false, false, physical);
            _display.SubmitKeyUp(Key.LeftCtrl, false, true, PhysicalKey.ControlLeft);
            _display.SubmitKeyDown(key, false, true, physical);
            _display.SubmitText("g");
            _display.SubmitKeyUp(key, false, true, physical);
            _display.SubmitKeyUp(Key.LeftAlt, false, false, PhysicalKey.AltLeft);
            Assert.That(Keys(), Is.Empty);

            _display.SubmitKeyDown(Key.LeftCtrl, false, true, PhysicalKey.ControlLeft);
            _display.SubmitKeyDown(key, false, true, physical);
            Assert.That(Keys(), Is.EqualTo("LeftCtrl down, " + key + " down, "));
        }

        /// <summary>
        /// Another window in front, a dialog over the window, the picture taken out of its window, and the window closed: each
        /// gives the pointer back.
        /// </summary>
        /// <param name="how">
        /// What happens.
        /// </param>
        [AvaloniaTest]
        [TestCase("focus")]
        [TestCase("pointer taken")]
        [TestCase("taken out")]
        [TestCase("closed")]
        [TestCase("lost")]
        public void ThePointerIsGivenBack(string how)
        {
            Open(reportsMoves: true);
            MoveIn();
            Assert.That(_lock.Held, Is.True, "precondition: the pointer is held");

            if (how == "focus") _capture.FocusLost();
            else if (how == "pointer taken") _pointer!.Capture(null);     // what a dialog over the window does
            else if (how == "taken out") _window.Content = null;
            else if (how == "closed") _window.Close();
            else _lock.Lose();
            PumpFor(50);

            Assert.That(_lock.Held, Is.False);
            Assert.That(_capture.IsCaptured, Is.False, "and the program knows it");
        }

        /// <summary>
        /// While another window has the keyboard the pointer is not taken: the release key would go
        /// to that window.
        /// </summary>
        [AvaloniaTest]
        public void AWindowWithoutTheKeyboard_DoesNotTakeThePointer()
        {
            Open(reportsMoves: true, active: false);
            Assert.That(_window.IsActive, Is.False, "precondition: another window is in front");

            MoveIn();
            Assert.That(_capture.IsCaptured, Is.False);

            _window.Activate();
            PumpFor(50);
            _window.MouseMove(Inside + new Point(4, 4));
            Assert.That(_lock.Held, Is.True, "in front again: taken");
        }

        /// <summary>
        /// When the pointer is refused (another window has it while a button is down) the moves of the
        /// window go on, and the pointer is asked for again.
        /// </summary>
        [AvaloniaTest]
        public void ARefusedPointer_IsAskedForAgain()
        {
            Open(reportsMoves: true);
            _lock.Refuse = true;
            MoveIn();
            Assert.That(_lock.Held, Is.False);
            Total();
            _window.MouseMove(Inside + new Point(40, 0));
            Assert.That(Total().X, Is.GreaterThan(0), "the machine still gets the moves");

            _lock.Refuse = false;
            PumpFor(300);
            _window.MouseMove(Inside);
            Assert.That(_lock.Held, Is.True);
        }

        /// <summary>
        /// The Windows kind: the window's own moves count from the centre, and the pointer is put
        /// back on the centre after each.
        /// </summary>
        [AvaloniaTest]
        public void APointerThatIsPutBack_CountsFromTheCentre()
        {
            Open(reportsMoves: false);
            MoveIn();
            Assert.That(_lock.Held, Is.True);
            PixelPoint centre = _lock.Centre;
            Point middle = _window.PointToClient(centre);
            _window.MouseMove(middle);
            Total();
            int before = _lock.PutBacks;

            for (int i = 0; i < 10; i++)
            {
                _window.MouseMove(middle + new Point(50, 0));
                _window.MouseMove(middle);      // what the put-back itself causes
            }

            Assert.That(_lock.PutBacks - before, Is.EqualTo(10));
            Assert.That(Total().X, Is.GreaterThan(0), "ten moves to the right, none back");
        }

        /// <summary>
        /// The choice of a user who never chose (Ronny, 2026-12-29: "mous grabbign happens ONLY when
        /// mouse pointer clicks inside the window"): moving over the picture takes nothing and gives
        /// the machine nothing; a click takes the mouse, and the machine sees neither its press nor
        /// its release; after that moves and buttons are the machine's.
        /// </summary>
        /// <param name="reportsMoves">
        /// Whether the lock reports the moves itself (X11) or the window does (Windows).
        /// </param>
        [AvaloniaTest]
        [TestCase(true)]
        [TestCase(false)]
        public void OnlyAClick_TakesTheMouse_AndTheMachineNeverSeesThatClick(bool reportsMoves)
        {
            OpenForClick(reportsMoves);
            Total();
            MoveIn();
            _window.MouseMove(Inside + new Point(30, 20));
            _window.MouseMove(Inside);
            Assert.That(_capture.IsCaptured, Is.False, "moving in takes nothing");
            Assert.That(PointerEvents(), Is.Zero, "and the machine's mouse stands still");

            _window.MouseDown(Inside, MouseButton.Left);
            PumpFor(50);
            _window.MouseUp(Inside, MouseButton.Left);
            PumpFor(50);
            Assert.That(_capture.IsCaptured, Is.True, "a click takes it");
            Assert.That(_lock.Held, Is.True);
            Assert.That(PointerEvents(), Is.Zero, "the machine sees nothing of that click");

            if (reportsMoves) _lock.Move(20, 0, true, false, false);
            else _window.MouseDown(_window.PointToClient(_lock.Centre), MouseButton.Left);
            Assert.That(Total().Left, Is.True, "the next click is the machine's");
        }

        /// <summary>
        /// After the mouse is freed only a new click takes it again: moving about, leaving and coming
        /// back do nothing. A click that starts or ends beside the picture is no click in it.
        /// </summary>
        /// <param name="how">What frees it.</param>
        [AvaloniaTest]
        [TestCase("key")]
        [TestCase("focus")]
        public void AFreedMouse_IsTakenAgain_OnlyByANewClick(string how)
        {
            OpenForClick(reportsMoves: true);
            MoveIn();
            Click(Inside, Inside);
            Assert.That(_lock.Held, Is.True, "precondition: taken");

            if (how == "key") _capture.ReleaseKeyPressed();
            else _capture.FocusLost();
            Assert.That(_lock.Held, Is.False);
            MoveIn();
            _window.MouseMove(Inside + new Point(9, 9));
            MoveIn();
            Assert.That(_capture.IsCaptured, Is.False, "moving does nothing");
            Click(Outside, Inside);
            Assert.That(_capture.IsCaptured, Is.False, "pressed beside the picture");
            Click(Inside, Outside);
            Assert.That(_capture.IsCaptured, Is.False, "let go beside the picture");

            Click(Inside, Inside);
            Assert.That(_lock.Held, Is.True, "a new click");
        }

        /// <summary>
        /// A button held while the mouse is freed is let go for the machine at once: nothing of the
        /// free pointer reaches the machine, so its release would never come.
        /// </summary>
        [AvaloniaTest]
        public void AButtonHeldWhileTheMouseIsFreed_IsLetGoInTheMachine()
        {
            OpenForClick(reportsMoves: false);
            MoveIn();
            Click(Inside, Inside);
            _window.MouseDown(_window.PointToClient(_lock.Centre), MouseButton.Left);
            Assert.That(Total().Left, Is.True, "precondition: down in the machine");

            _capture.ReleaseKeyPressed();
            Assert.That(PointerEvents(out bool anyDown), Is.EqualTo(1));
            Assert.That(anyDown, Is.False);
            _window.MouseUp(Inside, MouseButton.Left);
            PumpFor(50);
            Assert.That(PointerEvents(), Is.Zero);
            Assert.That(_capture.IsCaptured, Is.False, "that release is no click");
        }

        /// <summary>
        /// Closes the window.
        /// </summary>
        [TearDown]
        public void Close()
        {
            Dispatcher.UIThread.Invoke(() => _window?.Close());
        }

        // The tests of the lock itself take the mouse by moving in, one of the user's choices.
        private void Open(bool reportsMoves, bool active = true, MouseTake? chosen = MouseTake.Move)
        {
            _engine = new EmulationEngine();
            _engine.AttachMachine(new MouseMachine());
            _lock = new FakeLock(reportsMoves);
            _capture = new PointerCapture();
            if (chosen != null) _capture.Take = chosen.Value;
            _display = new EmulatorDisplayControl { PointerLockMaker = _ => _lock };
            _display.UsePointerCapture(_capture);
            _display.SetEngine(_engine);
            Border frame = new Border { Padding = new Thickness(20), Background = global::Avalonia.Media.Brushes.Gray, Child = _display };
            _window = new Window { Width = 640, Height = 480, Content = frame, ShowActivated = active };
            _window.PointerMoved += (_, e) => _pointer = e.Pointer;
            _window.Show();
            _engine.Frames.BeginWrite(320, 200).Fill(0xFF808080);
            _engine.Frames.Publish();
            _display.PollFrameForTests();
            PumpFor(50);
            _window.CaptureRenderedFrame();
            Assert.That(_display.HasPicture, Is.True, "precondition: a picture");
        }

        // The program as a user has it who never chose when the mouse is taken.
        private void OpenForClick(bool reportsMoves)
        {
            Open(reportsMoves, chosen: null);
        }

        private void Click(Point down, Point up)
        {
            _window.MouseMove(down);
            _window.MouseDown(down, MouseButton.Left);
            _window.MouseMove(up);
            _window.MouseUp(up, MouseButton.Left);
            PumpFor(50);
        }

        // How many mouse events the machine would get.
        private int PointerEvents()
        {
            return PointerEvents(out _);
        }

        private int PointerEvents(out bool anyDown)
        {
            int count = 0;
            anyDown = false;
            while (_engine.Input.TryDequeue(out HostInputEvent one))
            {
                if (one.Kind != HostInputEventKind.PointerMove) continue;
                count++;
                anyDown |= one.Button1 || one.Button2 || one.Button3;
            }
            return count;
        }

        private void MoveIn()
        {
            _window.MouseMove(Outside);
            _window.MouseMove(Inside);
        }

        // Everything the machine would get: the moves added up, and the buttons at the end.
        private (int X, int Y, bool Left, bool Middle, bool Right) Total()
        {
            int x = 0;
            int y = 0;
            bool left = false;
            bool middle = false;
            bool right = false;
            while (_engine.Input.TryDequeue(out HostInputEvent one))
            {
                if (one.Kind != HostInputEventKind.PointerMove) continue;
                x += one.DeltaX;
                y += one.DeltaY;
                left = one.Button1;
                middle = one.Button3;
                right = one.Button2;
            }
            return (x, y, left, middle, right);
        }

        // Every key and character the machine would get.
        private string Keys()
        {
            string all = "";
            while (_engine.Input.TryDequeue(out HostInputEvent one))
            {
                if (one.Kind == HostInputEventKind.KeyDown) all += one.Key + " down, ";
                else if (one.Kind == HostInputEventKind.KeyUp) all += one.Key + " up, ";
                else if (one.Kind == HostInputEventKind.TextInput) all += "text " + one.Character + ", ";
            }
            return all;
        }

        private static void PumpFor(int milliseconds)
        {
            long end = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }

        private sealed class MouseMachine : StubMachine, IPointerInputMachine
        {
            public MouseMachine() : base(new RetroCore.SystemBus.SystemBus())
            {
            }

            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
            {
            }
        }

        private sealed class FakeLock : IRealPointerLock
        {
            public FakeLock(bool reportsMoves)
            {
                ReportsMoves = reportsMoves;
            }

            public event HeldPointerMoved? OnMoved;

            public event HeldPointerLost? OnLost;

            public bool ReportsMoves { get; }

            public bool Held { get; private set; }

            public bool Refuse { get; set; }

            public PixelPoint Centre { get; private set; }

            public int PutBacks { get; private set; }

            public bool Hold(PixelRect picture, PixelPoint centre)
            {
                Assert.That(picture.Contains(centre), Is.True, "the centre is in the picture");
                Centre = centre;
                Held = !Refuse;
                return Held;
            }

            public void PutBack(PixelPoint centre)
            {
                PutBacks++;
            }

            public void LetGo()
            {
                Held = false;
            }

            public void Move(double x, double y, bool left, bool middle, bool right)
            {
                OnMoved?.Invoke(x, y, left, middle, right);
            }

            public void Lose()
            {
                Held = false;
                OnLost?.Invoke();
            }
        }
    }
}
