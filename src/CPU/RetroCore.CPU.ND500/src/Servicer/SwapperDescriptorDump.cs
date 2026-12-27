using System;
using System.Text;

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// Formats the swapper's physical-segment descriptor table entries (SWAPPER-K01, DSEG logical
    /// 0x08038000, 100-byte = 0o144 entries) for a log line, read through the CALLER's own address
    /// translation. One formatter for both rounds (macro CpuND500 and microword CpuND5000UC) so the
    /// two dumps compare column for column.
    /// </summary>
    /// <remarks>
    /// Rung 12 (2026-09-09). The swapper's fn-0xA arm calls its descriptor check (PSEG 1000042045):
    /// descriptor[id].+0o14 (halfword at +12) must be non-zero, or the byte at +5 must carry a flag
    /// bit, else it answers 2067B "Illegal physical segment". Both rounds declare segments 0xA, 0xB
    /// and 0xC through the same MON sequence (macro montrail run678 #18-#47, microword run682), and
    /// only the macro passes the check for segment 0xB. The declared descriptors must therefore
    /// differ in content, and the mapping of the table lies beyond the loaded DSEG image (lesson
    /// #48), so the bytes are read through the process mapping at the moment SINTRAN hands the
    /// swapper the job, never through a computed physical address.
    /// </remarks>
    public static class SwapperDescriptorDump
    {
        /// <summary>DSEG logical address of descriptor 0 (`by3 laddr $1000700000+` in the check).</summary>
        public const uint TableBase = 0x08038000u;

        /// <summary>Bytes per descriptor (`w2 * $144`).</summary>
        public const int EntryBytes = 100;

        /// <summary>Halfwords printed per descriptor (the whole entry).</summary>
        public const int EntryHalfwords = EntryBytes / 2;

        /// <summary>
        /// Formats descriptors <paramref name="firstId"/> .. <paramref name="firstId"/>+<paramref name="count"/>-1
        /// as one line each: <c>desc[11]@0x0803844C: hhhh hhhh ...</c>. A halfword the reader cannot
        /// map prints as <c>----</c>, so an unmapped page is visible as such and never as zeros.
        /// </summary>
        /// <param name="readHalfword">Reads the big-endian halfword at a LOGICAL byte address through
        /// the current process mapping, or null when the address does not translate.</param>
        /// <param name="firstId">First descriptor id.</param>
        /// <param name="count">How many descriptors.</param>
        /// <param name="indent">Prefix for every line (the log's own indentation).</param>
        public static string Format(Func<uint, ushort?> readHalfword, int firstId, int count, string indent)
        {
            var sb = new StringBuilder(count * (EntryHalfwords * 5 + 40));
            for (int id = firstId; id < firstId + count; id++)
            {
                uint entry = TableBase + (uint)(id * EntryBytes);
                sb.Append(indent).Append("desc[").Append(id).Append("]@0x").Append(entry.ToString("X8")).Append(':');
                for (int hw = 0; hw < EntryHalfwords; hw++)
                {
                    // Group by 8 halfwords (16 bytes) so an offset can be read off the line: the
                    // check's +0o14 halfword is the 7th group-1 cell, the +5 byte sits in halfword 2.
                    sb.Append(hw % 8 == 0 ? "  " : " ");
                    ushort? v = readHalfword(entry + (uint)(hw * 2));
                    sb.Append(v.HasValue ? v.Value.ToString("X4") : "----");
                }
                if (id < firstId + count - 1)
                {
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }
    }
}
