//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Input
{
    /// <summary>
    /// Tells a host that the mouse was captured or released.
    /// </summary>
    /// <param name="captured">True when the machine now has the mouse.</param>
    public delegate void PointerCaptureChangedHandler(bool captured);

    /// <summary>
    /// What a host does to hold the mouse for the machine and to give it back.
    /// </summary>
    public interface IHostPointerLock
    {
        /// <summary>
        /// Holds the host pointer in the machine's picture and hides it, so every move reaches
        /// the machine as motion and the pointer cannot leave the picture.
        /// </summary>
        void Lock();

        /// <summary>
        /// Gives the host pointer back: shown again and free to move.
        /// </summary>
        void Unlock();
    }

    /// <summary>
    /// Mouse capture for every machine that takes a mouse, shared by both hosts (Nuget/TODO.md item
    /// 16, Ronny's decisions of 2026-11-22).
    /// </summary>
    /// <remarks>
    /// <para><b>Why.</b> A host sends the machine how far its pointer moved. Without a lock the host
    /// pointer stops at the screen edge or leaves the picture, the guest stops getting motion, the
    /// guest clamps and speeds up its own pointer, and the two arrows drift apart for good. OS/2 and
    /// Windows were almost unusable that way.</para>
    /// <para><b>Rules.</b></para>
    /// <list type="bullet">
    ///   <item><description><see cref="Take"/> says when: on a click in the picture (the default,
    ///   Ronny, 2026-12-29), when the pointer moves into it, or never. It counts for every machine
    ///   that takes a mouse, unless the machine places its pointer at the host position (an absolute
    ///   pointer that is working), or <c>mouse.capture off</c> was given for it.</description></item>
    ///   <item><description>While a click is waited for (<see cref="WaitsForClick"/>) nothing of the
    ///   mouse goes to the machine, and neither does the click that captures.</description></item>
    ///   <item><description>Ctrl+Alt+G (or Ctrl+Alt+End) releases it in both hosts; losing focus releases it
    ///   too.</description></item>
    ///   <item><description>After a release only a new click captures again. With
    ///   <see cref="MouseTake.Move"/> it is captured again when the pointer has left the picture and
    ///   comes back in; otherwise it would be captured again at once.</description></item>
    /// </list>
    /// <para>Used on the host's UI thread only.</para>
    /// </remarks>
    public sealed class PointerCapture
    {
        /// <summary>The text that tells the user how to get the mouse back.</summary>
        public const string ReleaseHint = "Ctrl+Alt+G releases the mouse";

        /// <summary>The text that tells the user how to give the machine the mouse.</summary>
        public const string ClickHint = "Click in the picture to use the mouse";

        private IHostPointerLock? _lock;
        private MouseTake _take = MouseTake.Click;
        private bool _clickBegun;
        private bool _captured;
        private bool _waitForLeave;
        private bool _enabled = true;
        private string? _machineId;

        /// <summary>
        /// Gets or sets how the host holds and gives back its pointer. The bootstrap makes this
        /// object (so the <c>mouse.capture</c> command and both hosts share it); the host sets its
        /// lock once its window exists. Without a lock nothing is captured.
        /// </summary>
        public IHostPointerLock? HostLock
        {
            get
            {
                return _lock;
            }

            set
            {
                Release(waitForLeave: false);
                _lock = value;
            }
        }

        /// <summary>
        /// Raised when the mouse is captured or released.
        /// </summary>
        public event PointerCaptureChangedHandler? OnCaptureChanged;

        /// <summary>
        /// Gets a value indicating whether the machine has the mouse now.
        /// </summary>
        public bool IsCaptured => _captured;

        /// <summary>
        /// Gets or sets when the mouse is captured: the program-wide choice. The host sets it from the
        /// saved choice; <c>mouse.capture click|move|never</c> changes it for this run.
        /// <see cref="MouseTake.Never"/> releases a captured mouse.
        /// </summary>
        public MouseTake Take
        {
            get
            {
                return _take;
            }

            set
            {
                _take = value;
                if (value == MouseTake.Never) Release(waitForLeave: false);
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the attached machine may capture the mouse at all
        /// (<c>mouse.capture on|off</c>, one line in a machine's .ini). On by default; set back to on
        /// when another machine is attached (<see cref="MachineChanged"/>), before its .ini runs.
        /// Turning it off releases a captured mouse.
        /// </summary>
        public bool Enabled
        {
            get
            {
                return _enabled;
            }

            set
            {
                _enabled = value;
                if (!value) Release(waitForLeave: false);
            }
        }

        /// <summary>
        /// Whether a machine is one whose mouse is captured: it takes a mouse, the mouse is
        /// plugged in (a machine whose mouse can be unplugged by a setting says so through
        /// <see cref="IPluggablePointerMachine"/>), and it does not place its pointer at the host
        /// position (an absolute pointer that is on keeps the free host pointer).
        /// </summary>
        /// <param name="machine">The attached machine, or null.</param>
        /// <returns>True when capture applies.</returns>
        public static bool AppliesTo(object? machine)
        {
            if (machine is not IPointerInputMachine) return false;
            if (machine is IPluggablePointerMachine pluggable && !pluggable.PointerPluggedIn) return false;
            return !(machine is IAbsolutePointerMachine absolute
                     && absolute.AbsolutePointerSupported
                     && absolute.AbsolutePointerEnabled);
        }

        /// <summary>
        /// Whether a key press is the release key: Ctrl+Alt+G, or Ctrl+Alt+End.
        /// </summary>
        /// <remarks>
        /// <para>G because a laptop may have End only behind Fn, or on a key it shares with a
        /// function key, and Ctrl+Alt with a function key changes the login screen on Linux. End is
        /// still taken; the texts name G only.</para>
        /// <para>G is found by its letter. A keyboard for another alphabet has no letter G; there it
        /// is the key on the place where G stands. A key on that place with another Latin letter
        /// (Dvorak: I) is that letter.</para>
        /// <para>Windows reports AltGr as Ctrl and Alt together. The Norwegian layout has no sign on
        /// AltGr+G (KBDNO, scan code 22: g and G only), so nothing is lost there. A few layouts have
        /// one, the Hungarian "]" (KBDHU): typed while the mouse is captured, it releases the
        /// mouse.</para>
        /// </remarks>
        /// <param name="key">The key by its letter or name; None when the host has no name for it.</param>
        /// <param name="placeOfG">True when it is the key on the place of G on a US keyboard.</param>
        /// <param name="control">True while Ctrl is held.</param>
        /// <param name="alt">True while Alt is held.</param>
        /// <returns>True for the release key.</returns>
        public static bool IsReleaseKey(HostKey key, bool placeOfG, bool control, bool alt)
        {
            if (!control || !alt) return false;
            if (key == HostKey.G || key == HostKey.End) return true;
            bool latinLetter = key >= HostKey.A && key <= HostKey.Z;
            return placeOfG && !latinLetter;
        }

        /// <summary>
        /// Whether the machine gets the mouse on the next click in its picture. Until then the host
        /// sends it no move and no button.
        /// </summary>
        /// <param name="machine">The attached machine, or null.</param>
        /// <returns>True while a click is waited for.</returns>
        public bool WaitsForClick(object? machine)
        {
            return _take == MouseTake.Click && MayCapture(machine);
        }

        /// <summary>
        /// A button went down while <see cref="WaitsForClick"/>.
        /// </summary>
        /// <param name="inPicture">Whether the pointer is in the machine's picture.</param>
        public void ButtonPressed(bool inPicture)
        {
            _clickBegun = inPicture;
        }

        /// <summary>
        /// A button came up while <see cref="WaitsForClick"/>: says whether that was a click in the
        /// picture. The host then calls <see cref="ClickInPicture"/>.
        /// </summary>
        /// <remarks>
        /// The mouse is taken when the click is over, not when the button goes down: while a button is
        /// down X11 gives the pointer to nobody else, and the release would reach the machine.
        /// </remarks>
        /// <param name="inPicture">Whether the pointer is in the machine's picture.</param>
        /// <param name="buttonsStillDown">Whether another button is down.</param>
        /// <returns>True when the click began and ended in the picture and no button is down.</returns>
        public bool ButtonReleased(bool inPicture, bool buttonsStillDown)
        {
            if (buttonsStillDown) return false;
            bool click = _clickBegun && inPicture;
            _clickBegun = false;
            return click;
        }

        /// <summary>
        /// The user clicked in the machine's picture: captures the mouse when a click is waited for.
        /// </summary>
        /// <param name="machine">The attached machine, or null.</param>
        /// <returns>True when the mouse was captured by this call.</returns>
        public bool ClickInPicture(object? machine)
        {
            return WaitsForClick(machine) && Capture();
        }

        /// <summary>
        /// The host pointer moved into the machine's picture (or moves inside it): captures the
        /// mouse when the choice is <see cref="MouseTake.Move"/> and the rules allow.
        /// </summary>
        /// <param name="machine">The attached machine, or null.</param>
        /// <returns>True when the mouse was captured by this call.</returns>
        public bool PointerInPicture(object? machine)
        {
            return _take == MouseTake.Move && !_waitForLeave && MayCapture(machine) && Capture();
        }

        /// <summary>
        /// Gets the line both hosts show when the mouse was released: how the machine gets it again.
        /// </summary>
        /// <returns>The line.</returns>
        public string ReleasedText()
        {
            if (!_enabled || _take == MouseTake.Never) return "Mouse released.";
            return _take == MouseTake.Click
                ? "Mouse released. " + ClickHint + " again."
                : "Mouse released. Move out of the picture and back in to capture it again.";
        }

        /// <summary>
        /// The host pointer is outside the machine's picture (only possible while free): the next
        /// move into the picture may capture again.
        /// </summary>
        public void PointerLeftPicture()
        {
            if (!_captured) _waitForLeave = false;
        }

        /// <summary>
        /// The release key (<see cref="IsReleaseKey"/>): releases the mouse. Captured again only by a
        /// new click, or with <see cref="MouseTake.Move"/> after the pointer has left the picture and
        /// come back.
        /// </summary>
        /// <returns>True when the mouse was captured and is released now.</returns>
        public bool ReleaseKeyPressed()
        {
            return Release(waitForLeave: true);
        }

        /// <summary>
        /// The host window lost focus (another window came forward): releases the mouse.
        /// </summary>
        public void FocusLost()
        {
            Release(waitForLeave: true);
        }

        /// <summary>
        /// A machine was attached (or built again, as by Power Off): releases the mouse. When it is
        /// another machine than before, <see cref="Enabled"/> goes back to on, so the new machine's
        /// .ini decides; the same machine built again keeps its setting.
        /// </summary>
        /// <param name="machineId">The attached machine's id, or null when none is attached.</param>
        public void MachineChanged(string? machineId)
        {
            Release(waitForLeave: true);
            if (!string.Equals(machineId, _machineId, StringComparison.OrdinalIgnoreCase))
            {
                _machineId = machineId;
                _enabled = true;
            }
        }

        private bool MayCapture(object? machine)
        {
            return !_captured && _enabled && _lock != null && AppliesTo(machine);
        }

        private bool Capture()
        {
            _captured = true;
            _lock!.Lock();
            OnCaptureChanged?.Invoke(true);
            return true;
        }

        private bool Release(bool waitForLeave)
        {
            _clickBegun = false;
            if (!_captured) return false;
            _captured = false;
            _waitForLeave = waitForLeave;
            _lock?.Unlock();
            OnCaptureChanged?.Invoke(false);
            return true;
        }
    }
}
