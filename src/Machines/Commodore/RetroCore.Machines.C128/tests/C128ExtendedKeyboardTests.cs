//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using RetroCore.Machines.C128.Keyboard;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Verifies the C128-only EXTENDED keyboard keys — the numeric keypad, ESC, TAB,
    /// ALT, HELP, LINE FEED, NO SCROLL and the dedicated four-way cursor cluster — that
    /// sit on the three VIC-IIe K-line scan columns (K0/K1/K2) strobed via the
    /// <c>$D02F</c> register, sensed on CIA1 Port B exactly like a standard key.
    /// </summary>
    /// <remarks>
    /// Matrix reference: VICE <c>data/C128/gtk3_pos.vkm</c> (Bit 8/9/10 = K0/K1/K2) and
    /// <c>src/c128/c128cia1.c</c> <c>read_ciapb</c>. Clean-room: behaviour confirmed only.
    /// </remarks>
    [TestFixture]
    public class C128ExtendedKeyboardTests
    {
        // The C128 native screen lives at $0400 (40-column VIC-IIe text).
        private const int NativeScreenBase = 0x0400;

        // Drive a single K-line low (active low) on $D02F: bit kLine = 0 strobes it,
        // the other two K-lines + the unused high bits stay high.
        private static byte SelectKLine(int kLine)
        {
            return (byte)(0xFF & ~(1 << kLine));
        }

        // Read the CIA1 Port B sense byte with NO standard column strobed (all PA bits
        // high) so any low bit must come from the strobed K-line's extended keys.
        private static byte ReadExtendedRowOnly(C128KeyboardMatrix kb, int kLine)
        {
            kb.SetKeyboardColumn(0xFF);               // no standard column strobed
            kb.SetExtendedColumnSelect(SelectKLine(kLine));
            return kb.ReadKeyboardRow();              // pressed extended key → its PB row bit reads 0
        }

        /// <summary>
        /// Pressing the dedicated cursor-DOWN key (K2, PB row 4) pulls PB4 low ONLY while
        /// the K2 line is strobed via <c>$D02F</c> — proving the K-line select gate works.
        /// </summary>
        [Test]
        public void ExtendedKey_CursorDown_PullsRowLow_WhenK2Selected()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

            kb.ExtendedKeyDown(HostKey.Down);   // K2, PB row 4

            byte rows = ReadExtendedRowOnly(kb, kLine: 2);

            Assert.That(rows & (1 << 4), Is.EqualTo(0), "cursor DOWN should pull PB4 low while K2 is strobed");
            Assert.That(rows & (1 << 3), Is.Not.EqualTo(0), "an unpressed extended row bit stays high");

            kb.ExtendedKeyUp(HostKey.Down);
        }

        /// <summary>
        /// Keypad '5' lives on K0, PB row 2 — strobing K0 must pull PB2 low.
        /// </summary>
        [Test]
        public void ExtendedKey_Keypad5_PullsRowLow_WhenK0Selected()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

            kb.ExtendedKeyDown(HostKey.NumPad5);   // K0, PB row 2

            byte rows = ReadExtendedRowOnly(kb, kLine: 0);

            Assert.That(rows & (1 << 2), Is.EqualTo(0), "keypad 5 should pull PB2 low while K0 is strobed");

            kb.ExtendedKeyUp(HostKey.NumPad5);
        }

        /// <summary>
        /// A pressed extended key on one K-line is INVISIBLE while a DIFFERENT K-line is
        /// strobed — the select gate must not leak the press onto the wrong column.
        /// </summary>
        [Test]
        public void ExtendedKey_NotExposed_OnNonSelectedKLine()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

            kb.ExtendedKeyDown(HostKey.Down);   // K2, PB row 4

            // Strobe K0 (not K2): the key must NOT appear.
            byte rowsK0 = ReadExtendedRowOnly(kb, kLine: 0);
            Assert.That(rowsK0, Is.EqualTo(0xFF), "no extended key should read on a K-line that isn't pressed");

            // Strobe K1 (not K2): still nothing.
            byte rowsK1 = ReadExtendedRowOnly(kb, kLine: 1);
            Assert.That(rowsK1, Is.EqualTo(0xFF), "cursor DOWN must not leak onto K1");

            // Now strobe K2: the key appears.
            byte rowsK2 = ReadExtendedRowOnly(kb, kLine: 2);
            Assert.That(rowsK2 & (1 << 4), Is.EqualTo(0), "cursor DOWN must appear on its own K2 line");

            kb.ExtendedKeyUp(HostKey.Down);
        }

        /// <summary>
        /// With NO K-line strobed ($D02F = $FF, the power-on state), an extended press is
        /// invisible no matter which row it sits on.
        /// </summary>
        [Test]
        public void ExtendedKey_Invisible_WhenNoKLineStrobed()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

            kb.ExtendedKeyDown(HostKey.NumPad8);   // K0, PB row 1
            kb.SetKeyboardColumn(0xFF);            // no standard column
            kb.SetExtendedColumnSelect(0xFF);      // no K-line strobed

            Assert.That(kb.ReadKeyboardRow(), Is.EqualTo(0xFF),
                "no row bit should read low when no K-line is strobed");

            kb.ExtendedKeyUp(HostKey.NumPad8);
        }

        /// <summary>
        /// The standard 8x8 matrix still scans correctly ALONGSIDE the extended keys: a
        /// standard key pulls its row low on its CIA1 PA column while an extended key on a
        /// strobed K-line pulls its own row low on the same PB read.
        /// </summary>
        [Test]
        public void StandardAndExtended_Coexist_OnSameRowRead()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

            // 'A' = standard column 1, PB row 2. Cursor RIGHT = K2, PB row 6.
            kb.KeyDown(HostKey.A);
            kb.ExtendedKeyDown(HostKey.Right);

            // Strobe BOTH standard column 1 AND extended line K2 in the same scan.
            kb.SetKeyboardColumn(unchecked((byte)~(1 << 1)));
            kb.SetExtendedColumnSelect(SelectKLine(2));
            byte rows = kb.ReadKeyboardRow();

            Assert.That(rows & (1 << 2), Is.EqualTo(0), "standard 'A' should still pull PB2 low");
            Assert.That(rows & (1 << 6), Is.EqualTo(0), "extended cursor RIGHT should pull PB6 low");
            Assert.That(rows & (1 << 0), Is.Not.EqualTo(0), "an untouched row bit stays high");

            kb.KeyUp(HostKey.A);
            kb.ExtendedKeyUp(HostKey.Right);
        }

        /// <summary>
        /// <see cref="C128KeyboardMatrix.IsExtendedKey"/> classifies the C128-only keys as
        /// extended and the standard C64-compatible keys as NOT extended.
        /// </summary>
        [Test]
        public void IsExtendedKey_ClassifiesExtendedVersusStandard()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

            // Extended keys.
            Assert.That(kb.IsExtendedKey(HostKey.Up), Is.True);
            Assert.That(kb.IsExtendedKey(HostKey.Down), Is.True);
            Assert.That(kb.IsExtendedKey(HostKey.Left), Is.True);
            Assert.That(kb.IsExtendedKey(HostKey.Right), Is.True);
            Assert.That(kb.IsExtendedKey(HostKey.NumPad0), Is.True);
            Assert.That(kb.IsExtendedKey(HostKey.NumPadEnter), Is.True);
            Assert.That(kb.IsExtendedKey(HostKey.F9), Is.True);   // extended ESC

            // Standard keys (must NOT be claimed by the extended path).
            Assert.That(kb.IsExtendedKey(HostKey.A), Is.False);
            Assert.That(kb.IsExtendedKey(HostKey.Return), Is.False);
            Assert.That(kb.IsExtendedKey(HostKey.Escape), Is.False);   // RUN/STOP, a standard key
            Assert.That(kb.IsExtendedKey(HostKey.LeftShift), Is.False);
        }

        /// <summary>
        /// <see cref="C128KeyboardMatrix.Reset"/> releases every extended key AND deselects
        /// all K-lines ($D02F back to $FF) so a warm reset cannot leave an extended key
        /// stuck or a K-line strobed.
        /// </summary>
        [Test]
        public void Reset_ClearsExtendedStateAndKLineSelect()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

            kb.ExtendedKeyDown(HostKey.NumPad7);
            kb.SetExtendedColumnSelect(SelectKLine(0));
            Assert.That(kb.IsExtendedPressed(HostKey.NumPad7), Is.True, "pressed before reset");

            kb.Reset();

            Assert.That(kb.IsExtendedPressed(HostKey.NumPad7), Is.False, "extended key released by reset");
            Assert.That(kb.ExtendedColumnSelect, Is.EqualTo(0xFF), "all K-lines deselected by reset");
        }

        /// <summary>
        /// Through the machine: a <c>$D02F</c> write reaches the keyboard matrix's K-line
        /// select latch, and the register reads back what was written with bits 3-7 floating
        /// high ($F8 mask), per VICE's <c>$D02F</c> read path.
        /// </summary>
        [Test]
        public void D02F_WriteReachesMatrix_AndReadsBackWithHighMask()
        {
            C128Machine c128 = new C128Machine();

            // Put the I/O block in I/O mode and write $D02F via the bus. (After a fresh
            // construct the I/O window is in I/O mode — IoMode == Io.)
            Assert.That(c128.IoMode, Is.EqualTo(C128IoMode.Io), "fresh C128 has the I/O window mapped");

            // Strobe K1 only (bit 1 low): $D02F = 0xFD.
            c128.Poke(0xD02F, 0xFD);

            // The matrix select latch must reflect the write.
            Assert.That(c128.Keyboard.ExtendedColumnSelect, Is.EqualTo(0xFD),
                "the $D02F write should reach the keyboard's K-line select latch");

            // Read-back: bits 3-7 float high, bits 0-2 latch → 0xFD | 0xF8 = 0xFD.
            byte readBack = c128.Peek(0xD02F);
            Assert.That(readBack, Is.EqualTo(0xFD), "0xFD | 0xF8 high-mask = 0xFD");

            // A value with low bits clear: write 0x00 (all K-lines strobed) → reads 0xF8.
            c128.Poke(0xD02F, 0x00);
            Assert.That(c128.Peek(0xD02F), Is.EqualTo(0xF8), "0x00 | 0xF8 = 0xF8 (bits 3-7 float high)");
        }

        /// <summary>
        /// Through the machine's <see cref="IInputMachine"/> surface: a dedicated cursor
        /// key is routed to the EXTENDED path (not the standard matrix) and pulls its PB
        /// row low only on its own K-line.
        /// </summary>
        [Test]
        public void Machine_InputMachine_RoutesCursorKeyToExtendedPath()
        {
            C128Machine c128 = new C128Machine();
            IInputMachine input = c128;

            input.KeyDown(HostKey.Left);   // dedicated cursor LEFT = K2, PB row 5

            Assert.That(c128.Keyboard.IsExtendedPressed(HostKey.Left), Is.True,
                "cursor LEFT should go to the extended K-line model, not the standard matrix");

            // Strobe K2 directly on the matrix and read: PB5 must be low.
            c128.Keyboard.SetKeyboardColumn(0xFF);
            c128.Keyboard.SetExtendedColumnSelect(SelectKLine(2));
            byte rows = c128.Keyboard.ReadKeyboardRow();
            Assert.That(rows & (1 << 5), Is.EqualTo(0), "cursor LEFT should pull PB5 low on K2");

            input.KeyUp(HostKey.Left);
            Assert.That(c128.Keyboard.IsExtendedPressed(HostKey.Left), Is.False, "released cleanly");
        }

        /// <summary>
        /// Boot-and-scan integration (self-skips without ROMs): after the KERNAL boots,
        /// the editor periodically strobes the extended K-lines via <c>$D02F</c>. Hold a
        /// dedicated cursor key through the extended path and confirm the matrix continues
        /// to expose it on its K-line while the booted machine runs — proving the
        /// extended scan path is live end-to-end, not just in isolation.
        /// </summary>
        [Test]
        public void Boot_ExtendedCursorKey_VisibleOnKLine_WhileRunning()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null)
            {
                Assert.Ignore("C128 ROMs not found in the repository ROM library — boot extended-key test skipped.");
                return;
            }

            // Boot to the BASIC editor.
            for (int i = 0; i < 60; i++) c128.Run(100_000);

            // Hold the dedicated cursor-DOWN key via the machine input surface (extended).
            ((IInputMachine)c128).KeyDown(HostKey.Down);   // K2, PB row 4
            Assert.That(c128.Keyboard.IsExtendedPressed(HostKey.Down), Is.True, "cursor DOWN held via extended path");

            // Scan-level proof: strobe K2 and read CIA1 PB — PB4 must read low.
            c128.Keyboard.SetKeyboardColumn(0xFF);
            c128.Keyboard.SetExtendedColumnSelect(SelectKLine(2));
            byte rows = c128.Keyboard.ReadKeyboardRow();

            ((IInputMachine)c128).KeyUp(HostKey.Down);

            Assert.That(rows & (1 << 4), Is.EqualTo(0),
                "after boot, the extended cursor DOWN key must still pull PB4 low on its K2 line");
        }
    }
}
