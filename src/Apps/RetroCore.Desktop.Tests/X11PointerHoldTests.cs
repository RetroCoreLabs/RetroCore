//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

using Avalonia;

using RetroCore.Desktop.Input;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// <see cref="X11PointerHold"/> against a real X server that shows nothing (Xvfb), with moves
    /// and buttons made by the server's own test extension.
    /// </summary>
    /// <remarks>
    /// The server is one of its own on a number it picks itself, never the user's screen, and it
    /// ends by itself when the last connection to it closes (<c>-terminate</c>). These tests say
    /// nothing about XWayland, which needs a desktop.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    [Platform("Linux")]
    public class X11PointerHoldTests
    {
        private const int WindowX = 200;
        private const int WindowY = 150;
        private const int WindowWidth = 300;
        private const int WindowHeight = 200;
        private const string X11 = "libX11.so.6";
        private const string XTest = "libXtst.so.6";

        private readonly ConcurrentQueue<PointerHoldWork> _work = new ConcurrentQueue<PointerHoldWork>();
        private string _name = "";
        private IntPtr _display;
        private IntPtr _root;
        private IntPtr _window;
        private X11PointerHold _hold = null!;
        private double _x;
        private double _y;
        private (bool Left, bool Middle, bool Right) _buttons;
        private int _lost;

        /// <summary>
        /// Starts the X server and makes a window on it.
        /// </summary>
        [SetUp]
        public void Start()
        {
            if (!File.Exists("/usr/bin/Xvfb")) Assert.Ignore("Xvfb is not installed on this computer, and the test must not use the user's own screen.");
            ProcessStartInfo start = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("exec /usr/bin/Xvfb -displayfd 1 -terminate -nolisten tcp -screen 0 1000x700x24 2>/dev/null");
            Process server = Process.Start(start)!;
            _name = ":" + server.StandardOutput.ReadLine();
            Assert.That(_name.Length, Is.GreaterThan(1), "precondition: the X server started");

            _display = XOpenDisplay(_name);
            Assert.That(_display, Is.Not.EqualTo(IntPtr.Zero), "precondition: connected to the test's own X server");
            _root = XDefaultRootWindow(_display);
            _window = XCreateSimpleWindow(_display, _root, WindowX, WindowY, WindowWidth, WindowHeight, 0, 0, 0);
            XDefineCursor(_display, _window, XCreateFontCursor(_display, 68));     // XC_left_ptr
            XMapWindow(_display, _window);
            XWarpPointer(_display, IntPtr.Zero, _root, 0, 0, 0, 0, WindowX + 10, WindowY + 10);
            XSync(_display, 0);

            _x = 0;
            _y = 0;
            _buttons = default;
            _lost = 0;
            _work.Clear();
            _hold = NewHold();
        }

        /// <summary>
        /// Lets go and closes the connection, which ends the X server.
        /// </summary>
        [TearDown]
        public void Stop()
        {
            _hold?.LetGo();
            if (_display != IntPtr.Zero) XCloseDisplay(_display);
            _display = IntPtr.Zero;
        }

        /// <summary>
        /// The movement goes on far past the window and the screen, both ways, while the pointer
        /// itself stays in the window.
        /// </summary>
        [Test]
        public void TheMovement_HasNoEnd_AndThePointerStaysInTheWindow()
        {
            Assert.That(Take(), Is.True);

            Push(40, 25, 100);
            Assert.That(WaitFor(() => _x >= 4000 && _y >= 2500), Is.True, "got " + _x + "," + _y);
            Assert.That(_x, Is.EqualTo(4000).Within(1), "four times the width of the screen");
            Assert.That(_y, Is.EqualTo(2500).Within(1));
            Assert.That(InWindow(), Is.True);

            Push(-40, -25, 200);
            Assert.That(WaitFor(() => _x <= -4000 && _y <= -2500), Is.True, "got " + _x + "," + _y);
            Assert.That(_x, Is.EqualTo(-4000).Within(1));
            Assert.That(InWindow(), Is.True);
        }

        /// <summary>
        /// The pointer of the computer is not shown while it is held, and is shown again after.
        /// </summary>
        [Test]
        public void TheHostPointer_IsHiddenWhileHeld()
        {
            Assert.That(PointerIsShown(), Is.True, "precondition");
            Assert.That(Take(), Is.True);
            Assert.That(PointerIsShown(), Is.False);
            _hold.LetGo();
            Assert.That(PointerIsShown(), Is.True);
        }

        /// <summary>
        /// The three buttons are reported down and up.
        /// </summary>
        [Test]
        public void TheButtons_AreReported()
        {
            Assert.That(Take(), Is.True);
            Button(1, true);
            Assert.That(WaitFor(() => _buttons == (true, false, false)), Is.True);
            Button(2, true);
            Assert.That(WaitFor(() => _buttons == (true, true, false)), Is.True);
            Button(1, false);
            Button(2, false);
            Button(3, true);
            Assert.That(WaitFor(() => _buttons == (false, false, true)), Is.True);
            Button(3, false);
            Assert.That(WaitFor(() => _buttons == (false, false, false)), Is.True);
        }

        /// <summary>
        /// Let go, the pointer stands on the centre, moves over the whole screen, and nothing more is
        /// reported.
        /// </summary>
        [Test]
        public void LetGo_FreesThePointer()
        {
            Assert.That(Take(), Is.True);
            Assert.That(GrabIsFree(), Is.False, "precondition: held");

            _hold.LetGo();

            Assert.That(Place(), Is.EqualTo((WindowX + WindowWidth / 2, WindowY + WindowHeight / 2)));
            Assert.That(GrabIsFree(), Is.True);
            Pump(50);
            _x = 0;
            Push(300, 0, 2);
            Assert.That(Place().X, Is.GreaterThan(WindowX + WindowWidth), "it leaves the window");
            Pump(300);
            Assert.That(_x, Is.EqualTo(0));

            Assert.That(Take(), Is.True, "and it can be taken again");
        }

        /// <summary>
        /// The pointer is refused while another program has it, and works after that.
        /// </summary>
        [Test]
        public void APointerAnotherProgramHas_IsRefused()
        {
            Assert.That(XGrabPointer(_display, _root, 0, 4, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero), Is.EqualTo(0), "precondition");
            XSync(_display, 0);
            Assert.That(Take(), Is.False);
            XUngrabPointer(_display, IntPtr.Zero);
            XSync(_display, 0);
            Assert.That(Take(), Is.True);
        }

        /// <summary>
        /// A window that takes no reports any more cannot see the release key, so the pointer is
        /// given back without it.
        /// </summary>
        [Test]
        public void AWindowThatHangs_LosesThePointer()
        {
            Assert.That(Take(), Is.True);
            Push(1, 0, 1);

            // Nothing runs the waiting work here: the window hangs.
            Stopwatch clock = Stopwatch.StartNew();
            while (!GrabIsFree() && clock.ElapsedMilliseconds < 20_000) Thread.Sleep(50);

            Assert.That(GrabIsFree(), Is.True);
            Assert.That(clock.ElapsedMilliseconds, Is.GreaterThan(X11PointerHold.MaximumWaitMilliseconds - 500), "not too early");
            Assert.That(WaitFor(() => _lost == 1), Is.True, "the window is told when it answers again");
        }

        private X11PointerHold NewHold()
        {
            X11PointerHold hold = new X11PointerHold(_window, work => _work.Enqueue(work), _name);
            hold.OnMoved += (x, y, left, middle, right) =>
            {
                _x += x;
                _y += y;
                _buttons = (left, middle, right);
            };
            hold.OnLost += () => _lost++;
            return hold;
        }

        private bool Take()
        {
            return _hold.Hold(new PixelRect(WindowX, WindowY, WindowWidth, WindowHeight),
                new PixelPoint(WindowX + WindowWidth / 2, WindowY + WindowHeight / 2));
        }

        private void Push(int x, int y, int times)
        {
            for (int i = 0; i < times; i++) XTestFakeRelativeMotionEvent(_display, x, y, 0);
            XSync(_display, 0);
        }

        private void Button(uint button, bool down)
        {
            XTestFakeButtonEvent(_display, button, down ? 1 : 0, 0);
            XSync(_display, 0);
        }

        private (int X, int Y) Place()
        {
            XQueryPointer(_display, _root, out _, out _, out int x, out int y, out _, out _, out _);
            return (x, y);
        }

        private bool InWindow()
        {
            (int x, int y) = Place();
            return x >= WindowX && x < WindowX + WindowWidth && y >= WindowY && y < WindowY + WindowHeight;
        }

        // XFixesCursorImage: width at 4, height at 6, pixels at 24, one long for each.
        private bool PointerIsShown()
        {
            XSync(_display, 0);
            IntPtr image = XFixesGetCursorImage(_display);
            Assert.That(image, Is.Not.EqualTo(IntPtr.Zero), "precondition: the server tells the shape");
            int dots = Marshal.ReadInt16(image, 4) * Marshal.ReadInt16(image, 6);
            IntPtr pixels = Marshal.ReadIntPtr(image, 24);
            bool shown = false;
            for (int i = 0; i < dots; i++) shown |= Marshal.ReadInt32(pixels, 8 * i) != 0;
            XFree(image);
            return shown;
        }

        private bool GrabIsFree()
        {
            int result = XGrabPointer(_display, _root, 0, 4, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (result == 0) XUngrabPointer(_display, IntPtr.Zero);
            XSync(_display, 0);
            return result == 0;
        }

        private void Pump(int milliseconds)
        {
            WaitFor(() => false, milliseconds);
        }

        private bool WaitFor(Func<bool> done, int milliseconds = 10_000)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (true)
            {
                while (_work.TryDequeue(out PointerHoldWork? work)) work();
                if (done()) return true;
                if (clock.ElapsedMilliseconds > milliseconds) return false;
                Thread.Sleep(5);
            }
        }

        [DllImport(X11)]
        private static extern IntPtr XOpenDisplay([MarshalAs(UnmanagedType.LPStr)] string name);

        [DllImport(X11)]
        private static extern int XCloseDisplay(IntPtr display);

        [DllImport(X11)]
        private static extern IntPtr XDefaultRootWindow(IntPtr display);

        [DllImport(X11)]
        private static extern IntPtr XCreateSimpleWindow(IntPtr display, IntPtr parent, int x, int y, uint width, uint height, uint border, nuint borderColour, nuint background);

        [DllImport(X11)]
        private static extern int XMapWindow(IntPtr display, IntPtr window);

        [DllImport(X11)]
        private static extern int XSync(IntPtr display, int discard);

        [DllImport(X11)]
        private static extern int XWarpPointer(IntPtr display, IntPtr from, IntPtr to, int fromX, int fromY, uint fromWidth, uint fromHeight, int x, int y);

        [DllImport(X11)]
        private static extern int XQueryPointer(IntPtr display, IntPtr window, out IntPtr root, out IntPtr child, out int rootX, out int rootY, out int x, out int y, out uint mask);

        [DllImport(X11)]
        private static extern int XGrabPointer(IntPtr display, IntPtr window, int ownerEvents, uint eventMask, int pointerMode, int keyboardMode, IntPtr confineTo, IntPtr cursor, IntPtr time);

        [DllImport(X11)]
        private static extern int XUngrabPointer(IntPtr display, IntPtr time);

        [DllImport(X11)]
        private static extern int XDefineCursor(IntPtr display, IntPtr window, IntPtr cursor);

        [DllImport(X11)]
        private static extern IntPtr XCreateFontCursor(IntPtr display, uint shape);

        [DllImport(X11)]
        private static extern int XFree(IntPtr data);

        [DllImport("libXfixes.so.3")]
        private static extern IntPtr XFixesGetCursorImage(IntPtr display);

        [DllImport(XTest)]
        private static extern int XTestFakeRelativeMotionEvent(IntPtr display, int x, int y, nuint delay);

        [DllImport(XTest)]
        private static extern int XTestFakeButtonEvent(IntPtr display, uint button, int down, nuint delay);
    }
}
