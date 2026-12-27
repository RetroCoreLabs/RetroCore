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

namespace ND5000FieldGen
{
    /// <summary>
    /// Generates the ND-5000 microword field and mnemonic tables from
    /// <c>microcode-5000-def.json</c> (the same single source of truth the
    /// ND110Compile <c>ND5000Tokens.cs</c> is generated from).
    /// </summary>
    /// <remarks>
    /// Usage: <c>ND5000FieldGen &lt;microcode-5000-def.json&gt; &lt;output-directory&gt;</c>.
    /// <para><b>Outputs</b></para>
    /// Two auto-generated C# files (checked in, regenerated when the JSON changes):
    ///  - <c>MicroFields.g.cs</c> — the canonical non-overlapping 128-bit partition, the
    ///    overlapping view fields (LARG/SARG/MARG/MEMORY), and the named subfields.
    ///  - <c>MicroMnemonics.g.cs</c> — value-to-mnemonic tables for every enumerated field.
    /// <para><b>Partition rules</b></para>
    /// The partition mirrors the validated ND110Compile <c>ND5000Fields.Partition</c>
    /// (round-trip verified bit-exact against all 13 preserved images):
    ///  - The JSON MEMORY field (bits 41-32) is a SPLIT field: op-code bit 3 is microword
    ///    bit 41 (<c>MEM_BIT3</c>) and op-code bits 2-0 are microword bits 34-32
    ///    (<c>MEM_BITS20</c>); bits 40-35 in between belong to other fields.
    ///  - <c>AD_ARTI</c> (bit 40) and <c>RESERVED_36</c> (bit 36) are not JSON fields but are
    ///    required so the partition covers all 128 bits exactly once.
    /// The generator throws if the resulting partition does not cover bits 0..127 exactly once.
    /// </remarks>
    public static class Program
    {
        /// <summary>
        /// One field extracted from the JSON definition, ready for emission.
        /// </summary>
        private sealed class FieldDef
        {
            public string Name = string.Empty;
            public string Group = string.Empty;
            public int HighBit;
            public int LowBit;
            public string Description = string.Empty;

            /// <summary>Sparse value-to-mnemonic table; null when the field is not enumerated.</summary>
            public Dictionary<int, string>? Values;
        }

        /// <summary>
        /// Entry point. See class remarks for usage.
        /// </summary>
        /// <param name="args">
        /// Two elements: path to <c>microcode-5000-def.json</c> and the output directory.
        /// </param>
        /// <returns>
        /// Zero on success, one on bad arguments or a partition-coverage failure.
        /// </returns>
        public static int Main(string[] args)
        {
            if (args.Length == 3 && args[0] == "dispatch")
            {
                return GenerateDispatchMap(args[1], args[2]);
            }
            if (args.Length != 2)
            {
                Console.Error.WriteLine("Usage: ND5000FieldGen <microcode-5000-def.json> <output-directory>");
                Console.Error.WriteLine("   or: ND5000FieldGen dispatch <dispatch-map-b30.json> <output-directory>");
                return 1;
            }

            string jsonPath = args[0];
            string outDir = args[1];

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            JsonElement root = doc.RootElement;
            JsonElement groups = root.GetProperty("fieldGroups");

            List<FieldDef> fields = new List<FieldDef>();
            List<FieldDef> subfields = new List<FieldDef>();

            JsonElement.ObjectEnumerator groupEnum = groups.EnumerateObject();
            while (groupEnum.MoveNext())
            {
                string groupName = groupEnum.Current.Name;
                JsonElement groupFields = groupEnum.Current.Value.GetProperty("fields");
                JsonElement.ObjectEnumerator fieldEnum = groupFields.EnumerateObject();
                while (fieldEnum.MoveNext())
                {
                    FieldDef field = ParseField(fieldEnum.Current.Name, groupName, fieldEnum.Current.Value);
                    fields.Add(field);

                    if (fieldEnum.Current.Value.TryGetProperty("subfields", out JsonElement subs))
                    {
                        JsonElement.ObjectEnumerator subEnum = subs.EnumerateObject();
                        while (subEnum.MoveNext())
                        {
                            // Subfield names collide across parents (both ALU_TRUE and ALU_FALSE
                            // have an "ALU" subfield), so emitted names are parent-qualified.
                            FieldDef sub = ParseField(
                                field.Name + "_" + subEnum.Current.Name, groupName, subEnum.Current.Value);
                            subfields.Add(sub);
                        }
                    }
                }
            }

            List<FieldDef> partition = BuildPartition(fields);
            ValidatePartition(partition);

            List<FieldDef> overlays = BuildOverlays(fields, partition);

            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "MicroFields.g.cs"),
                EmitFields(partition, overlays, subfields));
            File.WriteAllText(Path.Combine(outDir, "MicroMnemonics.g.cs"),
                EmitMnemonics(fields, subfields));

            Console.WriteLine($"Generated MicroFields.g.cs ({partition.Count} partition, {overlays.Count} overlay, {subfields.Count} subfields) and MicroMnemonics.g.cs into {outDir}");
            return 0;
        }

        /// <summary>
        /// Generates <c>DispatchMapB30.g.cs</c> from the reconstructed IMAP research table
        /// (docs\dispatch-map-b30.json): a sparse opcode-to-entry lookup emulating the
        /// mother-card IMAP PROM for the MICRO-5800-B30 image.
        /// </summary>
        private static int GenerateDispatchMap(string jsonPath, string outDir)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            StringBuilder sb = new StringBuilder(128 * 1024);
            EmitHeader(sb);
            sb.AppendLine("namespace RetroCore.CPU.Microcode.ND5000UC");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// Reconstructed IMAP dispatch table for the MICRO-5800-B30 image: macro opcode");
            sb.AppendLine("    /// to microprogram entry address.");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    /// <remarks>");
            sb.AppendLine("    /// The real map lives in the IMAP PROM on the mother card (no dump preserved);");
            sb.AppendLine("    /// this table is reconstructed from the assembler LABE symbols, the ND-05.022.1");
            sb.AppendLine("    /// chapter 12 anchors and the ND-500 opcode reference - evidence chain in");
            sb.AppendLine("    /// docs\\DISPATCH-MAP.md. Unmapped opcodes return -1 (treat as ILLEG).");
            sb.AppendLine("    /// </remarks>");
            sb.AppendLine("    public static class DispatchMapB30");
            sb.AppendLine("    {");
            sb.AppendLine("        private static readonly System.Collections.Generic.Dictionary<int, DispatchEntry> s_map = Build();");
            sb.AppendLine();
            sb.AppendLine("        /// <summary>");
            sb.AppendLine("        /// Looks up the microprogram entry for a macro opcode.");
            sb.AppendLine("        /// </summary>");
            sb.AppendLine("        /// <param name=\"opcode\">");
            sb.AppendLine("        /// The macro opcode (single-byte 0-255 or two-byte 0xFFxx form as fetched).");
            sb.AppendLine("        /// </param>");
            sb.AppendLine("        /// <returns>");
            sb.AppendLine("        /// The control-store entry address, or -1 when the opcode is not mapped.");
            sb.AppendLine("        /// </returns>");
            sb.AppendLine("        public static int Lookup(int opcode)");
            sb.AppendLine("        {");
            sb.AppendLine("            return s_map.TryGetValue(opcode, out DispatchEntry e) ? e.Entry : -1;");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        /// <summary>");
            sb.AppendLine("        /// Looks up the full dispatch record (entry + RIN/data-type metadata).");
            sb.AppendLine("        /// </summary>");
            sb.AppendLine("        /// <param name=\"opcode\">");
            sb.AppendLine("        /// The macro opcode.");
            sb.AppendLine("        /// </param>");
            sb.AppendLine("        /// <param name=\"entry\">");
            sb.AppendLine("        /// The dispatch record when found.");
            sb.AppendLine("        /// </param>");
            sb.AppendLine("        /// <returns>");
            sb.AppendLine("        /// True when the opcode is mapped.");
            sb.AppendLine("        /// </returns>");
            sb.AppendLine("        public static bool TryLookup(int opcode, out DispatchEntry entry)");
            sb.AppendLine("        {");
            sb.AppendLine("            return s_map.TryGetValue(opcode, out entry);");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        private static System.Collections.Generic.Dictionary<int, DispatchEntry> Build()");
            sb.AppendLine("        {");
            sb.AppendLine("            var map = new System.Collections.Generic.Dictionary<int, DispatchEntry>();");

            int count = 0;
            JsonElement.ArrayEnumerator rows = doc.RootElement.EnumerateArray();
            while (rows.MoveNext())
            {
                JsonElement row = rows.Current;
                int opcode = row.GetProperty("opcode").GetInt32();
                int entry = row.GetProperty("entry").GetInt32();
                string mnemonic = row.GetProperty("mnemonic").GetString() ?? string.Empty;
                string evidence = row.GetProperty("evidence").GetString() ?? string.Empty;
                ParseRinAndType(mnemonic, out int rin, out int dataType);
                // Explicit override: an entry may carry a "dataType" field (DATATYPE-field
                // encoding 0-6) when the mnemonic has no parseable type prefix but the
                // instruction's TYP,DR (ICA-controlled) microwords still need a concrete
                // width. Example: INIT is a type-less control instruction whose stack-frame
                // reads/writes are 32-bit WORDs (dataType 0); without this its TYP,DR memory
                // access resolves to 7 and throws. [swapper bring-up 2026-07-22]
                if (row.TryGetProperty("dataType", out JsonElement dtOverride)
                    && dtOverride.ValueKind == JsonValueKind.Number)
                {
                    dataType = dtOverride.GetInt32();
                }
                // Likewise an optional "rin" override for opcodes whose register-in-instruction
                // digit is not expressible in the reconstructed mnemonic.
                if (row.TryGetProperty("rin", out JsonElement rinOverride)
                    && rinOverride.ValueKind == JsonValueKind.Number)
                {
                    rin = rinOverride.GetInt32();
                }
                // Optional direct/inline-operand metadata: "directMask" (per-operand bitmask,
                // bit i => operand i is a bare inline literal with no address-code byte) plus
                // "directSizes" (array of per-operand byte lengths). Mirrors the functional
                // CpuND500's DirectOperandMask / DirectOperandSizes. Without it the microword
                // decoder misreads INIT/ENT/branch/LOOP inline literals as 1-byte specifiers
                // and desyncs the whole operand stream. [swapper bring-up 2026-07-22]
                int directMask = 0;
                if (row.TryGetProperty("directMask", out JsonElement dmask)
                    && dmask.ValueKind == JsonValueKind.Number)
                {
                    directMask = dmask.GetInt32();
                }
                uint directSizes = 0;
                if (row.TryGetProperty("directSizes", out JsonElement dsizes)
                    && dsizes.ValueKind == JsonValueKind.Array)
                {
                    int idx = 0;
                    JsonElement.ArrayEnumerator sizeEnum = dsizes.EnumerateArray();
                    while (sizeEnum.MoveNext() && idx < 4)
                    {
                        // Pack operand idx's byte length into bits [8*idx .. 8*idx+7].
                        directSizes |= (uint)(sizeEnum.Current.GetInt32() & 0xFF) << (8 * idx);
                        idx++;
                    }
                }
                // Free-text research note for this row, emitted after the evidence tag as a
                // second bracket group: "// BY DCONV [labe] [direction-corrected 2026-09-08: ...]".
                // These notes record WHY a row was corrected and are the only place that reasoning
                // lives. They were lost once (2026-09-22) because the generator did not emit them
                // and the rows had been hand-patched into the generated file instead.
                string note = row.TryGetProperty("note", out JsonElement noteEl)
                    && noteEl.ValueKind == JsonValueKind.String
                    // NOT XmlEscape'd: this lands in a // line comment, where "->" must stay
                    // "->". Newlines are stripped so a note can never break the emitted line.
                    ? " [" + (noteEl.GetString() ?? string.Empty).Replace("\r", " ").Replace("\n", " ") + "]"
                    : string.Empty;
                if (directMask != 0)
                {
                    sb.AppendLine($"            map[{opcode}] = new DispatchEntry({entry}, {rin}, {dataType}, 0x{directMask:X2}, 0x{directSizes:X8}); // {XmlEscape(mnemonic)} [{evidence}]{note}");
                }
                else
                {
                    sb.AppendLine($"            map[{opcode}] = new DispatchEntry({entry}, {rin}, {dataType}); // {XmlEscape(mnemonic)} [{evidence}]{note}");
                }
                count++;
            }

            sb.AppendLine("            return map;");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");

            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "DispatchMapB30.g.cs"), sb.ToString());
            Console.WriteLine($"Generated DispatchMapB30.g.cs ({count} opcodes) into {outDir}");
            return 0;
        }

        /// <summary>
        /// Best-effort parse of the IMAP RIN / data-type metadata from a reconstructed
        /// mnemonic (the <c>&lt;TYPE&gt;&lt;n&gt; &lt;op&gt;</c> convention, e.g.
        /// <c>BY1 :=</c> = register 1, type BY). Unparseable mnemonics get -1/-1.
        /// </summary>
        private static void ParseRinAndType(string mnemonic, out int rin, out int dataType)
        {
            rin = -1;
            dataType = -1;

            // Parse the DATATYPE PREFIX (the head, before the first space) FIRST. The prefix is the
            // instruction's operation data type; a trailing :B/:H/:W is only used as a FALLBACK when the
            // head carries no datatype. This ordering matters for the dual-axis LOOP/LOOPI/LOOPD
            // families ("H LOOPD:B"): the counter data type is the PREFIX (H), and :B/:H is merely the
            // branch-displacement width (handled by the microcode's G,DIR1/G,DIR2, not by TYP,DR). The
            // old code returned on the :B/:H suffix first, so "H LOOPD:B" decoded as BY (:B -> 3) instead
            // of H (2) - the microword then decremented a halfword counter at byte width. Only the
            // loop-family mnemonics carry both a prefix and a suffix, so this reordering changes nothing
            // for GO/IF/JUMP (whose head is not a datatype, e.g. "IF < GO:B" -> falls through to :B).
            // [LOOP/LOOPI/LOOPD counter-datatype fix, mirrors the nd500-opcodes exporter fix 2026-07-27]
            int space = mnemonic.IndexOf(' ');
            string head = space > 0 ? mnemonic.Substring(0, space) : mnemonic;
            if (head.Length > 0)
            {
                char last = head[head.Length - 1];
                if (last < '1' || last > '4')
                {
                    // Pure-type head without a register digit ("W ADD2", "H LOOPD:B"): data type only.
                    dataType = head switch
                    {
                        "W" => 0,
                        "F" => 1,
                        "H" => 2,
                        "BY" => 3,
                        "BI" => 4,
                        "D" => 5,
                        _ => -1,
                    };
                }
                else
                {
                    string type = head.Substring(0, head.Length - 1);
                    if (type.Length == 0)
                    {
                        // Bare-digit head ("1 CLR (int)"): register number only; the integer
                        // ops treat the register as a word [D].
                        rin = last - '1';
                        dataType = 0;
                    }
                    else
                    {
                        int dt = type switch
                        {
                            "W" => 0,
                            "F" => 1,
                            "H" => 2,
                            "BY" => 3,
                            "BI" => 4,
                            "D" => 5,
                            _ => -1,
                        };
                        if (dt >= 0)
                        {
                            rin = last - '1';
                            dataType = dt;
                        }
                    }
                }
            }

            // Fallback: displacement-width suffix ("GO:B", "IF < GO:H") drives the branch displacement
            // fetch width when the head carried no datatype prefix.
            if (dataType < 0)
            {
                if (mnemonic.EndsWith(":B", StringComparison.Ordinal)) dataType = 3;
                else if (mnemonic.EndsWith(":H", StringComparison.Ordinal)) dataType = 2;
                else if (mnemonic.EndsWith(":W", StringComparison.Ordinal)) dataType = 0;
            }
        }

        private static FieldDef ParseField(string name, string group, JsonElement element)
        {
            FieldDef field = new FieldDef
            {
                Name = name,
                Group = group,
                HighBit = element.GetProperty("highBit").GetInt32(),
                LowBit = element.GetProperty("lowBit").GetInt32(),
            };
            if (element.TryGetProperty("description", out JsonElement desc))
            {
                field.Description = desc.GetString() ?? string.Empty;
            }
            if (element.TryGetProperty("values", out JsonElement values))
            {
                field.Values = new Dictionary<int, string>();
                JsonElement.ObjectEnumerator valueEnum = values.EnumerateObject();
                while (valueEnum.MoveNext())
                {
                    int key = int.Parse(valueEnum.Current.Name);
                    string mnemonic = valueEnum.Current.Value.GetProperty("mnemonic").GetString() ?? string.Empty;
                    field.Values[key] = mnemonic;
                }
            }
            return field;
        }

        /// <summary>
        /// Builds the canonical non-overlapping partition from the JSON fields, applying the
        /// MEMORY split and adding the AD_ARTI / RESERVED_36 filler fields (see class remarks).
        /// </summary>
        private static List<FieldDef> BuildPartition(List<FieldDef> fields)
        {
            List<FieldDef> partition = new List<FieldDef>();
            for (int i = 0; i < fields.Count; i++)
            {
                FieldDef field = fields[i];

                // Overlapping ADDRESS views are excluded from the partition (kept as overlays):
                // LARG (31-0), SARG (15-0), MARG (7-0) overlay ABS_ADDR/AA/AB/SCAL/ORCON.
                if (field.Name == "LARG" || field.Name == "SARG" || field.Name == "MARG")
                {
                    continue;
                }

                if (field.Name == "MEMORY")
                {
                    // Split field: JSON declares bits 41-32 but only bit 41 and bits 34-32
                    // belong to the memory op code; 40-35 are other fields' bits.
                    partition.Add(new FieldDef
                    {
                        Name = "MEM_BIT3",
                        Group = field.Group,
                        HighBit = 41,
                        LowBit = 41,
                        Description = "Memory operation code bit 3 (split field; combine as (MEM_BIT3 << 3) | MEM_BITS20)",
                    });
                    partition.Add(new FieldDef
                    {
                        Name = "MEM_BITS20",
                        Group = field.Group,
                        HighBit = 34,
                        LowBit = 32,
                        Description = "Memory operation code bits 2-0 (split field; combine as (MEM_BIT3 << 3) | MEM_BITS20)",
                    });
                    continue;
                }

                partition.Add(field);
            }

            // Filler bits not present in the JSON definition (mirrors ND5000Fields.cs).
            partition.Add(new FieldDef
            {
                Name = "AD_ARTI",
                Group = "MEMORY",
                HighBit = 40,
                LowBit = 40,
                Description = "Address arithmetic control (OCA versus MICRO controlled)",
            });
            partition.Add(new FieldDef
            {
                Name = "RESERVED_36",
                Group = "MEMORY",
                HighBit = 36,
                LowBit = 36,
                Description = "Reserved bit 36 (kept so the partition is lossless)",
            });

            // Highest bit first, for readable output and deterministic ordering.
            partition.Sort(CompareByHighBitDescending);
            return partition;
        }

        private static int CompareByHighBitDescending(FieldDef a, FieldDef b)
        {
            return b.HighBit.CompareTo(a.HighBit);
        }

        /// <summary>
        /// Throws when the partition does not cover bits 0..127 exactly once.
        /// </summary>
        private static void ValidatePartition(List<FieldDef> partition)
        {
            int[] coverage = new int[128];
            for (int i = 0; i < partition.Count; i++)
            {
                for (int bit = partition[i].LowBit; bit <= partition[i].HighBit; bit++)
                {
                    coverage[bit]++;
                }
            }
            for (int bit = 0; bit < 128; bit++)
            {
                if (coverage[bit] != 1)
                {
                    throw new InvalidOperationException(
                        $"Partition coverage error: bit {bit} covered {coverage[bit]} times");
                }
            }
        }

        private static List<FieldDef> BuildOverlays(List<FieldDef> fields, List<FieldDef> partition)
        {
            List<FieldDef> overlays = new List<FieldDef>();
            for (int i = 0; i < fields.Count; i++)
            {
                FieldDef field = fields[i];
                bool inPartition = false;
                for (int p = 0; p < partition.Count; p++)
                {
                    if (partition[p].Name == field.Name)
                    {
                        inPartition = true;
                        break;
                    }
                }
                if (!inPartition)
                {
                    overlays.Add(field);
                }
            }
            return overlays;
        }

        private static string EmitFields(List<FieldDef> partition, List<FieldDef> overlays, List<FieldDef> subfields)
        {
            StringBuilder sb = new StringBuilder(32 * 1024);
            EmitHeader(sb);
            sb.AppendLine("namespace RetroCore.CPU.Microcode.ND5000UC");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// Bit positions of every named field of the ND-5000 128-bit microword.");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    /// <remarks>");
            sb.AppendLine("    /// Generated from microcode-5000-def.json (ND-05.022.1 Appendix A / MICROCODE-FIELDS.md).");
            sb.AppendLine("    /// <see cref=\"Partition\"/> covers all 128 bits exactly once; <see cref=\"Overlays\"/> are");
            sb.AppendLine("    /// alternative views over partition bits (LARG/SARG/MARG argument views and the split");
            sb.AppendLine("    /// MEMORY op code); <see cref=\"Subfields\"/> are named sub-ranges of partition fields.");
            sb.AppendLine("    /// </remarks>");
            sb.AppendLine("    public static class MicroFields");
            sb.AppendLine("    {");

            EmitFieldConstants(sb, partition);
            EmitFieldConstants(sb, overlays);
            EmitFieldConstants(sb, subfields);

            EmitFieldArray(sb, "Partition", "The canonical non-overlapping partition, highest bit first.", partition);
            EmitFieldArray(sb, "Overlays", "Overlapping view fields (not part of the partition).", overlays);
            EmitFieldArray(sb, "Subfields", "Named sub-ranges of partition fields (parent-qualified names).", subfields);

            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void EmitFieldConstants(StringBuilder sb, List<FieldDef> fields)
        {
            for (int i = 0; i < fields.Count; i++)
            {
                FieldDef field = fields[i];
                sb.AppendLine("        /// <summary>");
                sb.AppendLine($"        /// {XmlEscape(FieldSummary(field))}");
                sb.AppendLine("        /// </summary>");
                sb.AppendLine($"        public static readonly MicroField {CsName(field.Name)} = new MicroField(\"{field.Name}\", {field.HighBit}, {field.LowBit});");
                sb.AppendLine();
            }
        }

        private static string FieldSummary(FieldDef field)
        {
            string range = field.HighBit == field.LowBit
                ? $"bit {field.HighBit}"
                : $"bits {field.HighBit}-{field.LowBit}";
            return field.Description.Length != 0
                ? $"{field.Name} ({range}): {field.Description}"
                : $"{field.Name} ({range}).";
        }

        private static void EmitFieldArray(StringBuilder sb, string name, string summary, List<FieldDef> fields)
        {
            sb.AppendLine("        /// <summary>");
            sb.AppendLine($"        /// {XmlEscape(summary)}");
            sb.AppendLine("        /// </summary>");
            sb.AppendLine($"        public static readonly MicroField[] {name} =");
            sb.AppendLine("        {");
            for (int i = 0; i < fields.Count; i++)
            {
                sb.AppendLine($"            {CsName(fields[i].Name)},");
            }
            sb.AppendLine("        };");
            sb.AppendLine();
        }

        private static string EmitMnemonics(List<FieldDef> fields, List<FieldDef> subfields)
        {
            StringBuilder sb = new StringBuilder(64 * 1024);
            EmitHeader(sb);
            sb.AppendLine("namespace RetroCore.CPU.Microcode.ND5000UC");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// Value-to-mnemonic tables for every enumerated microword field, for tracing and");
            sb.AppendLine("    /// disassembly. Sparse entries are null (value has no defined mnemonic).");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    /// <remarks>");
            sb.AppendLine("    /// Generated from microcode-5000-def.json. Table names match");
            sb.AppendLine("    /// <see cref=\"MicroFields\"/> member names with a Values suffix.");
            sb.AppendLine("    /// </remarks>");
            sb.AppendLine("    public static class MicroMnemonics");
            sb.AppendLine("    {");

            List<FieldDef> all = new List<FieldDef>(fields.Count + subfields.Count);
            all.AddRange(fields);
            all.AddRange(subfields);

            List<FieldDef> enumerated = new List<FieldDef>();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Values != null && all[i].Values!.Count != 0)
                {
                    enumerated.Add(all[i]);
                }
            }

            for (int i = 0; i < enumerated.Count; i++)
            {
                FieldDef field = enumerated[i];
                Dictionary<int, string> values = field.Values!;
                int max = 0;
                Dictionary<int, string>.KeyCollection.Enumerator keys = values.Keys.GetEnumerator();
                while (keys.MoveNext())
                {
                    if (keys.Current > max)
                    {
                        max = keys.Current;
                    }
                }

                sb.AppendLine("        /// <summary>");
                sb.AppendLine($"        /// Mnemonics for {XmlEscape(field.Name)} (index = field value; null = undefined).");
                sb.AppendLine("        /// </summary>");
                sb.AppendLine($"        public static readonly string?[] {CsName(field.Name)}Values =");
                sb.AppendLine("        {");
                for (int v = 0; v <= max; v++)
                {
                    if (values.TryGetValue(v, out string? mnemonic))
                    {
                        sb.AppendLine($"            \"{mnemonic.Replace("\\", "\\\\").Replace("\"", "\\\"")}\",  // {v}");
                    }
                    else
                    {
                        sb.AppendLine($"            null,  // {v}");
                    }
                }
                sb.AppendLine("        };");
                sb.AppendLine();
            }

            EmitMnemonicLookup(sb, enumerated);

            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void EmitMnemonicLookup(StringBuilder sb, List<FieldDef> enumerated)
        {
            sb.AppendLine("        /// <summary>");
            sb.AppendLine("        /// Looks up the mnemonic for a field value by JSON field name.");
            sb.AppendLine("        /// </summary>");
            sb.AppendLine("        /// <param name=\"fieldName\">");
            sb.AppendLine("        /// The JSON field name (subfields are parent-qualified, e.g. <c>ALU_TRUE_ALU</c>).");
            sb.AppendLine("        /// </param>");
            sb.AppendLine("        /// <param name=\"value\">");
            sb.AppendLine("        /// The raw field value.");
            sb.AppendLine("        /// </param>");
            sb.AppendLine("        /// <param name=\"mnemonic\">");
            sb.AppendLine("        /// The mnemonic, when defined.");
            sb.AppendLine("        /// </param>");
            sb.AppendLine("        /// <returns>");
            sb.AppendLine("        /// True when <paramref name=\"fieldName\"/> is an enumerated field and");
            sb.AppendLine("        /// <paramref name=\"value\"/> has a defined mnemonic.");
            sb.AppendLine("        /// </returns>");
            sb.AppendLine("        public static bool TryLookup(string fieldName, int value, out string mnemonic)");
            sb.AppendLine("        {");
            sb.AppendLine("            string?[]? table = fieldName switch");
            sb.AppendLine("            {");
            for (int i = 0; i < enumerated.Count; i++)
            {
                sb.AppendLine($"                \"{enumerated[i].Name}\" => {CsName(enumerated[i].Name)}Values,");
            }
            sb.AppendLine("                _ => null,");
            sb.AppendLine("            };");
            sb.AppendLine("            if (table != null && value >= 0 && value < table.Length && table[value] != null)");
            sb.AppendLine("            {");
            sb.AppendLine("                mnemonic = table[value]!;");
            sb.AppendLine("                return true;");
            sb.AppendLine("            }");
            sb.AppendLine("            mnemonic = string.Empty;");
            sb.AppendLine("            return false;");
            sb.AppendLine("        }");
        }

        private static void EmitHeader(StringBuilder sb)
        {
            sb.AppendLine("//");
            sb.AppendLine("// SPDX-License-Identifier: MIT");
            sb.AppendLine("// Copyright (c) 1985-2026 Ronny Hansen");
            sb.AppendLine("// RetroCore Labs — https://github.com/RetroCoreLabs");
            sb.AppendLine("// RetroCore -- Emulating yesterday's technology with today's code");
            sb.AppendLine("//");
            sb.AppendLine("// <auto-generated>");
            sb.AppendLine("// Generated by tools\\ND5000FieldGen from tools\\microcode-5000-def.json.");
            sb.AppendLine("// Do not edit by hand - regenerate with:");
            sb.AppendLine("//   dotnet run --project tools\\ND5000FieldGen -- tools\\microcode-5000-def.json src\\Generated");
            sb.AppendLine("// </auto-generated>");
            sb.AppendLine();
            // The <auto-generated> marker opts the file out of the project-wide nullable
            // context (CS8669), so the generated source re-enables it explicitly.
            sb.AppendLine("#nullable enable");
            sb.AppendLine();
        }

        /// <summary>
        /// Converts an UPPER_SNAKE JSON field name to a PascalCase C# identifier
        /// (for example <c>ALU_TRUE</c> to <c>AluTrue</c>).
        /// </summary>
        private static string CsName(string jsonName)
        {
            StringBuilder sb = new StringBuilder(jsonName.Length);
            bool upperNext = true;
            for (int i = 0; i < jsonName.Length; i++)
            {
                char c = jsonName[i];
                if (c == '_' || c == '-' || c == ',')
                {
                    upperNext = true;
                    continue;
                }
                if (char.IsDigit(c))
                {
                    sb.Append(c);
                    upperNext = true;
                    continue;
                }
                sb.Append(upperNext ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
                upperNext = false;
            }
            return sb.ToString();
        }

        private static string XmlEscape(string text)
        {
            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
