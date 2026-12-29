//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Discriminates the payload carried by a <see cref="HostInputEvent"/>.
    /// </summary>
    public enum HostInputEventKind : byte
    {
        /// <summary>
        /// A keyboard key was pressed; <see cref="HostInputEvent.Key"/> is valid.
        /// </summary>
        KeyDown = 0,

        /// <summary>
        /// A keyboard key was released; <see cref="HostInputEvent.Key"/> is valid.
        /// </summary>
        KeyUp = 1,

        /// <summary>
        /// A layout-resolved character was typed; <see cref="HostInputEvent.Character"/> is valid.
        /// </summary>
        TextInput = 2,

        /// <summary>
        /// Relative pointer motion and button state; the pointer fields are valid.
        /// </summary>
        PointerMove = 3,

        /// <summary>
        /// Pointer motion carrying an ABSOLUTE guest-screen position as well as the relative
        /// delta, so a machine that cannot place its pointer yet can still be given the movement.
        /// </summary>
        PointerMoveAbsolute = 7,

        /// <summary>
        /// A key of the keyboard joystick went down; <see cref="HostInputEvent.Key"/> is valid. It
        /// goes to the controller ports (the host's controller router), never to the machine's
        /// keyboard.
        /// </summary>
        ControllerKeyDown = 4,

        /// <summary>
        /// A key of the keyboard joystick came up; <see cref="HostInputEvent.Key"/> is valid.
        /// </summary>
        ControllerKeyUp = 5,

        /// <summary>
        /// One raw key code for a machine whose keyboard sends codes of its own (a terminal's serial
        /// keyboard); delivered through <c>IKeyCodeMachine.SendKeyCode</c>. The on-screen keyboard
        /// uses it for keys that have no host key to stand in for them.
        /// </summary>
        KeyCode = 8,
    }

    /// <summary>
    /// A single host input event queued from the UI thread for the emulation thread to apply.
    /// </summary>
    /// <remarks>
    /// One flat value type carries every input kind so the <see cref="InputEventQueue"/> ring can
    /// store events without boxing or per-event allocation. Only the fields named by the event's
    /// <see cref="Kind"/> are meaningful; the rest are left at their defaults. Use the static
    /// factory methods rather than populating fields by hand so call sites stay readable.
    /// </remarks>
    public readonly struct HostInputEvent
    {
        /// <summary>Which payload fields are valid.</summary>
        public readonly HostInputEventKind Kind;

        /// <summary>Key identity for <see cref="HostInputEventKind.KeyDown"/> / <see cref="HostInputEventKind.KeyUp"/>.</summary>
        public readonly HostKey Key;

        /// <summary>Typed character for <see cref="HostInputEventKind.TextInput"/>.</summary>
        public readonly char Character;

        /// <summary>Relative horizontal motion in guest pixels for <see cref="HostInputEventKind.PointerMove"/>.</summary>
        public readonly int DeltaX;

        /// <summary>Relative vertical motion in guest pixels for <see cref="HostInputEventKind.PointerMove"/>.</summary>
        public readonly int DeltaY;

        /// <summary>
        /// Absolute horizontal position in guest pixels (PointerMoveAbsolute only).
        /// </summary>
        public readonly int AbsoluteX;

        /// <summary>
        /// Absolute vertical position in guest pixels (PointerMoveAbsolute only).
        /// </summary>
        public readonly int AbsoluteY;

        /// <summary>Primary (left) button state for <see cref="HostInputEventKind.PointerMove"/>.</summary>
        public readonly bool Button1;

        /// <summary>Secondary (right) button state for <see cref="HostInputEventKind.PointerMove"/>.</summary>
        public readonly bool Button2;

        /// <summary>Middle button state for <see cref="HostInputEventKind.PointerMove"/>.</summary>
        public readonly bool Button3;

        /// <summary>The key code for <see cref="HostInputEventKind.KeyCode"/>.</summary>
        public readonly byte Code;

        /// <summary>
        /// Initializes a new <see cref="HostInputEvent"/> from explicit fields.
        /// </summary>
        /// <remarks>
        /// Prefer the static factory methods; this constructor exists so all fields can stay
        /// <c>readonly</c> while the factories remain the documented call surface.
        /// </remarks>
        /// <param name="kind">
        /// Which payload fields are valid.
        /// </param>
        /// <param name="key">
        /// Key identity for the keyboard kinds.
        /// </param>
        /// <param name="character">
        /// Typed character for <see cref="HostInputEventKind.TextInput"/>.
        /// </param>
        /// <param name="deltaX">
        /// Relative horizontal pointer motion.
        /// </param>
        /// <param name="deltaY">
        /// Relative vertical pointer motion.
        /// </param>
        /// <param name="button1">
        /// Primary pointer button state.
        /// </param>
        /// <param name="button2">
        /// Secondary pointer button state.
        /// </param>
        /// <param name="absoluteX">
        /// Absolute horizontal position in guest pixels (PointerMoveAbsolute only).
        /// </param>
        /// <param name="absoluteY">
        /// Absolute vertical position in guest pixels (PointerMoveAbsolute only).
        /// </param>
        /// <param name="code">
        /// The key code (KeyCode only).
        /// </param>
        /// <param name="button3">
        /// Middle pointer button state.
        /// </param>
        public HostInputEvent(
            HostInputEventKind kind,
            HostKey key = HostKey.None,
            char character = '\0',
            int deltaX = 0,
            int deltaY = 0,
            bool button1 = false,
            bool button2 = false,
            int absoluteX = 0,
            int absoluteY = 0,
            byte code = 0,
            bool button3 = false)
        {
            Kind = kind;
            Key = key;
            Character = character;
            DeltaX = deltaX;
            DeltaY = deltaY;
            Button1 = button1;
            Button2 = button2;
            AbsoluteX = absoluteX;
            AbsoluteY = absoluteY;
            Code = code;
            Button3 = button3;
        }

        /// <summary>
        /// Creates a key-code event: one byte for a machine whose keyboard sends codes of its own.
        /// </summary>
        /// <param name="code">
        /// The key code, as the machine's keyboard would send it for the key.
        /// </param>
        /// <returns>
        /// A <see cref="HostInputEventKind.KeyCode"/> event.
        /// </returns>
        public static HostInputEvent KeyCode(byte code)
        {
            return new HostInputEvent(HostInputEventKind.KeyCode, code: code);
        }

        /// <summary>
        /// Creates a key-press event.
        /// </summary>
        /// <param name="key">
        /// The key that went down.
        /// </param>
        /// <returns>
        /// A <see cref="HostInputEventKind.KeyDown"/> event.
        /// </returns>
        public static HostInputEvent KeyDown(HostKey key)
        {
            return new HostInputEvent(HostInputEventKind.KeyDown, key: key);
        }

        /// <summary>
        /// Creates a key-release event.
        /// </summary>
        /// <param name="key">
        /// The key that went up.
        /// </param>
        /// <returns>
        /// A <see cref="HostInputEventKind.KeyUp"/> event.
        /// </returns>
        public static HostInputEvent KeyUp(HostKey key)
        {
            return new HostInputEvent(HostInputEventKind.KeyUp, key: key);
        }

        /// <summary>
        /// Creates a typed-character event.
        /// </summary>
        /// <param name="character">
        /// The layout-resolved character.
        /// </param>
        /// <returns>
        /// A <see cref="HostInputEventKind.TextInput"/> event.
        /// </returns>
        public static HostInputEvent Text(char character)
        {
            return new HostInputEvent(HostInputEventKind.TextInput, character: character);
        }

        /// <summary>
        /// Creates a relative pointer-motion event.
        /// </summary>
        /// <param name="deltaX">
        /// Relative horizontal motion in guest pixels.
        /// </param>
        /// <param name="deltaY">
        /// Relative vertical motion in guest pixels.
        /// </param>
        /// <param name="button1">
        /// Primary (left) button held.
        /// </param>
        /// <param name="button2">
        /// Secondary (right) button held.
        /// </param>
        /// <param name="button3">
        /// Middle button held.
        /// </param>
        /// <returns>
        /// A <see cref="HostInputEventKind.PointerMove"/> event.
        /// </returns>
        public static HostInputEvent Pointer(int deltaX, int deltaY, bool button1, bool button2, bool button3)
        {
            return new HostInputEvent(HostInputEventKind.PointerMove, deltaX: deltaX, deltaY: deltaY, button1: button1, button2: button2, button3: button3);
        }

        /// <summary>
        /// Creates an absolute pointer event that also carries the relative delta.
        /// </summary>
        /// <param name="x">
        /// Absolute horizontal position in guest pixels.
        /// </param>
        /// <param name="y">
        /// Absolute vertical position in guest pixels.
        /// </param>
        /// <param name="deltaX">
        /// Relative horizontal motion, used if the machine refuses the position.
        /// </param>
        /// <param name="deltaY">
        /// Relative vertical motion, used if the machine refuses the position.
        /// </param>
        /// <param name="button1">
        /// Primary (left) button held.
        /// </param>
        /// <param name="button2">
        /// Secondary (right) button held.
        /// </param>
        /// <param name="button3">
        /// Middle button held, used if the machine refuses the position.
        /// </param>
        /// <returns>
        /// A <see cref="HostInputEventKind.PointerMoveAbsolute"/> event.
        /// </returns>
        /// <remarks>
        /// Both are carried because absolute delivery can be refused at any moment — a Macintosh
        /// refuses until its System owns the cursor globals, which is most of a boot. Sending only
        /// the position would leave the pointer dead for those seconds and then have it spring to
        /// life, which reads as a fault. Carrying the delta as well lets the dispatcher fall back
        /// without a second event or a round trip.
        /// </remarks>
        public static HostInputEvent PointerAbsolute(int x, int y, int deltaX, int deltaY, bool button1, bool button2, bool button3 = false)
        {
            return new HostInputEvent(HostInputEventKind.PointerMoveAbsolute, deltaX: deltaX, deltaY: deltaY,
                                      button1: button1, button2: button2, absoluteX: x, absoluteY: y, button3: button3);
        }

        /// <summary>
        /// Creates a keyboard joystick key-press event.
        /// </summary>
        /// <param name="key">
        /// The host key that went down.
        /// </param>
        /// <returns>
        /// A <see cref="HostInputEventKind.ControllerKeyDown"/> event.
        /// </returns>
        public static HostInputEvent ControllerKeyDown(HostKey key)
        {
            return new HostInputEvent(HostInputEventKind.ControllerKeyDown, key: key);
        }

        /// <summary>
        /// Creates a keyboard joystick key-release event.
        /// </summary>
        /// <param name="key">
        /// The host key that came up.
        /// </param>
        /// <returns>
        /// A <see cref="HostInputEventKind.ControllerKeyUp"/> event.
        /// </returns>
        public static HostInputEvent ControllerKeyUp(HostKey key)
        {
            return new HostInputEvent(HostInputEventKind.ControllerKeyUp, key: key);
        }
    }
}
