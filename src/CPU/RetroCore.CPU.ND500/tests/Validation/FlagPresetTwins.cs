//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Adds a flag-preset twin for every clean positive scenario: the same instruction
    /// and operands with the data status bits Z, C, S, K and O all set beforehand.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The generators predict every expected status from a clean start, so a CPU that
    /// fails to clear a flag, or clears one it must keep, passes the whole corpus - the
    /// "corpus seeds clean architectural states" gap named in the ND500UC golden-vector
    /// sweep. The manual (ND-05.009.4 section 6.5.1): "Bits that are set, reset or left
    /// unaffected are mentioned explicitly. All data status bits not mentioned are reset."
    /// So in a twin, a flag in <see cref="DataStatusSpec.Entry.Unaffected"/> must still be
    /// set afterwards, and every other data flag must end exactly as in the clean original
    /// (computed if the list names it, cleared if it does not). Bits outside Z C S K O are
    /// unchanged.
    /// </para>
    /// <para>
    /// No twin is made when the scenario expects a trap, pins no full "st", or uses a
    /// per-flag "st:X" expectation; nor when the instruction reads a flag, moves the whole
    /// status register, or has no fully resolved Data status list. <see cref="LastReport"/>
    /// counts every reason, so a shrinking twin set shows up by name.
    /// </para>
    /// <para>
    /// <see cref="ComprehensiveTestScenario.ExpectedFlags"/> is deliberately left as the
    /// original's: the trap-coverage gate reads it as "the conditions this instruction
    /// raised", and a flag that is set only because it was preset was not raised.
    /// </para>
    /// </remarks>
    public static class FlagPresetTwins
    {
        /// <summary>Appended to the original scenario's name.</summary>
        public const string NameSuffix = "_FlagsPreset";

        /// <summary>Tag carried by every twin.</summary>
        public const string Tag = "flags-preset";

        /// <summary>Scenarios per outcome ("twinned" or a skip reason) of the last run.</summary>
        public static Dictionary<string, int> LastReport { get; private set; } = new Dictionary<string, int>();

        /// <summary>Append a twin for every eligible scenario in <paramref name="scenarios"/>.</summary>
        public static void Append(List<ComprehensiveTestScenario> scenarios)
        {
            var report = new Dictionary<string, int>();
            var twins = new List<ComprehensiveTestScenario>();
            foreach (ComprehensiveTestScenario s in scenarios)
            {
                string skip = SkipReason(s, out DataStatusSpec.Entry entry);
                Count(report, skip ?? "twinned");
                if (skip == null)
                {
                    twins.Add(MakeTwin(s, entry));
                }
            }
            scenarios.AddRange(twins);
            LastReport = report;
        }

        private static string SkipReason(ComprehensiveTestScenario s, out DataStatusSpec.Entry entry)
        {
            entry = null;
            if (s is NegativeTestScenario)
                return "negative test";
            if (s.ExpectedTrap != TrapType.None || s.ExpectedTrapBits != 0)
                return "expects a trap";
            if (!s.ExpectedRegisters.ContainsKey("st"))
                return "no full st expectation";
            foreach (string key in s.ExpectedRegisters.Keys)
            {
                if (key.StartsWith("st:"))
                    return "per-flag st expectation";
            }
            if (s.Mnemonic == null || !DataStatusSpec.ByMnemonic.TryGetValue(s.Mnemonic, out entry))
                return "mnemonic not in DataStatusSpec";
            if (entry.ReadsFlags != null)
                return "instruction reads flags";
            if (!entry.Mapped)
                return "Data status list not resolved";
            if (!IsInteger(s.DataType) && !IsFloat(s.DataType))
                return "unknown data type";
            return null;
        }

        private static ComprehensiveTestScenario MakeTwin(ComprehensiveTestScenario s, DataStatusSpec.Entry entry)
        {
            uint preset = DataStatusSpec.DataFlags;
            uint kept = Kept(entry, s.DataType);

            var twin = new ComprehensiveTestScenario();
            twin.CopyFrom(s);
            twin.Id = s.Id == null ? null : s.Id + NameSuffix;
            twin.Name = s.Name + NameSuffix;
            twin.Tags.Add(Tag);

            s.InitialRegisters.TryGetValue("st", out uint initialSt);
            twin.InitialRegisters["st"] = initialSt | preset;

            uint expected = s.ExpectedRegisters["st"];
            twin.ExpectedRegisters["st"] = (expected & ~preset)        // bits outside Z C S K O
                                         | (expected & preset & ~kept)    // written or cleared, as in the original
                                         | (preset & kept);               // "Unaffected": must survive
            return twin;
        }

        /// <summary>
        /// The flags that the instruction leaves alone.
        /// </summary>
        /// <remarks>
        /// Two entries of <see cref="DataStatusSpec"/> are not what an ND-500 does:
        ///  - W GETBF. The entry keeps every flag, from the microprogram of the ND-5000 (003431B to 003436B). Manual 10.31 gives Z and S for all types, and the
        ///    ND-500 sets them (001522B, 001550B to 001552B).
        ///  - BMOVE. The entry keeps K, because K is not named in 15.1 ("All cleared"). The ND-500 puts K off before the first element (003016B, 003020B, K,ZRO).
        /// </remarks>
        private static uint Kept(DataStatusSpec.Entry entry, string dataType)
        {
            if (entry.Mnemonic == "getbf")
            {
                return entry.Unaffected;
            }
            if (entry.Mnemonic == "bmove")
            {
                return 0;
            }
            return entry.UnaffectedByDataType != null
                   && entry.UnaffectedByDataType.TryGetValue(dataType, out uint byType)
                ? byType
                : entry.Unaffected;
        }

        private static bool IsFloat(string dataType) => dataType == "F" || dataType == "D";

        private static bool IsInteger(string dataType) =>
            dataType == "BY" || dataType == "H" || dataType == "W" || dataType == "BI";

        private static void Count(Dictionary<string, int> report, string key)
        {
            report.TryGetValue(key, out int n);
            report[key] = n + 1;
        }
    }
}
