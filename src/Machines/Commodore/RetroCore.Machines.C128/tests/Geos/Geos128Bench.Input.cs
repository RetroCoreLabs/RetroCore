//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Printing;
using System;
using System.Globalization;
using NUnit.Framework;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// The part of the bench that works GEOS by hand: the 1351 mouse, key presses with the
    /// Commodore key, and waiting for a part of the picture to change.
    /// </summary>
    internal sealed partial class Geos128Bench
    {
        // ── Constants ──

        // Where GEOS keeps the pointer: mouseXPos (two bytes, low first) and mouseYPos (one
        // byte). Source: inc/geossym.inc of the GEOS source, "mouseXPos = $3a", "mouseYPos = $3c".
        private const uint GeosMouseXPos = 0x3A;
        private const uint GeosMouseYPos = 0x3C;

        // System clock ticks one mouse count takes to reach the POT lines: the mouse lets one
        // count out every DefaultSamplesPerCount samples of CyclesPerSample cycles.
        private const int TicksPerMouseCount = Commodore1351Mouse.CyclesPerSample * Commodore1351Mouse.DefaultSamplesPerCount;

        // Counts sent in one go while the pointer is far from where it must be. Our choice:
        // fewer than the counts one 50-a-second scan of the driver can see without the 6-bit
        // counter wrapping (31), and they are out (12 ms) before the next scan but one.
        private const int MouseStepCounts = 12;

        // The pointer is "far" when more than this many pixels are left. Our choice.
        private const int MouseFarPixels = 40;

        // How often MovePointerTo looks and corrects before it gives up. 640 pixels need about
        // 50 far steps and 40 single ones.
        private const int MouseMaxCorrections = 400;

        // JoystickPointerTo: how close is close enough (the driver speeds up and slows down, so
        // one exact pixel cannot be asked for), and how often it corrects before it gives up.
        private const int JoystickNearEnough = 2;
        private const int JoystickMaxCorrections = 600;

        // ── Fields ──

        private int _columns;
        private LleDriveBoard? _secondDrive;
        private bool _mouseButton;

        // ── Properties ──

        /// <summary>
        /// Gets or sets which screen the test works on: 80 for the VDC's, 40 for the VIC's.
        /// Starts as the 40/80 key of the options; a test sets it after GEOS switched screens.
        /// </summary>
        public int Columns
        {
            get => _columns;
            set => _columns = value;
        }

        /// <summary>
        /// Gets the MPS-803 on device 4 (see <see cref="Geos128BenchOptions.Printer"/>), or
        /// <c>null</c> when the run has no printer.
        /// </summary>
        public PortPrinter? PrinterDevice
        {
            get
            {
                IPrinterMachine printers = _machine;
                for (int i = 0; i < printers.Printers.Count; i++)
                {
                    if (printers.Printers[i] is PortPrinter printer)
                    {
                        return printer;
                    }
                }
                return null;
            }
        }

        /// <summary>Gets the second real-ROM drive (device 9), or <c>null</c>.</summary>
        public LleDriveBoard? SecondDrive => _secondDrive;

        /// <summary>Gets the pointer's X position as GEOS holds it (mouseXPos).</summary>
        public int PointerX => _machine.Peek(GeosMouseXPos) | (_machine.Peek(GeosMouseXPos + 1) << 8);

        /// <summary>Gets the pointer's Y position as GEOS holds it (mouseYPos).</summary>
        public int PointerY => _machine.Peek(GeosMouseYPos);

        // ── Public methods ──

        /// <summary>
        /// Moves the 1351 mouse by a number of counts through the machine's pointer input (the
        /// call a host makes for a mouse movement) and runs the machine until the mouse has let
        /// all of them out on its POT lines, plus two frames for GEOS to read them.
        /// </summary>
        /// <param name="deltaX">Counts to the right (negative: left).</param>
        /// <param name="deltaY">Counts down (negative: up).</param>
        public void MoveMouse(int deltaX, int deltaY)
        {
            IPointerInputMachine pointer = _machine;
            pointer.MovePointer(deltaX, deltaY, _mouseButton, false);
            int counts = Math.Max(Math.Abs(deltaX), Math.Abs(deltaY));
            RunTicks(((long)counts * TicksPerMouseCount) + (2 * FrameTicks));
        }

        /// <summary>
        /// Moves the mouse until GEOS's own pointer position (mouseXPos, mouseYPos) is as near
        /// to the one asked for as one mouse count allows: looks where the pointer is, moves
        /// the mouse towards the place, looks again.
        /// </summary>
        /// <remarks>
        /// GEOS does not move the pointer one pixel per mouse count. The driver
        /// <c>128 COMM 1351</c> doubles the count and then halves it again or not by the pointer
        /// speed of the preferences (maxMouseSpeed, $8501; driver code at $FE2F-$FE56, read from
        /// the disk), and doubles X once more on the 80-column screen ($FD8E-$FD95). Measured at
        /// the speed the boot disk comes with: one count is 4 pixels in X and 2 in Y on the
        /// 80-column screen. So the method learns the pixels per count from its own steps and
        /// stops when the pointer is less than half such a step from the place.
        /// </remarks>
        /// <param name="x">GEOS screen X to reach.</param>
        /// <param name="y">GEOS screen Y to reach.</param>
        /// <returns><c>true</c> when the pointer is within one count of the place.</returns>
        public bool MovePointerTo(int x, int y)
        {
            int perCountX = 1;
            int perCountY = 1;
            for (int i = 0; i < MouseMaxCorrections; i++)
            {
                int dx = x - PointerX;
                int dy = y - PointerY;
                int stepX = Math.Abs(dx) * 2 > perCountX ? MouseStep(dx) : 0;
                int stepY = Math.Abs(dy) * 2 > perCountY ? MouseStep(dy) : 0;
                if (stepX == 0 && stepY == 0)
                {
                    return true;
                }
                int beforeX = PointerX;
                int beforeY = PointerY;
                MoveMouse(stepX, stepY);
                if (Math.Abs(stepX) == 1 && PointerX != beforeX)
                {
                    perCountX = Math.Abs(PointerX - beforeX);
                }
                if (Math.Abs(stepY) == 1 && PointerY != beforeY)
                {
                    perCountY = Math.Abs(PointerY - beforeY);
                }
            }
            return false;
        }

        /// <summary>
        /// Moves GEOS's pointer with the joystick in control port 1 until its position (mouseXPos,
        /// mouseYPos) is within two pixels of the one asked for: looks where the pointer is,
        /// holds the stick towards the place (ten frames while far, one frame when near), lets
        /// go, looks again. For a GEOS that runs its joystick driver.
        /// </summary>
        /// <param name="x">GEOS screen X to reach.</param>
        /// <param name="y">GEOS screen Y to reach.</param>
        /// <returns><c>true</c> when the pointer is within two pixels of the place.</returns>
        public bool JoystickPointerTo(int x, int y)
        {
            for (int i = 0; i < JoystickMaxCorrections; i++)
            {
                int dx = x - PointerX;
                int dy = y - PointerY;
                if (Math.Abs(dx) <= JoystickNearEnough && Math.Abs(dy) <= JoystickNearEnough)
                {
                    return true;
                }
                ControllerDirections directions = ControllerDirections.None;
                if (Math.Abs(dx) > JoystickNearEnough)
                {
                    directions |= dx > 0 ? ControllerDirections.Right : ControllerDirections.Left;
                }
                if (Math.Abs(dy) > JoystickNearEnough)
                {
                    directions |= dy > 0 ? ControllerDirections.Down : ControllerDirections.Up;
                }
                bool far = Math.Abs(dx) > MouseFarPixels || Math.Abs(dy) > MouseFarPixels;
                HoldJoystick(directions, fire: false, (far ? 10 : 1) * FrameTicks);

                // The driver lets the pointer run on a little after the stick is let go.
                RunTicks(6 * FrameTicks);
            }
            return Math.Abs(x - PointerX) <= JoystickNearEnough && Math.Abs(y - PointerY) <= JoystickNearEnough;
        }

        /// <summary>One press of the joystick button in control port 1: down five frames, up five.</summary>
        public void JoystickClick()
        {
            HoldJoystick(ControllerDirections.None, fire: true, 5 * FrameTicks);
            RunTicks(5 * FrameTicks);
        }

        /// <summary>
        /// Presses or lets go of the left mouse button and runs four frames, so GEOS's
        /// 50-a-second scan sees the change.
        /// </summary>
        /// <param name="down"><c>true</c> to press.</param>
        public void MouseButton(bool down)
        {
            _mouseButton = down;
            IPointerInputMachine pointer = _machine;
            pointer.MovePointer(0, 0, down, false);
            RunTicks(4 * FrameTicks);
        }

        /// <summary>One click of the left mouse button: down four frames, up four frames.</summary>
        public void MouseClick()
        {
            MouseButton(true);
            MouseButton(false);
        }

        /// <summary>Two clicks one after the other, 16 frames in all: a GEOS double click.</summary>
        public void MouseDoubleClick()
        {
            MouseClick();
            MouseClick();
        }

        /// <summary>
        /// Presses a key while another is held (for example the Commodore key, host key
        /// <see cref="HostKey.Tab"/> on this machine's keyboard, with a letter).
        /// </summary>
        /// <param name="held">The key held down first.</param>
        /// <param name="key">The key pressed while it is held.</param>
        public void PressWith(HostKey held, HostKey key)
        {
            IInputMachine input = _machine;
            input.KeyDown(held);
            RunTicks(2 * FrameTicks);
            input.KeyDown(key);
            RunTicks(4 * FrameTicks);
            input.KeyUp(key);
            RunTicks(2 * FrameTicks);
            input.KeyUp(held);
            RunTicks(4 * FrameTicks);
        }

        /// <summary>Presses one key for four frames.</summary>
        /// <param name="key">The key.</param>
        public void Press(HostKey key)
        {
            IInputMachine input = _machine;
            input.KeyDown(key);
            RunTicks(4 * FrameTicks);
            input.KeyUp(key);
            RunTicks(4 * FrameTicks);
        }

        /// <summary>
        /// Gives the shape checksum of a rectangle of the screen the test works on
        /// (<see cref="Columns"/>), in GEOS screen coordinates.
        /// </summary>
        /// <param name="left">Left edge.</param>
        /// <param name="top">Top edge.</param>
        /// <param name="width">Width.</param>
        /// <param name="height">Height.</param>
        /// <returns>The checksum, or 0 when the display has no frame.</returns>
        public uint PartChecksum(int left, int top, int width, int height)
        {
            int pictureWidth;
            int pictureHeight;
            uint[]? pixels;
            if (_columns == 40)
            {
                pixels = CaptureVic(out pictureWidth, out pictureHeight);
                left += Geos128DeskTopCheck.Vic40Left;
                top += Geos128DeskTopCheck.Vic40Top;
            }
            else
            {
                pixels = CaptureVdc(out pictureWidth, out pictureHeight);
            }
            if (pixels == null || left + width > pictureWidth || top + height > pictureHeight)
            {
                return 0;
            }
            return Geos128DeskTopCheck.ShapeChecksum(pixels, pictureWidth, left, top, width, height);
        }

        /// <summary>
        /// Runs until a rectangle of the screen no longer has the checksum given, or the time
        /// is up.
        /// </summary>
        /// <param name="left">Left edge, GEOS screen coordinates.</param>
        /// <param name="top">Top edge.</param>
        /// <param name="width">Width.</param>
        /// <param name="height">Height.</param>
        /// <param name="before">The checksum the rectangle has now.</param>
        /// <param name="timeoutTicks">The longest emulated time to wait.</param>
        /// <returns><c>true</c> when the rectangle changed.</returns>
        public bool WaitForPartChange(int left, int top, int width, int height, uint before, long timeoutTicks)
        {
            long deadline = Ticks + timeoutTicks;
            while (Ticks < deadline)
            {
                if (PartChecksum(left, top, width, height) != before)
                {
                    return true;
                }
                RunTicks(5 * FrameTicks);
            }
            return PartChecksum(left, top, width, height) != before;
        }

        /// <summary>
        /// Runs in steps until the machine is at rest (same pictures and a silent serial bus,
        /// three steps in a row) or the time is up, with a sample and pictures after each step.
        /// </summary>
        /// <param name="timeoutTicks">The longest emulated time to wait.</param>
        /// <returns><c>true</c> when the machine came to rest.</returns>
        public bool RunToRest(long timeoutTicks)
        {
            long deadline = Ticks + timeoutTicks;
            int first = _samples.Count;
            while (Ticks < deadline)
            {
                RunTicks(_options.StepTicks);
                Geos128Sample sample = TakeSample("step");
                TestContext.Progress.WriteLine(Describe(sample));
                if (_samples.Count - first >= 4 && AtRest(3))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Runs until no serial bus line has changed for a length of emulated time (the disk
        /// work is over), or the time is up. For screens that never stand still, such as one
        /// with a running clock, where <see cref="RunToRest"/> cannot be used.
        /// </summary>
        /// <param name="quietTicks">How long the bus must stay silent.</param>
        /// <param name="timeoutTicks">The longest emulated time to wait.</param>
        /// <returns><c>true</c> when the bus went quiet in time.</returns>
        public bool WaitForQuietBus(long quietTicks, long timeoutTicks)
        {
            long deadline = Ticks + timeoutTicks;
            long edges = _busEdgesTotal;
            long quietSince = Ticks;
            while (Ticks < deadline)
            {
                RunTicks(5 * FrameTicks);
                if (_busEdgesTotal != edges)
                {
                    edges = _busEdgesTotal;
                    quietSince = Ticks;
                }
                else if (Ticks - quietSince >= quietTicks)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Takes a sample with pictures and writes one step line into the report with the
        /// picture of the screen the test works on.
        /// </summary>
        /// <param name="what">A word for the picture file names.</param>
        /// <param name="sent">What the test did.</param>
        /// <param name="seen">What it found.</param>
        /// <returns>Full path of the picture of the screen the test works on, or <c>null</c>.</returns>
        public string? Shot(string what, string sent, string seen)
        {
            Geos128Sample s = TakeSample(what);
            string? picture = PictureOfChosenScreen(s);
            OsTestReport.Current?.Step(sent, seen + " (pointer " + PointerX.ToString(CultureInfo.InvariantCulture) + ","
                + PointerY.ToString(CultureInfo.InvariantCulture) + ", drive writes so far "
                + _driveWriteSwitchesTotal.ToString(CultureInfo.InvariantCulture) + ")", picture);
            TestContext.Progress.WriteLine(what + ": " + sent + " -> " + seen + " " + Describe(s));
            return picture;
        }

        // ── Private methods ──

        // The counts to send for a distance left: a full step while far, one count when near.
        private static int MouseStep(int pixelsLeft)
        {
            if (pixelsLeft == 0)
            {
                return 0;
            }
            int size = Math.Abs(pixelsLeft) > MouseFarPixels ? MouseStepCounts : 1;
            return pixelsLeft > 0 ? size : -size;
        }
    }
}
