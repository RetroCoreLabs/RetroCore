//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Applies a single dequeued host input event to a machine and its input sinks.
    /// </summary>
    /// <remarks>
    /// Factored out of the engine loop so the delivery rules are unit-testable without a running
    /// thread: keyboard presses go to the cached <see cref="IInputMachine"/>; typed characters go
    /// through <see cref="MachineInputHelper.InjectLive"/> (which targets a matrix keyboard's
    /// <c>QueueChar</c> or a latch keyboard's <c>TextInput</c>); pointer motion goes to the cached
    /// <see cref="IPointerInputMachine"/>; keyboard joystick keys go to the host's
    /// <see cref="ControllerRouter"/>, never to the machine's keyboard. Any front end (Avalonia,
    /// Blazor, SDL) reuses the same delivery. Game pads do not come through here at all: the router
    /// reads them once per frame.
    /// </remarks>
    public static class HostInputDispatch
    {
        /// <summary>
        /// Delivers one input event to the appropriate sink.
        /// </summary>
        /// <param name="evt">
        /// The event to deliver.
        /// </param>
        /// <param name="machine">
        /// The attached machine (used for character injection).
        /// </param>
        /// <param name="keyboard">
        /// The machine's keyboard sink, or <c>null</c> when it has none.
        /// </param>
        /// <param name="pointer">
        /// The machine's pointer sink, or <c>null</c> when it has none.
        /// </param>
        public static void Apply(in HostInputEvent evt, object machine, IInputMachine? keyboard, IPointerInputMachine? pointer)
        {
            Apply(evt, machine, keyboard, pointer, console: null, ctrlHeld: false, controllers: null);
        }

        /// <summary>
        /// Delivers one input event, routing keyboard input to a serial console when the attached
        /// machine has one instead of a keyboard.
        /// </summary>
        /// <param name="evt">The event to deliver.</param>
        /// <param name="machine">The attached machine (character injection).</param>
        /// <param name="keyboard">The machine's keyboard sink, or <c>null</c> when it has none.</param>
        /// <param name="pointer">The machine's pointer sink, or <c>null</c> when it has none.</param>
        /// <param name="console">Console port to receive typed bytes, or <c>null</c>.</param>
        /// <param name="ctrlHeld"><see langword="true"/> while a Ctrl key is down, for chord translation.</param>
        /// <param name="controllers">
        /// The host's controller router, which takes the keyboard joystick keys; null drops them.
        /// </param>
        /// <remarks>
        /// Routing is EXCLUSIVE — console XOR keyboard, never both — so a machine that has each of
        /// them cannot receive every keystroke twice. A console-only machine (ACCP, CP/M, ND-100)
        /// used to receive nothing at all here: it has no <see cref="IInputMachine"/>, so every key
        /// was silently dropped and typing into its window did nothing.
        /// </remarks>
        public static void Apply(
            in HostInputEvent evt,
            object machine,
            IInputMachine? keyboard,
            IPointerInputMachine? pointer,
            IMachineConsole? console,
            bool ctrlHeld,
            ControllerRouter? controllers = null)
        {
            // The key the machine gets: the PC key itself, except a keypad Enter that the machine's
            // key list does not claim, which is the big Enter (see MachineInputHelper.MachineKeyFor).
            HostKey key = evt.Kind == HostInputEventKind.KeyDown || evt.Kind == HostInputEventKind.KeyUp
                ? MachineInputHelper.MachineKeyFor(evt.Key, machine)
                : evt.Key;

            if (console != null)
            {
                // The host is the terminal: on a 7-bit line with parity every typed byte carries the
                // parity bit, as a real terminal of that format sends it (ConsoleLineFormat).
                ConsoleLineFormat line = ConsoleLineFormats.Of(console);
                switch (evt.Kind)
                {
                    case HostInputEventKind.KeyDown:
                        // A Ctrl chord never produces a character, so it must be translated here or
                        // Ctrl+C could never interrupt a guest program.
                        if (ctrlHeld && ConsoleKeyBytes.TryTranslateCtrlChord(key, out byte chord))
                        {
                            console.TryWriteByte(line.FromTerminal(chord));
                            return;
                        }
                        if (ConsoleKeyBytes.TryTranslateControlKey(key, out byte ctrl))
                        {
                            console.TryWriteByte(line.FromTerminal(ctrl));
                        }
                        return;

                    case HostInputEventKind.KeyUp:
                        // A byte stream has no key-release concept — swallow it.
                        return;

                    case HostInputEventKind.TextInput:
                        // Printable ASCII only; a serial port carries bytes, not Unicode.
                        if (evt.Character < 0x80) console.TryWriteByte(line.FromTerminal((byte)evt.Character));
                        return;

                    case HostInputEventKind.KeyCode:
                        // A key code belongs to the machine's own keyboard, not to a byte stream
                        // typed at a console. It reaches the machine below.
                        break;

                    default:
                        // Pointer and keyboard joystick keys still go below.
                        break;
                }
            }

            switch (evt.Kind)
            {
                case HostInputEventKind.KeyDown:
                    if (keyboard != null)
                    {
                        keyboard.KeyDown(key);
                    }

                    break;

                case HostInputEventKind.KeyUp:
                    if (keyboard != null)
                    {
                        keyboard.KeyUp(key);
                    }

                    break;

                case HostInputEventKind.TextInput:
                    // Matrix keyboard -> QueueChar (layout-correct, scan-paced); latch -> TextInput.
                    MachineInputHelper.InjectLive(machine, evt.Character);
                    break;

                case HostInputEventKind.KeyCode:
                    // Only a machine whose keyboard sends codes of its own can take one; any other
                    // machine drops it, as it would an unmapped key.
                    if (machine is IKeyCodeMachine keyCodes)
                    {
                        keyCodes.SendKeyCode(evt.Code);
                    }

                    break;

                case HostInputEventKind.PointerMove:
                    if (pointer != null)
                    {
                        pointer.MoveThreeButtonPointer(evt.DeltaX, evt.DeltaY, evt.Button1, evt.Button2, evt.Button3);
                    }

                    break;

                case HostInputEventKind.PointerMoveAbsolute:
                {
                    // Try the absolute position first, and fall back to the relative delta the
                    // event also carries when the machine refuses it. A Macintosh refuses for as
                    // long as its System has not taken ownership of the cursor globals, which is
                    // most of a boot; without the fallback the pointer would look dead for those
                    // seconds and then spring to life.
                    bool placed = false;
                    if (machine is IAbsolutePointerMachine absolute && absolute.AbsolutePointerEnabled)
                    {
                        placed = absolute.MovePointerAbsolute(evt.AbsoluteX, evt.AbsoluteY, evt.Button1, evt.Button2);
                    }

                    if (!placed && pointer != null)
                    {
                        pointer.MoveThreeButtonPointer(evt.DeltaX, evt.DeltaY, evt.Button1, evt.Button2, evt.Button3);
                    }

                    break;
                }

                case HostInputEventKind.ControllerKeyDown:
                    controllers?.KeyDown(evt.Key);
                    break;

                case HostInputEventKind.ControllerKeyUp:
                    controllers?.KeyUp(evt.Key);
                    break;
            }
        }
    }
}
