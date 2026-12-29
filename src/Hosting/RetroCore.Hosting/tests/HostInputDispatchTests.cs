//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// Verifies that host input events are delivered to the correct machine sink: keyboard presses
    /// to <see cref="IInputMachine"/>, typed characters to latch vs. matrix keyboards, and pointer
    /// motion to <see cref="IPointerInputMachine"/>.
    /// </summary>
    [TestFixture]
    public sealed class HostInputDispatchTests
    {
        /// <summary>
        /// A key-down event reaches the keyboard sink with the same key.
        /// </summary>
        [Test]
        public void KeyDown_DeliversToKeyboard()
        {
            LatchKeyboardMachine machine = new LatchKeyboardMachine();

            HostInputDispatch.Apply(HostInputEvent.KeyDown(HostKey.Return), machine, machine, null);

            Assert.That(machine.KeyDowns.Count, Is.EqualTo(1));
            Assert.That(machine.KeyDowns[0], Is.EqualTo(HostKey.Return));
        }

        /// <summary>
        /// A machine with one Enter key (no key list claims keypad Enter) gets the big Enter from the
        /// PC keypad Enter, down and up, as the hosts always gave it.
        /// </summary>
        [Test]
        public void KeypadEnter_NotClaimed_ArrivesAsReturn()
        {
            LatchKeyboardMachine machine = new LatchKeyboardMachine();

            HostInputDispatch.Apply(HostInputEvent.KeyDown(HostKey.NumPadEnter), machine, machine, null);
            HostInputDispatch.Apply(HostInputEvent.KeyUp(HostKey.NumPadEnter), machine, machine, null);

            Assert.That(machine.KeyDowns[0], Is.EqualTo(HostKey.Return));
            Assert.That(machine.KeyUps[0], Is.EqualTo(HostKey.Return));
        }

        /// <summary>
        /// A machine whose key list names keypad Enter among a key's PC keys gets keypad Enter.
        /// </summary>
        [Test]
        public void KeypadEnter_ClaimedByTheKeyList_ArrivesAsKeypadEnter()
        {
            KeyListMachine machine = new KeyListMachine();

            HostInputDispatch.Apply(HostInputEvent.KeyDown(HostKey.NumPadEnter), machine, machine, null);
            HostInputDispatch.Apply(HostInputEvent.KeyDown(HostKey.Return), machine, machine, null);

            Assert.That(machine.KeyDowns[0], Is.EqualTo(HostKey.NumPadEnter));
            Assert.That(machine.KeyDowns[1], Is.EqualTo(HostKey.Return), "the big Enter is unchanged");
        }

        /// <summary>
        /// A key-up event reaches the keyboard sink with the same key.
        /// </summary>
        [Test]
        public void KeyUp_DeliversToKeyboard()
        {
            LatchKeyboardMachine machine = new LatchKeyboardMachine();

            HostInputDispatch.Apply(HostInputEvent.KeyUp(HostKey.Left), machine, machine, null);

            Assert.That(machine.KeyUps.Count, Is.EqualTo(1));
            Assert.That(machine.KeyUps[0], Is.EqualTo(HostKey.Left));
        }

        /// <summary>
        /// A typed character reaches a latch keyboard's <see cref="IInputMachine.TextInput"/>.
        /// </summary>
        [Test]
        public void TextInput_OnLatchMachine_CallsTextInput()
        {
            LatchKeyboardMachine machine = new LatchKeyboardMachine();

            HostInputDispatch.Apply(HostInputEvent.Text('A'), machine, machine, null);

            Assert.That(machine.Chars.Count, Is.EqualTo(1));
            Assert.That(machine.Chars[0], Is.EqualTo('A'));
        }

        /// <summary>
        /// A key code reaches a machine whose keyboard sends codes of its own, and nothing else on
        /// it: no key press, no character.
        /// </summary>
        [Test]
        public void KeyCode_OnAKeyCodeMachine_CallsSendKeyCode()
        {
            KeyCodeMachine machine = new KeyCodeMachine();

            HostInputDispatch.Apply(HostInputEvent.KeyCode(0x0C), machine, machine, null);

            Assert.That(machine.Codes, Is.EqualTo(new byte[] { 0x0C }));
            Assert.That(machine.KeyDowns.Count, Is.Zero);
            Assert.That(machine.Chars.Count, Is.Zero);
        }

        /// <summary>
        /// A machine that does not take key codes drops one, the way it drops an unmapped key.
        /// </summary>
        [Test]
        public void KeyCode_OnAnyOtherMachine_IsDropped()
        {
            LatchKeyboardMachine machine = new LatchKeyboardMachine();

            HostInputDispatch.Apply(HostInputEvent.KeyCode(0x0C), machine, machine, null);

            Assert.That(machine.KeyDowns.Count, Is.Zero);
            Assert.That(machine.Chars.Count, Is.Zero);
        }

        /// <summary>
        /// A typed character on a matrix keyboard reaches <c>QueueChar</c>, not <c>TextInput</c>.
        /// </summary>
        [Test]
        public void TextInput_OnMatrixMachine_CallsQueueChar()
        {
            MatrixKeyboardMachine machine = new MatrixKeyboardMachine();

            HostInputDispatch.Apply(HostInputEvent.Text('Q'), machine, machine, null);

            Assert.That(machine.QueuedChars.Count, Is.EqualTo(1));
            Assert.That(machine.QueuedChars[0], Is.EqualTo('Q'));
            Assert.That(machine.TextInputChars.Count, Is.Zero);
        }

        /// <summary>
        /// Pointer motion reaches the pointer sink with the delta and button state intact.
        /// </summary>
        [Test]
        public void PointerMove_DeliversToPointer()
        {
            PointerMachine machine = new PointerMachine();

            HostInputDispatch.Apply(HostInputEvent.Pointer(7, -4, button1: true, button2: false, button3: false), machine, null, machine);

            Assert.That(machine.Moves.Count, Is.EqualTo(1));
            Assert.That(machine.Moves[0].Dx, Is.EqualTo(7));
            Assert.That(machine.Moves[0].Dy, Is.EqualTo(-4));
            Assert.That(machine.Moves[0].Button1, Is.True);
            Assert.That(machine.Moves[0].Button2, Is.False);
        }

        /// <summary>
        /// The middle button reaches a machine whose mouse has one, also when an absolute position
        /// is refused.
        /// </summary>
        [Test]
        public void PointerMove_DeliversTheMiddleButton()
        {
            ThreeButtonMachine machine = new ThreeButtonMachine();

            HostInputDispatch.Apply(HostInputEvent.Pointer(1, 2, button1: false, button2: false, button3: true), machine, null, machine);
            Assert.That(machine.Middle, Is.True);
            HostInputDispatch.Apply(HostInputEvent.PointerAbsolute(9, 9, 1, 2, button1: false, button2: false), machine, null, machine);
            Assert.That(machine.Middle, Is.False);
            HostInputDispatch.Apply(HostInputEvent.PointerAbsolute(9, 9, 1, 2, button1: false, button2: false, button3: true), machine, null, machine);
            Assert.That(machine.Middle, Is.True);
        }

        private sealed class ThreeButtonMachine : IPointerInputMachine
        {
            public bool Middle { get; private set; }

            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
            {
                MoveThreeButtonPointer(deltaX, deltaY, button1, button2, false);
            }

            public void MoveThreeButtonPointer(int deltaX, int deltaY, bool button1, bool button2, bool button3)
            {
                Middle = button3;
            }
        }

        /// <summary>
        /// Latch-style keyboard test double recording every sink call.
        /// </summary>
        /// <summary>
        /// A keyboard on a serial line: takes key codes beside host keys and characters.
        /// </summary>
        private sealed class KeyCodeMachine : IInputMachine, IKeyCodeMachine
        {
            /// <summary>Keys received by <see cref="KeyDown"/>.</summary>
            public readonly List<HostKey> KeyDowns = new List<HostKey>();

            /// <summary>Characters received by <see cref="TextInput"/>.</summary>
            public readonly List<char> Chars = new List<char>();

            /// <summary>Codes received by <see cref="SendKeyCode"/>.</summary>
            public readonly List<byte> Codes = new List<byte>();

            /// <summary>
            /// Records a key-down.
            /// </summary>
            /// <param name="key">
            /// The pressed key.
            /// </param>
            public void KeyDown(HostKey key)
            {
                KeyDowns.Add(key);
            }

            /// <summary>
            /// Ignores a key-up.
            /// </summary>
            /// <param name="key">
            /// The released key.
            /// </param>
            public void KeyUp(HostKey key)
            {
            }

            /// <summary>
            /// Records a character.
            /// </summary>
            /// <param name="c">
            /// The character.
            /// </param>
            public void TextInput(char c)
            {
                Chars.Add(c);
            }

            /// <summary>
            /// Records a key code.
            /// </summary>
            /// <param name="code">
            /// The code.
            /// </param>
            public void SendKeyCode(byte code)
            {
                Codes.Add(code);
            }
        }

        private sealed class LatchKeyboardMachine : IInputMachine
        {
            /// <summary>Keys received by <see cref="KeyDown"/>.</summary>
            public readonly List<HostKey> KeyDowns = new List<HostKey>();

            /// <summary>Keys received by <see cref="KeyUp"/>.</summary>
            public readonly List<HostKey> KeyUps = new List<HostKey>();

            /// <summary>Characters received by <see cref="TextInput"/>.</summary>
            public readonly List<char> Chars = new List<char>();

            /// <summary>
            /// Records a key-down.
            /// </summary>
            /// <param name="key">
            /// The pressed key.
            /// </param>
            public void KeyDown(HostKey key)
            {
                KeyDowns.Add(key);
            }

            /// <summary>
            /// Records a key-up.
            /// </summary>
            /// <param name="key">
            /// The released key.
            /// </param>
            public void KeyUp(HostKey key)
            {
                KeyUps.Add(key);
            }

            /// <summary>
            /// Records a typed character.
            /// </summary>
            /// <param name="c">
            /// The character.
            /// </param>
            public void TextInput(char c)
            {
                Chars.Add(c);
            }
        }

        /// <summary>
        /// A keyboard whose key list has a separate keypad ENTER, pressed by the PC keypad Enter.
        /// </summary>
        private sealed class KeyListMachine : IInputMachine, IVirtualKeyboardMachine
        {
            /// <summary>Keys received by <see cref="KeyDown"/>.</summary>
            public readonly List<HostKey> KeyDowns = new List<HostKey>();

            /// <summary>
            /// Records a key-down.
            /// </summary>
            /// <param name="key">
            /// The pressed key.
            /// </param>
            public void KeyDown(HostKey key)
            {
                KeyDowns.Add(key);
            }

            /// <summary>
            /// Ignores a key-up.
            /// </summary>
            /// <param name="key">
            /// The released key.
            /// </param>
            public void KeyUp(HostKey key)
            {
            }

            /// <summary>
            /// Ignores a typed character.
            /// </summary>
            /// <param name="c">
            /// The character.
            /// </param>
            public void TextInput(char c)
            {
            }

            /// <summary>
            /// One key, ENTER, pressed by the PC keypad Enter.
            /// </summary>
            /// <returns>
            /// The layout.
            /// </returns>
            public KeyboardLayout GetKeyboardLayout()
            {
                PcKey[] pcKeys = { new PcKey(HostKey.NumPadEnter) };
                KeyLegend[] legends = { new KeyLegend("ENTER", LegendPosition.Center) };
                KeyDefinition enter = new KeyDefinition(0, 0, 1, 1, KeyCategory.Alphanumeric, KeyRenderMode.Text, null,
                    KeyModifier.None, legends, System.Array.Empty<KeyOutput>(), -1, -1, null, "ENTER", pcKeys);
                KeyDefinition[] keys = { enter };
                KeyboardSection[] sections = { new KeyboardSection("Main", 0, 0, keys) };
                return new KeyboardLayout("test", "test", sections);
            }
        }

        /// <summary>
        /// Matrix-style keyboard test double; the inject helper must prefer <c>QueueChar</c>.
        /// </summary>
        private sealed class MatrixKeyboardMachine : IInputMachine, IMatrixKeyboardMachine
        {
            /// <summary>Characters received by <see cref="QueueChar"/>.</summary>
            public readonly List<char> QueuedChars = new List<char>();

            /// <summary>Characters received by <see cref="TextInput"/> (should stay empty).</summary>
            public readonly List<char> TextInputChars = new List<char>();

            /// <summary>
            /// Records a key-down (unused by these tests).
            /// </summary>
            /// <param name="key">
            /// The pressed key.
            /// </param>
            public void KeyDown(HostKey key)
            {
            }

            /// <summary>
            /// Records a key-up (unused by these tests).
            /// </summary>
            /// <param name="key">
            /// The released key.
            /// </param>
            public void KeyUp(HostKey key)
            {
            }

            /// <summary>
            /// Records a character delivered through the latch path (should not happen for a matrix).
            /// </summary>
            /// <param name="c">
            /// The character.
            /// </param>
            public void TextInput(char c)
            {
                TextInputChars.Add(c);
            }

            /// <summary>
            /// Records a character queued for scan-paced playback.
            /// </summary>
            /// <param name="c">
            /// The character.
            /// </param>
            public void QueueChar(char c)
            {
                QueuedChars.Add(c);
            }
        }

        /// <summary>
        /// Pointer test double recording every motion.
        /// </summary>
        private sealed class PointerMachine : IPointerInputMachine
        {
            /// <summary>Recorded pointer motions.</summary>
            public readonly List<Motion> Moves = new List<Motion>();

            /// <summary>
            /// Records a pointer motion.
            /// </summary>
            /// <param name="deltaX">
            /// Relative horizontal motion.
            /// </param>
            /// <param name="deltaY">
            /// Relative vertical motion.
            /// </param>
            /// <param name="button1">
            /// Primary button state.
            /// </param>
            /// <param name="button2">
            /// Secondary button state.
            /// </param>
            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
            {
                Moves.Add(new Motion(deltaX, deltaY, button1, button2));
            }

            /// <summary>
            /// One recorded pointer motion.
            /// </summary>
            public readonly struct Motion
            {
                /// <summary>Relative horizontal motion.</summary>
                public readonly int Dx;

                /// <summary>Relative vertical motion.</summary>
                public readonly int Dy;

                /// <summary>Primary button state.</summary>
                public readonly bool Button1;

                /// <summary>Secondary button state.</summary>
                public readonly bool Button2;

                /// <summary>
                /// Initializes a new <see cref="Motion"/>.
                /// </summary>
                /// <param name="dx">
                /// Relative horizontal motion.
                /// </param>
                /// <param name="dy">
                /// Relative vertical motion.
                /// </param>
                /// <param name="button1">
                /// Primary button state.
                /// </param>
                /// <param name="button2">
                /// Secondary button state.
                /// </param>
                public Motion(int dx, int dy, bool button1, bool button2)
                {
                    Dx = dx;
                    Dy = dy;
                    Button1 = button1;
                    Button2 = button2;
                }
            }
        }
    }
}
