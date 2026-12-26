//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// Builds the shared TDV 2200/9 S terminal specification by running the real 9 S firmware (U93,
    /// U32) with the real 4580 keyboard ROM tables: keys.json, host-sequences.json, pc-keymap.json,
    /// the font folder and SPEC.md.
    /// </summary>
    /// <remarks>
    /// <para><b>Rules the generator keeps</b></para>
    /// Every measured value is produced here by the machine; nothing measured is typed in. The
    /// machine is driven only through its inputs (keyboard line bytes, host line bytes, set-up menu
    /// keys) and read only through its outputs (host line bytes, character and attribute RAM, the
    /// cursor registers, the rendered picture). Every key case and every host case runs on its own
    /// freshly booted terminal, so no case can leave state behind for the next.
    /// <para><b>Set-up states</b></para>
    /// A is the factory set-up (Graphic Rendition Attr., Extended Control Mode Off) with the Online
    /// switch on. B is A with Graphic Rendition SGR and Extended Control Mode On, set through the
    /// terminal's own set-up menu; the set-up bytes the firmware then writes are read back and used
    /// to boot every state B case.
    /// </remarks>
    internal static class Tdv2200SpecGenerator
    {
        /// <summary>
        /// The spec's version: major changes when a file's shape changes, minor when cases are added.
        /// </summary>
        public const string SpecVersion = "1.1.0";

        /// <summary>
        /// The set-up memory parameter bytes the terminal starts from.
        /// </summary>
        public const int SetupByteCount = 11;

        /// <summary>
        /// Set-up byte 3 with the Online switch on, as every host-line test boots (factory has it off).
        /// </summary>
        public const byte OnlineSetupByte3 = 0x21;

        /// <summary>
        /// Escape.
        /// </summary>
        private const byte Esc = 0x1B;

        /// <summary>
        /// The key position names and the names printed in "Keyboard Layout-Definitions 965313 -0-.txt"
        /// (Tandberg ROM archive, folder "TDV-2200S Keyboard 4580"), column Name, as pairs. The three
        /// Norwegian letter keys are written as their letters.
        /// </summary>
        private static readonly string[] s_layoutNames =
        {
            "A5", "Space", "E10", "0 =", "E1", "1 !", "E2", "2 \"", "E3", "3 #", "E4", "4 $", "E5", "5 %",
            "E6", "6 &", "E7", "7 /", "E8", "8 (", "E9", "9 )", "C11", "Æ", "C10", "Ø", "B8", ", ;",
            "E11", "+ ?", "B9", ". :", "B10", "- _", "D11", "Å", "C1", "A", "B5", "B", "B3", "C", "C3", "D",
            "D3", "E", "C4", "F", "C5", "G", "C6", "H", "D8", "I", "C7", "J", "C8", "K", "C9", "L", "B7", "M",
            "B6", "N", "D9", "O", "D10", "P", "D1", "Q", "D4", "R", "C2", "S", "D5", "T", "D7", "U", "B4", "V",
            "D2", "W", "B2", "X", "D6", "Y", "B1", "Z", "D12", "^ ~", "B0", "< >", "C12", "' *", "E12", "@ `",
            "E14", "Del", "G50", "---", "G9", "MERK", "G10", "FELT", "E50", "---", "G11", "AVSN", "D50", "---",
            "G12", "SETN", "C50", "---", "G13", "ORD", "B50", "---", "A47", "TABLeft", "A50", "---",
            "A49", "TABRight", "F47", "TAB+ TAB-", "E48", "JUST", "F48", "(... ...)", "F49", "/aaa aaa",
            "E51", "F5", "E52", "F6", "E53", "F7", "E54", "F8", "D48", "ANGRE", "D99", "EKSP INNS",
            "C99", "Squiggle", "E47", "<< >>", "E49", "<> ><", "D13", "LineFeed", "F54", "F4 [CLEAR]",
            "F52", "F2 [SI]", "F50", "---", "F51", "F1", "F53", "F3 [SO]", "G1", "P1", "G2", "P2", "G3", "P3",
            "G4", "P4", "G5", "P5", "G6", "P6", "G7", "P7", "G8", "P8", "C48", "Up", "A48", "Down",
            "B49", "Right", "B47", "Left", "B48", "Home", "G51", "FUNK [STOP PRINT]", "G52", "SKRIV [START PRINT]",
            "C47", "FieldLeft", "C49", "FieldRight", "D47", "RollUp RollLeft", "D49", "RollDown RollRight",
            "G53", "HJELP [MODE]", "G54", "SLUTT [BREAK]", "C13", "CartridgeReturn", "G0", "ESC",
            "A51", "0 (np)", "B51", "1 (np)", "B52", "2 (np)", "B53", "3 (np)", "C51", "4 (np)", "C52", "5 (np)",
            "C53", "6 (np)", "D51", "7 (np)", "D52", "8 (np)", "D53", "9 (np)", "C54", "- (np)", "A53", ". (np)",
            "D54", "SP (np)", "B54", "ENTER (np)", "E13", "NewParagraph", "G49", "FLYTT", "G47", "STRYK",
            "G48", "KOPI", "G14", "LOKAL",
        };

        /// <summary>
        /// The modifier states measured for every key.
        /// </summary>
        private static readonly string[] s_modifiers = { "plain", "shift", "ctrl", "ctrl+shift", "lock", "caps" };

        private static readonly string[] s_c0Names =
        {
            "NUL", "SOH", "STX", "ETX", "EOT", "ENQ", "ACK", "BEL", "BS", "HT", "LF", "VT", "FF", "CR", "SO", "SI",
            "DLE", "DC1", "DC2", "DC3", "DC4", "NAK", "SYN", "ETB", "CAN", "EM", "SUB", "ESC", "FS", "GS", "RS", "US",
        };

        /// <summary>
        /// Writes the common header of every JSON file.
        /// </summary>
        /// <param name="w">
        /// The writer.
        /// </param>
        /// <param name="file">
        /// The file's kind.
        /// </param>
        public delegate void HeaderWriter(Utf8JsonWriter w, string file);

        /// <summary>
        /// The set-up bytes of state A: the older TDV 2115 compatible set-up
        /// (<see cref="TDV2200Machine.Tdv2115CompatibleParameters"/>, the emulator's factory set-up
        /// until 2026-12-07) with the Online switch on. Set explicitly, so the spec does not follow
        /// the emulator's default.
        /// </summary>
        /// <returns>
        /// Eleven bytes.
        /// </returns>
        public static byte[] StateASetup()
        {
            byte[] bytes = new byte[SetupByteCount];
            Array.Copy(TDV2200Machine.Tdv2115CompatibleParameters, bytes, SetupByteCount);
            bytes[3] = OnlineSetupByte3;
            return bytes;
        }

        /// <summary>
        /// Makes state B through the terminal's own set-up menu: Function Switches, Graphic
        /// Rendition Mode stepped to SGR and Extended Control Mode to On, Make Switches Permanent,
        /// leave set-up. Returns the set-up bytes the firmware wrote.
        /// </summary>
        /// <param name="nvramFolder">
        /// Scratch folder for the machine.
        /// </param>
        /// <param name="rows">
        /// Receives the two menu rows as the firmware showed them after the change.
        /// </param>
        /// <returns>
        /// Eleven bytes read back from the set-up chip.
        /// </returns>
        public static byte[] MakeStateBSetup(string nvramFolder, out string[] rows)
        {
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(StateASetup(), nvramFolder);
            OpenMenuPage(rig, 1);
            // The page opens on its first row (screen row 2); Graphic Rendition is row 4 and
            // Extended Control Mode row 13, as the firmware draws the page (Rev. Lev. 24).
            StepRowTo(rig, 2, 4, "SGR");
            StepRowTo(rig, 9, 13, "On");
            rows = new[] { rig.RowText(4), rig.RowText(13) };
            rig.Press(HostKey.Escape, false, 3_000_000);
            rig.Press(HostKey.Escape, false, 3_000_000);
            Expect(rig.RowText(9).Contains("Make Switches Permanent", StringComparison.Ordinal), "the exit menu");
            rig.Press(HostKey.NumPadEnter, false, 3_000_000);
            rig.Press(HostKey.Escape, false, 20_000_000);
            byte[] bytes = new byte[SetupByteCount];
            for (int i = 0; i < SetupByteCount; i++)
            {
                bytes[i] = rig.Machine.Earom.ReadPackedByte(i);
            }
            return bytes;
        }

        /// <summary>
        /// Every key case for both states, keyboard bytes and repeat rule from the ROM, not yet measured.
        /// </summary>
        /// <param name="keyboard">
        /// The 4580 model over its ROM.
        /// </param>
        /// <returns>
        /// The cases, position by position.
        /// </returns>
        public static List<KeyCase> BuildKeyCases(Tdv4580Keyboard keyboard)
        {
            List<KeyCase> cases = new List<KeyCase>();
            string[] states = { "A", "B" };
            Span<byte> codes = stackalloc byte[2];
            for (int position = 0; position < Tdv4580Keyboard.KeyCount; position++)
            {
                if (Tdv4580Keyboard.PositionName(position).Length == 0)
                {
                    continue;
                }
                for (int s = 0; s < states.Length; s++)
                {
                    for (int m = 0; m < s_modifiers.Length; m++)
                    {
                        string modifiers = s_modifiers[m];
                        bool shift = modifiers == "shift" || modifiers == "ctrl+shift";
                        bool control = modifiers == "ctrl" || modifiers == "ctrl+shift";
                        bool shiftLock = modifiers == "lock";
                        int n = keyboard.CodesFor(position, shift, shiftLock, control, codes);
                        KeyCase c = new KeyCase
                        {
                            Position = position,
                            State = states[s],
                            Modifiers = modifiers,
                            KeyboardBytes = codes.Slice(0, n).ToArray(),
                            CapsFirst = modifiers == "caps",
                            Repeats = keyboard.Repeats(position, shift, shiftLock, control),
                        };
                        cases.Add(c);
                    }
                }
            }
            return cases;
        }

        /// <summary>
        /// Measures every key case, one fresh terminal for each distinct input (state, CAPS, keyboard
        /// bytes). Cases that put exactly the same bytes on the keyboard line from the same state
        /// share one measurement: the terminal cannot tell them apart (LOCK is inside the keyboard;
        /// Ctrl+Shift sends the Ctrl bytes).
        /// </summary>
        /// <param name="cases">
        /// The cases.
        /// </param>
        /// <param name="setupA">
        /// State A set-up bytes.
        /// </param>
        /// <param name="setupB">
        /// State B set-up bytes.
        /// </param>
        /// <param name="scratch">
        /// Scratch folder.
        /// </param>
        /// <param name="parallel">
        /// Terminals run at once.
        /// </param>
        public static void MeasureKeyCases(List<KeyCase> cases, byte[] setupA, byte[] setupB, string scratch, int parallel)
        {
            Dictionary<string, int> firstOf = new Dictionary<string, int>();
            List<int> jobs = new List<int>();
            int[] owner = new int[cases.Count];
            for (int i = 0; i < cases.Count; i++)
            {
                owner[i] = -1;
                if (cases[i].KeyboardBytes.Length == 0)
                {
                    continue;
                }
                string key = cases[i].State + "|" + cases[i].CapsFirst + "|" + Hex(cases[i].KeyboardBytes);
                if (firstOf.TryGetValue(key, out int first))
                {
                    owner[i] = first;
                    continue;
                }
                firstOf[key] = i;
                owner[i] = i;
                jobs.Add(i);
            }
            Measurement[] results = new Measurement[cases.Count];
            ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = parallel };
            Parallel.For(0, jobs.Count, options, j =>
            {
                KeyCase c = cases[jobs[j]];
                results[jobs[j]] = MeasureKey(c.State == "A" ? setupA : setupB, c.CapsFirst, c.KeyboardBytes,
                    Path.Combine(scratch, "k" + j));
            });
            for (int i = 0; i < cases.Count; i++)
            {
                if (owner[i] >= 0)
                {
                    cases[i].Result = results[owner[i]];
                }
            }
        }

        /// <summary>
        /// Measures one key on a fresh terminal: boots, switches CAPS on when asked, then puts the
        /// key's keyboard bytes on the keyboard line and waits until the host line is quiet.
        /// </summary>
        /// <param name="setup">
        /// The set-up bytes.
        /// </param>
        /// <param name="capsFirst">
        /// True to send FF C1 (the 4580's CAPS on) first.
        /// </param>
        /// <param name="keyboardBytes">
        /// The key's bytes.
        /// </param>
        /// <param name="nvramFolder">
        /// Scratch folder for the machine.
        /// </param>
        /// <returns>
        /// The measurement.
        /// </returns>
        public static Measurement MeasureKey(byte[] setup, bool capsFirst, byte[] keyboardBytes, string nvramFolder)
        {
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, nvramFolder);
            rig.RunUntilQuiet();
            rig.TakeHostBytes();
            Measurement m = new Measurement();
            if (capsFirst)
            {
                rig.SendFromKeyboard(new byte[] { 0xFF, 0xC1 });
                rig.RunUntilQuiet();
                m.CapsHostBytes = rig.TakeHostBytes();
            }
            m.Before = rig.Snapshot();
            rig.SendFromKeyboard(keyboardBytes);
            rig.RunUntilQuiet();
            m.HostBytes = rig.TakeHostBytes();
            m.After = rig.Snapshot();
            Tdv2200SpecRig.RemoveFolder(nvramFolder);
            return m;
        }

        /// <summary>
        /// Measures one host case on a fresh terminal: boots, erases the screen with EM (19), then
        /// sends the case's bytes and waits until the line is quiet.
        /// </summary>
        /// <param name="setup">
        /// The set-up bytes.
        /// </param>
        /// <param name="bytes">
        /// The case's bytes.
        /// </param>
        /// <param name="nvramFolder">
        /// Scratch folder for the machine.
        /// </param>
        /// <returns>
        /// The measurement.
        /// </returns>
        public static Measurement MeasureHost(byte[] setup, byte[] bytes, string nvramFolder)
        {
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, nvramFolder);
            rig.SendFromHost(new byte[] { 0x19 });
            rig.RunUntilQuiet();
            rig.TakeHostBytes();
            Measurement m = new Measurement();
            m.Before = rig.Snapshot();
            rig.SendFromHost(bytes);
            rig.RunUntilQuiet();
            m.HostBytes = rig.TakeHostBytes();
            m.After = rig.Snapshot();
            Tdv2200SpecRig.RemoveFolder(nvramFolder);
            return m;
        }

        /// <summary>
        /// Measures every host case, one fresh terminal each.
        /// </summary>
        /// <param name="cases">
        /// The cases.
        /// </param>
        /// <param name="setupA">
        /// State A set-up bytes.
        /// </param>
        /// <param name="setupB">
        /// State B set-up bytes.
        /// </param>
        /// <param name="scratch">
        /// Scratch folder.
        /// </param>
        /// <param name="parallel">
        /// Terminals run at once.
        /// </param>
        public static void MeasureHostCases(List<HostCase> cases, byte[] setupA, byte[] setupB, string scratch, int parallel)
        {
            ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = parallel };
            Parallel.For(0, cases.Count, options, i =>
            {
                HostCase c = cases[i];
                c.Result = MeasureHost(c.State == "A" ? setupA : setupB, c.Bytes, Path.Combine(scratch, "h" + i));
            });
        }

        /// <summary>
        /// The host cases, for both states unless a group says otherwise.
        /// </summary>
        /// <returns>
        /// The cases.
        /// </returns>
        public static List<HostCase> BuildHostCases()
        {
            List<HostCase> cases = new List<HostCase>();
            string[] both = { "A", "B" };
            byte[] four = Ascii("AAAA");
            byte[] down12 = Repeat(0x0B, 12);
            for (int s = 0; s < both.Length; s++)
            {
                string st = both[s];
                // Every C0 code and DEL, on the top row and after twelve VT (0B) bytes.
                for (int code = 0; code <= 0x20; code++)
                {
                    byte b = code == 0x20 ? (byte)0x7F : (byte)code;
                    string n = ByteName(b);
                    Add(cases, st, "c0", "c0-top-" + b.ToString("X2"), "AAAA, " + n + ", Z", Cat(four, new[] { b }, Ascii("Z")));
                    Add(cases, st, "c0", "c0-mid-" + b.ToString("X2"), "VT x12, AAAA, " + n + ", Z", Cat(down12, four, new[] { b }, Ascii("Z")));
                }
                // DLE with two bytes after it, then Z.
                byte[,] dle =
                {
                    { 0x00, 0x00 }, { 0x05, 0x0A }, { 0x18, 0x4F }, { 0x19, 0x00 }, { 0x1F, 0x00 }, { 0x00, 0x50 },
                    { 0x00, 0x60 }, { 0x20, 0x20 }, { 0x25, 0x2A }, { 0x38, 0x6F }, { 0x39, 0x20 }, { 0x20, 0x70 },
                    { 0x40, 0x40 }, { 0x7F, 0x7F },
                };
                for (int i = 0; i < dle.GetLength(0); i++)
                {
                    byte r = dle[i, 0];
                    byte c = dle[i, 1];
                    Add(cases, st, "dle", "dle-" + r.ToString("X2") + c.ToString("X2"), "DLE " + r.ToString("X2") + " " + c.ToString("X2") + ", Z",
                        new byte[] { 0x10, r, c, (byte)'Z' });
                }
                // The last column.
                Add(cases, st, "line-end", "col79-two", "79 x A, then B C", Cat(Repeat((byte)'A', 79), Ascii("BC")));
                Add(cases, st, "line-end", "col79-crlf", "80 x A, CR, LF, Z", Cat(Repeat((byte)'A', 80), new byte[] { 0x0D, 0x0A }, Ascii("Z")));
                Add(cases, st, "line-end", "row24-lf", "VT x24, X, LF, Y", Cat(Repeat(0x0B, 24), Ascii("X"), new byte[] { 0x0A }, Ascii("Y")));
                Add(cases, st, "line-end", "row24-col79", "VT x24, 79 x A, B, C", Cat(Repeat(0x0B, 24), Repeat((byte)'A', 79), Ascii("BC")));
                // Rolls with a marker on the top and the bottom row.
                byte[] marks = Cat(Ascii("TOP"), new byte[] { 0x0D }, Repeat(0x0B, 24), Ascii("BOT"), new byte[] { 0x0D }, Repeat(0x1C, 12));
                Add(cases, st, "roll", "roll-ff", "TOP, CR, VT x24, BOT, CR, FS x12, FF", Cat(marks, new byte[] { 0x0C }));
                Add(cases, st, "roll", "roll-etb", "TOP, CR, VT x24, BOT, CR, FS x12, ETB", Cat(marks, new byte[] { 0x17 }));
                Add(cases, st, "roll", "roll-ff-ff", "TOP, CR, VT x24, BOT, CR, FS x12, FF, FF", Cat(marks, new byte[] { 0x0C, 0x0C }));
                // Tab stops.
                Add(cases, st, "tab", "tab-plain", "HT A HT B", new byte[] { 0x09, (byte)'A', 0x09, (byte)'B' });
                Add(cases, st, "tab", "tab-esc-h", "20 spaces, ESC H, CR, HT, A", Cat(Repeat(0x20, 20), new byte[] { Esc, (byte)'H', 0x0D, 0x09 }, Ascii("A")));
                Add(cases, st, "tab", "tab-esc-h-csi-0g", "20 spaces, ESC H, CR, 20 spaces, CSI 0 g, CR, HT, A",
                    Cat(Repeat(0x20, 20), new byte[] { Esc, (byte)'H', 0x0D }, Repeat(0x20, 20), Csi("0g"), new byte[] { 0x0D, 0x09 }, Ascii("A")));
                Add(cases, st, "tab", "tab-csi-3g", "CSI 3 g, CR, HT, A", Cat(Csi("3g"), new byte[] { 0x0D, 0x09 }, Ascii("A")));
                Add(cases, st, "tab", "tab-at-col-20", "20 spaces, HT, A", Cat(Repeat(0x20, 20), new byte[] { 0x09 }, Ascii("A")));
                // SO and SI, and bytes with bit 7 set.
                Add(cases, st, "so-si", "so-si", "A SO B SI C", new byte[] { (byte)'A', 0x0E, (byte)'B', 0x0F, (byte)'C' });
                Add(cases, st, "so-si", "so-y-si", "SO Y SI A", new byte[] { 0x0E, (byte)'Y', 0x0F, (byte)'A' });
                byte[] high = { 0x80, 0x81, 0x8E, 0x8F, 0x9B, 0xA0, 0xC1, 0xDB, 0xE1, 0xFF };
                for (int i = 0; i < high.Length; i++)
                {
                    Add(cases, st, "8-bit", "high-" + high[i].ToString("X2"), "A, " + high[i].ToString("X2") + ", B", new byte[] { (byte)'A', high[i], (byte)'B' });
                }
                Add(cases, st, "8-bit", "high-9b-43", "A, 9B 43, B", new byte[] { (byte)'A', 0x9B, 0x43, (byte)'B' });
                // ESC and every byte 20-7E, then a.
                for (int b = 0x20; b <= 0x7E; b++)
                {
                    Add(cases, st, "esc", "esc-" + b.ToString("X2"), "ESC " + ByteName((byte)b) + ", a", new byte[] { Esc, (byte)b, (byte)'a' });
                }
                for (int d = (byte)'0'; d <= (byte)'9'; d++)
                {
                    Add(cases, st, "esc", "esc-23-" + d.ToString("X2"), "AB, ESC # " + (char)d + ", CD", new byte[] { (byte)'A', (byte)'B', Esc, (byte)'#', (byte)d, (byte)'C', (byte)'D' });
                }
                Add(cases, st, "esc", "esc-O-two", "ESC O, a, b", new byte[] { Esc, (byte)'O', (byte)'a', (byte)'b' });
                Add(cases, st, "esc", "esc-privacy", "ESC ^ H I ESC \\, then Z", new byte[] { Esc, (byte)'^', (byte)'H', (byte)'I', Esc, (byte)'\\', (byte)'Z' });
                Add(cases, st, "extended", "esc-q-then-csi-c", "ESC Q, CSI C, Z", Cat(new byte[] { Esc, (byte)'Q' }, Csi("C"), Ascii("Z")));
                Add(cases, st, "extended", "csi-66l-then-csi-c", "CSI 66 l, CSI C, Z", Cat(Csi("66l"), Csi("C"), Ascii("Z")));
                Add(cases, st, "extended", "csi-66h-then-csi-c", "CSI 66 h, CSI C, Z", Cat(Csi("66h"), Csi("C"), Ascii("Z")));
                Add(cases, st, "extended", "csi-66l-esc-q-csi-c", "CSI 66 l, ESC Q, CSI C, Z", Cat(Csi("66l"), new byte[] { Esc, (byte)'Q' }, Csi("C"), Ascii("Z")));
                // Reports.
                byte[] at37 = Cat(Repeat(0x0B, 3), Repeat(0x20, 7));
                Add(cases, st, "report", "csi-6n-r3c7", "VT x3, 7 spaces, CSI 6 n", Cat(at37, Csi("6n")));
                Add(cases, st, "report", "csi-5n", "CSI 5 n", Csi("5n"));
                Add(cases, st, "report", "csi-c", "CSI c", Csi("c"));
                Add(cases, st, "report", "csi-0c", "CSI 0 c", Csi("0c"));
                Add(cases, st, "report", "csi-x", "CSI x", Csi("x"));
                Add(cases, st, "report", "esc-Z", "ESC Z", new byte[] { Esc, (byte)'Z' });
                Add(cases, st, "report", "enq", "ENQ", new byte[] { 0x05 });
                // SGR parameters.
                int[] sgr = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 21, 22, 24, 25, 27, 28, 50 };
                for (int i = 0; i < sgr.Length; i++)
                {
                    string p = sgr[i].ToString();
                    Add(cases, st, "sgr", "sgr-" + p, "CSI " + p + " m, AB, CSI 0 m, C", Cat(Csi(p + "m"), Ascii("AB"), Csi("0m"), Ascii("C")));
                }
                string[] sgrPairs = { "4;7", "2;5", "1;4", "7;8", "", "5;0" };
                for (int i = 0; i < sgrPairs.Length; i++)
                {
                    string p = sgrPairs[i];
                    Add(cases, st, "sgr", "sgr-pair-" + (p.Length == 0 ? "empty" : p.Replace(';', '-')), "CSI " + p + " m, AB, CSI m, C",
                        Cat(Csi(p + "m"), Ascii("AB"), Csi("m"), Ascii("C")));
                }
            }
            // Every CSI final byte 40-7E, state B, on three lines of text with the cursor at row 1,
            // column 3 (CSI 2;4 H), without a parameter and with 2; then an asterisk.
            byte[] text = Cat(Ascii("ABCDEFGHIJ"), new byte[] { 0x0D, 0x0B }, Ascii("KLMNOPQRST"), new byte[] { 0x0D, 0x0B }, Ascii("UVWXYZ0123"), Csi("2;4H"));
            for (int f = 0x40; f <= 0x7E; f++)
            {
                string fs = ((char)f).ToString();
                Add(cases, "B", "csi", "csi-" + f.ToString("X2"), "3 lines, CSI 2;4 H, CSI " + fs + ", *", Cat(text, Csi(fs), Ascii("*")));
                Add(cases, "B", "csi", "csi-2-" + f.ToString("X2"), "3 lines, CSI 2;4 H, CSI 2 " + fs + ", *", Cat(text, Csi("2" + fs), Ascii("*")));
            }
            // Cursor addressing with CSI H and f, in and out of range, state B.
            string[] h = { "H", "1;1H", "5;10H", "25;80H", "26;1H", "1;81H", "0;0H", "99;99H", "12;40f", "5H", ";5H" };
            for (int i = 0; i < h.Length; i++)
            {
                Add(cases, "B", "cup", "cup-" + h[i].Replace(';', '-'), "CSI " + h[i] + ", Z", Cat(Csi(h[i]), Ascii("Z")));
            }
            string[] moves = { "A", "B", "C", "D", "3A", "3B", "3C", "3D", "30B", "90C" };
            for (int i = 0; i < moves.Length; i++)
            {
                Add(cases, "B", "cup", "move-" + moves[i], "CSI 10;20 H, CSI " + moves[i] + ", Z", Cat(Csi("10;20H"), Csi(moves[i]), Ascii("Z")));
            }
            string[] erase = { "J", "0J", "1J", "2J", "K", "0K", "1K", "2K" };
            for (int i = 0; i < erase.Length; i++)
            {
                Add(cases, "B", "erase", "erase-" + erase[i], "3 lines, CSI 2;4 H, CSI " + erase[i] + ", *", Cat(text, Csi(erase[i]), Ascii("*")));
            }
            return cases;
        }

        /// <summary>
        /// Two-way readable form of bytes: two hex digits each, separated by spaces.
        /// </summary>
        /// <param name="bytes">
        /// The bytes.
        /// </param>
        /// <returns>
        /// For example "1B 5B 41"; empty for no bytes.
        /// </returns>
        public static string Hex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 3);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(' ');
                }
                sb.Append(bytes[i].ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Bytes in words for people: control codes by name, printable characters as themselves.
        /// </summary>
        /// <param name="bytes">
        /// The bytes.
        /// </param>
        /// <returns>
        /// For example "ESC [ 4 0 _".
        /// </returns>
        public static string Readable(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(' ');
                }
                sb.Append(ByteName(bytes[i]));
            }
            return sb.ToString();
        }

        /// <summary>
        /// One byte's name: NUL..US, SP, DEL, the character, or hex above 7F.
        /// </summary>
        /// <param name="b">
        /// The byte.
        /// </param>
        /// <returns>
        /// The name.
        /// </returns>
        public static string ByteName(byte b)
        {
            if (b < 0x20)
            {
                return s_c0Names[b];
            }
            if (b == 0x20)
            {
                return "SP";
            }
            if (b == 0x7F)
            {
                return "DEL";
            }
            if (b > 0x7F)
            {
                return b.ToString("X2");
            }
            return ((char)b).ToString();
        }

        /// <summary>
        /// The name printed for a key position in the layout file.
        /// </summary>
        /// <param name="position">
        /// The position name.
        /// </param>
        /// <returns>
        /// The legend, or an empty string.
        /// </returns>
        public static string LayoutName(string position)
        {
            for (int i = 0; i < s_layoutNames.Length; i += 2)
            {
                if (string.Equals(s_layoutNames[i], position, StringComparison.Ordinal))
                {
                    return s_layoutNames[i + 1];
                }
            }
            return string.Empty;
        }

        /// <summary>
        /// Writes keys.json.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="keyboard">
        /// The 4580 model over its ROM.
        /// </param>
        /// <param name="cases">
        /// The measured key cases.
        /// </param>
        /// <param name="header">
        /// Writes the common header fields.
        /// </param>
        public static void WriteKeys(string path, Tdv4580Keyboard keyboard, List<KeyCase> cases, HeaderWriter header)
        {
            using FileStream stream = File.Create(path);
            using Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            header(w, "keys");
            w.WriteString("method", "Each case runs on its own freshly booted terminal: the key's keyboard bytes (from the 4580 ROM tables, as its key routine picks them) are put on the keyboard line, and the terminal's host line is read until it has been quiet for "
                + Tdv2200SpecRig.QuietRoundsNeeded + " rounds of " + Tdv2200SpecRig.QuietRoundInstructions + " 8085 instructions (at most " + Tdv2200SpecRig.QuietMaxRounds
                + " rounds). For caps, the keyboard's CAPS-on bytes FF C1 go first. Cases with exactly the same keyboard bytes in the same state share one run: the terminal cannot tell them apart (LOCK is inside the keyboard; Ctrl+Shift sends the Ctrl bytes).");
            w.WriteStartArray("keys");
            Span<byte> codes = stackalloc byte[2];
            int index = 0;
            for (int position = 0; position < Tdv4580Keyboard.KeyCount; position++)
            {
                string name = Tdv4580Keyboard.PositionName(position);
                if (name.Length == 0)
                {
                    continue;
                }
                w.WriteStartObject();
                w.WriteString("position", name);
                w.WriteNumber("romIndex", position);
                w.WriteString("legend", LayoutName(name));
                w.WriteStartObject("legendSource");
                w.WriteString("source", "rom");
                w.WriteString("reference", "Keyboard Layout-Definitions 965313 -0-.txt, column Name (Tandberg ROM archive, beside the 965313 dump)");
                w.WriteEndObject();
                w.WriteStartObject("rom");
                w.WriteString("source", "rom");
                w.WriteString("reference", "4580 keyboard ROM 965313: flags at 600h, normal codes at 680h, shifted at 700h, control at 780h, index romIndex");
                w.WriteString("flags", keyboard.FlagsOf(position).ToString("X2"));
                w.WriteString("normal", Hex(codes.Slice(0, keyboard.CodesFor(position, false, false, false, codes)).ToArray()));
                w.WriteString("shift", Hex(codes.Slice(0, keyboard.CodesFor(position, true, false, false, codes)).ToArray()));
                w.WriteString("lock", Hex(codes.Slice(0, keyboard.CodesFor(position, false, true, false, codes)).ToArray()));
                w.WriteString("ctrl", Hex(codes.Slice(0, keyboard.CodesFor(position, false, false, true, codes)).ToArray()));
                w.WriteEndObject();
                w.WriteStartArray("cases");
                while (index < cases.Count && cases[index].Position == position)
                {
                    WriteKeyCase(w, cases[index]);
                    index++;
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("specialKeys");
            w.WriteStartObject();
            w.WriteString("position", "E0");
            w.WriteString("legend", "CAPS");
            w.WriteString("note", "Not in the ROM's key table. Each press flips CAPS: on sends FF C1, off sends FF C0 (ROM L01CD / L01E1). The keyboard's codes do not change; the terminal does the case change. What the terminal sends to the host for FF C1 is in every caps case as capsKeyHostBytes.");
            w.WriteString("source", "rom");
            w.WriteEndObject();
            w.WriteStartObject();
            w.WriteString("position", "C0");
            w.WriteString("legend", "LOCK");
            w.WriteString("note", "Not in the ROM's key table. Latches shift and lights the LOCK lamp; sends nothing (ROM L0197). Shift going down releases it (ROM L018D). Under LOCK a key with flag bit 1 sends its shifted code; a key with only flag bit 2 sends nothing.");
            w.WriteString("source", "rom");
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }

        /// <summary>
        /// Writes host-sequences.json.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="cases">
        /// The measured host cases.
        /// </param>
        /// <param name="header">
        /// Writes the common header fields.
        /// </param>
        public static void WriteHostCases(string path, List<HostCase> cases, HeaderWriter header)
        {
            using FileStream stream = File.Create(path);
            using Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            header(w, "host-sequences");
            w.WriteString("method", "Each case runs on its own freshly booted terminal. The host sends EM (19h), the line is left until quiet, the screen is read (screenBefore), then the case's hostBytes are sent "
                + Tdv2200SpecRig.InstructionsPerHostByte + " 8085 instructions apart and the line is left until quiet. cells lists every cell that differs from screenBefore. Rows and columns count from 0 at the top left.");
            w.WriteStartObject("clearedScreen");
            WriteClearedScreen(w, cases, "A");
            WriteClearedScreen(w, cases, "B");
            w.WriteEndObject();
            w.WriteStartArray("cases");
            for (int i = 0; i < cases.Count; i++)
            {
                HostCase c = cases[i];
                Measurement m = c.Result!;
                w.WriteStartObject();
                w.WriteString("id", c.State + "-" + c.Id);
                w.WriteString("state", c.State);
                w.WriteString("group", c.Group);
                w.WriteString("name", c.Name);
                w.WriteString("hostBytes", Hex(c.Bytes));
                w.WriteString("source", "firmware");
                w.WriteStartObject("expected");
                WriteCells(w, "cells", m.Before, m.After);
                w.WriteStartObject("cursor");
                w.WriteNumber("row", m.After.CursorRow);
                w.WriteNumber("col", m.After.CursorColumn);
                w.WriteBoolean("shown", m.After.CursorShown);
                w.WriteEndObject();
                w.WriteString("terminalSent", Hex(m.HostBytes));
                w.WriteEndObject();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        /// <summary>
        /// Writes the cells that differ between two screens.
        /// </summary>
        /// <param name="w">
        /// The writer.
        /// </param>
        /// <param name="name">
        /// The property name.
        /// </param>
        /// <param name="before">
        /// The screen before.
        /// </param>
        /// <param name="after">
        /// The screen after.
        /// </param>
        public static void WriteCells(Utf8JsonWriter w, string name, Tdv2200ScreenState before, Tdv2200ScreenState after)
        {
            w.WriteStartArray(name);
            for (int i = 0; i < before.Characters.Length; i++)
            {
                if (before.Characters[i] == after.Characters[i] && before.Attributes[i] == after.Attributes[i])
                {
                    continue;
                }
                w.WriteStartObject();
                w.WriteNumber("row", i / Tdv2200SpecRig.Columns);
                w.WriteNumber("col", i % Tdv2200SpecRig.Columns);
                w.WriteString("char", after.Characters[i].ToString("X2"));
                w.WriteString("attr", after.Attributes[i].ToString("X2"));
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        /// <summary>
        /// The cells that differ between two screens, as text for tables and checks.
        /// </summary>
        /// <param name="before">
        /// The screen before.
        /// </param>
        /// <param name="after">
        /// The screen after.
        /// </param>
        /// <returns>
        /// For example "0,4=41/00 0,5=5A/00".
        /// </returns>
        public static string CellsText(Tdv2200ScreenState before, Tdv2200ScreenState after)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < before.Characters.Length; i++)
            {
                if (before.Characters[i] == after.Characters[i] && before.Attributes[i] == after.Attributes[i])
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }
                sb.Append(i / Tdv2200SpecRig.Columns).Append(',').Append(i % Tdv2200SpecRig.Columns).Append('=')
                    .Append(after.Characters[i].ToString("X2")).Append('/').Append(after.Attributes[i].ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Opens one page of the configuration menu: MODE twice (Ctrl+F11 is Ctrl+HJELP, F8 from
        /// the keyboard), Down to the page, keypad Enter.
        /// </summary>
        /// <param name="rig">
        /// A booted terminal showing no set-up menu.
        /// </param>
        /// <param name="page">
        /// 0 Convenience Switches, 1 Function Switches, 2 Communication Switches.
        /// </param>
        public static void OpenMenuPage(Tdv2200SpecRig rig, int page)
        {
            rig.Press(HostKey.F11, true, 300_000);
            rig.Press(HostKey.F11, true, 6_000_000);
            Expect(rig.RowText(7).Contains("C O N F I G U R A T I O N   M E N U", StringComparison.Ordinal), "the configuration menu");
            for (int i = 0; i < page; i++)
            {
                rig.Press(HostKey.Down, false, 1_000_000);
            }
            rig.Press(HostKey.NumPadEnter, false, 6_000_000);
        }

        /// <summary>
        /// On an open menu page: moves down, then steps the row's choice right until the row shows
        /// the wanted word.
        /// </summary>
        /// <param name="rig">
        /// The terminal.
        /// </param>
        /// <param name="downs">
        /// Down presses from the current row.
        /// </param>
        /// <param name="screenRow">
        /// The screen row the menu row is on.
        /// </param>
        /// <param name="wanted">
        /// The choice wanted, as shown right of column 38.
        /// </param>
        public static void StepRowTo(Tdv2200SpecRig rig, int downs, int screenRow, string wanted)
        {
            for (int i = 0; i < downs; i++)
            {
                rig.Press(HostKey.Down, false, 600_000);
            }
            for (int step = 0; step < 8; step++)
            {
                if (ChoiceOf(rig.RowText(screenRow)) == wanted)
                {
                    return;
                }
                rig.Press(HostKey.NumPadEnter, false, 3_000_000);
                rig.Press(HostKey.Right, false, 1_000_000);
                rig.Press(HostKey.NumPadEnter, false, 3_000_000);
            }
            throw new InvalidOperationException("menu row " + screenRow + " never showed " + wanted + ": " + rig.RowText(screenRow));
        }

        /// <summary>
        /// The choice shown on a menu row: the word from column 39.
        /// </summary>
        /// <param name="row">
        /// The row text.
        /// </param>
        /// <returns>
        /// The choice.
        /// </returns>
        public static string ChoiceOf(string row)
        {
            if (row.Length <= 39)
            {
                return string.Empty;
            }
            return row.Substring(39).Trim('.', ' ');
        }

        /// <summary>
        /// CSI (ESC [) and ASCII text.
        /// </summary>
        /// <param name="rest">
        /// What follows ESC [.
        /// </param>
        /// <returns>
        /// The bytes.
        /// </returns>
        public static byte[] Csi(string rest)
        {
            return Cat(new byte[] { Esc, (byte)'[' }, Ascii(rest));
        }

        /// <summary>
        /// ASCII text as bytes.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <returns>
        /// The bytes.
        /// </returns>
        public static byte[] Ascii(string text)
        {
            return Encoding.ASCII.GetBytes(text);
        }

        /// <summary>
        /// The commit RetroCore is at, and whether this package has changes not committed.
        /// </summary>
        /// <param name="packageFolder">
        /// The package folder.
        /// </param>
        /// <param name="dirty">
        /// True when the package has changes not committed.
        /// </param>
        /// <returns>
        /// The commit hash.
        /// </returns>
        public static string RetroCoreCommit(string packageFolder, out bool dirty)
        {
            string head = Git(packageFolder, "rev-parse HEAD").Trim();
            dirty = Git(packageFolder, "status --porcelain -- . ../RetroCore.Machines.TdvFamily").Trim().Length > 0;
            return head;
        }

        private static string Git(string folder, string args)
        {
            ProcessStartInfo info = new ProcessStartInfo("git", args)
            {
                WorkingDirectory = folder,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using Process process = Process.Start(info)!;
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return output;
        }

        private static void WriteKeyCase(Utf8JsonWriter w, KeyCase c)
        {
            w.WriteStartObject();
            w.WriteString("state", c.State);
            w.WriteString("modifiers", c.Modifiers);
            w.WriteString("keyboardBytes", Hex(c.KeyboardBytes));
            w.WriteBoolean("repeats", c.Repeats);
            if (c.Result == null)
            {
                w.WriteNull("hostBytes");
                w.WriteString("source", "rom");
                w.WriteString("note", "the keyboard sends nothing for this key in this state, so the terminal gets nothing");
            }
            else
            {
                w.WriteString("hostBytes", Hex(c.Result.HostBytes));
                w.WriteString("source", "firmware");
                if (c.CapsFirst)
                {
                    w.WriteString("capsKeyHostBytes", Hex(c.Result.CapsHostBytes));
                }
                WriteCells(w, "screenChanges", c.Result.Before, c.Result.After);
                if (c.Result.Before.CursorRow != c.Result.After.CursorRow || c.Result.Before.CursorColumn != c.Result.After.CursorColumn)
                {
                    w.WriteStartObject("cursorMoved");
                    w.WriteNumber("fromRow", c.Result.Before.CursorRow);
                    w.WriteNumber("fromCol", c.Result.Before.CursorColumn);
                    w.WriteNumber("row", c.Result.After.CursorRow);
                    w.WriteNumber("col", c.Result.After.CursorColumn);
                    w.WriteEndObject();
                }
            }
            w.WriteEndObject();
        }

        private static void WriteClearedScreen(Utf8JsonWriter w, List<HostCase> cases, string state)
        {
            for (int i = 0; i < cases.Count; i++)
            {
                if (cases[i].State != state)
                {
                    continue;
                }
                Tdv2200ScreenState s = cases[i].Result!.Before;
                w.WriteStartObject(state);
                w.WriteString("char", s.Characters[0].ToString("X2"));
                w.WriteString("attr", s.Attributes[0].ToString("X2"));
                Tdv2200ScreenState uniform = new Tdv2200ScreenState();
                for (int k = 0; k < uniform.Characters.Length; k++)
                {
                    uniform.Characters[k] = s.Characters[0];
                    uniform.Attributes[k] = s.Attributes[0];
                }
                WriteCells(w, "otherCells", uniform, s);
                w.WriteStartObject("cursor");
                w.WriteNumber("row", s.CursorRow);
                w.WriteNumber("col", s.CursorColumn);
                w.WriteEndObject();
                w.WriteString("source", "firmware");
                w.WriteEndObject();
                return;
            }
        }

        private static void Add(List<HostCase> cases, string state, string group, string id, string name, byte[] bytes)
        {
            cases.Add(new HostCase { State = state, Group = group, Id = id, Name = name, Bytes = bytes });
        }

        private static byte[] Repeat(byte b, int count)
        {
            byte[] bytes = new byte[count];
            Array.Fill(bytes, b);
            return bytes;
        }

        private static byte[] Cat(params byte[][] parts)
        {
            int length = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                length += parts[i].Length;
            }
            byte[] all = new byte[length];
            int at = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                Array.Copy(parts[i], 0, all, at, parts[i].Length);
                at += parts[i].Length;
            }
            return all;
        }

        private static void Expect(bool condition, string what)
        {
            if (!condition)
            {
                throw new InvalidOperationException("expected " + what);
            }
        }

        /// <summary>
        /// A key case: one key position in one set-up state and one modifier state.
        /// </summary>
        public sealed class KeyCase
        {
            /// <summary>
            /// The key's table index.
            /// </summary>
            public int Position;

            /// <summary>
            /// "A" or "B".
            /// </summary>
            public string State = string.Empty;

            /// <summary>
            /// One of <see cref="s_modifiers"/>.
            /// </summary>
            public string Modifiers = string.Empty;

            /// <summary>
            /// What the keyboard puts on its line for the key, from the ROM tables; empty when it
            /// sends nothing.
            /// </summary>
            public byte[] KeyboardBytes = Array.Empty<byte>();

            /// <summary>
            /// True when CAPS was switched on (keyboard bytes FF C1) before the key.
            /// </summary>
            public bool CapsFirst;

            /// <summary>
            /// Whether the keyboard repeats the key while held, from the ROM's rules.
            /// </summary>
            public bool Repeats;

            /// <summary>
            /// The measurement, shared by cases that put the same bytes on the keyboard line from the
            /// same state; null when the keyboard sends nothing.
            /// </summary>
            public Measurement? Result;
        }

        /// <summary>
        /// A host case: bytes from the host after the screen is erased, and what the terminal did.
        /// </summary>
        public sealed class HostCase
        {
            /// <summary>
            /// A unique id.
            /// </summary>
            public string Id = string.Empty;

            /// <summary>
            /// "A" or "B".
            /// </summary>
            public string State = string.Empty;

            /// <summary>
            /// The group, for the tables.
            /// </summary>
            public string Group = string.Empty;

            /// <summary>
            /// What the bytes are, in words that claim nothing about what the terminal does.
            /// </summary>
            public string Name = string.Empty;

            /// <summary>
            /// The bytes sent after the erase (EM).
            /// </summary>
            public byte[] Bytes = Array.Empty<byte>();

            /// <summary>
            /// The measurement.
            /// </summary>
            public Measurement? Result;
        }

        /// <summary>
        /// What one run measured.
        /// </summary>
        public sealed class Measurement
        {
            /// <summary>
            /// Bytes the terminal sent to the host.
            /// </summary>
            public byte[] HostBytes = Array.Empty<byte>();

            /// <summary>
            /// The screen just before the measured input.
            /// </summary>
            public Tdv2200ScreenState Before = new Tdv2200ScreenState();

            /// <summary>
            /// The screen after the line was quiet.
            /// </summary>
            public Tdv2200ScreenState After = new Tdv2200ScreenState();

            /// <summary>
            /// Bytes the terminal sent for the CAPS key itself (FF C1), when the case switched CAPS on.
            /// </summary>
            public byte[] CapsHostBytes = Array.Empty<byte>();
        }
    }
}
