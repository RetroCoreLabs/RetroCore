//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using RetroIO.Storage.Ckd;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>
    /// The decoder against object code that IBM's own 3705 assembler made (the volume stays on
    /// this PC; nothing of it is in the repository).
    /// </summary>
    /// <remarks>
    /// An object module's RLD cards give the address of every relocatable 3-byte constant. Those
    /// that the assembler made for BAL and LA mark an instruction whose place is known without
    /// decoding anything. From each the test follows the code (fall through and branch targets) to
    /// where it cannot follow, and every halfword it reaches must be an instruction; a marked
    /// instruction must never be found in the middle of another one.
    /// </remarks>
    [TestFixture]
    public sealed class Ibm3705ObjectCodeTests
    {
        /// <summary>Disassemble what the marks lead to.</summary>
        [Test]
        [Explicit("Needs IBM's 3705 program volume, which is only on this PC.")]
        public void Object_code_of_the_ibm_assembler()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Downloads", "github.com", "IBM3705_R5-ncpssp.3350", "ncpssp.3350");
            Assert.That(File.Exists(path), Is.True, "IBM's 3705 program volume is not on this PC: " + path);

            Ibm3705TestFixture f = Ibm3705TestFixture.Create(Ibm3705Model.Ibm3705IIModelsJToL, 512 * 1024, 0);
            SortedDictionary<string, int> mnemonics = new SortedDictionary<string, int>(StringComparer.Ordinal);
            List<string> faults = new List<string>();
            int modules = 0;
            int marks = 0;
            int instructions = 0;
            List<Section> sections = new List<Section>();
            using (CkdImage image = CkdImage.Open(path, false))
            {
                modules = ReadModules(image, sections);
            }

            for (int i = 0; i < sections.Count; i++)
            {
                Section section = sections[i];
                if (section.Marks.Count == 0 || section.End == 0) continue;
                Array.Clear(f.Memory);
                for (int a = 0; a < section.End; a++) f.Memory[a] = section.Text[a];
                marks += Follow(f, section, mnemonics, faults, ref instructions);
            }

            TestContext.Out.WriteLine(modules + " modules, " + marks + " marked instructions, " + instructions + " instructions reached");
            PrintCounts(mnemonics);
            for (int i = 0; i < faults.Count; i++) TestContext.Out.WriteLine(faults[i]);
            Assert.That(marks, Is.GreaterThan(9000), "marked instructions");
            Assert.That(faults, Is.Empty);
        }

        private static void PrintCounts(SortedDictionary<string, int> mnemonics)
        {
            string[] names = new string[mnemonics.Count];
            mnemonics.Keys.CopyTo(names, 0);
            for (int i = 0; i < names.Length; i++) TestContext.Out.WriteLine(names[i] + " " + mnemonics[names[i]]);
        }

        /// <summary>Follow the code of one section.</summary>
        private static int Follow(Ibm3705TestFixture f, Section section, SortedDictionary<string, int> mnemonics, List<string> faults, ref int instructions)
        {
            Ibm3705Instructionset set = f.Cpu.Instructionset;
            byte[] seen = new byte[section.End + 4];         // 1 first halfword, 2 second halfword
            Stack<int> work = new Stack<int>();
            int marks = 0;
            for (int i = 0; i < section.Marks.Count; i++)
            {
                // The constant is 3 bytes from the odd byte of the first halfword.
                int at = section.Marks[i] - 1;
                if (at < 0 || (at & 1) != 0 || !section.Has(at, 4)) continue;
                string name = set.Lookup((uint)f.Half((uint)at)).OpCodeName;
                if (name != "BAL" && name != "LA") continue; // a 3-byte address constant in data
                marks++;
                work.Push(at);
            }

            while (work.Count != 0)
            {
                int at = work.Pop();
                while (true)
                {
                    if (!section.Has(at, 2) || seen[at] == 1) break;
                    uint op = (uint)f.Half((uint)at);
                    Ibm3705Instruction inst = set.Lookup(op);
                    if (seen[at] == 2) faults.Add(section.Where(at) + " is the second halfword of an instruction");
                    if (inst.Format == Ibm3705Format.Invalid)
                    {
                        faults.Add(section.Where(at) + " is no instruction: " + op.ToString("X4", CultureInfo.InvariantCulture));
                        break;
                    }

                    seen[at] = 1;
                    if (inst.Length == 4) seen[at + 2] = 2;
                    instructions++;
                    mnemonics[inst.OpCodeName] = mnemonics.GetValueOrDefault(inst.OpCodeName) + 1;
                    int next = at + inst.Length;
                    if (inst.Format == Ibm3705Format.RT || inst.Format == Ibm3705Format.RTBit || inst.Format == Ibm3705Format.RTCount)
                    {
                        // The address the disassembler shows.
                        string text = f.Cpu.DebuggerDisassembler.DisassembleSingleInstruction((uint)at);
                        int quote = text.LastIndexOf("X'", StringComparison.Ordinal);
                        int target = int.Parse(text.AsSpan(quote + 2, 5), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        if (target < section.End) work.Push(target);
                        if (inst.OpCodeName == "B") break;
                    }

                    // What follows a call may be data, and what follows a write of register 0 is not reached.
                    if (Leaves(inst, op)) break;
                    at = next;
                }
            }

            return marks;
        }

        /// <summary>Whether the instruction branches (or may) to where the test cannot follow.</summary>
        private static bool Leaves(Ibm3705Instruction inst, uint op)
        {
            bool registerZero = ((op >> 8) & 7) == 0;
            switch (inst.Format)
            {
                case Ibm3705Format.RA: return inst.OpCodeName == "BAL" || registerZero;
                case Ibm3705Format.RR: return inst.OpCodeName == "BALR" || (registerZero && inst.OpCodeName != "CR" && inst.OpCodeName != "CHR");
                case Ibm3705Format.RS: return registerZero && (inst.OpCodeName == "L" || inst.OpCodeName == "LH");
                case Ibm3705Format.RE: return registerZero && inst.OpCodeName == "IN";
                case Ibm3705Format.Exit: return true;
                default: return false;
            }
        }

        /// <summary>Read the object modules: ESD, TXT, RLD and END cards.</summary>
        private static int ReadModules(CkdImage image, List<Section> sections)
        {
            int modules = 0;
            Dictionary<int, Section>? module = null;
            string name = string.Empty;
            bool hasText = false;
            for (int track = 0; track < image.TrackCount; track++)
            {
                byte[] bytes = image.ReadTrack(track / image.Heads, track % image.Heads);
                for (int r = 0; CkdTrack.TryGetRecordAt(bytes, r, out CkdRecord record); r++)
                {
                    ReadOnlySpan<byte> data = record.Data(bytes);
                    if (data.Length == 0 || data.Length % 80 != 0 || data[0] != 0x02) continue;
                    for (int c = 0; c < data.Length; c += 80)
                    {
                        ReadOnlySpan<byte> card = data.Slice(c, 80);

                        // EBCDIC ESD, TXT, RLD, END.
                        int kind = (card[1] << 16) | (card[2] << 8) | card[3];
                        if (kind == 0xC5E2C4)
                        {
                            if (module == null || hasText)
                            {
                                module = new Dictionary<int, Section>();
                                name = "module " + modules.ToString(CultureInfo.InvariantCulture);
                                modules++;
                                hasText = false;
                            }
                        }
                        else if (module != null && kind == 0xE3E7E3)
                        {
                            hasText = true;
                            int at = (card[5] << 16) | (card[6] << 8) | card[7];
                            Get(module, sections, name, (card[14] << 8) | card[15]).Put(at, card.Slice(16, (card[10] << 8) | card[11]));
                        }
                        else if (module != null && kind == 0xD9D3C4)
                        {
                            ReadRelocations(card, module, sections, name);
                        }
                        else if (kind == 0xC5D5C4)
                        {
                            module = null;
                        }
                    }
                }
            }

            return modules;
        }

        private static void ReadRelocations(ReadOnlySpan<byte> card, Dictionary<int, Section> module, List<Section> sections, string name)
        {
            int end = 16 + ((card[10] << 8) | card[11]);
            int position = 0;
            bool same = false;
            for (int p = 16; p < end;)
            {
                if (!same)
                {
                    position = (card[p + 2] << 8) | card[p + 3];
                    p += 4;
                }

                int flags = card[p];
                int at = (card[p + 1] << 16) | (card[p + 2] << 8) | card[p + 3];
                p += 4;
                same = (flags & 1) != 0;
                if ((flags & 0x0C) == 0x08) Get(module, sections, name, position).Marks.Add(at);
            }
        }

        private static Section Get(Dictionary<int, Section> module, List<Section> sections, string name, int id)
        {
            if (module.TryGetValue(id, out Section? section)) return section;
            section = new Section(name + " section " + id.ToString(CultureInfo.InvariantCulture));
            module.Add(id, section);
            sections.Add(section);
            return section;
        }

        /// <summary>The text of one control section.</summary>
        private sealed class Section
        {
            private readonly string _name;

            private bool[] _there = new bool[4096];

            public Section(string name)
            {
                _name = name;
            }

            public byte[] Text { get; private set; } = new byte[4096];

            public List<int> Marks { get; } = new List<int>();

            public int End { get; private set; }

            public void Put(int at, ReadOnlySpan<byte> bytes)
            {
                if (at + bytes.Length > Text.Length)
                {
                    int size = Math.Max(at + bytes.Length, Text.Length * 2);
                    byte[] text = Text;
                    Array.Resize(ref text, size);
                    Text = text;
                    Array.Resize(ref _there, size);
                }

                bytes.CopyTo(Text.AsSpan(at));
                Array.Fill(_there, true, at, bytes.Length);
                End = Math.Max(End, at + bytes.Length);
            }

            public bool Has(int at, int count)
            {
                for (int i = 0; i < count; i++)
                {
                    if (at + i >= End || !_there[at + i]) return false;
                }

                return true;
            }

            public string Where(int at) => _name + " +" + at.ToString("X5", CultureInfo.InvariantCulture);
        }
    }
}
