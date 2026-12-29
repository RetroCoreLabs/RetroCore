//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Hosting;
using RetroCore.Desktop.Input;
using RetroCore.Desktop.Themes;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// One screen of the running machine, with its mouse: draws the picture and sends what the pointer
    /// does in it to the machine.
    /// </summary>
    /// <remarks>
    /// Every screen of a machine is one of these: the main one (<see cref="EmulatorDisplayControl"/>, which
    /// adds the keyboard) and each extra one, in a tab or in a window of its own. They share one
    /// <see cref="RetroCore.Hosting.Machines.Input.PointerCapture"/>, because the machine has one mouse.
    /// Pointer motion is sent as distances in dots of this screen; the part of a dot left over counts with
    /// the next move.
    /// </remarks>
    public class MachineScreenControl : FrameSurfaceControl, RetroCore.Hosting.Machines.Input.IHostPointerLock
    {
        /// <summary>The shared mouse capture (TODO item 16), or null until the window sets it.</summary>
        private RetroCore.Hosting.Machines.Input.PointerCapture? _capture;

        /// <summary>The pointer seen last, which a capture holds.</summary>
        private IPointer? _lastIPointer;

        /// <summary>How long to wait between two tries to take the real pointer.</summary>
        private const int HoldRetryMilliseconds = 250;

        /// <summary>
        /// The lock for the window the picture is in, or null when that window has none (a test
        /// without a screen). <see cref="_pointerHoldWindow"/> is the window it was made for.
        /// </summary>
        private IRealPointerLock? _pointerHold;

        /// <summary>The window <see cref="_pointerHold"/> was made for.</summary>
        private global::Avalonia.Controls.TopLevel? _pointerHoldWindow;

        /// <summary>True while a capture holds the real pointer.</summary>
        private bool _realHold;

        /// <summary>True while a capture holds a pointer that is put back on the centre after every move.</summary>
        private bool _realLock;

        /// <summary>
        /// True after a lock that took the pointer over has given it back inside the picture, until
        /// the window sees it there. The window lost sight of the pointer when it was taken, so that
        /// first sight looks like a move into the picture.
        /// </summary>
        private bool _freedInside;

        /// <summary>
        /// When the real pointer may be tried again (<see cref="Environment.TickCount64"/>); 0 when
        /// it was not refused.
        /// </summary>
        private long _nextHoldTry;

        /// <summary>The buttons a lock that reports moves gave last: left, middle, right.</summary>
        private (bool Left, bool Middle, bool Right) _heldButtons;

        /// <summary>Whether the last event of the free or put-back pointer had a button down.</summary>
        private bool _buttonSent;

        /// <summary>The centre of the control in control pixels while <see cref="_realLock"/> holds.</summary>
        private Point _lockCentre;

        /// <summary>The engine receiving input, or <c>null</c> until attached.</summary>
        private EmulationEngine? _engine;

        /// <summary>Last pointer position in control pixels, or <c>null</c> when the pointer is absent.</summary>
        private Point? _lastPointer;

        /// <summary>
        /// True while the host pointer is over this control.
        /// </summary>
        private bool _pointerIsOver;

        /// <summary>The captured pointer while a grab is held, else null.</summary>
        private IPointer? _grabPointer;

        /// <summary>
        /// Reports that the pointer grab was taken or given up.
        /// </summary>
        /// <param name="grabbed">
        /// <see langword="true"/> when the machine now holds the pointer.
        /// </param>
        public delegate void PointerGrabChangedHandler(bool grabbed);

        /// <summary>
        /// Raised when the pointer grab is taken or released, so the host can say so.
        /// </summary>
        /// <remarks>
        /// A grab with nothing on screen to announce it is a trap: the pointer stops behaving like
        /// a Windows pointer and the user has no idea why, or how to get it back.
        /// </remarks>
        public event PointerGrabChangedHandler? PointerGrabChanged;

        /// <summary>
        /// Whether this screen holds the host pointer for the machine.
        /// </summary>
        /// <value>
        /// <see langword="true"/> while the grab is held.
        /// </value>
        public bool PointerGrabbed
        {
            get { return _grabPointer != null; }
        }

        /// <summary>
        /// Uses the shared mouse capture: it decides when the machine takes the mouse, and the screen the
        /// pointer is in holds the pointer for it (<see cref="Lock"/>).
        /// </summary>
        /// <param name="capture">The capture from the host's services.</param>
        public virtual void UsePointerCapture(RetroCore.Hosting.Machines.Input.PointerCapture capture)
        {
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        }

        /// <summary>
        /// Sets the engine whose machine gets the mouse of this screen.
        /// </summary>
        /// <param name="engine">The engine, or null for none.</param>
        public void SetMouseEngine(EmulationEngine? engine)
        {
            _engine = engine;
        }

        /// <summary>
        /// Gets the engine whose machine gets the mouse of this screen, or null.
        /// </summary>
        protected EmulationEngine? Engine => _engine;

        /// <summary>
        /// Gets a value indicating whether the machine has the mouse, through this screen or another one.
        /// </summary>
        protected bool MachineHasMouse => PointerGrabbed || (_capture != null && _capture.IsCaptured);

        /// <summary>
        /// Raises <see cref="PointerGrabChanged"/>.
        /// </summary>
        /// <param name="grabbed">Whether the machine has the mouse now.</param>
        protected void TellPointerGrab(bool grabbed)
        {
            PointerGrabChanged?.Invoke(grabbed);
        }

        // The machine has one mouse and may have several screens: the one the pointer is in holds it.
        private void HoldHere()
        {
            if (_capture != null && !_capture.IsCaptured && !ReferenceEquals(_capture.HostLock, this)) _capture.HostLock = this;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Holds the pointer: captured by this control so it keeps getting motion, the host arrow
        /// hidden, and in a real window held by the <see cref="IRealPointerLock"/> for that window,
        /// so it can never reach a screen edge (Avalonia has no pointer lock of its own).
        /// </remarks>
        public void Lock()
        {
            IPointer? pointer = _lastIPointer;
            if (pointer != null)
            {
                _grabPointer = pointer;
                pointer.Capture(this);
            }
            _lastPointer = null;
            Cursor = new Cursor(StandardCursorType.None);
            _realLock = false;
            _nextHoldTry = 0;
            HoldRealPointer();
        }

        /// <summary>
        /// Gets or sets what makes the lock for the real pointer. A test puts its own here.
        /// </summary>
        public RealPointerLockMaker PointerLockMaker { get; set; } = RealPointerLocks.For;

        // The lock for the window the picture is in now.
        private IRealPointerLock? PointerHold()
        {
            global::Avalonia.Controls.TopLevel? top = global::Avalonia.Controls.TopLevel.GetTopLevel(this);
            if (top != _pointerHoldWindow)
            {
                _pointerHoldWindow = top;
                _pointerHold = top == null ? null : PointerLockMaker(top);
                if (_pointerHold != null)
                {
                    _pointerHold.OnMoved += TakeHeldMove;
                    _pointerHold.OnLost += LoseHeldPointer;
                }
            }
            return _pointerHold;
        }

        private void HoldRealPointer()
        {
            IRealPointerLock? hold = PointerHold();
            if (hold == null || Bounds.Width <= 2 || Bounds.Height <= 2) return;
            PixelPoint a = this.PointToScreen(new Point(0, 0));
            PixelPoint b = this.PointToScreen(new Point(Bounds.Width, Bounds.Height));
            _lockCentre = new Point(Bounds.Width / 2, Bounds.Height / 2);
            if (!hold.Hold(new PixelRect(a, b), this.PointToScreen(_lockCentre)))
            {
                _nextHoldTry = Environment.TickCount64 + HoldRetryMilliseconds;
                return;
            }
            _nextHoldTry = 0;
            _realHold = true;
            if (hold.ReportsMoves)
            {
                _heldButtons = default;
                return;
            }
            _lastPointer = _lockCentre;
            _realLock = true;
        }

        /// <summary>
        /// Whether the picture may capture the mouse now.
        /// </summary>
        /// <returns>
        /// False for a lock that takes the pointer over while another window has the keyboard: the
        /// release key would go to that window, and nothing would give the mouse back.
        /// </returns>
        private bool MayCaptureNow()
        {
            if (!HasPicture) return false;
            IRealPointerLock? hold = PointerHold();
            return hold == null || !hold.ReportsMoves
                   || _pointerHoldWindow is not global::Avalonia.Controls.Window window || window.IsActive;
        }

        // A move or a button from a lock that reports them itself.
        private void TakeHeldMove(double deltaX, double deltaY, bool left, bool middle, bool right)
        {
            if (!_realHold) return;
            _heldButtons = (left, middle, right);
            double scaling = _pointerHoldWindow?.RenderScaling ?? 1;
            ToGuestMove(deltaX / scaling, deltaY / scaling, out int dx, out int dy);
            EnqueueHeldPointer(dx, dy);
        }

        private void EnqueueHeldPointer(int deltaX, int deltaY)
        {
            _engine?.Input.TryEnqueue(HostInputEvent.Pointer(deltaX, deltaY, _heldButtons.Left, _heldButtons.Right, _heldButtons.Middle));
        }

        // The lock gave the pointer back by itself, so the machine does not have it any more.
        private void LoseHeldPointer()
        {
            if (_realHold) _capture?.FocusLost();
        }

        /// <summary>
        /// Turns a move in control pixels into whole guest pixels and keeps the rest for the next
        /// move, so slow moves still count.
        /// </summary>
        /// <param name="controlX">The move to the right in control pixels.</param>
        /// <param name="controlY">The move down in control pixels.</param>
        /// <param name="guestX">The move to the right in guest pixels.</param>
        /// <param name="guestY">The move down in guest pixels.</param>
        private void ToGuestMove(double controlX, double controlY, out int guestX, out int guestY)
        {
            double x = controlX / RenderScaleX + _pointerRemainderX;
            double y = controlY / RenderScaleY + _pointerRemainderY;
            guestX = (int)Math.Truncate(x);
            guestY = (int)Math.Truncate(y);
            _pointerRemainderX = x - guestX;
            _pointerRemainderY = y - guestY;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A dialog over the window takes the pointer from this control: a lock that has taken the
        /// pointer over must give it back then, or nobody could use the dialog.
        /// </remarks>
        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            if (_realHold && _pointerHold != null && _pointerHold.ReportsMoves) _capture?.FocusLost();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The picture goes from the window (closed, or another tab in front): the mouse is given back.
        /// </remarks>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            if (_realHold && _pointerHold != null && _pointerHold.ReportsMoves) _capture?.FocusLost();
            base.OnDetachedFromVisualTree(e);
        }

        /// <inheritdoc/>
        public void Unlock()
        {
            if (_realHold)
            {
                _realHold = false;
                _realLock = false;
                _pointerHold?.LetGo();
                // With another window in front the pointer really comes back from outside.
                _freedInside = _pointerHold != null && _pointerHold.ReportsMoves
                               && (_pointerHoldWindow as global::Avalonia.Controls.Window)?.IsActive == true;
                if (_heldButtons != default)
                {
                    // Its release goes to the window from now on, so the machine is told here.
                    _heldButtons = default;
                    EnqueueHeldPointer(0, 0);
                }
            }
            if (_grabPointer != null && _grabPointer.Captured == this)
            {
                _grabPointer.Capture(null);
            }
            _grabPointer = null;
            _lastPointer = null;
            LetGoOfSentButtons();
            Cursor = Cursor.Default;
            ApplyCursorForMachine();
        }

        // A button the machine saw go down must come up there: what the pointer does while it is
        // free may not reach the machine any more.
        private void LetGoOfSentButtons()
        {
            if (!_buttonSent) return;
            _buttonSent = false;
            _engine?.Input.TryEnqueue(HostInputEvent.Pointer(0, 0, false, false, false));
        }

        // The machine gets the mouse on the next click, and nothing of it before that.
        private bool WaitsForClick()
        {
            return _capture != null && _capture.WaitsForClick(_engine?.CurrentMachine);
        }

        private bool InPicture(PointerEventArgs e)
        {
            return HasPicture && new Rect(Bounds.Size).Contains(e.GetPosition(this));
        }

        private static bool AnyButtonDown(PointerPointProperties properties)
        {
            return properties.IsLeftButtonPressed || properties.IsRightButtonPressed || properties.IsMiddleButtonPressed;
        }

        /// <summary>Carried sub-pixel horizontal remainder so slow mouse moves still register.</summary>
        private double _pointerRemainderX;

        /// <summary>Carried sub-pixel vertical remainder.</summary>
        private double _pointerRemainderY;

        /// <summary>
        /// Takes focus and enqueues the current button state on a pointer press.
        /// </summary>
        /// <param name="e">
        /// Pointer event data.
        /// </param>
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            Focus();

            // Take the pointer on the first click into the machine. Captured, the control keeps
            // receiving motion even when the host pointer wanders outside it, so the guest cursor
            // no longer falls off the edge mid-drag while the user is still steering by it.
            _lastIPointer = e.Pointer;
            if (_capture == null && _grabPointer == null && WantsPointerGrab())
            {
                _grabPointer = e.Pointer;
                e.Pointer.Capture(this);
                _lastPointer = null;
                PointerGrabChanged?.Invoke(true);
            }

            HoldHere();
            if (WaitsForClick())
            {
                _capture!.ButtonPressed(InPicture(e));
            }
            EnqueuePointer(e, 0, 0);

            base.OnPointerPressed(e);
        }

        /// <summary>
        /// Maps a position in this control's pixel space to a pixel in the guest's framebuffer.
        /// </summary>
        /// <param name="controlPosition">
        /// Position in control pixels.
        /// </param>
        /// <param name="guestX">
        /// Horizontal guest pixel.
        /// </param>
        /// <param name="guestY">
        /// Vertical guest pixel.
        /// </param>
        /// <returns>
        /// <see langword="false"/> when the render transform is not established yet.
        /// </returns>
        /// <remarks>
        /// Undoes the render transform: the centring offset, then the integer scale multiplied by
        /// the pixel-aspect factor. Kept in ONE place because the click path and the absolute
        /// pointer path must agree exactly — two copies of this arithmetic would drift, and a
        /// pointer that lands a pixel away from where clicks land is worse than either alone.
        /// </remarks>
        private bool TryMapToGuestPixel(Point controlPosition, out int guestX, out int guestY)
        {
            if (RenderScaleX <= 0 || RenderScaleY <= 0)
            {
                guestX = 0;
                guestY = 0;
                return false;
            }

            guestX = GuestPixelMapping.ToGuestPixel(controlPosition.X, RenderOffsetX, RenderScaleX);
            guestY = GuestPixelMapping.ToGuestPixel(controlPosition.Y, RenderOffsetY, RenderScaleY);
            return true;
        }

        /// <summary>
        /// Enqueues the updated button state on a pointer release.
        /// </summary>
        /// <param name="e">
        /// Pointer event data.
        /// </param>
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            bool clicked = WaitsForClick()
                && _capture!.ButtonReleased(InPicture(e), AnyButtonDown(e.GetCurrentPoint(this).Properties));
            EnqueuePointer(e, 0, 0);
            base.OnPointerReleased(e);
            if (clicked)
            {
                // After this event: the window lets go of the pointer at its end, which would look
                // as if a dialog had taken it (OnPointerCaptureLost).
                _lastIPointer = e.Pointer;
                Dispatcher.UIThread.Post(TakeAfterClick, DispatcherPriority.Input);
            }
        }

        private void TakeAfterClick()
        {
            if (_capture != null && MayCaptureNow()) _capture.ClickInPicture(_engine?.CurrentMachine);
        }

        /// <summary>
        /// Converts pointer motion to a relative guest-pixel delta and enqueues it.
        /// </summary>
        /// <param name="e">
        /// Pointer event data.
        /// </param>
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            Point position = e.GetPosition(this);
            _lastIPointer = e.Pointer;
            // Moving into the picture captures the mouse when the user chose that (MouseTake.Move).
            if (_capture != null && !_capture.IsCaptured && new Rect(Bounds.Size).Contains(position) && MayCaptureNow())
            {
                HoldHere();
                _capture.PointerInPicture(_engine?.CurrentMachine);
            }
            ApplyCursorForMachine();

            if (_capture != null && _capture.IsCaptured && _nextHoldTry != 0 && Environment.TickCount64 >= _nextHoldTry)
            {
                // Another window had the pointer at the first try (a button was down).
                HoldRealPointer();
            }
            if (_realHold && !_realLock)
            {
                // The lock reports the moves; this one was still on its way when it took the pointer.
                base.OnPointerMoved(e);
                return;
            }

            if (_realLock)
            {
                // The pointer is put back on the centre after each move, so each event's distance
                // from the centre is the whole move; the event the put-back itself causes is 0.
                ToGuestMove(position.X - _lockCentre.X, position.Y - _lockCentre.Y, out int ldx, out int ldy);
                if (position.X != _lockCentre.X || position.Y != _lockCentre.Y)
                {
                    _pointerHold?.PutBack(this.PointToScreen(_lockCentre));
                }
                EnqueuePointer(e, ldx, ldy);
                base.OnPointerMoved(e);
                return;
            }

            if (_lastPointer == null)
            {
                _lastPointer = position;
                base.OnPointerMoved(e);
                return;
            }

            // Convert control-pixel motion to guest pixels by dividing out the per-axis render
            // scale (integer scale × pixel-aspect factor), carrying the sub-pixel remainder so slow
            // drags still move the guest pointer.
            double rawDx = (position.X - _lastPointer.Value.X) / RenderScaleX + _pointerRemainderX;
            double rawDy = (position.Y - _lastPointer.Value.Y) / RenderScaleY + _pointerRemainderY;
            _lastPointer = position;

            int dx = (int)Math.Truncate(rawDx);
            int dy = (int)Math.Truncate(rawDy);
            _pointerRemainderX = rawDx - dx;
            _pointerRemainderY = rawDy - dy;

            EnqueuePointer(e, dx, dy);
            base.OnPointerMoved(e);
        }

        /// <summary>
        /// Enqueues a pointer event with the given guest-pixel delta and current button state.
        /// </summary>
        /// <param name="e">
        /// Pointer event data supplying the button state.
        /// </param>
        /// <param name="deltaX">
        /// Relative horizontal motion in guest pixels.
        /// </param>
        /// <param name="deltaY">
        /// Relative vertical motion in guest pixels.
        /// </param>
        private void EnqueuePointer(PointerEventArgs e, int deltaX, int deltaY)
        {
            EmulationEngine? engine = _engine;
            if (engine == null)
            {
                return;
            }

            PointerPointProperties properties = e.GetCurrentPoint(this).Properties;
            bool button1 = properties.IsLeftButtonPressed;
            bool button2 = properties.IsRightButtonPressed;
            bool button3 = properties.IsMiddleButtonPressed;
            if (WaitsForClick())
            {
                LetGoOfSentButtons();
                return;
            }
            _buttonSent = AnyButtonDown(properties);

            // A machine that can place its pointer absolutely gets the position AS WELL AS the
            // delta, and the dispatcher decides which to use. The delta still travels because the
            // machine can refuse the position at any moment — a Macintosh refuses until its System
            // owns the cursor globals, which is most of a boot.
            if (AbsolutePointerActive(engine)
                && TryMapToGuestPixel(e.GetPosition(this), out int guestX, out int guestY))
            {
                engine.Input.TryEnqueue(HostInputEvent.PointerAbsolute(guestX, guestY, deltaX, deltaY, button1, button2, button3));
                return;
            }

            engine.Input.TryEnqueue(HostInputEvent.Pointer(deltaX, deltaY, button1, button2, button3));
        }

        /// <summary>
        /// Whether the attached machine benefits from holding the pointer.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when a grab is worth taking.
        /// </returns>
        /// <remarks>
        /// Only for a machine whose OWN cursor is the one the user steers by — the host cursor is
        /// hidden for those, so losing the pointer off an edge is invisible until it has already
        /// happened. A machine that shows the host cursor needs no grab: the user can see exactly
        /// where the real pointer is. The rule itself is in <see cref="HostCursorPolicy"/>, which
        /// covers relative-mouse machines (Sun-3, Atari ST) as well as the Mac.
        /// </remarks>
        private bool WantsPointerGrab()
        {
            return HostCursorPolicy.WantsPointerGrab(_engine?.CurrentMachine);
        }

        /// <summary>
        /// Gives the host pointer back.
        /// </summary>
        /// <remarks>
        /// Safe to call when no grab is held. The host calls this on Ctrl+Alt+G, and also when
        /// the machine goes away — a grab outliving its machine would leave the pointer captured
        /// by a control with nothing behind it.
        /// </remarks>
        public void ReleasePointerGrab()
        {
            if (_capture != null && _capture.IsCaptured)
            {
                _capture.ReleaseKeyPressed();
                return;
            }
            if (_grabPointer == null) return;

            if (_grabPointer.Captured == this)
            {
                _grabPointer.Capture(null);
            }

            _grabPointer = null;
            _lastPointer = null;
            Cursor = Cursor.Default;
            PointerGrabChanged?.Invoke(false);
        }

        /// <summary>
        /// Whether the attached machine currently wants absolute pointer positions.
        /// </summary>
        /// <param name="engine">
        /// The running engine, or null when nothing is attached.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when positions should be sent.
        /// </returns>
        private static bool AbsolutePointerActive(EmulationEngine? engine)
        {
            return engine?.CurrentMachine is IAbsolutePointerMachine absolute
                   && absolute.AbsolutePointerSupported
                   && absolute.AbsolutePointerEnabled;
        }

        /// <summary>
        /// Applies the machine's cursor preference while the pointer is over the display.
        /// </summary>
        /// <remarks>
        /// A machine that draws its own pointer (a Macintosh) wants the host cursor hidden, or the
        /// user sees two arrows on one pixel. A machine that draws none (the Commodore LCD) needs
        /// it shown or the user is pointing at nothing. The cursor is ALWAYS restored when the
        /// pointer leaves, so reaching for a menu or another window never loses the mouse. A
        /// relative-mouse machine that draws its own pointer (a Sun-3 in SunView) asks the same
        /// way through its <c>host-cursor</c> option; see <see cref="HostCursorPolicy"/>.
        /// </remarks>
        private void ApplyCursorForMachine()
        {
            // While a click is waited for, the machine's own arrow does not follow: the user needs
            // the computer's.
            bool hide = (_pointerIsOver && !WaitsForClick() && HostCursorPolicy.HidesHostCursor(_engine?.CurrentMachine))
                        || (_capture != null && _capture.IsCaptured);

            Cursor = hide ? new Cursor(StandardCursorType.None) : Cursor.Default;
        }

        /// <summary>
        /// Notes that the pointer entered the display and applies the machine's cursor preference.
        /// </summary>
        /// <param name="e">
        /// Pointer event data.
        /// </param>
        protected override void OnPointerEntered(PointerEventArgs e)
        {
            // Coming in means it was outside first: after a release, this move in may capture again.
            // Not at the first sight of a pointer that was given back inside the picture: it would be
            // captured again at once, and Ctrl+Alt+G would seem to do nothing.
            if (_capture != null && !_capture.IsCaptured && !_freedInside) _capture.PointerLeftPicture();
            _freedInside = false;
            _pointerIsOver = true;
            ApplyCursorForMachine();
            base.OnPointerEntered(e);
        }

        /// <summary>
        /// Restores the host cursor as soon as the pointer leaves the display.
        /// </summary>
        /// <param name="e">
        /// Pointer event data.
        /// </param>
        /// <remarks>
        /// Unconditional. Whatever the machine asked for, the cursor must come back the moment the
        /// pointer is somewhere the machine does not own — otherwise the mouse vanishes when the
        /// user goes for the menu bar or another window.
        /// </remarks>
        protected override void OnPointerExited(PointerEventArgs e)
        {
            // A grabbed pointer has not really gone anywhere — the control still owns it and is
            // still told where it is. Restoring the cursor here would flash the Windows arrow
            // back every time the user crossed an edge mid-drag.
            if (_grabPointer != null)
            {
                base.OnPointerExited(e);
                return;
            }

            _pointerIsOver = false;
            _lastPointer = null;
            Cursor = Cursor.Default;
            // Free and outside the picture: the next move in may capture again.
            _freedInside = false;
            _capture?.PointerLeftPicture();
            base.OnPointerExited(e);
        }

        /// <summary>
        /// Initializes the screen. It can have the keyboard focus, so that a click in it takes the keyboard
        /// from a text box.
        /// </summary>
        public MachineScreenControl()
        {
            Focusable = true;
        }

        /// <summary>
        /// Gets or sets a line drawn on top of the picture, or null. A screen in a window of its own has no
        /// status row, and the user must see there how to get the mouse back.
        /// </summary>
        public string? Hint
        {
            get
            {
                return _hint;
            }

            set
            {
                _hint = value;
                InvalidateVisual();
            }
        }

        private string? _hint;

        /// <inheritdoc/>
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (_hint == null) return;
            FormattedText text = new FormattedText(_hint, System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, Typeface.Default, HintTextSize, ThemeBrushes.PrimaryText);
            Rect box = new Rect((Bounds.Width - text.Width) / 2 - HintPadding, HintTop,
                text.Width + 2 * HintPadding, text.Height + HintPadding);
            context.DrawRectangle(ThemeBrushes.PanelBackground, new Pen(ThemeBrushes.Border), box, 4, 4);
            context.DrawText(text, new Point(box.X + HintPadding, box.Y + HintPadding / 2));
        }

        // The size and place of the main window's own hint (MouseHint in MainWindow.axaml).
        private const double HintTextSize = 14;
        private const double HintPadding = 12;
        private const double HintTop = 40;
    }
}
