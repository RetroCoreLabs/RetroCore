//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Input;
using Avalonia.Threading;

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Input;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The primary machine display: a <see cref="FrameSurfaceControl"/> that also routes keyboard
    /// and pointer input to the running machine.
    /// </summary>
    /// <remarks>
    /// The frame rendering — triple-buffer polling, scaling, the reused <see cref="System.Span{T}"/>
    /// memory copy — lives in the <see cref="FrameSurfaceControl"/> base and is shared with the
    /// secondary-display windows. This subclass adds only the input surface.
    ///
    /// <para><b>Input</b></para>
    /// The control is focusable and is the keyboard/pointer surface. Physical keys translate to
    /// <see cref="HostKey"/> and enqueue into the engine's input ring; printable characters arrive
    /// through <see cref="SubmitText"/> and are routed by the engine to the machine's matrix or latch
    /// input. Char-producing keys are suppressed on the key path while text input is enabled (the
    /// <see cref="InputModeState"/> toggle) so the same keystroke is not delivered twice — the same
    /// single host-level guard the SDL2 host uses. Pointer motion is delivered as relative deltas in
    /// guest pixels, with sub-pixel remainder carried between events.
    /// </remarks>
    public sealed class EmulatorDisplayControl : FrameSurfaceControl, RetroCore.Hosting.Machines.Input.IHostPointerLock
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

        /// <summary>The engine the typed keys go to: <see cref="_engine"/>, or an emulated terminal's.</summary>
        private EmulationEngine? _keyEngine;

        /// <summary>Host text-input mode (drives char-producing-key suppression), or <c>null</c>.</summary>
        private InputModeState? _inputMode;

        /// <summary>Machine-console surface, when the attached machine has no framebuffer of its own.</summary>
        private ConsoleAutoAttach? _console;

        /// <summary>Console lines scrolled per wheel notch — matches the SDL2 host.</summary>
        private const int WheelLinesPerNotch = 3;

        /// <summary>Translates key events into engine input events; rebuilt when the engine changes.</summary>
        private KeyboardRouter? _keyboard;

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
        /// Whether the machine currently holds the host pointer.
        /// </summary>
        /// <value>
        /// <see langword="true"/> while the grab is held.
        /// </value>
        public bool PointerGrabbed
        {
            get { return _grabPointer != null; }
        }

        /// <summary>
        /// Uses the shared mouse capture: it decides when the machine takes the mouse, and this
        /// control holds the pointer for it (<see cref="Lock"/>).
        /// </summary>
        /// <param name="capture">The capture from the host's services.</param>
        public void UsePointerCapture(RetroCore.Hosting.Machines.Input.PointerCapture capture)
        {
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
            capture.HostLock = this;
            capture.OnCaptureChanged += captured => PointerGrabChanged?.Invoke(captured);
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
        /// Initializes the control as a focusable input surface.
        /// </summary>
        public EmulatorDisplayControl()
        {
            // Accept keyboard focus so input routes through this control.
            Focusable = true;
        }

        /// <summary>
        /// Attaches the engine whose primary frames this control displays and whose machine receives input.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine, or <c>null</c> to detach.
        /// </param>
        public void SetEngine(EmulationEngine? engine)
        {
            _engine = engine;
            SetSource(engine?.Frames);
            KeysGoTo(engine);
        }

        /// <summary>
        /// Sends the typed keys to another engine than the one whose screen this control shows, for as
        /// long as an emulated terminal's tab is in front.
        /// </summary>
        /// <param name="terminal">
        /// The engine that runs the terminal, or <c>null</c> to give the keys back to the machine.
        /// </param>
        public void SetTerminalInFront(EmulationEngine? terminal)
        {
            EmulationEngine? wanted = terminal ?? _engine;
            if (ReferenceEquals(wanted, _keyEngine)) return;

            // A key held down now would never be let go in the machine it went down in.
            _keyboard?.ReleaseAll();
            KeysGoTo(wanted);
        }

        /// <summary>Gets a value indicating whether the typed keys go to an emulated terminal.</summary>
        public bool TerminalInFront => _keyEngine != null && !ReferenceEquals(_keyEngine, _engine);

        private void KeysGoTo(EmulationEngine? engine)
        {
            _keyEngine = engine;
            _keyboard = engine == null
                ? null
                : new KeyboardRouter(engine.Input, () => _inputMode == null || _inputMode.TextInputEnabled, engine.Controllers);
        }

        /// <summary>
        /// Supplies the host text-input mode used to suppress double-typing.
        /// </summary>
        /// <param name="inputMode">
        /// The shared <see cref="InputModeState"/>, or <c>null</c> to treat text input as enabled.
        /// </param>
        public void SetConsole(ConsoleAutoAttach? console)
        {
            _console = console;
        }

        /// <summary>
        /// Drip-feed any pending console paste, honouring the port's back-pressure.
        /// </summary>
        /// <remarks>
        /// Called from the same ~60 Hz frame timer that consumes frames. Without it a queued
        /// console paste would sit in the queue for ever and never reach the machine.
        /// </remarks>
        protected override void OnFrameTick()
        {
            _console?.TickPaste();
        }

        /// <summary>
        /// Scroll the console back / forward on the mouse wheel, and drip-feed any pending paste.
        /// </summary>
        /// <param name="e">Wheel event data.</param>
        /// <remarks>
        /// Only meaningful while a console renderer is attached (a machine with no framebuffer of
        /// its own). A machine showing its own framebuffer has no scrollback, so the wheel is left
        /// to the base control.
        /// </remarks>
        protected override void OnPointerWheelChanged(global::Avalonia.Input.PointerWheelEventArgs e)
        {
            ConsoleAutoAttach? console = _console;
            if (console != null && console.HasConsole)
            {
                double dy = e.Delta.Y;
                if (dy > 0) console.ScrollUp((int)(dy * WheelLinesPerNotch));
                else if (dy < 0) console.ScrollDown((int)(-dy * WheelLinesPerNotch));
                e.Handled = true;
                return;
            }

            base.OnPointerWheelChanged(e);
        }

        public void SetInputMode(InputModeState? inputMode)
        {
            _inputMode = inputMode;
        }

        /// <summary>
        /// Takes keyboard focus when the control enters the visual tree so typing works immediately.
        /// </summary>
        /// <param name="e">
        /// Event data.
        /// </param>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);

            // Defer the focus to after layout — focusing a bare control synchronously during
            // attach is unreliable. A focused element is required for the platform to deliver
            // TextInput (layout-correct character) events.
            Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Input);
        }

        /// <summary>
        /// Routes a key press to the machine, synthesizing a character or a physical-key event.
        /// </summary>
        /// <remarks>
        /// Called by the window's tunnelling key handler so input works regardless of which child
        /// holds focus.
        /// </remarks>
        /// <param name="key">
        /// The Avalonia physical key that went down.
        /// </param>
        /// <param name="shift">
        /// Whether a Shift modifier is held.
        /// </param>
        /// <param name="ctrlOrAlt">
        /// Whether a Ctrl or Alt modifier is held.
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// <c>true</c> when the key was consumed; otherwise <c>false</c>.
        /// </returns>
        public bool SubmitKeyDown(Key key, bool shift, bool ctrlOrAlt, PhysicalKey physical = PhysicalKey.None)
        {
            // Shift + PageUp / PageDown / End scrolls the console history rather than reaching the
            // machine — the same binding the SDL2 host uses. Only while a console renderer is
            // attached; a machine showing its own framebuffer has no scrollback to move.
            ConsoleAutoAttach? console = _console;
            if (shift && console != null && console.HasConsole)
            {
                if (key == Key.PageUp) { console.ScrollPageUp(); return true; }
                if (key == Key.PageDown) { console.ScrollPageDown(); return true; }
                if (key == Key.End) { console.ScrollToLive(); return true; }
            }

            return _keyboard != null && _keyboard.KeyDown(key, shift, ctrlOrAlt, physical);
        }

        /// <summary>
        /// Routes a key release to the machine, symmetric to <see cref="SubmitKeyDown"/>.
        /// </summary>
        /// <param name="key">
        /// The Avalonia physical key that went up.
        /// </param>
        /// <param name="shift">
        /// Whether a Shift modifier is held.
        /// </param>
        /// <param name="ctrlOrAlt">
        /// Whether a Ctrl or Alt modifier is held.
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// <c>true</c> when the key was consumed; otherwise <c>false</c>.
        /// </returns>
        public bool SubmitKeyUp(Key key, bool shift, bool ctrlOrAlt, PhysicalKey physical = PhysicalKey.None)
        {
            return _keyboard != null && _keyboard.KeyUp(key, shift, ctrlOrAlt, physical);
        }

        /// <summary>
        /// Lets go of one key in the machine, but only when the machine holds it.
        /// </summary>
        /// <param name="key">
        /// The Avalonia physical key that went up.
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// <c>true</c> when a key-up was sent.
        /// </returns>
        public bool ReleaseKeyIfHeld(Key key, PhysicalKey physical = PhysicalKey.None)
        {
            return _keyboard != null && _keyboard.ReleaseIfHeld(key, physical);
        }

        /// <summary>
        /// Lets go of every key the machine still holds.
        /// </summary>
        /// <remarks>
        /// Called when the window loses focus, because the key releases then go to another window.
        /// </remarks>
        public void ReleaseAllHeldKeys()
        {
            _keyboard?.ReleaseAll();
        }

        /// <summary>
        /// Routes layout-correct typed text from the platform to the machine.
        /// </summary>
        /// <param name="text">
        /// The platform-resolved text (honours the active keyboard layout).
        /// </param>
        public void SubmitText(string? text)
        {
            _keyboard?.Text(text);
        }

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
        /// Gives the host pointer back when a key press is the release key.
        /// </summary>
        /// <param name="key">
        /// The key that went down.
        /// </param>
        /// <param name="physical">
        /// The physical key.
        /// </param>
        /// <param name="modifiers">
        /// The modifiers held.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the pointer was held and is free now: the key is the host's,
        /// and neither it nor its Ctrl and Alt stay down in the machine. False without a held
        /// pointer: the key is the machine's.
        /// </returns>
        public bool TryReleaseMouseWithKey(Key key, PhysicalKey physical, KeyModifiers modifiers)
        {
            if (!PointerGrabbed || !RetroCore.Hosting.Machines.Input.PointerCapture.IsReleaseKey(
                AvaloniaKeyMap.Translate(key, physical), physical == PhysicalKey.G,
                modifiers.HasFlag(KeyModifiers.Control), modifiers.HasFlag(KeyModifiers.Alt)))
            {
                return false;
            }

            _keyboard?.MouseReleasedWith(key, physical);
            ReleasePointerGrab();
            return true;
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
    }
}
