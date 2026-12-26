//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Verifies the keyboard-layout builder: row/column auto-flow, sections, dual legends,
    /// modifier keys, spacers, and per-modifier output resolution.
    /// </summary>
    [TestFixture]
    public sealed class KeyboardLayoutBuilderTests
    {
        /// <summary>
        /// Keys in a row auto-advance their column by each key's width.
        /// </summary>
        [Test]
        public void Row_AutoFlowsColumns_ByWidth()
        {
            KeyboardLayout layout = new KeyboardLayoutBuilder("test", "Test")
                .Section("main")
                .Row()
                    .Special("Tab", HostKey.Tab, width: 1.5)
                    .Char('q')
                    .Char('w')
                .Build();

            KeyboardSection section = layout.Sections[0];
            Assert.That(section.Keys.Count, Is.EqualTo(3));
            Assert.That(section.Keys[0].Column, Is.EqualTo(0.0));
            Assert.That(section.Keys[0].Width, Is.EqualTo(1.5));
            // Second key starts after the 1.5-wide Tab.
            Assert.That(section.Keys[1].Column, Is.EqualTo(1.5));
            Assert.That(section.Keys[2].Column, Is.EqualTo(2.5));
            Assert.That(section.Keys[0].Row, Is.EqualTo(0.0));
        }

        /// <summary>
        /// A new row resets the column and can apply a stagger offset.
        /// </summary>
        [Test]
        public void Row_NewRow_ResetsColumnWithStagger()
        {
            KeyboardLayout layout = new KeyboardLayoutBuilder("test", "Test")
                .Section("main")
                .Row()
                    .Char('1')
                .Row(offset: 0.25)
                    .Char('a')
                .Build();

            KeyboardSection section = layout.Sections[0];
            Assert.That(section.Keys[0].Row, Is.EqualTo(0.0));
            Assert.That(section.Keys[1].Row, Is.EqualTo(1.0));
            Assert.That(section.Keys[1].Column, Is.EqualTo(0.25));
        }

        /// <summary>
        /// A section origin positions its whole cluster.
        /// </summary>
        [Test]
        public void Section_CarriesOrigin()
        {
            KeyboardLayout layout = new KeyboardLayoutBuilder("test", "Test")
                .Section("main")
                    .Row().Char('a')
                .Section("keypad", originRow: 0, originColumn: 16)
                    .Row().Char('7')
                .Build();

            Assert.That(layout.Sections.Count, Is.EqualTo(2));
            Assert.That(layout.Sections[1].Name, Is.EqualTo("keypad"));
            Assert.That(layout.Sections[1].OriginColumn, Is.EqualTo(16.0));
        }

        /// <summary>
        /// A dual-legend key carries both legends and both outputs.
        /// </summary>
        [Test]
        public void CharShift_HasBothLegendsAndOutputs()
        {
            KeyboardLayout layout = new KeyboardLayoutBuilder("test", "Test")
                .Section("main")
                .Row()
                    .CharShift('1', '!')
                .Build();

            KeyDefinition key = layout.Sections[0].Keys[0];

            // Unshifted resolves to '1'; Shift resolves to '!'.
            KeyOutput? none = key.ResolveOutput(KeyModifier.None);
            KeyOutput? shift = key.ResolveOutput(KeyModifier.Shift);
            Assert.That(none, Is.Not.Null);
            Assert.That(none!.Character, Is.EqualTo('1'));
            Assert.That(shift, Is.Not.Null);
            Assert.That(shift!.Character, Is.EqualTo('!'));

            // Both legends present.
            Assert.That(key.Legends.Count, Is.EqualTo(2));
        }

        /// <summary>
        /// A modifier key is flagged and latches the requested modifier.
        /// </summary>
        [Test]
        public void Mod_IsModifier_AndLatches()
        {
            KeyboardLayout layout = new KeyboardLayoutBuilder("test", "Test")
                .Section("main")
                .Row()
                    .Mod("Shift", KeyModifier.Shift, width: 2.0)
                    .Mod("Ctrl", KeyModifier.Ctrl, HostKey.LeftCtrl)
                .Build();

            KeyDefinition shift = layout.Sections[0].Keys[0];
            KeyDefinition ctrl = layout.Sections[0].Keys[1];

            Assert.That(shift.IsModifier, Is.True);
            Assert.That(shift.LatchModifier, Is.EqualTo(KeyModifier.Shift));
            // Latch-only modifier has no outputs.
            Assert.That(shift.Outputs.Count, Is.Zero);

            // Ctrl latches AND holds a host key.
            Assert.That(ctrl.IsModifier, Is.True);
            Assert.That(ctrl.LatchModifier, Is.EqualTo(KeyModifier.Ctrl));
            Assert.That(ctrl.Outputs.Count, Is.EqualTo(1));
            Assert.That(ctrl.Outputs[0].Kind, Is.EqualTo(KeyOutputKind.HostKey));
            Assert.That(ctrl.Outputs[0].Key, Is.EqualTo(HostKey.LeftCtrl));
        }

        /// <summary>
        /// A spacer is categorized as a spacer and carries no outputs.
        /// </summary>
        [Test]
        public void Spacer_IsSpacer()
        {
            KeyboardLayout layout = new KeyboardLayoutBuilder("test", "Test")
                .Section("main")
                .Row()
                    .Spacer(2.0)
                    .Char('a')
                .Build();

            KeyDefinition spacer = layout.Sections[0].Keys[0];
            Assert.That(spacer.Category, Is.EqualTo(KeyCategory.Spacer));
            Assert.That(spacer.Outputs.Count, Is.Zero);
            // The next key still flows after the spacer width.
            Assert.That(layout.Sections[0].Keys[1].Column, Is.EqualTo(2.0));
        }

        /// <summary>
        /// A rich key (C64-style) carries several legends and per-modifier outputs.
        /// </summary>
        [Test]
        public void Rich_MultiLegendAndPerModifierOutputs()
        {
            KeyLegend[] legends =
            {
                new KeyLegend("A", LegendPosition.Center),
                new KeyLegend("♠", LegendPosition.BottomRight, KeyModifier.Commodore, LegendStyle.Graphic),
            };
            KeyOutput[] outputs =
            {
                KeyOutput.Char('a'),
                KeyOutput.Char('A', KeyModifier.Shift),
                KeyOutput.Char('♠', KeyModifier.Commodore),
            };

            KeyboardLayout layout = new KeyboardLayoutBuilder("c64", "C64")
                .Section("main")
                .Row()
                    .Rich(1.0, KeyCategory.Alphanumeric, KeyRenderMode.MultiLegend, KeyModifier.None, null, legends, outputs)
                .Build();

            KeyDefinition key = layout.Sections[0].Keys[0];
            Assert.That(key.Legends.Count, Is.EqualTo(2));
            Assert.That(key.ResolveOutput(KeyModifier.Commodore)!.Character, Is.EqualTo('♠'));
            Assert.That(key.ResolveOutput(KeyModifier.Shift)!.Character, Is.EqualTo('A'));
            // Unknown modifier falls back to the unmodified output.
            Assert.That(key.ResolveOutput(KeyModifier.Meta)!.Character, Is.EqualTo('a'));
        }
    }
}
