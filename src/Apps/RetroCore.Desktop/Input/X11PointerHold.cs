//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

using Avalonia;

using RetroCore.Common;

namespace RetroCore.Desktop.Input
{
    /// <summary>
    /// Work the pointer lock wants done on the UI thread.
    /// </summary>
    public delegate void PointerHoldWork();

    /// <summary>
    /// Runs work on the UI thread, later.
    /// </summary>
    /// <param name="work">
    /// The work.
    /// </param>
    public delegate void PointerHoldPoster(PointerHoldWork work);

    /// <summary>
    /// Holds the pointer on X11, and under Wayland through XWayland.
    /// </summary>
    /// <remarks>
    /// <para><b>How</b></para>
    /// The pointer is grabbed with the window as its limit and with an empty picture as its shape,
    /// and the moves are read as raw movement (XInput 2, XI_RawMotion). Raw movement goes on when the
    /// pointer stands at the edge of the window, so nothing has to be put back on the centre: no move
    /// is lost between a move and a put-back, and no put-back has to be told from a move.
    /// <para><b>XWayland</b></para>
    /// A program under Wayland cannot move the pointer. XWayland locks it for the program instead,
    /// and passes on the movement alone, when three things hold: the shape of the pointer is empty,
    /// the pointer has a window as its limit, and it is in that window (xwayland-input.c,
    /// xwl_seat_maybe_lock_on_hidden_cursor, version 24.1.10: "Some clients use hidden
    /// cursor+confineTo+relative motion to implement infinite panning"). The grab gives all three. A
    /// move of the pointer (XWarpPointer) also makes it lock, but only while the shape is empty.
    /// <para><b>Never a stuck pointer</b></para>
    /// The grab is made on a connection of its own, closed when the pointer is let go. The X server
    /// ends a grab when its connection goes, so a program that ends or fails gives the pointer back
    /// in every case. A window thread that hangs cannot see the release key; when it has not taken a
    /// report for <see cref="MaximumWaitMilliseconds"/>, the reading thread lets the pointer go.
    /// </remarks>
    public sealed class X11PointerHold : IRealPointerLock
    {
        /// <summary>
        /// How long the UI thread may leave a report lying before the pointer is let go.
        /// </summary>
        public const int MaximumWaitMilliseconds = 2_000;

        // How often the reading thread looks at the clock when nothing comes from the server.
        private const int PollMilliseconds = 200;

        private const int ButtonPress = 4;
        private const int ButtonRelease = 5;
        private const int GenericEvent = 35;
        private const int XiRawMotion = 17;
        private const int XiAllMasterDevices = 1;
        private const int XiValuatorClass = 2;
        private const int XiModeAbsolute = 1;
        private const uint ButtonMasks = (1 << 2) | (1 << 3);   // ButtonPressMask, ButtonReleaseMask
        private const int GrabModeAsync = 1;
        private const int LeftButton = 1;
        private const int MiddleButton = 2;
        private const int RightButton = 3;

        private readonly IntPtr _window;
        private readonly PointerHoldPoster _post;
        private readonly string? _displayName;

        // Every call on the connection, and every field below, is under this lock: the UI thread
        // takes and lets go, the reading thread reads.
        private readonly object _gate = new object();
        private readonly List<Report> _reports = new List<Report>();
        private readonly Dictionary<int, Axes> _devices = new Dictionary<int, Axes>();
        private IntPtr _display;
        private int _inputExtension;
        private PixelPoint _centre;
        private int _buttons;
        private bool _held;
        private bool _posted;
        private long _postedAt;
        private int _hold;      // counts the holds, so a late report of an old one is known

        /// <summary>
        /// Makes a lock for a window. It touches nothing until <see cref="Hold"/>.
        /// </summary>
        /// <param name="window">
        /// The X11 window the pointer is held in.
        /// </param>
        /// <param name="post">
        /// Runs work on the UI thread.
        /// </param>
        /// <param name="displayName">
        /// The X server, or null for the one the environment names (DISPLAY).
        /// </param>
        public X11PointerHold(IntPtr window, PointerHoldPoster post, string? displayName = null)
        {
            _window = window;
            _post = post ?? throw new ArgumentNullException(nameof(post));
            _displayName = displayName;
        }

        /// <inheritdoc/>
        public event HeldPointerMoved? OnMoved;

        /// <inheritdoc/>
        public event HeldPointerLost? OnLost;

        /// <inheritdoc/>
        public bool ReportsMoves => true;

        /// <inheritdoc/>
        public bool Hold(PixelRect picture, PixelPoint centre)
        {
            lock (_gate)
            {
                if (_held) return true;
                try
                {
                    if (!Open()) return false;
                }
                catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
                {
                    Logger.Log("[MOUSE] The mouse cannot be held: " + ex.Message, Logger.LogLevel.Warning);
                    return false;
                }

                _centre = centre;
                _held = true;
                _buttons = 0;
                _posted = false;
                _reports.Clear();
                _devices.Clear();
                _hold++;
                int hold = _hold;
                Thread reader = new Thread(() => ReadUntilLetGo(hold)) { IsBackground = true, Name = "Held mouse" };
                reader.Start();
                return true;
            }
        }

        /// <inheritdoc/>
        public void PutBack(PixelPoint centre)
        {
        }

        /// <inheritdoc/>
        public void LetGo()
        {
            lock (_gate)
            {
                Close();
            }
        }

        // Opens the connection and grabs the pointer. On false everything is closed again.
        private bool Open()
        {
            // The layouts read below are those of a 64-bit program.
            if (IntPtr.Size != 8) return false;
            _display = XOpenDisplay(_displayName);
            if (_display == IntPtr.Zero) return false;

            int major = 2;
            int minor = 2;
            if (XQueryExtension(_display, "XInputExtension", out _inputExtension, out _, out _) == 0
                || XIQueryVersion(_display, ref major, ref minor) != 0)
            {
                Logger.Log("[MOUSE] The mouse cannot be held: the X server has no XInput 2.", Logger.LogLevel.Warning);
                CloseConnection();
                return false;
            }

            IntPtr root = XDefaultRootWindow(_display);
            SelectRawMotion(root);

            // A shape with no dot set: the server then shows no pointer, and XWayland takes the
            // pointer as hidden.
            byte[] noDots = { 0 };
            IntPtr dots = XCreateBitmapFromData(_display, root, noDots, 1, 1);
            byte[] black = new byte[16];
            IntPtr empty = XCreatePixmapCursor(_display, dots, dots, black, black, 0, 0);
            int result = XGrabPointer(_display, _window, 0, ButtonMasks, GrabModeAsync, GrabModeAsync, _window, empty, IntPtr.Zero);
            XFreeCursor(_display, empty);
            XFreePixmap(_display, dots);
            if (result != 0)
            {
                // Usually a button is down, and its window has the pointer until it is let go.
                Logger.Log("[MOUSE] The mouse was not taken: another window has it (" + result + ").", Logger.LogLevel.Device);
                CloseConnection();
                return false;
            }
            XFlush(_display);
            return true;
        }

        private void SelectRawMotion(IntPtr root)
        {
            byte[] bits = new byte[4];
            bits[XiRawMotion >> 3] = 1 << (XiRawMotion & 7);
            GCHandle pinned = GCHandle.Alloc(bits, GCHandleType.Pinned);
            try
            {
                EventMask mask = new EventMask { Device = XiAllMasterDevices, Length = bits.Length, Bits = pinned.AddrOfPinnedObject() };
                XISelectEvents(_display, root, ref mask, 1);
            }
            finally
            {
                pinned.Free();
            }
        }

        // Puts the pointer on the centre of the picture, where the user looks for it, and frees it.
        private void Close()
        {
            if (!_held) return;
            _held = false;
            IntPtr root = XDefaultRootWindow(_display);
            XWarpPointer(_display, IntPtr.Zero, root, 0, 0, 0, 0, _centre.X - 1, _centre.Y);
            XUngrabPointer(_display, IntPtr.Zero);
            // One more dot after the grab is gone: this move the window sees, so it knows at once
            // where the pointer is.
            XWarpPointer(_display, IntPtr.Zero, root, 0, 0, 0, 0, _centre.X, _centre.Y);
            CloseConnection();
        }

        private void CloseConnection()
        {
            XCloseDisplay(_display);
            _display = IntPtr.Zero;
        }

        private void ReadUntilLetGo(int hold)
        {
            IntPtr buffer = Marshal.AllocHGlobal(24 * 8);    // XEvent: a union of 24 longs
            try
            {
                while (true)
                {
                    PollDescriptor wait;
                    lock (_gate)
                    {
                        if (!_held || hold != _hold) return;
                        while (XPending(_display) > 0) ReadOne(buffer);
                        if (_posted && Environment.TickCount64 - _postedAt > MaximumWaitMilliseconds)
                        {
                            Logger.Log("[MOUSE] The window does not answer, so the mouse is given back.", Logger.LogLevel.Warning);
                            Close();
                            _post(() => OnLost?.Invoke());
                            return;
                        }
                        wait = new PollDescriptor { Descriptor = XConnectionNumber(_display), Events = 1 };   // POLLIN
                    }
                    // Outside the lock, so letting go never waits. If the connection is closed now, the
                    // wait ends at the latest after its time, and the check above ends the thread.
                    poll(ref wait, 1, PollMilliseconds);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private void ReadOne(IntPtr xevent)
        {
            XNextEvent(_display, xevent);
            int type = Marshal.ReadInt32(xevent);
            if (type == ButtonPress || type == ButtonRelease)
            {
                int button = Marshal.ReadInt32(xevent, 84);     // XButtonEvent.button
                if (button < LeftButton || button > RightButton) return;    // the wheel is no button of the machine
                if (type == ButtonPress) _buttons |= 1 << button;
                else _buttons &= ~(1 << button);
                Add(0, 0);
                return;
            }

            // XGenericEventCookie: extension at 32, evtype at 36, data at 48.
            if (type != GenericEvent || Marshal.ReadInt32(xevent, 32) != _inputExtension) return;
            if (XGetEventData(_display, xevent) == 0) return;
            if (Marshal.ReadInt32(xevent, 36) == XiRawMotion) ReadRawMotion(Marshal.ReadIntPtr(xevent, 48));
            XFreeEventData(_display, xevent);
        }

        // XIRawEvent: sourceid at 52, then the valuators: mask_len at 64, mask at 72, values at 80.
        // "values" are the moves with the user's mouse speed applied, as on Windows; "raw_values"
        // behind them are without it.
        private void ReadRawMotion(IntPtr raw)
        {
            int source = Marshal.ReadInt32(raw, 52);
            int maskLength = Marshal.ReadInt32(raw, 64);
            IntPtr mask = Marshal.ReadIntPtr(raw, 72);
            IntPtr values = Marshal.ReadIntPtr(raw, 80);
            if (maskLength == 0) return;
            byte present = Marshal.ReadByte(mask);
            Axes axes = AxesOf(source);
            int at = 0;
            double x = 0;
            double y = 0;
            if ((present & 1) != 0) x = axes.X.Move(BitConverter.Int64BitsToDouble(Marshal.ReadInt64(values, 8 * at++)));
            if ((present & 2) != 0) y = axes.Y.Move(BitConverter.Int64BitsToDouble(Marshal.ReadInt64(values, 8 * at)));
            if (x != 0 || y != 0) Add(x, y);
        }

        // A mouse gives how far it moved. A tablet, or the mouse of a virtual computer, gives where it
        // is in its own units; the move is then the difference to the place before.
        private Axes AxesOf(int device)
        {
            if (_devices.TryGetValue(device, out Axes? known)) return known;
            int screen = XDefaultScreen(_display);
            Axes axes = new Axes();
            IntPtr info = XIQueryDevice(_display, device, out int count);
            if (info != IntPtr.Zero)
            {
                // XIDeviceInfo: num_classes at 28, classes at 32.
                int classes = count > 0 ? Marshal.ReadInt32(info, 28) : 0;
                for (int i = 0; i < classes; i++)
                {
                    // XIValuatorClassInfo: type at 0, number at 8, min at 24, max at 32, mode at 52.
                    IntPtr one = Marshal.ReadIntPtr(Marshal.ReadIntPtr(info, 32), 8 * i);
                    int number = Marshal.ReadInt32(one, 8);
                    if (Marshal.ReadInt32(one) != XiValuatorClass || number > 1 || Marshal.ReadInt32(one, 52) != XiModeAbsolute) continue;
                    double range = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(one, 32)) - BitConverter.Int64BitsToDouble(Marshal.ReadInt64(one, 24));
                    int pixels = number == 0 ? XDisplayWidth(_display, screen) : XDisplayHeight(_display, screen);
                    (number == 0 ? axes.X : axes.Y).GivesPlaces(range > 0 ? pixels / range : 1);
                }
                XIFreeDeviceInfo(info);
            }
            _devices[device] = axes;
            return axes;
        }

        // Moves with the same buttons are added up until the UI thread takes them, so a fast mouse
        // never fills its queue.
        private void Add(double x, double y)
        {
            int last = _reports.Count - 1;
            if (last >= 0 && _reports[last].Buttons == _buttons)
            {
                Report sum = _reports[last];
                sum.X += x;
                sum.Y += y;
                _reports[last] = sum;
            }
            else
            {
                _reports.Add(new Report { X = x, Y = y, Buttons = _buttons });
            }
            if (_posted) return;
            _posted = true;
            _postedAt = Environment.TickCount64;
            int hold = _hold;
            _post(() => HandOver(hold));
        }

        // On the UI thread.
        private void HandOver(int hold)
        {
            Report[] reports;
            lock (_gate)
            {
                if (hold != _hold) return;
                _posted = false;
                if (!_held) return;
                reports = _reports.ToArray();
                _reports.Clear();
            }
            for (int i = 0; i < reports.Length; i++)
            {
                int buttons = reports[i].Buttons;
                OnMoved?.Invoke(reports[i].X, reports[i].Y,
                    (buttons & (1 << LeftButton)) != 0, (buttons & (1 << MiddleButton)) != 0, (buttons & (1 << RightButton)) != 0);
            }
        }

        private struct Report
        {
            public double X;
            public double Y;
            public int Buttons;
        }

        private sealed class Axes
        {
            public Axis X { get; } = new Axis();

            public Axis Y { get; } = new Axis();
        }

        private sealed class Axis
        {
            private bool _places;
            private double _scale = 1;
            private double? _before;

            public void GivesPlaces(double pixelsPerUnit)
            {
                _places = true;
                _scale = pixelsPerUnit;
            }

            public double Move(double value)
            {
                if (!_places) return value;
                double move = _before == null ? 0 : (value - _before.Value) * _scale;
                _before = value;
                return move;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EventMask
        {
            public int Device;
            public int Length;
            public IntPtr Bits;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PollDescriptor
        {
            public int Descriptor;
            public short Events;
            public short Returned;
        }

        private const string X11 = "libX11.so.6";
        private const string Xi = "libXi.so.6";

        [DllImport(X11)]
        private static extern IntPtr XOpenDisplay([MarshalAs(UnmanagedType.LPStr)] string? name);

        [DllImport(X11)]
        private static extern int XCloseDisplay(IntPtr display);

        [DllImport(X11)]
        private static extern IntPtr XDefaultRootWindow(IntPtr display);

        [DllImport(X11)]
        private static extern int XDefaultScreen(IntPtr display);

        [DllImport(X11)]
        private static extern int XDisplayWidth(IntPtr display, int screen);

        [DllImport(X11)]
        private static extern int XDisplayHeight(IntPtr display, int screen);

        [DllImport(X11)]
        private static extern int XConnectionNumber(IntPtr display);

        [DllImport(X11)]
        private static extern int XQueryExtension(IntPtr display, [MarshalAs(UnmanagedType.LPStr)] string name, out int major, out int firstEvent, out int firstError);

        [DllImport(X11)]
        private static extern IntPtr XCreateBitmapFromData(IntPtr display, IntPtr drawable, byte[] data, uint width, uint height);

        [DllImport(X11)]
        private static extern IntPtr XCreatePixmapCursor(IntPtr display, IntPtr source, IntPtr mask, byte[] foreground, byte[] background, uint x, uint y);

        [DllImport(X11)]
        private static extern int XFreeCursor(IntPtr display, IntPtr cursor);

        [DllImport(X11)]
        private static extern int XFreePixmap(IntPtr display, IntPtr pixmap);

        [DllImport(X11)]
        private static extern int XGrabPointer(IntPtr display, IntPtr window, int ownerEvents, uint eventMask, int pointerMode, int keyboardMode, IntPtr confineTo, IntPtr cursor, IntPtr time);

        [DllImport(X11)]
        private static extern int XUngrabPointer(IntPtr display, IntPtr time);

        [DllImport(X11)]
        private static extern int XWarpPointer(IntPtr display, IntPtr from, IntPtr to, int fromX, int fromY, uint fromWidth, uint fromHeight, int x, int y);

        [DllImport(X11)]
        private static extern int XFlush(IntPtr display);

        [DllImport(X11)]
        private static extern int XPending(IntPtr display);

        [DllImport(X11)]
        private static extern int XNextEvent(IntPtr display, IntPtr xevent);

        [DllImport(X11)]
        private static extern int XGetEventData(IntPtr display, IntPtr cookie);

        [DllImport(X11)]
        private static extern void XFreeEventData(IntPtr display, IntPtr cookie);

        [DllImport(Xi)]
        private static extern int XIQueryVersion(IntPtr display, ref int major, ref int minor);

        [DllImport(Xi)]
        private static extern int XISelectEvents(IntPtr display, IntPtr window, ref EventMask masks, int count);

        [DllImport(Xi)]
        private static extern IntPtr XIQueryDevice(IntPtr display, int device, out int count);

        [DllImport(Xi)]
        private static extern void XIFreeDeviceInfo(IntPtr info);

        [DllImport("libc")]
        private static extern int poll(ref PollDescriptor descriptors, nuint count, int milliseconds);
    }
}
