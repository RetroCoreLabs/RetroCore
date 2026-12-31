//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64;
using RetroCore.Machines.C64.Keyboard;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Verifies the C64 keyboard matrix decodes to the same key indices the
    /// KERNAL's SCNKEY routine expects (decodeIndex = column*8 + row), catching
    /// any row/column transposition, and that a key typed through the matrix
    /// reaches the booted KERNAL as the correct PETSCII character.
    /// </summary>
    [TestFixture]
    public class C64KeyboardTests
    {
        // The text screen after power-on, and TBLX, the cursor's row (KERNAL zero page, $D6).
        private const int ScreenMemory = 0x0400;
        private const int ScreenColumns = 40;
        private const uint CursorRow = 0xD6;

        // Expected KERNAL keyboard-decode index (column*8 + row) for a spread of
        // keys across the whole matrix. These are the canonical C64 positions.
        private static readonly (HostKey Key, int Index)[] ExpectedIndices =
        {
            (HostKey.Back, 0),       // INST/DEL
            (HostKey.Return, 1),
            (HostKey.Right, 2),      // CRSR right
            (HostKey.F1, 4),
            (HostKey.D3, 8),
            (HostKey.W, 9),
            (HostKey.A, 10),
            (HostKey.Z, 12),
            (HostKey.LeftShift, 15),
            (HostKey.D5, 16),
            (HostKey.X, 23),
            (HostKey.M, 36),
            (HostKey.OemComma, 47),  // ,
            (HostKey.Home, 51),
            (HostKey.RightShift, 52),
            (HostKey.D1, 56),
            (HostKey.Space, 60),
            (HostKey.Q, 62),
            (HostKey.Escape, 63),    // RUN/STOP
        };

        // Drive the matrix exactly like SCNKEY: strobe one column low at a time
        // and read the row sense byte. Returns the single decode index whose bit
        // reads low while <paramref name="key"/> is held, or -1 if none.
        private static int ScanForPressedIndex(C64KeyboardMatrix kb)
        {
            int found = -1;
            for (int col = 0; col < 8; col++)
            {
                kb.SetKeyboardColumn((byte)~(1 << col));  // only this column strobed (bit low)
                byte rows = kb.ReadKeyboardRow();         // pressed key → its row bit reads 0
                for (int row = 0; row < 8; row++)
                {
                    if ((rows & (1 << row)) == 0)
                    {
                        found = col * 8 + row;
                    }
                }
            }
            return found;
        }

        /// <summary>
        /// The PC keys that are SHIFT and another key on a C64. The KERNAL puts the code of the key at $0277
        /// (cursor left 157, up 145, F2, F4, F6, F8 137 to 140: Commodore 64 Programmer's Reference Guide,
        /// appendix "ASCII and CHR$ codes").
        /// </summary>
        [TestCase(HostKey.Left, 157)]
        [TestCase(HostKey.Up, 145)]
        [TestCase(HostKey.F2, 137)]
        [TestCase(HostKey.F4, 138)]
        [TestCase(HostKey.F6, 139)]
        [TestCase(HostKey.F8, 140)]
        [TestCase(HostKey.F7, 136)]
        public void APcKeyThatIsShiftAndAnotherKey_GivesItsCode_AndLetsGoOfBoth(HostKey key, int code)
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            c64.Cpu.TurboMode = true;
            Run(c64, 3_000_000);
            // SEI, JSR $FF9F (SCNKEY), JMP to itself: one look at the keyboard, and nobody empties the buffer.
            byte[] program = { 0x78, 0x20, 0x9F, 0xFF, 0x4C, 0x04, 0xC0 };
            for (int i = 0; i < program.Length; i++)
            {
                c64.Poke(0xC000 + (uint)i, program[i]);
            }
            IInputMachine keys = c64;
            keys.KeyDown(key);
            c64.Poke(0x00C6, 0);
            c64.Cpu.Registers.State.PC = 0xC000;
            Run(c64, 5000);
            Assert.That(c64.Peek(0x00C6), Is.EqualTo(1), "one key in the buffer");
            Assert.That(c64.Peek(0x0277), Is.EqualTo(code));

            keys.KeyUp(key);
            c64.Cpu.Registers.State.PC = 0xC000;
            Run(c64, 5000);
            Assert.That(c64.Peek(0x00CB), Is.EqualTo(64), "no key down");
            Assert.That(c64.Peek(0x028D), Is.EqualTo(0), "no SHIFT down");
        }

        private static void Run(C64Machine c64, long clocks)
        {
            long end = c64.DeviceScheduler!.CurrentTick + clocks;
            while (c64.DeviceScheduler!.CurrentTick < end)
            {
                c64.Run(100);
            }
        }

        /// <summary>
        /// A system with its own table of the keys, such as GEOS, gets queued text with its capitals: it switches the
        /// KERNAL ROM off, scans once a frame, and takes a key only when two scans in a row read the same (GEOS
        /// source, <c>_DoKeyboardScan</c>).
        /// </summary>
        [Test]
        public void QueuedText_ReadOnceAFrameWithoutTheKernalRom_KeepsItsCapitals()
        {
            const long frame = 19_656;
            const ushort program = 0xC000;
            const uint columns = 0xDC00, rows = 0xDC01;
            const byte allOff = 0xFF;
            const int leftShift = 15;
            // Column * 8 + row of the letters in the text.
            Dictionary<int, char> letters = new Dictionary<int, char> { { 10, 'a' }, { 28, 'b' }, { 20, 'c' }, { 14, 'e' } };
            using C64Machine c64 = C64TestSupport.BuildBootMachine();
            c64.Cpu.TurboMode = true;
            c64.Run(1_000_000);
            byte[] ramWithIo = { 0x78, 0xA9, 0x35, 0x85, 0x01, 0x4C, 0x05, 0xC0 };   // SEI; LDA #$35; STA $01; JMP *
            for (int i = 0; i < ramWithIo.Length; i++)
            {
                c64.Poke((uint)(program + i), ramWithIo[i]);
            }

            c64.Cpu.Registers.State.PC = program;
            c64.Run(10);
            string taken = string.Empty;
            byte[] last = new byte[8], accepted = new byte[8];
            IMatrixKeyboardMachine keys = c64;
            const string text = "aBcEEe";
            for (int i = 0; i < text.Length; i++)
            {
                keys.QueueChar(text[i]);
            }

            for (int scan = 0; scan < 80; scan++)
            {
                long end = c64.DeviceScheduler!.CurrentTick + frame;
                while (c64.DeviceScheduler.CurrentTick < end)
                {
                    c64.Run(50);
                }

                for (int column = 0; column < 8; column++)
                {
                    c64.Poke(columns, (byte)~(1 << column));
                    byte down = (byte)~c64.Peek(rows);
                    byte before = accepted[column];
                    if (down == last[column])
                    {
                        accepted[column] = down;
                    }

                    last[column] = down;
                    for (int row = 0; row < 8; row++)
                    {
                        int key = (column * 8) + row;
                        if (((accepted[column] & ~before) & (1 << row)) != 0 && key != leftShift)
                        {
                            bool shift = (accepted[leftShift / 8] & (1 << (leftShift % 8))) != 0;
                            char letter = letters.GetValueOrDefault(key, '?');
                            taken += shift ? char.ToUpperInvariant(letter) : letter;
                        }
                    }
                }

                c64.Poke(columns, allOff);
            }

            Assert.That(taken, Is.EqualTo(text));
        }

        /// <summary>
        /// A momentary press — KeyDown then KeyUp with no scan in between, the way
        /// an on-screen-keyboard click delivers it — is still held for exactly one
        /// scan so the guest's keyboard poll registers it (RETURN, cursor and
        /// function keys went missing before this).
        /// </summary>
        [Test]
        public void MomentaryPress_SurvivesOneScan()
        {
            C64KeyboardMatrix kb = new C64KeyboardMatrix();

            kb.KeyDown(HostKey.Return);
            kb.KeyUp(HostKey.Return);     // released before any scan ran

            // RETURN is matrix index 1 (column 0, row 1).
            Assert.That(ScanForPressedIndex(kb), Is.EqualTo(1), "held for the first scan");
            Assert.That(ScanForPressedIndex(kb), Is.EqualTo(-1), "released after one scan");
        }

        /// <summary>
        /// Text typed through the queue reaches the screen whole, like characters in a row and shifted ones
        /// too. The real KERNAL reads the matrix here; it takes a key held through two passes for one key.
        /// </summary>
        [Test]
        public void QueuedText_LikeCharactersInARow_AllReachTheScreen()
        {
            const string text = "S+11 *220 AABB\"\"!!";
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            C64TestSupport.TypeCommand(c64, text);

            Assert.That(c64.Keyboard.QueuedCount, Is.EqualTo(0), "the whole text is typed");
            uint line = (uint)(ScreenMemory + ScreenColumns * c64.Peek(CursorRow));
            char[] seen = new char[text.Length + 1];
            for (int i = 0; i < seen.Length; i++)
            {
                // Screen codes 1-26 are the letters; bit 7 is the blinking cursor.
                int code = c64.Peek(line + (uint)i) & 0x7F;
                seen[i] = (char)(code < 0x20 ? code + 0x40 : code);
            }
            Assert.That(new string(seen), Is.EqualTo(text + " "));
        }

        /// <summary>Tab is the Commodore (C=) key — pressing it holds the C= matrix cell.</summary>
        [Test]
        public void Tab_IsCommodoreKey()
        {
            C64Machine c64 = new C64Machine();
            ((IInputMachine)c64).KeyDown(HostKey.Tab);
            Assert.That(c64.Keyboard.IsPressed(HostKey.Tab), Is.True, "Tab holds the C= cell");

            ((IInputMachine)c64).KeyUp(HostKey.Tab);
            // The momentary hold defers the release until a scan observes the cell.
            ScanForPressedIndex(c64.Keyboard);
            ScanForPressedIndex(c64.Keyboard);
            Assert.That(c64.Keyboard.IsPressed(HostKey.Tab), Is.False, "released after a scan");
        }

        /// <summary>Every probed key decodes to its canonical KERNAL matrix index.</summary>
        [Test]
        public void Matrix_DecodeIndices_MatchKernalTable()
        {
            C64KeyboardMatrix kb = new C64KeyboardMatrix();

            for (int i = 0; i < ExpectedIndices.Length; i++)
            {
                HostKey key = ExpectedIndices[i].Key;
                int expected = ExpectedIndices[i].Index;

                kb.KeyDown(key);
                int actual = ScanForPressedIndex(kb);
                kb.KeyUp(key);

                Assert.That(actual, Is.EqualTo(expected),
                    $"{key} should decode to matrix index {expected} (col {expected / 8}, row {expected % 8})");
            }
        }

        // Find a rendered key by its centre-legend label text.
        private static RetroCore.Abstractions.Input.KeyDefinition? FindKey(
            RetroCore.Abstractions.Input.KeyboardLayout layout, string label)
        {
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                var keys = layout.Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    var legends = keys[k].Legends;
                    for (int l = 0; l < legends.Count; l++)
                    {
                        if (legends[l].Text == label) return keys[k];
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// The virtual keyboard renders in PHYSICAL key order (QWERTY), not the
        /// scrambled electrical-matrix order — so the on-screen keyboard reads like
        /// a real C64.
        /// </summary>
        [Test]
        public void VirtualKeyboard_RendersPhysicalQwertyLayout()
        {
            C64Machine c64 = new C64Machine();
            var layout = ((IVirtualKeyboardMachine)c64).GetKeyboardLayout();

            // The QWERTY row reads left to right on one visual row.
            string[] topRow = { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P" };
            double row = -1;
            double prevCol = -1;
            for (int i = 0; i < topRow.Length; i++)
            {
                var key = FindKey(layout, topRow[i]);
                Assert.That(key, Is.Not.Null, $"'{topRow[i]}' should be on the virtual keyboard");
                if (i == 0) row = key!.Row;
                Assert.That(key!.Row, Is.EqualTo(row), $"'{topRow[i]}' should be on the QWERTY row");
                Assert.That(key.Column, Is.GreaterThan(prevCol), $"'{topRow[i]}' should sit right of the previous key");
                prevCol = key.Column;
            }

            // Rows stack top to bottom: number row above QWERTY above ASDF above ZXCV.
            double qRow = FindKey(layout, "Q")!.Row;
            double aRow = FindKey(layout, "A")!.Row;
            double zRow = FindKey(layout, "Z")!.Row;
            double oneRow = FindKey(layout, "1")!.Row;
            Assert.That(oneRow, Is.LessThan(qRow), "number row above QWERTY");
            Assert.That(qRow, Is.LessThan(aRow), "QWERTY above ASDF");
            Assert.That(aRow, Is.LessThan(zRow), "ASDF above ZXCV");
        }

        /// <summary>
        /// The virtual keyboard carries the C64-specific keys: RESTORE, RUN/STOP,
        /// SHIFT LOCK, the F2/F4/F6/F8 sub-labels, and a wide space bar.
        /// </summary>
        [Test]
        public void VirtualKeyboard_HasC64SpecificKeys()
        {
            C64Machine c64 = new C64Machine();
            var layout = ((IVirtualKeyboardMachine)c64).GetKeyboardLayout();

            Assert.That(FindKey(layout, "RESTORE"), Is.Not.Null, "RESTORE key present");
            Assert.That(FindKey(layout, "RUN\nSTOP"), Is.Not.Null, "RUN/STOP key present");
            Assert.That(FindKey(layout, "SHIFT\nLOCK"), Is.Not.Null, "SHIFT LOCK key present");
            Assert.That(FindKey(layout, "f 2"), Is.Not.Null, "F2 sub-label present");
            Assert.That(FindKey(layout, "f 8"), Is.Not.Null, "F8 sub-label present");

            var space = FindKeyThatSends(layout, ' ');
            Assert.That(space, Is.Not.Null, "space bar present");
            Assert.That(space!.Width, Is.GreaterThan(4.0), "space bar spans the main block");
        }

        // The space bar has no print, so it is found by what it sends.
        private static KeyDefinition? FindKeyThatSends(KeyboardLayout layout, char character)
        {
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                IReadOnlyList<KeyDefinition> keys = layout.Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    for (int o = 0; o < keys[k].Outputs.Count; o++)
                    {
                        if (keys[k].Outputs[o].Kind == KeyOutputKind.Character && keys[k].Outputs[o].Character == character) return keys[k];
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Letter keys carry the two PETSCII front graphics (Commodore + Shift) taken
        /// from the character ROM, drawn as 8x8 glyph legends.
        /// </summary>
        [Test]
        public void VirtualKeyboard_LetterKeysCarryCharRomGraphics()
        {
            // Fake 4 KB chargen with recognizable glyphs at A's shift ($41) and
            // Commodore ($61) screen codes.
            byte[] chargen = new byte[4096];
            for (int i = 0; i < 8; i++)
            {
                chargen[0x41 * 8 + i] = 0xFF;
                chargen[0x61 * 8 + i] = 0xAA;
            }
            C64Machine c64 = new C64Machine(null, null, chargen);
            var layout = ((IVirtualKeyboardMachine)c64).GetKeyboardLayout();

            var a = FindKey(layout, "A");
            Assert.That(a, Is.Not.Null, "A key present");

            int glyphLegends = 0;
            for (int i = 0; i < a!.Legends.Count; i++)
            {
                if (a.Legends[i].Glyph != null) glyphLegends++;
            }
            Assert.That(glyphLegends, Is.EqualTo(2), "A key shows its Commodore + Shift graphics");
        }

        // Absolute left edge of a key (section origin + key column), or NaN if absent.
        private static double AbsColumn(RetroCore.Abstractions.Input.KeyboardLayout layout, string label)
        {
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                var sec = layout.Sections[s];
                for (int k = 0; k < sec.Keys.Count; k++)
                {
                    var legends = sec.Keys[k].Legends;
                    for (int l = 0; l < legends.Count; l++)
                    {
                        if (legends[l].Text == label) return sec.OriginColumn + sec.Keys[k].Column;
                    }
                }
            }
            return double.NaN;
        }

        private static double AbsRow(RetroCore.Abstractions.Input.KeyboardLayout layout, string label)
        {
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                var sec = layout.Sections[s];
                for (int k = 0; k < sec.Keys.Count; k++)
                {
                    var legends = sec.Keys[k].Legends;
                    for (int l = 0; l < legends.Count; l++)
                    {
                        if (legends[l].Text == label) return sec.OriginRow + sec.Keys[k].Row;
                    }
                }
            }
            return double.NaN;
        }

        /// <summary>
        /// The four function keys form a vertically-stacked column on the far right,
        /// all at the same x and to the right of the main typewriter block.
        /// </summary>
        [Test]
        public void VirtualKeyboard_FunctionKeysAreARightAlignedColumn()
        {
            C64Machine c64 = new C64Machine();
            var layout = ((IVirtualKeyboardMachine)c64).GetKeyboardLayout();

            double f1 = AbsColumn(layout, "f 1");
            double f3 = AbsColumn(layout, "f 3");
            double f5 = AbsColumn(layout, "f 5");
            double f7 = AbsColumn(layout, "f 7");
            Assert.That(f1, Is.Not.NaN, "F1 should be present");
            Assert.That(f3, Is.EqualTo(f1), "F3 aligned under F1");
            Assert.That(f5, Is.EqualTo(f1), "F5 aligned under F1");
            Assert.That(f7, Is.EqualTo(f1), "F7 aligned under F1");

            // Stacked top to bottom and right of the main block (Q is in the QWERTY row).
            Assert.That(AbsRow(layout, "f 1"), Is.LessThan(AbsRow(layout, "f 7")), "F1 above F7");
            Assert.That(f1, Is.GreaterThan(AbsColumn(layout, "Q")), "function column is right of the main block");
        }

        /// <summary>
        /// Only a read of $DC01 is a scan of the keyboard. Selecting a column makes the machine look at
        /// the light pen line on the same port; that look must not use up the time a typed key is held.
        /// </summary>
        [Test]
        public void SelectingAColumn_DoesNotCountAsAScan()
        {
            C64Machine c64 = new C64Machine(new byte[0x2000], new byte[0x2000], new byte[0x1000]);
            c64.Run(1);                              // takes the power-on reset
            int scans = 0;
            c64.Keyboard.OnColumnScanned += () => scans++;

            c64.Bus.WriteMemory(0xDC02, 0xFF);
            c64.Bus.WriteMemory(0xDC00, 0xFD);
            Assert.That(scans, Is.EqualTo(0), "scans after writes only");

            c64.Bus.ReadMemory(0xDC01);
            Assert.That(scans, Is.EqualTo(1), "scans after one read of $DC01");
        }

        /// <summary>
        /// Diagnostic: after boot, select a column on CIA1 Port A through the bus
        /// and read CIA1 Port B — a held key's row bit must read low. Proves the
        /// CIA1 ⇄ matrix wiring works at the bus level (independent of KERNAL timing).
        /// </summary>
        [Test]
        public void Cia1_BusLevel_KeyboardScan_SeesHeldKey()
        {
            // The installed ROMs; a missing one fails the test (C64TestSupport.BuildBootMachine).
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            for (int i = 0; i < 30; i++) c64.Run(100_000);

            // 'A' is at column 1, row 2. Hold it, select column 1 ($DC00 = ~bit1),
            // read $DC01 — bit 2 must be low.
            c64.Keyboard.KeyDown(HostKey.A);
            c64.Poke(0xDC00, unchecked((byte)~(1 << 1)));
            byte portB = c64.Peek(0xDC01);
            c64.Keyboard.KeyUp(HostKey.A);

            byte ddrA = c64.Peek(0xDC02);
            byte ddrB = c64.Peek(0xDC03);
            Assert.That((portB & (1 << 2)), Is.EqualTo(0),
                $"CIA1 PB2 should read low for 'A' (DDRA=${ddrA:X2} DDRB=${ddrB:X2} PB=${portB:X2})");
        }

        /// <summary>
        /// End-to-end: after the KERNAL boots to READY, characters typed through
        /// the matrix are echoed onto the screen as the correct screen codes —
        /// proving the matrix wiring + CIA1 scan path deliver real keystrokes.
        /// </summary>
        [Test]
        public void TypedText_EchoesToScreen_ThroughBootedKernal()
        {
            // The installed ROMs; a missing one fails the test (C64TestSupport.BuildBootMachine).
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            // Boot to READY.
            for (int i = 0; i < 30; i++) c64.Run(100_000);

            // Type "PRINT" the same way the host does — one queued char at a time.
            ((IMatrixKeyboardMachine)c64).QueueChar('P');
            ((IMatrixKeyboardMachine)c64).QueueChar('R');
            ((IMatrixKeyboardMachine)c64).QueueChar('I');
            ((IMatrixKeyboardMachine)c64).QueueChar('N');
            ((IMatrixKeyboardMachine)c64).QueueChar('T');

            // Pump until the matrix queue has played every key into the KERNAL's
            // 60 Hz scan, then a little more so the screen editor echoes them.
            for (int i = 0; i < 200 && c64.Keyboard.QueuedCount > 0; i++) c64.Run(8_000);
            for (int i = 0; i < 20; i++) c64.Run(20_000);

            // Screen codes for P R I N T = $10 $12 $09 $0E $14.
            byte[] print = { 0x10, 0x12, 0x09, 0x0E, 0x14 };
            bool found = false;
            for (int baseAddr = 0x0400; baseAddr <= 0x0400 + 1000 - print.Length && !found; baseAddr++)
            {
                bool match = true;
                for (int j = 0; j < print.Length; j++)
                {
                    if (c64.Peek((uint)(baseAddr + j)) != print[j]) { match = false; break; }
                }
                found = match;
            }

            Assert.That(found, Is.True,
                $"typed PRINT should appear on the C64 screen (keyboard buffer count $C6=${c64.Peek(0x00C6):X2})");
        }
    }
}
