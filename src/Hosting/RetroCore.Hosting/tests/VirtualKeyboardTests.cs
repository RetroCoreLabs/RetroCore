//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Hosting.VirtualKeyboard;

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// Verifies the virtual keyboard controller: character / host-key / sequence sends, latching
    /// modifiers (latch-only and host-key-holding), and per-modifier output selection.
    /// </summary>
    [TestFixture]
    public sealed class VirtualKeyboardTests
    {
        /// <summary>
        /// Pressing a character key enqueues a single text event.
        /// </summary>
        [Test]
        public void Press_CharacterKey_EnqueuesText()
        {
            InputEventQueue queue = new InputEventQueue(16);
            VirtualKeyboardController controller = new VirtualKeyboardController(queue);

            KeyboardLayout layout = new KeyboardLayoutBuilder("t", "t").Section("m").Row().Char('a').Build();
            controller.Press(layout.Sections[0].Keys[0]);

            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.TextInput));
            Assert.That(evt.Character, Is.EqualTo('a'));
            Assert.That(queue.TryDequeue(out _), Is.False);
        }

        /// <summary>
        /// Pressing a key that carries a key code enqueues one key-code event and nothing else: no
        /// host key goes down or up for it.
        /// </summary>
        [Test]
        public void Press_KeyCodeKey_EnqueuesOneKeyCode()
        {
            InputEventQueue queue = new InputEventQueue(16);
            VirtualKeyboardController controller = new VirtualKeyboardController(queue);

            KeyDefinition rollUp = new KeyDefinition(0, 0, 1, 1, KeyCategory.Special, KeyRenderMode.Text, null,
                KeyModifier.None, new[] { new KeyLegend("ROLL UP") },
                new[] { KeyOutput.Code(0x0C), KeyOutput.Code(0xC6, KeyModifier.Ctrl) }, -1, -1);
            controller.Press(rollUp);

            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyCode));
            Assert.That(evt.Code, Is.EqualTo(0x0C));
            Assert.That(queue.TryDequeue(out _), Is.False);
        }

        /// <summary>
        /// A latched Ctrl picks the key's control code.
        /// </summary>
        [Test]
        public void Press_CtrlThenKeyCodeKey_SendsTheControlCode()
        {
            InputEventQueue queue = new InputEventQueue(16);
            VirtualKeyboardController controller = new VirtualKeyboardController(queue);

            KeyboardLayout layout = new KeyboardLayoutBuilder("t", "t")
                .Section("m").Row().Mod("Ctrl", KeyModifier.Ctrl).Build();
            KeyDefinition rollUp = new KeyDefinition(0, 1, 1, 1, KeyCategory.Special, KeyRenderMode.Text, null,
                KeyModifier.None, new[] { new KeyLegend("ROLL UP") },
                new[] { KeyOutput.Code(0x0C), KeyOutput.Code(0xC6, KeyModifier.Ctrl) }, -1, -1);

            controller.Press(layout.Sections[0].Keys[0]);
            controller.Press(rollUp);

            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.KeyCode));
            Assert.That(evt.Code, Is.EqualTo(0xC6));
        }

        /// <summary>
        /// Pressing a host-key (special) key enqueues a press followed by a release.
        /// </summary>
        [Test]
        public void Press_HostKey_EnqueuesDownThenUp()
        {
            InputEventQueue queue = new InputEventQueue(16);
            VirtualKeyboardController controller = new VirtualKeyboardController(queue);

            KeyboardLayout layout = new KeyboardLayoutBuilder("t", "t").Section("m").Row().Special("Break", HostKey.Pause).Build();
            controller.Press(layout.Sections[0].Keys[0]);

            Assert.That(queue.TryDequeue(out HostInputEvent down), Is.True);
            Assert.That(down.Kind, Is.EqualTo(HostInputEventKind.KeyDown));
            Assert.That(down.Key, Is.EqualTo(HostKey.Pause));
            Assert.That(queue.TryDequeue(out HostInputEvent up), Is.True);
            Assert.That(up.Kind, Is.EqualTo(HostInputEventKind.KeyUp));
            Assert.That(up.Key, Is.EqualTo(HostKey.Pause));
        }

        /// <summary>
        /// A latch-only modifier (Shift) latches without enqueuing, and selects the shifted output
        /// of the next character key.
        /// </summary>
        [Test]
        public void Press_ShiftThenCharKey_SendsShiftedOutput()
        {
            InputEventQueue queue = new InputEventQueue(16);
            VirtualKeyboardController controller = new VirtualKeyboardController(queue);

            KeyboardLayout layout = new KeyboardLayoutBuilder("t", "t")
                .Section("m")
                .Row()
                    .Mod("Shift", KeyModifier.Shift)
                    .CharShift('1', '!')
                .Build();

            KeyDefinition shift = layout.Sections[0].Keys[0];
            KeyDefinition one = layout.Sections[0].Keys[1];

            controller.Press(shift);
            Assert.That(controller.IsModifierLatched(KeyModifier.Shift), Is.True);
            // Latch-only modifier enqueues nothing.
            Assert.That(queue.TryDequeue(out _), Is.False);

            controller.Press(one);
            Assert.That(queue.TryDequeue(out HostInputEvent evt), Is.True);
            Assert.That(evt.Kind, Is.EqualTo(HostInputEventKind.TextInput));
            Assert.That(evt.Character, Is.EqualTo('!'));
        }

        /// <summary>
        /// A modifier that holds a host key (Ctrl) enqueues key-down on latch and key-up on release.
        /// </summary>
        [Test]
        public void Press_HostKeyModifier_HoldsAndReleasesHostKey()
        {
            InputEventQueue queue = new InputEventQueue(16);
            VirtualKeyboardController controller = new VirtualKeyboardController(queue);

            KeyboardLayout layout = new KeyboardLayoutBuilder("t", "t")
                .Section("m").Row().Mod("Ctrl", KeyModifier.Ctrl, HostKey.LeftCtrl).Build();
            KeyDefinition ctrl = layout.Sections[0].Keys[0];

            controller.Press(ctrl);
            Assert.That(controller.IsModifierLatched(KeyModifier.Ctrl), Is.True);
            Assert.That(queue.TryDequeue(out HostInputEvent down), Is.True);
            Assert.That(down.Kind, Is.EqualTo(HostInputEventKind.KeyDown));
            Assert.That(down.Key, Is.EqualTo(HostKey.LeftCtrl));

            controller.Press(ctrl);
            Assert.That(controller.IsModifierLatched(KeyModifier.Ctrl), Is.False);
            Assert.That(queue.TryDequeue(out HostInputEvent up), Is.True);
            Assert.That(up.Kind, Is.EqualTo(HostInputEventKind.KeyUp));
            Assert.That(up.Key, Is.EqualTo(HostKey.LeftCtrl));
        }

        /// <summary>
        /// Releasing all modifiers emits key-up for any held host keys and clears the latched state.
        /// </summary>
        [Test]
        public void ReleaseAllModifiers_EmitsUpForHeld()
        {
            InputEventQueue queue = new InputEventQueue(16);
            VirtualKeyboardController controller = new VirtualKeyboardController(queue);

            KeyboardLayout layout = new KeyboardLayoutBuilder("t", "t")
                .Section("m").Row().Mod("Ctrl", KeyModifier.Ctrl, HostKey.LeftCtrl).Build();
            controller.Press(layout.Sections[0].Keys[0]);
            queue.TryDequeue(out _); // drain the down

            controller.ReleaseAllModifiers();

            Assert.That(controller.IsModifierLatched(KeyModifier.Ctrl), Is.False);
            Assert.That(queue.TryDequeue(out HostInputEvent up), Is.True);
            Assert.That(up.Kind, Is.EqualTo(HostInputEventKind.KeyUp));
            Assert.That(up.Key, Is.EqualTo(HostKey.LeftCtrl));
        }
    }
}
