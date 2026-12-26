//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Input;

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Hosting;
using RetroCore.Desktop.Input;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Verifies the keyboard router's SDL-parity split: layout-correct characters arrive through
    /// <see cref="KeyboardRouter.Text"/>; control and raw-matrix keys are delivered as physical key
    /// events; and Ctrl/Alt combinations (e.g. Ctrl+C BASIC break) bypass char suppression so the
    /// machine forms the control code.
    /// </summary>
    [TestFixture]
    public sealed class KeyboardRouterTests
    {
        /// <summary>
        /// In text mode a char-producing key with no modifier is suppressed on the key path and
        /// enqueues nothing — its character will arrive through <see cref="KeyboardRouter.Text"/>.
        /// </summary>
        [Test]
        public void KeyDown_CharKey_TextMode_IsSuppressed()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            bool consumed = router.KeyDown(Key.H, shift: false, ctrlOrAlt: false);

            Assert.That(consumed, Is.False);
            Assert.That(queue.TryDequeue(out _), Is.False);
        }

        /// <summary>
        /// With Ctrl held, a char-producing key is delivered on the physical-key path (no plain
        /// TextInput companion exists) so the machine can form control codes such as Ctrl+C.
        /// </summary>
        [Test]
        public void KeyDown_CharKey_WithCtrl_DeliversPhysicalKey()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            bool consumed = router.KeyDown(Key.C, shift: false, ctrlOrAlt: true);

            Assert.That(consumed, Is.True);
            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyDown));
            Assert.That(evt.Key, Is.EqualTo(HostKey.C));
        }

        /// <summary>
        /// Layout-correct characters delivered through <see cref="KeyboardRouter.Text"/> enqueue
        /// text events verbatim — a Nordic <c>"</c> stays a <c>"</c>.
        /// </summary>
        [Test]
        public void Text_EnqueuesCharactersVerbatim()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            router.Text("\"");

            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.TextInput));
            Assert.That(evt.Character, Is.EqualTo('"'));
        }

        /// <summary>
        /// Control characters in a text-input string are skipped (they flow through the key path).
        /// </summary>
        [Test]
        public void Text_SkipsControlCharacters()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            router.Text("\r");

            Assert.That(queue.TryDequeue(out _), Is.False);
        }

        /// <summary>
        /// A control key (Enter) enqueues a physical key-down and is consumed.
        /// </summary>
        [Test]
        public void KeyDown_Enter_EnqueuesPhysicalKey()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            bool consumed = router.KeyDown(Key.Enter, shift: false, ctrlOrAlt: false);

            Assert.That(consumed, Is.True);
            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyDown));
            Assert.That(evt.Key, Is.EqualTo(HostKey.Return));
        }

        /// <summary>
        /// In raw matrix mode (text input disabled) a printable key is delivered as a physical key.
        /// </summary>
        [Test]
        public void KeyDown_CharKey_MatrixMode_EnqueuesPhysicalKey()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => false);

            bool consumed = router.KeyDown(Key.H, shift: false, ctrlOrAlt: false);

            Assert.That(consumed, Is.True);
            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyDown));
            Assert.That(evt.Key, Is.EqualTo(HostKey.H));
        }

        /// <summary>
        /// An unmapped key is not consumed and enqueues nothing.
        /// </summary>
        [Test]
        public void KeyDown_UnmappedKey_NotConsumed()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            bool consumed = router.KeyDown(Key.Cancel, shift: false, ctrlOrAlt: false);

            Assert.That(consumed, Is.False);
            Assert.That(queue.TryDequeue(out _), Is.False);
        }

        /// <summary>
        /// Releasing a control key enqueues a physical key-up; releasing a char key enqueues nothing.
        /// </summary>
        [Test]
        public void KeyUp_ControlKeyEnqueuesUp_CharKeySuppressed()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            Assert.That(router.KeyUp(Key.Left, shift: false, ctrlOrAlt: false), Is.True);
            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyUp));
            Assert.That(evt.Key, Is.EqualTo(HostKey.Left));

            // A char-producing key's release is suppressed in text mode.
            Assert.That(router.KeyUp(Key.H, shift: false, ctrlOrAlt: false), Is.False);
            Assert.That(queue.TryDequeue(out _), Is.False);
        }

        /// <summary>
        /// A key pressed with Alt held is released in the machine even when Alt was let go first.
        /// </summary>
        /// <remarks>
        /// The key went down on the physical path because Alt was held. Its release arrives with
        /// no modifier, and judged on that alone it looks like a text key whose release is
        /// dropped, which leaves the key held down in the machine for ever.
        /// </remarks>
        [Test]
        public void KeyPressedWithAlt_IsReleasedEvenWhenAltWasLetGoFirst()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            Assert.That(router.KeyDown(Key.X, shift: false, ctrlOrAlt: true), Is.True);
            Assert.That(queue.TryDequeue(out _), Is.True);

            Assert.That(router.KeyUp(Key.X, shift: false, ctrlOrAlt: false), Is.True,
                "X went down in the machine, so its release must reach the machine");
            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyUp));
            Assert.That(evt.Key, Is.EqualTo(HostKey.X));
        }

        /// <summary>
        /// Releasing all held keys lets go of every key the machine still holds, once.
        /// </summary>
        /// <remarks>
        /// 11 November 2026: during the OS/2 Warp install the BIOS showed left Alt held down,
        /// so every Enter was stored as Alt+Enter and the installer ignored it. The window had
        /// lost focus with Alt down and the release went to another window.
        /// </remarks>
        [Test]
        public void ReleaseAll_LetsGoOfEveryKeyStillHeldInTheMachine()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            Assert.That(router.KeyDown(Key.LeftAlt, shift: false, ctrlOrAlt: true), Is.True);
            Assert.That(router.KeyDown(Key.Enter, shift: false, ctrlOrAlt: true), Is.True);
            Assert.That(router.KeyUp(Key.Enter, shift: false, ctrlOrAlt: true), Is.True);
            while (queue.TryDequeue(out _))
            {
            }

            Assert.That(router.ReleaseAll(), Is.EqualTo(1), "only Alt is still held");
            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyUp));
            Assert.That(evt.Key, Is.EqualTo(HostKey.LeftAlt));
            Assert.That(queue.TryDequeue(out _), Is.False);

            Assert.That(router.ReleaseAll(), Is.EqualTo(0), "nothing is held any more");
            Assert.That(queue.TryDequeue(out _), Is.False);
        }

        /// <summary>
        /// Letting go of one key releases it only when the machine holds it.
        /// </summary>
        /// <remarks>
        /// Used when a key goes up while a text box has focus: a key the machine holds must
        /// still be released there, and any other key must not reach the machine.
        /// </remarks>
        [Test]
        public void ReleaseIfHeld_ReleasesOnlyAKeyTheMachineHolds()
        {
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            Assert.That(router.ReleaseIfHeld(Key.Left), Is.False);
            Assert.That(queue.TryDequeue(out _), Is.False);

            Assert.That(router.KeyDown(Key.Left, shift: false, ctrlOrAlt: false), Is.True);
            Assert.That(queue.TryDequeue(out _), Is.True);

            Assert.That(router.ReleaseIfHeld(Key.Left), Is.True);
            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyUp));
            Assert.That(evt.Key, Is.EqualTo(HostKey.Left));
        }

        /// <summary>
        /// While the keyboard joystick is on, a key of a port set to the keyboard goes to the
        /// joystick only, also a letter key in text mode, and comes up the same way even when the
        /// switch went off in between. With the switch off the key types as usual.
        /// </summary>
        [Test]
        public void KeyboardJoystickKey_GoesToTheJoystickOnly()
        {
            ControllerPort port = new ControllerPort(
                new ControllerPortInfo("joy", "Joystick", ControllerPortKind.Switches, fireButtons: 1), 0, null);
            Assert.That(new ControllerPortSettings { Source = ControllerSource.Keyboard, Keys = KeyboardKeySet.WasdAndSpace, Fire = new[] { GamepadButtons.FaceButtons } }.ApplyTo(port, out _), Is.True);
            ControllerPortList list = new ControllerPortList(port);
            ControllerRouter controllers = new ControllerRouter(new GamepadInbox());
            controllers.Attach(new OnePortMachine(list));
            controllers.Update();
            InputEventQueue queue = new InputEventQueue(16);
            KeyboardRouter router = new KeyboardRouter(queue, () => true, controllers);

            Assert.That(router.KeyDown(Key.W, shift: false, ctrlOrAlt: false), Is.False, "switch off: W is text");
            Assert.That(queue.TryDequeue(out _), Is.False);

            list.KeyboardJoystick = true;
            Assert.That(router.KeyDown(Key.W, shift: false, ctrlOrAlt: false), Is.True);
            Assert.That(queue.TryDequeue(out HostInputEvent down), Is.True);
            Assert.That(down.Kind, Is.EqualTo(HostInputEventKind.ControllerKeyDown));
            Assert.That(down.Key, Is.EqualTo(HostKey.W));

            list.KeyboardJoystick = false;
            Assert.That(router.KeyUp(Key.W, shift: false, ctrlOrAlt: false), Is.True);
            Assert.That(queue.TryDequeue(out HostInputEvent up), Is.True);
            Assert.That(up.Kind, Is.EqualTo(HostInputEventKind.ControllerKeyUp));
        }

        /// <summary>
        /// The six PC keys of the TDV 2200 key check reach the machine as key presses, with the
        /// window in text mode (the TDV's normal state): Tab, Ctrl+Tab, Backspace, Left arrow,
        /// Alt+P and Alt+K. Ctrl and Alt arrive as their own key presses before the key, so the
        /// machine sees which one is held.
        /// </summary>
        /// <remarks>
        /// The step after this one (PC key to 4580 key: Tab = A49, Ctrl+Tab = F47, Backspace = E14,
        /// Left = B47, Alt+P = G52, Alt+K = G48) is checked by Tdv2200SpecTests against the shared
        /// spec table. Together the two cover the desktop window from Avalonia key to 4580 key.
        /// </remarks>
        [Test]
        public void TdvKeyCheckKeys_ReachTheMachineAsKeyPresses()
        {
            InputEventQueue queue = new InputEventQueue(32);
            KeyboardRouter router = new KeyboardRouter(queue, () => true);

            Assert.That(router.KeyDown(Key.Tab, shift: false, ctrlOrAlt: false), Is.True, "Tab");
            Assert.That(router.KeyDown(Key.Back, shift: false, ctrlOrAlt: false), Is.True, "Backspace");
            Assert.That(router.KeyDown(Key.Left, shift: false, ctrlOrAlt: false), Is.True, "Left arrow");
            Assert.That(router.KeyDown(Key.LeftCtrl, shift: false, ctrlOrAlt: true), Is.True, "Ctrl");
            Assert.That(router.KeyDown(Key.Tab, shift: false, ctrlOrAlt: true), Is.True, "Ctrl+Tab");
            Assert.That(router.KeyDown(Key.LeftAlt, shift: false, ctrlOrAlt: true), Is.True, "Alt");
            Assert.That(router.KeyDown(Key.P, shift: false, ctrlOrAlt: true), Is.True, "Alt+P");
            Assert.That(router.KeyDown(Key.K, shift: false, ctrlOrAlt: true), Is.True, "Alt+K");

            HostKey[] expected =
            {
                HostKey.Tab, HostKey.Back, HostKey.Left, HostKey.LeftCtrl, HostKey.Tab,
                HostKey.LeftAlt, HostKey.P, HostKey.K,
            };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True, "event " + i);
                Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyDown), "event " + i);
                Assert.That(evt.Key, Is.EqualTo(expected[i]), "event " + i);
            }
            Assert.That(queue.TryDequeue(out _), Is.False, "no extra events");
        }

        // A machine that is only a controller port list.
        private sealed class OnePortMachine : IControllerPortMachine
        {
            public OnePortMachine(ControllerPortList ports)
            {
                ControllerPorts = ports;
            }

            public ControllerPortList ControllerPorts { get; }
        }
    }
}
