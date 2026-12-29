//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using NUnit.Framework;
using SDL3;

namespace RetroCore.UI.Sdl2.Tests
{
    [TestFixture]
    public sealed class Sdl2KeyTranslationTests
    {
        // ----- Translate(SDL_Keycode) — sample of every cluster -----

        [Test]
        public void Unknown_Key_Maps_To_None()
        {
            // SDLK_HELP (0x4000003a in extended range) is not in the table.
            HostKey k = Sdl2KeyTranslation.Translate(SDL.Keycode.Help);
            Assert.That(k, Is.EqualTo(HostKey.None));
        }

        [Test]
        public void Control_Cluster_Translates()
        {
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Escape), Is.EqualTo(HostKey.Escape));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Return), Is.EqualTo(HostKey.Return));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Backspace), Is.EqualTo(HostKey.Back));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Tab), Is.EqualTo(HostKey.Tab));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Space), Is.EqualTo(HostKey.Space));
        }

        [Test]
        public void Arrows_Translate()
        {
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Left), Is.EqualTo(HostKey.Left));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Right), Is.EqualTo(HostKey.Right));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Up), Is.EqualTo(HostKey.Up));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Down), Is.EqualTo(HostKey.Down));
        }

        [Test]
        public void Modifier_Keys_Translate()
        {
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.LShift), Is.EqualTo(HostKey.LeftShift));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.RShift), Is.EqualTo(HostKey.RightShift));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.LCtrl), Is.EqualTo(HostKey.LeftCtrl));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.RCtrl), Is.EqualTo(HostKey.RightCtrl));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.LAlt), Is.EqualTo(HostKey.LeftAlt));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.RAlt), Is.EqualTo(HostKey.RightAlt));
        }

        [Test]
        public void All_Letters_Translate_AThruZ()
        {
            HostKey[] expected = new HostKey[]
            {
                HostKey.A, HostKey.B, HostKey.C, HostKey.D, HostKey.E, HostKey.F, HostKey.G,
                HostKey.H, HostKey.I, HostKey.J, HostKey.K, HostKey.L, HostKey.M, HostKey.N,
                HostKey.O, HostKey.P, HostKey.Q, HostKey.R, HostKey.S, HostKey.T, HostKey.U,
                HostKey.V, HostKey.W, HostKey.X, HostKey.Y, HostKey.Z,
            };
            for (int i = 0; i < 26; i++)
            {
                SDL.Keycode sdl = (SDL.Keycode)((int)SDL.Keycode.A + i);
                Assert.That(Sdl2KeyTranslation.Translate(sdl), Is.EqualTo(expected[i]), "letter index " + i);
            }
        }

        [Test]
        public void All_Digits_Translate_D0ThruD9()
        {
            HostKey[] expected = new HostKey[]
            {
                HostKey.D0, HostKey.D1, HostKey.D2, HostKey.D3, HostKey.D4,
                HostKey.D5, HostKey.D6, HostKey.D7, HostKey.D8, HostKey.D9,
            };
            for (int i = 0; i < 10; i++)
            {
                SDL.Keycode sdl = (SDL.Keycode)((int)SDL.Keycode.Alpha0 + i);
                Assert.That(Sdl2KeyTranslation.Translate(sdl), Is.EqualTo(expected[i]), "digit index " + i);
            }
        }

        [Test]
        public void Function_Keys_F1_Through_F12_Translate()
        {
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.F1), Is.EqualTo(HostKey.F1));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.F11), Is.EqualTo(HostKey.F11));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.F12), Is.EqualTo(HostKey.F12));
        }

        [Test]
        public void NumPad_Enter_Maps_To_NumPadEnter()
        {
            // Ronny's choice 2026-12-09: keypad Enter is its own key, so a machine with a separate
            // keypad ENTER (TDV 2200 set-up) can press it. Machines with one Enter still get Return:
            // MachineInputHelper.MachineKeyFor does that, and HostInputDispatchTests checks it.
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.KpEnter), Is.EqualTo(HostKey.NumPadEnter));
        }

        [Test]
        public void NumPad_Digits_Translate()
        {
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Kp0), Is.EqualTo(HostKey.NumPad0));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Kp5), Is.EqualTo(HostKey.NumPad5));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Kp9), Is.EqualTo(HostKey.NumPad9));
        }

        [Test]
        public void Punctuation_Translates_To_Oem_Codes()
        {
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Minus), Is.EqualTo(HostKey.OemMinus));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Equals), Is.EqualTo(HostKey.OemPlus));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Comma), Is.EqualTo(HostKey.OemComma));
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Grave), Is.EqualTo(HostKey.Oem3));
        }

        [Test]
        public void Nordic_Codepoints_Translate()
        {
            Assert.That(Sdl2KeyTranslation.Translate((SDL.Keycode)0xE5), Is.EqualTo(HostKey.NordicAA));
            Assert.That(Sdl2KeyTranslation.Translate((SDL.Keycode)0xE6), Is.EqualTo(HostKey.NordicAE));
            Assert.That(Sdl2KeyTranslation.Translate((SDL.Keycode)0xF8), Is.EqualTo(HostKey.NordicOE));
        }

        // ----- TranslateModifiers — bitmask -----

        [Test]
        public void Modifiers_None()
        {
            Assert.That(Sdl2KeyTranslation.TranslateModifiers(SDL.Keymod.None), Is.EqualTo(KeyModifiers.None));
        }

        [Test]
        public void Modifiers_Shift_Maps_To_Shift_Flag()
        {
            KeyModifiers k = Sdl2KeyTranslation.TranslateModifiers(SDL.Keymod.LShift);
            Assert.That(k & KeyModifiers.Shift, Is.EqualTo(KeyModifiers.Shift));
        }

        /// <summary>
        /// AltGr as SDL3 gives it on a layout with a third sign on its keys: the key and its modifier
        /// are called Mode there, not the right Alt key.
        /// </summary>
        [Test]
        public void AltGr_NamedMode_IsTheRightAltKey()
        {
            Assert.That(Sdl2KeyTranslation.Translate(SDL.Keycode.Mode), Is.EqualTo(HostKey.RightAlt));
            Assert.That(Sdl2KeyTranslation.TranslateModifiers(SDL.Keymod.Mode), Is.EqualTo(KeyModifiers.AltGr));
        }

        [Test]
        public void Modifiers_LAlt_Vs_RAlt_Map_To_Alt_Vs_AltGr()
        {
            KeyModifiers lalt = Sdl2KeyTranslation.TranslateModifiers(SDL.Keymod.LAlt);
            KeyModifiers ralt = Sdl2KeyTranslation.TranslateModifiers(SDL.Keymod.RAlt);
            Assert.That(lalt & KeyModifiers.Alt, Is.EqualTo(KeyModifiers.Alt));
            Assert.That(lalt & KeyModifiers.AltGr, Is.EqualTo(KeyModifiers.None));
            Assert.That(ralt & KeyModifiers.AltGr, Is.EqualTo(KeyModifiers.AltGr));
            Assert.That(ralt & KeyModifiers.Alt, Is.EqualTo(KeyModifiers.None));
        }

        [Test]
        public void Modifiers_Combined_Mask_Sets_Multiple_Flags()
        {
            SDL.Keymod combined = SDL.Keymod.LShift | SDL.Keymod.LCtrl;
            KeyModifiers k = Sdl2KeyTranslation.TranslateModifiers(combined);
            Assert.That(k & KeyModifiers.Shift, Is.EqualTo(KeyModifiers.Shift));
            Assert.That(k & KeyModifiers.Control, Is.EqualTo(KeyModifiers.Control));
        }

        [Test]
        public void Modifiers_Locks_Translate()
        {
            KeyModifiers caps = Sdl2KeyTranslation.TranslateModifiers(SDL.Keymod.Caps);
            KeyModifiers num = Sdl2KeyTranslation.TranslateModifiers(SDL.Keymod.Num);
            Assert.That(caps & KeyModifiers.CapsLock, Is.EqualTo(KeyModifiers.CapsLock));
            Assert.That(num & KeyModifiers.NumLock, Is.EqualTo(KeyModifiers.NumLock));
        }
    }
}
