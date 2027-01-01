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
    /// Verifies the C128 standard keyboard matrix decodes to the same key indices the
    /// native-mode editor expects (decodeIndex = column*8 + row, the C64-compatible
    /// layout), catching any row/column transposition, and that a key typed through the
    /// matrix reaches the booted KERNAL as the correct PETSCII character on the native
    /// 40-column screen.
    /// </summary>
    [TestFixture]
    public class C128KeyboardTests
    {
        // The C128 native screen lives at $0400 (40-column VIC-IIe text).
        private const int NativeScreenBase = 0x0400;

        // Expected editor keyboard-decode index (column*8 + row) for a spread of keys
        // across the whole matrix. These are the canonical C64-compatible positions the
        // C128 standard keys share.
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

        /// <summary>
        /// A typed character that needs SHIFT is never seen without it, wherever in the guest's
        /// keyboard scan it is taken from the queue: CP/M on the C128 decodes a key from the first scan
        /// that has it, and gave 8 for ( when the key came down half way through a scan.
        /// </summary>
        /// <param name="readsBefore">How many of the 11 reads of a scan are done before the character is typed.</param>
        [Test]
        public void QueuedShiftedCharacter_IsNeverSeenWithoutShift([Range(0, 10)] int readsBefore)
        {
            const int readsPerScan = 11;   // eight columns, then K0, K1 and K2
            const int shiftColumn = 1, shiftRow = 7;
            const int keyColumn = 3, keyRow = 3;
            C128KeyboardMatrix kb = new C128KeyboardMatrix();
            bool typed = false;
            int scansWithKey = 0;

            for (int scan = 0; scan < 12; scan++)
            {
                bool shiftSeen = false;
                bool keySeen = false;
                for (int read = 0; read < readsPerScan; read++)
                {
                    if (!typed && read == readsBefore)
                    {
                        kb.QueueChar('(');
                        typed = true;
                    }

                    kb.SetKeyboardColumn(read < 8 ? (byte)~(1 << read) : (byte)0xFF);
                    byte rows = kb.ReadKeyboardRow();
                    shiftSeen |= read == shiftColumn && (rows & (1 << shiftRow)) == 0;
                    keySeen |= read == keyColumn && (rows & (1 << keyRow)) == 0;
                }

                if (keySeen)
                {
                    scansWithKey++;
                    Assert.That(shiftSeen, Is.True, $"scan {scan} has the key 8 without SHIFT");
                }
            }

            Assert.That(scansWithKey, Is.GreaterThan(0), "the key was seen");
        }

        /// <summary>
        /// BASIC's keyboard scan takes the same character with its SHIFT, wherever in the scan it is typed.
        /// Measured on this machine with the KERNAL 318020-05: one read of all columns; when that shows a
        /// key, each column twice and eight reads for K0 to K2; then two reads of the last column.
        /// </summary>
        /// <param name="readsBefore">How many reads are done before the character is typed.</param>
        [Test]
        public void QueuedShiftedCharacter_IsTakenByTheScanOfBasic([Range(0, 5)] int readsBefore)
        {
            const byte allColumns = 0x00;
            const byte shiftColumn = 0xFD, lastColumn = 0x7F;
            const byte shiftRow = 1 << 7, quoteRow = 1 << 3;   // the quote is SHIFT and 2, in the last column
            C128KeyboardMatrix kb = new C128KeyboardMatrix();
            int reads = 0;
            int taken = 0;

            byte Read(byte mask)
            {
                if (reads++ == readsBefore)
                {
                    kb.QueueChar('"');
                }

                kb.SetKeyboardColumn(mask);
                return (byte)~kb.ReadKeyboardRow();
            }

            for (int scan = 0; scan < 12; scan++)
            {
                if (Read(allColumns) != 0)
                {
                    bool shift = false;
                    for (int column = 0; column < 8; column++)
                    {
                        byte mask = (byte)~(1 << column);
                        byte rows = (byte)(Read(mask) & Read(mask));
                        shift |= mask == shiftColumn && (rows & shiftRow) != 0;
                        if (mask == lastColumn && (rows & quoteRow) != 0)
                        {
                            Assert.That(shift, Is.True, $"scan {scan} has the key 2 without SHIFT");
                            taken++;
                        }
                    }

                    for (int i = 0; i < 8; i++)
                    {
                        Read(0xFF);
                    }
                }

                Read(lastColumn);
                Read(lastColumn);
            }

            Assert.That(taken, Is.GreaterThan(0), "a scan has the key");
        }

        /// <summary>
        /// The keyboard scan of GEOS 128 takes queued signs with their SHIFT, two like signs in a row as two.
        /// Its scan (GEOS source, <c>_DoKeyboardScan</c>) runs once a frame, looks at the SHIFT keys first, then
        /// reads each column once, and takes a key only when two scans in a row read the column the same.
        /// </summary>
        [Test]
        public void QueuedShiftedCharacters_AreTakenByTheScanOfGeos()
        {
            const long ticksPerFrame = 19_656;
            const byte noColumn = 0xFF, shiftColumn = 0xFD;
            const byte leftShiftRow = 1 << 7;
            C128KeyboardMatrix kb = new C128KeyboardMatrix();
            long now = 0;
            kb.MachineTicks = () => now;
            byte[] lastRead = new byte[8];
            byte[] taken = new byte[8];
            string text = string.Empty;

            byte Read(byte mask)
            {
                kb.SetKeyboardColumn(mask);
                return (byte)~kb.ReadKeyboardRow();
            }

            kb.QueueText("!((?");
            for (int frame = 0; frame < 60; frame++)
            {
                now += ticksPerFrame;
                Read(noColumn);
                Read(noColumn);
                bool shift = (Read(shiftColumn) & leftShiftRow) != 0;
                Read(0x7F);
                Read(0x7F);
                for (int i = 0; i < 7; i++)
                {
                    Read(noColumn);
                }

                for (int column = 7; column >= 0; column--)
                {
                    byte rows = Read((byte)~(1 << column));
                    bool same = rows == lastRead[column];
                    lastRead[column] = rows;
                    if (same && rows != taken[column])
                    {
                        byte down = (byte)(rows & ~taken[column]);
                        taken[column] = rows;
                        if (column == 1)
                        {
                            down &= unchecked((byte)~leftShiftRow);
                        }

                        text += (column, down, shift) switch
                        {
                            (7, 1 << 0, true) => "!",
                            (3, 1 << 3, true) => "(",
                            (6, 1 << 7, true) => "?",
                            (_, 0, _) => string.Empty,
                            _ => $"<column {column} rows {down:X2} shift {shift}>",
                        };
                    }

                    Read(noColumn);
                }
            }

            Assert.That(text, Is.EqualTo("!((?"));
        }

        // Drive the matrix exactly like the editor's scan: strobe one column low at a
        // time and read the row sense byte. Returns the single decode index whose bit
        // reads low while <paramref name="key"/> is held, or -1 if none.
        private static int ScanForPressedIndex(C128KeyboardMatrix kb)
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
        /// Matrix-scan unit test: select a column and assert the pressed key's row bit
        /// reads low. 'A' is column 1, row 2 — strobing column 1 must pull PB2 low.
        /// </summary>
        [Test]
        public void Matrix_SelectColumn_PressedKeyRowBitReadsLow()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

            kb.KeyDown(HostKey.A);
            kb.SetKeyboardColumn(unchecked((byte)~(1 << 1)));  // strobe column 1
            byte rows = kb.ReadKeyboardRow();
            kb.KeyUp(HostKey.A);

            Assert.That(rows & (1 << 2), Is.EqualTo(0), "'A' (col 1, row 2) should pull PB2 low");
            Assert.That(rows & (1 << 0), Is.Not.EqualTo(0), "an unpressed row bit stays high");
        }

        /// <summary>
        /// A momentary press — KeyDown then KeyUp with no scan in between, the way an
        /// on-screen-keyboard click delivers it — is still held for exactly one scan so
        /// the guest's keyboard poll registers it (RETURN, cursor and function keys).
        /// </summary>
        [Test]
        public void MomentaryPress_SurvivesOneScan()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

            kb.KeyDown(HostKey.Return);
            kb.KeyUp(HostKey.Return);     // released before any scan ran

            // RETURN is matrix index 1 (column 0, row 1).
            Assert.That(ScanForPressedIndex(kb), Is.EqualTo(1), "held for the first scan");
            Assert.That(ScanForPressedIndex(kb), Is.EqualTo(-1), "released after one scan");
        }

        /// <summary>Every probed key decodes to its canonical (C64-compatible) matrix index.</summary>
        [Test]
        public void Matrix_DecodeIndices_MatchEditorTable()
        {
            C128KeyboardMatrix kb = new C128KeyboardMatrix();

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

        /// <summary>
        /// The machine exposes a virtual keyboard whose top row reads as a physical
        /// QWERTY row (the on-screen keyboard reads like a real C128, not the scrambled
        /// electrical matrix order).
        /// </summary>
        [Test]
        public void VirtualKeyboard_RendersPhysicalQwertyLayout()
        {
            C128Machine c128 = new C128Machine();
            KeyboardLayout layout = ((IVirtualKeyboardMachine)c128).GetKeyboardLayout();

            string[] topRow = { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P" };
            double row = -1;
            double prevCol = -1;
            for (int i = 0; i < topRow.Length; i++)
            {
                KeyDefinition? key = FindKey(layout, topRow[i]);
                Assert.That(key, Is.Not.Null, $"'{topRow[i]}' should be on the virtual keyboard");
                if (i == 0) row = key!.Row;
                Assert.That(key!.Row, Is.EqualTo(row), $"'{topRow[i]}' should be on the QWERTY row");
                Assert.That(key.Column, Is.GreaterThan(prevCol), $"'{topRow[i]}' should sit right of the previous key");
                prevCol = key.Column;
            }
        }

        // Find a rendered key by its centre-legend (or any-legend) label text.
        /// <summary>
        /// Every key the C128 has more than the C64 is on the keyboard and reaches the machine: a contact on
        /// one of the three extra lines, or CAPS LOCK. 40/80 DISPLAY is a machine option and sends nothing.
        /// </summary>
        [Test]
        public void VirtualKeyboard_ExtraKeysReachTheMachine()
        {
            C128Machine c128 = new C128Machine();
            KeyboardLayout layout = ((IVirtualKeyboardMachine)c128).GetKeyboardLayout();
            KeyboardSection extra = layout.Sections[layout.Sections.Count - 1];
            Assert.That(extra.Keys.Count, Is.EqualTo(26));
            RetroCore.Machines.C128.Keyboard.C128KeyboardMatrix matrix = new RetroCore.Machines.C128.Keyboard.C128KeyboardMatrix();
            int extended = 0;
            for (int i = 0; i < extra.Keys.Count; i++)
            {
                KeyDefinition key = extra.Keys[i];
                if (key.Legends[0].Text == "40/80\nDISPLAY")
                {
                    Assert.That(key.Outputs.Count, Is.Zero);
                    continue;
                }
                HostKey host = key.Outputs[0].Key;
                if (host == HostKey.CapsLock) continue;
                Assert.That(matrix.IsExtendedKey(host), Is.True, key.Legends[0].Text);
                extended++;
            }
            Assert.That(extended, Is.EqualTo(24));
        }

        /// <summary>
        /// CAPS LOCK stays down after it is let go, and comes up at the next press. The repeats a PC sends
        /// for a held key are not presses.
        /// </summary>
        [Test]
        public void CapsLock_StaysDownUntilPressedAgain()
        {
            C128Machine c128 = new C128Machine();
            IInputMachine input = c128;
            input.KeyDown(HostKey.CapsLock);
            input.KeyDown(HostKey.CapsLock);
            Assert.That(c128.CapsLockKeyDown, Is.True);
            input.KeyUp(HostKey.CapsLock);
            Assert.That(c128.CapsLockKeyDown, Is.True, "let go");
            input.KeyDown(HostKey.CapsLock);
            Assert.That(c128.CapsLockKeyDown, Is.False, "second press");
        }

        /// <summary>
        /// The PC keys F2, F4, F6 and F8 are SHIFT and the function key beside them on a C128, whose four
        /// function keys are marked F1/F2, F3/F4, F5/F6 and F7/F8. Both cells go down, and both come up.
        /// </summary>
        /// <param name="key">The PC key.</param>
        /// <param name="under">The C128 key it is with SHIFT.</param>
        [TestCase(HostKey.F2, HostKey.F1)]
        [TestCase(HostKey.F4, HostKey.F3)]
        [TestCase(HostKey.F6, HostKey.F5)]
        [TestCase(HostKey.F8, HostKey.F7)]
        public void AnEvenFunctionKeyOfThePc_IsShiftAndTheOddOne_AndLetsGoOfBoth(HostKey key, HostKey under)
        {
            C128Machine c128 = new C128Machine();
            IInputMachine input = c128;
            C128KeyboardMatrix kb = c128.Keyboard;

            input.KeyDown(key);
            Assert.That(IsCellDown(kb, under), Is.True, "the function key");
            Assert.That(IsCellDown(kb, HostKey.LeftShift), Is.True, "SHIFT");
            Assert.That(CellsDown(kb), Is.EqualTo(2), "nothing else");

            input.KeyUp(key);
            Assert.That(CellsDown(kb), Is.EqualTo(0));

            input.KeyDown(under);
            Assert.That(CellsDown(kb), Is.EqualTo(1), "the odd key alone is without SHIFT");
            input.KeyUp(under);
        }

        private static bool IsCellDown(C128KeyboardMatrix kb, HostKey key)
        {
            RetroCore.Chips.Base.MatrixKey cell = kb.GetKey(key)!;
            kb.SetKeyboardColumn((byte)~(1 << cell.Column));
            return (kb.ReadKeyboardRow() & (1 << cell.Row)) == 0;
        }

        private static int CellsDown(C128KeyboardMatrix kb)
        {
            int down = 0;
            for (int col = 0; col < 8; col++)
            {
                kb.SetKeyboardColumn((byte)~(1 << col));
                byte rows = kb.ReadKeyboardRow();
                for (int row = 0; row < 8; row++)
                {
                    if ((rows & (1 << row)) == 0) down++;
                }
            }
            return down;
        }

        private static KeyDefinition? FindKey(KeyboardLayout layout, string label)
        {
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                System.Collections.Generic.IReadOnlyList<KeyDefinition> keys = layout.Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    System.Collections.Generic.IReadOnlyList<KeyLegend> legends = keys[k].Legends;
                    for (int l = 0; l < legends.Count; l++)
                    {
                        if (legends[l].Text == label) return keys[k];
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Diagnostic: after boot, select a column on CIA1 Port A through the bus and
        /// read CIA1 Port B — a held key's row bit must read low. Proves the CIA1 ⇄
        /// matrix wiring works at the bus level (independent of editor timing).
        /// </summary>
        [Test]
        public void Cia1_BusLevel_KeyboardScan_SeesHeldKey()
        {
            C128Machine c128 = C128TestSupport.BuildBootMachine();

            // Boot for a while so the KERNAL has programmed the CIA data-direction
            // registers (PA = output columns, PB = input rows).
            for (int i = 0; i < 30; i++) c128.Run(100_000);

            // 'A' is at column 1, row 2. Hold it, select column 1 ($DC00 = ~bit1),
            // read $DC01 — bit 2 must be low.
            c128.Keyboard.KeyDown(HostKey.A);
            c128.Poke(0xDC00, unchecked((byte)~(1 << 1)));
            byte portB = c128.Peek(0xDC01);
            c128.Keyboard.KeyUp(HostKey.A);

            byte ddrA = c128.Peek(0xDC02);
            byte ddrB = c128.Peek(0xDC03);
            Assert.That(portB & (1 << 2), Is.EqualTo(0),
                $"CIA1 PB2 should read low for 'A' (DDRA=${ddrA:X2} DDRB=${ddrB:X2} PB=${portB:X2})");
        }

        /// <summary>
        /// End-to-end: after the KERNAL boots, characters typed through the matrix are
        /// echoed onto the native 40-column screen as the correct screen codes — proving
        /// the matrix wiring + CIA1 scan path deliver real keystrokes to BASIC 7.0.
        /// </summary>
        [Test]
        public void TypedText_EchoesToScreen_ThroughBootedKernal()
        {
            C128Machine c128 = C128TestSupport.BuildBootMachine();

            // Boot to the BASIC editor.
            for (int i = 0; i < 60; i++) c128.Run(100_000);

            // Type "PRINT" the same way the host does — one queued char at a time.
            ((IMatrixKeyboardMachine)c128).QueueChar('P');
            ((IMatrixKeyboardMachine)c128).QueueChar('R');
            ((IMatrixKeyboardMachine)c128).QueueChar('I');
            ((IMatrixKeyboardMachine)c128).QueueChar('N');
            ((IMatrixKeyboardMachine)c128).QueueChar('T');

            // Pump until the matrix queue has played every key into the editor's 60 Hz
            // scan, then a little more so the screen editor echoes them.
            for (int i = 0; i < 400 && c128.Keyboard.QueuedCount > 0; i++) c128.Run(8_000);
            for (int i = 0; i < 40; i++) c128.Run(20_000);

            // Screen codes for P R I N T = $10 $12 $09 $0E $14.
            byte[] print = { 0x10, 0x12, 0x09, 0x0E, 0x14 };
            bool found = C128TestSupport.ScreenContains(c128, NativeScreenBase, print);

            Assert.That(found, Is.True,
                "typed PRINT should appear on the C128 native screen, proving the type path reaches BASIC 7.0");
        }

        /// <summary>
        /// Like characters in a row, shifted ones too, all reach the screen: the editor takes a key held
        /// through two passes for one key, so the queue must let it see every key up in between.
        /// </summary>
        [Test]
        public void QueuedText_LikeCharactersInARow_AllReachTheScreen()
        {
            const string text = "+11 *220 \"\"!!";      // screen code = ASCII for all of these
            C128Machine c128 = C128TestSupport.BuildBootMachine();
            for (int i = 0; i < 60; i++) c128.Run(100_000);

            byte[] screenCodes = new byte[text.Length];
            for (int i = 0; i < text.Length; i++)
            {
                screenCodes[i] = (byte)text[i];
                ((IMatrixKeyboardMachine)c128).QueueChar(text[i]);
            }
            for (int i = 0; i < 400 && c128.Keyboard.QueuedCount > 0; i++) c128.Run(8_000);
            Assert.That(c128.Keyboard.QueuedCount, Is.EqualTo(0), "the whole text is typed");
            for (int i = 0; i < 40; i++) c128.Run(20_000);

            Assert.That(C128TestSupport.ScreenContains(c128, NativeScreenBase, screenCodes), Is.True);
        }

        /// <summary>
        /// The CAPS LOCK key is bit 6 of the 8502 port at $01: 1 with the key up, 0 with it down
        /// ("Mapping the Commodore 128", location $01). The key starts up and a reset leaves it
        /// where it is. Needs no ROM: only the port is read.
        /// </summary>
        [Test]
        public void CapsLockKey_IsBit6OfThe8502Port_UpReads1()
        {
            C128Machine c128 = new C128Machine(c64Rom: null);
            c128.Poke(0x0000, 0x2F);          // the KERNAL's direction value: bit 6 is an input

            Assert.That(c128.CapsLockKeyDown, Is.False, "the key starts up");
            Assert.That(c128.Peek(0x0001) & 0x40, Is.EqualTo(0x40), "key up reads 1");


            c128.CapsLockKeyDown = true;
            Assert.That(c128.Peek(0x0001) & 0x40, Is.EqualTo(0x00), "key down reads 0");

            c128.Reset();
            c128.Poke(0x0000, 0x2F);
            Assert.That(c128.CapsLockKeyDown, Is.True, "a reset does not move a latching key");
            Assert.That(c128.Peek(0x0001) & 0x40, Is.EqualTo(0x00));
        }

        /// <summary>
        /// Typed ';' and ':' must reach the screen as ';' and ':' (screen codes $3B and $3A),
        /// the two keys right of L on the C128 keyboard. Found 2026-11-18 by the controller
        /// end-to-end test: the same text typed on a C64 arrived right, on the C128 ';' arrived as
        /// '[' and ':' as the pound sign. Cause (BUGS.md row "C128 typed ; and :"): the CAPS LOCK
        /// key line was not wired, bit 6 of $01 read 0 = key down, and a national KERNAL takes
        /// that key as ASCII/DIN and switched to its national key tables. With the key up the
        /// KERNAL uses the tables that match the key caps.
        /// <para>The fault only shows with a national KERNAL (the US KERNAL has one set of key
        /// tables), so the test asks for the Norwegian KERNAL by its checksum, whatever the
        /// installed file is called, and fails with the standard text when it is not
        /// installed.</para>
        /// </summary>
        [Test]
        public void TypedSemicolonAndColon_EchoAsThemselves_NorwegianKernal()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine(C128TestSupport.NorwegianKernalSha1);
            Assert.That(c128, Is.Not.Null, "C128 ROMs not found in the repository ROM library");

            for (int i = 0; i < 60; i++) c128!.Run(100_000);

            ((IMatrixKeyboardMachine)c128!).QueueChar('A');
            ((IMatrixKeyboardMachine)c128).QueueChar(';');
            ((IMatrixKeyboardMachine)c128).QueueChar(':');
            ((IMatrixKeyboardMachine)c128).QueueChar('A');
            for (int i = 0; i < 400 && c128.Keyboard.QueuedCount > 0; i++) c128.Run(8_000);
            for (int i = 0; i < 40; i++) c128.Run(20_000);

            // A ; : A = $01 $3B $3A $01.
            byte[] typed = { 0x01, 0x3B, 0x3A, 0x01 };
            Assert.That(C128TestSupport.ScreenContains(c128, NativeScreenBase, typed), Is.True,
                "typed A;:A should appear on the C128 screen as A;:A");
        }
    }
}
