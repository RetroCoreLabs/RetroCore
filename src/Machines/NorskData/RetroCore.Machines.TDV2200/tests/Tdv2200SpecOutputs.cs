//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The parts of the TDV 2200/9 S specification that are not key or host cases: the PC key map
    /// (the owner's decision), the character ROM and reference pictures, and SPEC.md made from the
    /// JSON files.
    /// </summary>
    internal static class Tdv2200SpecOutputs
    {
        private const string Nd120Reference = "nd-120 repository, Verilog/Terminals/README.md at commit 213f2b6e, tables \"PC key -> TDV key\" and \"Alt + letter\", with Tab = A49, Ctrl+Tab = F47 and Backspace = E14 from the owner's decisions 2026-12-11";

        /// <summary>
        /// The nd-120 FPGA terminal's PC keys, as triples: PC key (a RetroCore HostKey name), PC
        /// modifiers, 4580 position. Transcribed from <see cref="Nd120Reference"/>; the owner's
        /// decision of 2026-12-07 adds them to RetroCore's map.
        /// </summary>
        private static readonly string[] s_nd120Keys =
        {
            "Up", "", "C48", "Down", "", "A48", "Left", "", "B47", "Right", "", "B49", "Home", "", "B48",
            "Back", "", "E14", "Delete", "", "E14", "Tab", "", "A49", "Tab", "Ctrl", "F47", "Escape", "", "G0",
            "Return", "", "C13", "NumPadEnter", "", "B54",
            "F1", "", "F51", "F2", "", "F52", "F3", "", "F53", "F4", "", "F54",
            "F5", "", "E51", "F6", "", "E52", "F7", "", "E53", "F8", "", "E54",
            "F9", "", "G53", "F10", "", "G51", "LWin", "", "G51", "F11", "", "G52", "F12", "", "D48",
            "PageUp", "", "D49", "PageDown", "", "D47", "Insert", "", "D99", "End", "", "G54",
            "S", "Alt", "G47", "A", "Alt", "D48", "M", "Alt", "G9", "F", "Alt", "G10", "V", "Alt", "G11",
            "N", "Alt", "G12", "O", "Alt", "G13", "J", "Alt", "E48", "K", "Alt", "G48", "Y", "Alt", "G49",
            "P", "Alt", "G52", "U", "Alt", "G51", "H", "Alt", "G53", "X", "Alt", "G54", "I", "Alt", "D99",
            "T", "Alt", "A49", "R", "Alt", "A47", "G", "Alt", "C49", "D", "Alt", "C47", "E", "Alt", "E13",
            "B", "Alt", "E47", "C", "Alt", "E49", "W", "Alt", "F48", "Q", "Alt", "F49", "Z", "Alt", "C99",
        };

        /// <summary>
        /// Writes pc-keymap.json: RetroCore's map read from the keyboard model itself, plus the
        /// nd-120 terminal's keys; where the two send the same PC key to different 4580 keys, both
        /// are listed as a conflict for the owner and neither is chosen.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="keyboard">
        /// The 4580 model.
        /// </param>
        /// <param name="header">
        /// Writes the common header.
        /// </param>
        /// <param name="conflictCount">
        /// Receives the number of conflicts.
        /// </param>
        public static void WritePcKeymap(string path, Tdv4580Keyboard keyboard, Tdv2200SpecGenerator.HeaderWriter header, out int conflictCount)
        {
            // RetroCore: every host key the model maps, by numeric value (some names share one).
            List<string> rcKey = new List<string>();
            List<string> rcMods = new List<string>();
            List<string> rcPos = new List<string>();
            List<string> rcPosMods = new List<string>();
            HostKey[] values = Enum.GetValues<HostKey>();
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < values.Length; i++)
            {
                int v = (int)values[i];
                if (!seen.Add(v))
                {
                    continue;
                }
                int p = keyboard.PositionForHostKey(values[i]);
                if (p < 0)
                {
                    continue;
                }
                rcKey.Add(NamesOf(values[i]));
                rcMods.Add(string.Empty);
                rcPos.Add(Tdv4580Keyboard.PositionName(p));
                rcPosMods.Add(string.Empty);
            }
            // The keys the model handles outside its table (Tdv4580Keyboard.OnKeyDown) and MODE.
            rcKey.Add("CapsLock"); rcMods.Add(string.Empty); rcPos.Add("E0"); rcPosMods.Add(string.Empty);
            rcKey.Add("Scroll"); rcMods.Add(string.Empty); rcPos.Add("C0"); rcPosMods.Add(string.Empty);
            rcKey.Add("F11"); rcMods.Add("Ctrl"); rcPos.Add("G53"); rcPosMods.Add("Ctrl");
            // Ctrl + Tab is the TAB key left of Q (F47) without the 4580's Ctrl (Tdv4580Keyboard
            // MapCtrl, Ronny 2026-12-11); plain Tab is tab right (A49), read from the model above.
            rcKey.Add("Tab"); rcMods.Add("Ctrl"); rcPos.Add("F47"); rcPosMods.Add(string.Empty);

            using FileStream stream = File.Create(path);
            using Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            header(w, "pc-keymap");
            w.WriteString("source", "decision");
            w.WriteString("decision", "Owner's decision 2026-12-07: \"RetroCore's map + nd-120's Alt keys\". RetroCore's PC map, plus the nd-120 terminal's keys where they do not clash with it. Where the two give the same PC key to different 4580 keys, RetroCore's key is in keys and both are listed under conflicts, decided for RetroCore.");
            w.WriteString("modifierRule", "PC Shift and Ctrl are the 4580's Shift and Ctrl on every mapped key (RetroCore Tdv4580Keyboard: modifiers pass through). Alt is used only by the nd-120 Alt+letter keys.");
            w.WriteString("tabRule", "Owner's decision 2026-12-11: PC Tab is tab right (A49, the same key as Alt+T): NOTIS-BG moves to the next form field only on A49. Ctrl+Tab is the TAB key left of Q (F47, TAB+ TAB-, which NOTIS-WP uses to set and remove tab stops) and is sent without the 4580's Ctrl. Until then (owner 2026-12-06) PC Tab was F47.");
            w.WriteString("keyNames", "PC key names are RetroCore HostKey names (Windows virtual-key names); names that share a value are joined with /. Back = Backspace, Return = Enter, Scroll = Scroll Lock, LWin = left Windows key.");
            // Owner's decision 2026-12-09: a program that runs under an operating system leaves the
            // Windows key to that system; only the terminals with no operating system take it.
            w.WriteString("windowsKeyRule", "Owner's decision 2026-12-09: LWin = FUNK (G51) is for terminals with no operating system under them only: the nd-120 FPGA terminal and ndterm on the RP2350 PC. A program that runs under Windows, macOS or Linux (RetroCore, RetroTerm) does not use the Windows key and leaves it to the operating system. RetroTerm sends FUNK on Alt+U (the nd-120 Alt key); RetroCore's 4580 model has no Alt keys yet (Tdv4580Keyboard), so it has no PC key for FUNK.");
            w.WriteStartArray("keys");
            conflictCount = 0;
            List<string> conflicts = new List<string>();
            bool[] ndUsed = new bool[s_nd120Keys.Length / 3];
            for (int i = 0; i < rcKey.Count; i++)
            {
                int nd = FindNd120(rcKey[i], rcMods[i]);
                bool agree = nd >= 0 && s_nd120Keys[(nd * 3) + 2] == rcPos[i];
                if (nd >= 0)
                {
                    ndUsed[nd] = true;
                }
                if (nd >= 0 && !agree)
                {
                    // The owner decided these (2026-12-07): RetroCore's key wins, nd-120's is kept
                    // in the conflicts list for the record.
                    conflicts.Add(rcKey[i] + "|" + rcMods[i] + "|" + rcPos[i] + "|" + s_nd120Keys[(nd * 3) + 2]);
                }
                WriteMapEntry(w, rcKey[i], rcMods[i], rcPos[i], rcPosMods[i], agree ? "retrocore+nd-120" : "retrocore");
            }
            for (int k = 0; k < ndUsed.Length; k++)
            {
                if (ndUsed[k])
                {
                    continue;
                }
                WriteMapEntry(w, s_nd120Keys[k * 3], s_nd120Keys[(k * 3) + 1], s_nd120Keys[(k * 3) + 2], string.Empty, "nd-120");
            }
            w.WriteEndArray();
            w.WriteStartArray("conflicts");
            for (int i = 0; i < conflicts.Count; i++)
            {
                string[] parts = conflicts[i].Split('|');
                w.WriteStartObject();
                w.WriteString("pcKey", parts[0]);
                w.WriteString("pcModifiers", parts[1]);
                w.WriteStartObject("retrocore");
                w.WriteString("position", parts[2]);
                w.WriteString("legend", LegendOf(parts[2]));
                w.WriteEndObject();
                w.WriteStartObject("nd120");
                w.WriteString("position", parts[3]);
                w.WriteString("legend", LegendOf(parts[3]));
                w.WriteEndObject();
                w.WriteString("decided", "RetroCore");
                w.WriteString("by", "owner 2026-12-07");
                w.WriteEndObject();
            }
            conflictCount = conflicts.Count;
            w.WriteEndArray();
            w.WriteStartObject("sources");
            w.WriteString("retrocore", "RetroCore src/Machines/NorskData/RetroCore.Machines.TDV2200/src/Tdv4580Keyboard.cs MapHostKeys and OnKeyDown, read through the model (PositionForHostKey), plus Ctrl+F11 = MODE from the package README");
            w.WriteString("nd-120", Nd120Reference);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        /// <summary>
        /// Writes font/u63-block0.json: the first 4 KB of the U63 character ROM, the part the
        /// display reads with a character code in A4-A11 and the scan line in A0-A3.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="scansPerRow">
        /// Scan lines per character row, as the firmware programs the video timer (read after boot).
        /// </param>
        /// <param name="header">
        /// Writes the common header.
        /// </param>
        public static void WriteFont(string path, int scansPerRow, Tdv2200SpecGenerator.HeaderWriter header)
        {
            byte[] rom = Tdv2200TestRoms.U63;
            using FileStream stream = File.Create(path);
            using Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            header(w, "font");
            w.WriteString("source", "rom");
            w.WriteString("reference", "U63 965115 (27128, 16 KB), the dump in the machine's ROMs folder, bytes 0000-0FFF");
            w.WriteNumber("glyphCount", 256);
            w.WriteNumber("bytesPerGlyph", 16);
            w.WriteNumber("scanLinesUsed", scansPerRow);
            w.WriteString("scanLinesUsedSource", "firmware: the video timer's scans per data row after boot");
            w.WriteString("bitOrder", "one byte per scan line, top line first; bit 7 is the leftmost dot");
            w.WriteString("glyphAddress", "glyph code times 16 plus the scan line (character code on A4-A11, scan line on A0-A3)");
            w.WriteString("ninthDot", "A real 9 S cell is 9 dots wide (20.2608 MHz dot clock / 9 / 112 characters / 402 lines = 50.00 Hz, RetroCore TdvDisplay). The ROM holds 8 dots. RetroCore draws the 8 ROM dots and does not draw the 9th column at all, so its cells are 8 pixels wide. What the real board puts in the 9th column (always blank, or a copy of dot 8 for line-drawing characters) is NOT measured.");
            w.WriteString("otherBlocks", "Bytes 1000-3FFF hold more glyphs (at 1410h an A with an accent above). Which signals choose them is not known yet; they are not part of this file.");
            w.WriteStartArray("glyphs");
            StringBuilder sb = new StringBuilder(32);
            for (int g = 0; g < 256; g++)
            {
                sb.Clear();
                for (int i = 0; i < 16; i++)
                {
                    sb.Append(rom[(g * 16) + i].ToString("X2"));
                }
                w.WriteStringValue(sb.ToString());
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        /// <summary>
        /// Makes the reference pictures from the RetroCore screen: each attribute the firmware sets
        /// from SGR (state B), double width, both blink phases, and both cursor types, each as a PNG
        /// of whole cells, and writes font/reference-images.json describing them.
        /// </summary>
        /// <param name="folder">
        /// The font folder.
        /// </param>
        /// <param name="setupB">
        /// State B set-up bytes.
        /// </param>
        /// <param name="scratch">
        /// Scratch folder for machines.
        /// </param>
        /// <param name="header">
        /// Writes the common header.
        /// </param>
        /// <returns>
        /// The number of pictures.
        /// </returns>
        public static int WriteReferenceImages(string folder, byte[] setupB, string scratch, Tdv2200SpecGenerator.HeaderWriter header)
        {
            string png = Path.Combine(folder, "png");
            Directory.CreateDirectory(png);
            string[] names = { "normal", "inverse", "underline", "blink", "low-intensity", "invisible", "double-width" };
            string[] sgr = { "0", "7", "4", "5", "2", "8", "0" };
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setupB, Path.Combine(scratch, "img"));
            rig.SendFromHost(new byte[] { 0x19 });
            rig.RunUntilQuiet();
            for (int i = 0; i < names.Length; i++)
            {
                byte[] bytes = Tdv2200SpecGenerator.Csi((2 * i + 1) + ";1H");
                rig.SendFromHost(bytes);
                if (names[i] == "double-width")
                {
                    rig.SendFromHost(new byte[] { 0x1B, (byte)'#', (byte)'6' });
                }
                rig.SendFromHost(Tdv2200SpecGenerator.Csi(sgr[i] + "m"));
                rig.SendFromHost(Tdv2200SpecGenerator.Ascii("Ag_"));
                rig.SendFromHost(Tdv2200SpecGenerator.Csi("0m"));
            }
            // The cursor out of the way, on the last cell.
            rig.SendFromHost(Tdv2200SpecGenerator.Csi("25;80H"));
            rig.RunUntilQuiet();
            Tdv2200ScreenState screen = rig.Snapshot();
            int scans = rig.Machine.Vtc.ScansPerDataRow;

            List<string> entries = new List<string>();
            uint[] frame = PhaseFrame(rig, true);
            for (int i = 0; i < names.Length; i++)
            {
                int cells = names[i] == "double-width" ? 6 : 3;
                string file = "attr-" + names[i] + (names[i] == "blink" ? "-phase-on" : string.Empty) + ".png";
                SaveCells(Path.Combine(png, file), frame, 2 * i, 0, cells, scans);
                entries.Add(Entry(file, cells, scans, 2 * i, screen, "CSI " + (2 * i + 1) + ";1 H, " + (names[i] == "double-width" ? "ESC # 6, " : string.Empty) + "CSI " + sgr[i] + " m, Ag_, CSI 0 m", "blink phase high (BLKFRQ)"));
            }
            frame = PhaseFrame(rig, false);
            SaveCells(Path.Combine(png, "attr-blink-phase-off.png"), frame, 6, 0, 3, scans);
            entries.Add(Entry("attr-blink-phase-off.png", 3, scans, 6, screen, "CSI 7;1 H, CSI 5 m, Ag_, CSI 0 m", "blink phase low"));

            // The line cursor (factory Cursor Type), then the other Cursor Type, chosen in set-up.
            string[] cursorNames = new string[2];
            for (int pass = 0; pass < 2; pass++)
            {
                Tdv2200SpecRig c = Tdv2200SpecRig.Boot(setupB, Path.Combine(scratch, "cur" + pass));
                if (pass == 1)
                {
                    Tdv2200SpecGenerator.OpenMenuPage(c, 0);
                    string before = Tdv2200SpecGenerator.ChoiceOf(c.RowText(2));
                    c.Press(HostKey.NumPadEnter, false, 3_000_000);
                    c.Press(HostKey.Right, false, 1_000_000);
                    c.Press(HostKey.NumPadEnter, false, 3_000_000);
                    if (Tdv2200SpecGenerator.ChoiceOf(c.RowText(2)) == before)
                    {
                        throw new InvalidOperationException("Cursor Type did not change: " + c.RowText(2));
                    }
                    cursorNames[1] = Tdv2200SpecGenerator.ChoiceOf(c.RowText(2));
                    c.Press(HostKey.Escape, false, 3_000_000);
                    c.Press(HostKey.Escape, false, 3_000_000);
                    c.Press(HostKey.Escape, false, 20_000_000);
                }
                else
                {
                    Tdv2200SpecGenerator.OpenMenuPage(c, 0);
                    cursorNames[0] = Tdv2200SpecGenerator.ChoiceOf(c.RowText(2));
                    c.Press(HostKey.Escape, false, 3_000_000);
                    c.Press(HostKey.Escape, false, 3_000_000);
                    c.Press(HostKey.Escape, false, 20_000_000);
                }
                c.SendFromHost(new byte[] { 0x19 });
                c.SendFromHost(Tdv2200SpecGenerator.Csi("20;1H"));
                c.SendFromHost(Tdv2200SpecGenerator.Ascii("A"));
                c.SendFromHost(Tdv2200SpecGenerator.Csi("20;1H"));
                c.RunUntilQuiet();
                Tdv2200ScreenState cs = c.Snapshot();
                string type = cursorNames[pass].ToLowerInvariant();
                for (int phase = 0; phase < 2; phase++)
                {
                    uint[] f = PhaseFrame(c, phase == 0);
                    string file = "cursor-" + type + "-on-A-phase-" + (phase == 0 ? "on" : "off") + ".png";
                    SaveCells(Path.Combine(png, file), f, 19, 0, 2, scans);
                    entries.Add(Entry(file, 2, scans, 19, cs, "Cursor Type " + cursorNames[pass] + " (Convenience Switches), EM, CSI 20;1 H, A, CSI 20;1 H: the cursor on the A in column 0, column 1 blank", "blink phase " + (phase == 0 ? "high" : "low")));
                }
                Tdv2200SpecRig.RemoveFolder(Path.Combine(scratch, "cur" + pass));
            }
            Tdv2200SpecRig.RemoveFolder(Path.Combine(scratch, "img"));

            using FileStream stream = File.Create(Path.Combine(folder, "reference-images.json"));
            using Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            header(w, "reference-images");
            w.WriteString("source", "firmware");
            w.WriteString("method", "State B terminal; the text is put on screen by the host bytes given, then RetroCore's text display (TdvDisplay, through the U55 attribute PROM and the U63 character ROM) renders one frame at the blink phase given, and whole cells are cut out. 8 pixels per cell across (the 9th dot is not drawn, see u63-block0.json), scan lines per cell as the firmware set the video timer. Colours are RetroCore's: foreground 8FBC8F, low intensity 485E48, background 000000.");
            w.WriteNumber("cellWidth", TdvDisplay.CellWidth);
            w.WriteNumber("cellHeight", scans);
            w.WriteStartArray("images");
            for (int i = 0; i < entries.Count; i++)
            {
                w.WriteRawValue(entries[i]);
            }
            w.WriteEndArray();
            w.WriteEndObject();
            return entries.Count;
        }

        /// <summary>
        /// Writes SPEC.md from the JSON files already written in the folder: readable tables, never
        /// edited by hand.
        /// </summary>
        /// <param name="folder">
        /// The spec folder.
        /// </param>
        public static void WriteSpecMarkdown(string folder)
        {
            StringBuilder md = new StringBuilder();
            using JsonDocument keys = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "keys.json")));
            using JsonDocument host = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "host-sequences.json")));
            using JsonDocument map = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "pc-keymap.json")));
            JsonElement k = keys.RootElement;
            md.Append("# TDV 2200/9 S terminal specification (generated)\n\n");
            md.Append("Made from the JSON files in this folder by the RetroCore generator. **Do not edit by hand**; edit the generator and run it again.\n\n");
            md.Append("- Spec version: ").Append(k.GetProperty("specVersion").GetString()).Append('\n');
            md.Append("- RetroCore commit: ").Append(k.GetProperty("retroCoreCommit").GetString()).Append('\n');
            md.Append("- Set-up state A bytes: ").Append(k.GetProperty("setupStates").GetProperty("A").GetProperty("setupBytes").GetString()).Append('\n');
            md.Append("- Set-up state B bytes: ").Append(k.GetProperty("setupStates").GetProperty("B").GetProperty("setupBytes").GetString()).Append("\n\n");
            md.Append("Byte sequences are written with control codes by name (ESC, CR, ...). `-` means the keyboard sends nothing in that state; `(none)` means the keyboard sends bytes but the terminal sends nothing to the host.\n\n");

            string[] states = { "A", "B" };
            string[] mods = { "plain", "shift", "ctrl", "ctrl+shift", "lock", "caps" };
            for (int s = 0; s < states.Length; s++)
            {
                md.Append("## Keys, state ").Append(states[s]).Append("\n\n");
                md.Append("| Key | Legend | plain | Shift | Ctrl | Ctrl+Shift | LOCK | CAPS | repeats (plain/Shift) | on screen |\n|---|---|---|---|---|---|---|---|---|---|\n");
                JsonElement.ArrayEnumerator list = k.GetProperty("keys").EnumerateArray();
                while (list.MoveNext())
                {
                    JsonElement key = list.Current;
                    md.Append("| ").Append(key.GetProperty("position").GetString()).Append(" | ").Append(Cell(key.GetProperty("legend").GetString()!)).Append(" | ");
                    string repeatPlain = "-";
                    string repeatShift = "-";
                    StringBuilder screen = new StringBuilder();
                    for (int m = 0; m < mods.Length; m++)
                    {
                        JsonElement c = FindCase(key, states[s], mods[m]);
                        md.Append(HostText(c)).Append(" | ");
                        if (mods[m] == "plain")
                        {
                            repeatPlain = c.GetProperty("repeats").GetBoolean() ? "yes" : "no";
                        }
                        if (mods[m] == "shift")
                        {
                            repeatShift = c.GetProperty("repeats").GetBoolean() ? "yes" : "no";
                        }
                        if (c.TryGetProperty("screenChanges", out JsonElement sc) && sc.GetArrayLength() > 0)
                        {
                            screen.Append(mods[m]).Append(": ").Append(sc.GetArrayLength()).Append(" cells; ");
                        }
                    }
                    md.Append(repeatPlain).Append('/').Append(repeatShift).Append(" | ").Append(screen.ToString().TrimEnd(' ', ';')).Append(" |\n");
                }
                md.Append('\n');
            }

            md.Append("## Host sequences\n\n");
            md.Append("Each case starts from a screen erased with EM. Cells are `row,col=char/attr` in hex, rows and columns from 0. Cursor is `row,col` after the case.\n\n");
            string group = string.Empty;
            JsonElement.ArrayEnumerator hc = host.RootElement.GetProperty("cases").EnumerateArray();
            while (hc.MoveNext())
            {
                JsonElement c = hc.Current;
                string g = c.GetProperty("state").GetString() + " " + c.GetProperty("group").GetString();
                if (g != group)
                {
                    group = g;
                    md.Append("\n### State ").Append(c.GetProperty("state").GetString()).Append(", ").Append(c.GetProperty("group").GetString()).Append("\n\n");
                    md.Append("| id | bytes | cells changed | cursor | terminal sent |\n|---|---|---|---|---|\n");
                }
                JsonElement e = c.GetProperty("expected");
                md.Append("| ").Append(c.GetProperty("id").GetString()).Append(" | ").Append(Cell(ReadableHex(c.GetProperty("hostBytes").GetString()!))).Append(" | ");
                StringBuilder cells = new StringBuilder();
                JsonElement.ArrayEnumerator ce = e.GetProperty("cells").EnumerateArray();
                int shown = 0;
                int total = e.GetProperty("cells").GetArrayLength();
                while (ce.MoveNext() && shown < 12)
                {
                    JsonElement cell = ce.Current;
                    cells.Append(cell.GetProperty("row").GetInt32()).Append(',').Append(cell.GetProperty("col").GetInt32()).Append('=')
                        .Append(cell.GetProperty("char").GetString()).Append('/').Append(cell.GetProperty("attr").GetString()).Append(' ');
                    shown++;
                }
                if (total > shown)
                {
                    cells.Append("... (").Append(total).Append(" cells)");
                }
                JsonElement cur = e.GetProperty("cursor");
                md.Append(cells.ToString().Trim()).Append(" | ").Append(cur.GetProperty("row").GetInt32()).Append(',').Append(cur.GetProperty("col").GetInt32())
                    .Append(cur.GetProperty("shown").GetBoolean() ? string.Empty : " (hidden)").Append(" | ")
                    .Append(Cell(ReadableHex(e.GetProperty("terminalSent").GetString()!))).Append(" |\n");
            }

            md.Append("\n## PC key map (owner's decision)\n\n| PC key | PC modifiers | 4580 key | 4580 modifiers | from |\n|---|---|---|---|---|\n");
            JsonElement.ArrayEnumerator pk = map.RootElement.GetProperty("keys").EnumerateArray();
            while (pk.MoveNext())
            {
                JsonElement e = pk.Current;
                md.Append("| ").Append(e.GetProperty("pcKey").GetString()).Append(" | ").Append(e.GetProperty("pcModifiers").GetString()).Append(" | ")
                    .Append(e.GetProperty("position").GetString()).Append(' ').Append(Cell(e.GetProperty("legend").GetString()!)).Append(" | ")
                    .Append(e.GetProperty("positionModifiers").GetString()).Append(" | ").Append(e.GetProperty("from").GetString()).Append(" |\n");
            }
            md.Append("\n### Conflicts, decided by the owner\n\n| PC key | PC modifiers | RetroCore | nd-120 | decided | by |\n|---|---|---|---|---|---|\n");
            JsonElement.ArrayEnumerator cf = map.RootElement.GetProperty("conflicts").EnumerateArray();
            while (cf.MoveNext())
            {
                JsonElement e = cf.Current;
                md.Append("| ").Append(e.GetProperty("pcKey").GetString()).Append(" | ").Append(e.GetProperty("pcModifiers").GetString()).Append(" | ")
                    .Append(e.GetProperty("retrocore").GetProperty("position").GetString()).Append(' ').Append(Cell(e.GetProperty("retrocore").GetProperty("legend").GetString()!)).Append(" | ")
                    .Append(e.GetProperty("nd120").GetProperty("position").GetString()).Append(' ').Append(Cell(e.GetProperty("nd120").GetProperty("legend").GetString()!)).Append(" | ").Append(e.GetProperty("decided").GetString()).Append(" | ").Append(e.GetProperty("by").GetString()).Append(" |\n");
            }
            File.WriteAllText(Path.Combine(folder, "SPEC.md"), md.ToString().Replace("\n\n\n", "\n\n"), new UTF8Encoding(false));
        }

        private static JsonElement FindCase(JsonElement key, string state, string modifiers)
        {
            JsonElement.ArrayEnumerator cases = key.GetProperty("cases").EnumerateArray();
            while (cases.MoveNext())
            {
                JsonElement c = cases.Current;
                if (c.GetProperty("state").GetString() == state && c.GetProperty("modifiers").GetString() == modifiers)
                {
                    return c;
                }
            }
            throw new InvalidOperationException("no case " + state + " " + modifiers);
        }

        private static string HostText(JsonElement c)
        {
            JsonElement h = c.GetProperty("hostBytes");
            if (h.ValueKind == JsonValueKind.Null)
            {
                return "-";
            }
            string hex = h.GetString()!;
            return hex.Length == 0 ? "(none)" : Cell(ReadableHex(hex));
        }

        private static string ReadableHex(string hex)
        {
            if (hex.Length == 0)
            {
                return string.Empty;
            }
            string[] parts = hex.Split(' ');
            byte[] bytes = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                bytes[i] = Convert.ToByte(parts[i], 16);
            }
            return Tdv2200SpecGenerator.Readable(bytes);
        }

        private static string Cell(string text)
        {
            return text.Replace("|", "\\|").Replace("`", "\\`").Replace("*", "\\*").Replace("_", "\\_").Replace("<", "&lt;").Replace(">", "&gt;").Replace("[", "\\[");
        }

        private static uint[] PhaseFrame(Tdv2200SpecRig rig, bool high)
        {
            int guard = 0;
            while (rig.Machine.Display.BlinkPhase != high)
            {
                rig.Machine.Run(5_000);
                if (++guard > 100_000)
                {
                    throw new InvalidOperationException("the blink phase never changed");
                }
            }
            uint[] f = rig.Machine.Display.GetDisplayBuffer()!;
            uint[] copy = new uint[f.Length];
            Array.Copy(f, copy, f.Length);
            return copy;
        }

        private static void SaveCells(string path, uint[] frame, int row, int col, int cells, int scans)
        {
            int width = cells * TdvDisplay.CellWidth;
            uint[] cut = new uint[width * scans];
            for (int y = 0; y < scans; y++)
            {
                Array.Copy(frame, ((row * scans) + y) * TdvDisplay.PixelWidth + (col * TdvDisplay.CellWidth), cut, y * width, width);
            }
            RetroCore.Desktop.Tests.ScreenPng.Write(path, cut, width, scans);
        }

        private static string Entry(string file, int cells, int scans, int row, Tdv2200ScreenState screen, string bytes, string phase)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"file\":\"png/").Append(file).Append("\",\"width\":").Append(cells * TdvDisplay.CellWidth).Append(",\"height\":").Append(scans)
                .Append(",\"hostBytes\":\"").Append(bytes.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\",\"frame\":\"").Append(phase).Append("\",\"cells\":[");
            for (int c = 0; c < cells; c++)
            {
                int i = (row * Tdv2200SpecRig.Columns) + c;
                if (c > 0)
                {
                    sb.Append(',');
                }
                sb.Append("{\"col\":").Append(c).Append(",\"char\":\"").Append(screen.Characters[i].ToString("X2")).Append("\",\"attr\":\"").Append(screen.Attributes[i].ToString("X2")).Append("\"}");
            }
            sb.Append("],\"cursor\":{\"row\":").Append(screen.CursorRow).Append(",\"col\":").Append(screen.CursorColumn).Append("}}");
            return sb.ToString();
        }

        private static void WriteMapEntry(Utf8JsonWriter w, string pcKey, string pcMods, string position, string positionMods, string from)
        {
            w.WriteStartObject();
            w.WriteString("pcKey", pcKey);
            w.WriteString("pcModifiers", pcMods);
            w.WriteString("position", position);
            w.WriteString("legend", LegendOf(position));
            w.WriteString("positionModifiers", positionMods);
            w.WriteString("from", from);
            w.WriteString("source", "decision");
            w.WriteEndObject();
        }

        private static string LegendOf(string position)
        {
            if (position == "E0")
            {
                return "CAPS";
            }
            if (position == "C0")
            {
                return "LOCK";
            }
            return Tdv2200SpecGenerator.LayoutName(position);
        }

        private static int FindNd120(string pcKeyNames, string mods)
        {
            string[] names = pcKeyNames.Split('/');
            for (int k = 0; k < s_nd120Keys.Length / 3; k++)
            {
                if (s_nd120Keys[(k * 3) + 1] != mods)
                {
                    continue;
                }
                for (int n = 0; n < names.Length; n++)
                {
                    if (names[n] == s_nd120Keys[k * 3])
                    {
                        return k;
                    }
                }
            }
            return -1;
        }

        private static string NamesOf(HostKey key)
        {
            string[] all = Enum.GetNames<HostKey>();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < all.Length; i++)
            {
                if ((int)Enum.Parse<HostKey>(all[i]) == (int)key)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append('/');
                    }
                    sb.Append(all[i]);
                }
            }
            return sb.ToString();
        }
    }
}
