//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Apple.Keyboard;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// The key code each host key gives, against the pictures of the keyboards in Inside Macintosh.
    /// </summary>
    [TestFixture]
    public class MacKeyCodeTests
    {
        // Inside Macintosh I-251, figure 3: the first keyboard, codes in decimal.
        [TestCase(HostKey.Oem3, 50)]
        [TestCase(HostKey.D1, 18)]
        [TestCase(HostKey.D2, 19)]
        [TestCase(HostKey.D3, 20)]
        [TestCase(HostKey.D4, 21)]
        [TestCase(HostKey.D5, 23)]
        [TestCase(HostKey.D6, 22)]
        [TestCase(HostKey.D7, 26)]
        [TestCase(HostKey.D8, 28)]
        [TestCase(HostKey.D9, 25)]
        [TestCase(HostKey.D0, 29)]
        [TestCase(HostKey.OemMinus, 27)]
        [TestCase(HostKey.OemPlus, 24)]
        [TestCase(HostKey.Back, 51)]
        [TestCase(HostKey.Tab, 48)]
        [TestCase(HostKey.Q, 12)]
        [TestCase(HostKey.W, 13)]
        [TestCase(HostKey.E, 14)]
        [TestCase(HostKey.R, 15)]
        [TestCase(HostKey.T, 17)]
        [TestCase(HostKey.Y, 16)]
        [TestCase(HostKey.U, 32)]
        [TestCase(HostKey.I, 34)]
        [TestCase(HostKey.O, 31)]
        [TestCase(HostKey.P, 35)]
        [TestCase(HostKey.Oem4, 33)]
        [TestCase(HostKey.Oem6, 30)]
        [TestCase(HostKey.Oem5, 42)]
        [TestCase(HostKey.CapsLock, 57)]
        [TestCase(HostKey.A, 0)]
        [TestCase(HostKey.S, 1)]
        [TestCase(HostKey.D, 2)]
        [TestCase(HostKey.F, 3)]
        [TestCase(HostKey.G, 5)]
        [TestCase(HostKey.H, 4)]
        [TestCase(HostKey.J, 38)]
        [TestCase(HostKey.K, 40)]
        [TestCase(HostKey.L, 37)]
        [TestCase(HostKey.Oem1, 41)]
        [TestCase(HostKey.Oem7, 39)]
        [TestCase(HostKey.Return, 36)]
        [TestCase(HostKey.LeftShift, 56)]
        [TestCase(HostKey.RightShift, 56)]
        [TestCase(HostKey.Z, 6)]
        [TestCase(HostKey.X, 7)]
        [TestCase(HostKey.C, 8)]
        [TestCase(HostKey.V, 9)]
        [TestCase(HostKey.B, 11)]
        [TestCase(HostKey.N, 45)]
        [TestCase(HostKey.M, 46)]
        [TestCase(HostKey.OemComma, 43)]
        [TestCase(HostKey.OemPeriod, 47)]
        [TestCase(HostKey.Oem2, 44)]
        [TestCase(HostKey.LeftAlt, 58)]
        [TestCase(HostKey.RightAlt, 58)]
        [TestCase(HostKey.LWin, 55)]
        [TestCase(HostKey.RWin, 55)]
        [TestCase(HostKey.Space, 49)]
        public void TheFirstKeyboard_VolumeIPage251(HostKey key, int code) => Assert.That(CodeOf(key), Is.EqualTo(code));

        // Inside Macintosh V-191 and V-192, figures 2 and 3: codes in hexadecimal.
        [TestCase(HostKey.Escape, 0x35)]
        [TestCase(HostKey.F1, 0x7A)]
        [TestCase(HostKey.F2, 0x78)]
        [TestCase(HostKey.F3, 0x63)]
        [TestCase(HostKey.F4, 0x76)]
        [TestCase(HostKey.F5, 0x60)]
        [TestCase(HostKey.F6, 0x61)]
        [TestCase(HostKey.F7, 0x62)]
        [TestCase(HostKey.F8, 0x64)]
        [TestCase(HostKey.F9, 0x65)]
        [TestCase(HostKey.F10, 0x6D)]
        [TestCase(HostKey.F11, 0x67)]
        [TestCase(HostKey.F12, 0x6F)]
        [TestCase(HostKey.PrintScreen, 0x69)]
        [TestCase(HostKey.Scroll, 0x6B)]
        [TestCase(HostKey.Pause, 0x71)]
        [TestCase(HostKey.LeftCtrl, 0x3B)]
        [TestCase(HostKey.RightCtrl, 0x3B)]
        [TestCase(HostKey.Insert, 0x72)]
        [TestCase(HostKey.Home, 0x73)]
        [TestCase(HostKey.PageUp, 0x74)]
        [TestCase(HostKey.Delete, 0x75)]
        [TestCase(HostKey.End, 0x77)]
        [TestCase(HostKey.PageDown, 0x79)]
        [TestCase(HostKey.Left, 0x7B)]
        [TestCase(HostKey.Right, 0x7C)]
        [TestCase(HostKey.Down, 0x7D)]
        [TestCase(HostKey.Up, 0x7E)]
        [TestCase(HostKey.NumLock, 0x47)]
        [TestCase(HostKey.NumPadEquals, 0x51)]
        [TestCase(HostKey.Divide, 0x4B)]
        [TestCase(HostKey.Multiply, 0x43)]
        [TestCase(HostKey.Subtract, 0x4E)]
        [TestCase(HostKey.Add, 0x45)]
        [TestCase(HostKey.NumPadEnter, 0x4C)]
        [TestCase(HostKey.Decimal, 0x41)]
        [TestCase(HostKey.NumPad0, 0x52)]
        [TestCase(HostKey.NumPad1, 0x53)]
        [TestCase(HostKey.NumPad2, 0x54)]
        [TestCase(HostKey.NumPad3, 0x55)]
        [TestCase(HostKey.NumPad4, 0x56)]
        [TestCase(HostKey.NumPad5, 0x57)]
        [TestCase(HostKey.NumPad6, 0x58)]
        [TestCase(HostKey.NumPad7, 0x59)]
        [TestCase(HostKey.NumPad8, 0x5B)]
        [TestCase(HostKey.NumPad9, 0x5C)]
        public void TheLaterKeyboards_VolumeVPages191And192(HostKey key, int code) => Assert.That(CodeOf(key), Is.EqualTo(code));

        // Nordic host keys give the key in the same place; the key beside the left Shift is \ on the
        // European keyboard of Inside Macintosh I-251.
        [TestCase(HostKey.NordicAA, 33)]
        [TestCase(HostKey.NordicAE, 41)]
        [TestCase(HostKey.NordicOE, 39)]
        [TestCase(HostKey.NordicLessGreater, 42)]
        [TestCase(HostKey.Oem102, 42)]
        public void NordicKeys_GiveTheKeyInTheSamePlace(HostKey key, int code) => Assert.That(CodeOf(key), Is.EqualTo(code));

        // No key in the pictures of Inside Macintosh I-251, V-191 and V-192.
        [TestCase(HostKey.F16)]
        [TestCase(HostKey.Apps)]
        [TestCase(HostKey.BrowserBack)]
        [TestCase(HostKey.None)]
        public void AKeyTheMacintoshDoesNotHave_SendsNothing(HostKey key) => Assert.That(CodeOf(key), Is.EqualTo(-1));

        // Every letter, digit and named key gives one code, and no two of the main keys share one.
        [Test]
        public void TheKeyCodes_AreSevenBitsAndDifferent()
        {
            MacKeyboard.MacScanCode[] codes = System.Enum.GetValues<MacKeyboard.MacScanCode>();
            bool[] used = new bool[256];
            for (int i = 0; i < codes.Length; i++)
            {
                byte code = (byte)codes[i];
                Assert.That(used[code], Is.False, $"{codes[i]} = ${code:X2} is there twice");
                used[code] = true;
                Assert.That(code < 0x80 || codes[i] == MacKeyboard.MacScanCode.None, Is.True, $"{codes[i]} = ${code:X2}");
            }
        }

        // The keyboard answers an Inquiry ($10) with the code in bits 1 to 7 (Inside Macintosh III-31), or $7B for no key.
        private static int CodeOf(HostKey key)
        {
            MacKeyboard keyboard = new MacKeyboard();
            keyboard.Reset();
            int answer = -1;
            keyboard.OnByteSent += value => answer = value;
            keyboard.SendKeyDown(key);
            keyboard.ReceiveByte(0x10);
            for (int i = 0; i < 4001; i++) keyboard.Tick();
            Assert.That(answer, Is.Not.EqualTo(-1), "the keyboard answers");
            return answer == 0x7B ? -1 : answer >> 1;
        }
    }
}
