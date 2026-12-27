//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: CpuND100.OftWatch.cs
// PURPOSE: OPT-IN diagnostic watch on a small ND-100 PHYSICAL word-address range
//          (the SINTRAN Open-File Table file-type field), recording every READ and
//          WRITE that lands in the range together with the value, the access
//          direction, the guest PC and a monotonic sequence number.
//
//   Why this exists (CONVERT-DOM NO-SUCH-PAGE investigation):
//   A freshly-created indexed output file (WPD-CONV:DOM) faults NO SUCH PAGE on its
//   first page write. The ND-100 SINTRAN opens the file and fills the Open-File
//   Table (OFT); the ND-500 file-connect (FSCNT / MON 412B) later reads the OFT
//   file-type. The file's "Indexed" flag (SINTRAN ObjectEntry offset 28, Indexed =
//   1<<3 = 0x08; in the OFT the file-type sits at slot+5, Indexed = octal bit 0o10)
//   appears to be LOST somewhere on the ND-100 side, so the connect picks "install"
//   (non-growable) instead of "grow", and the first write faults.
//
//   This watch lets us see the OFT file-type WORD as it changes: whether the Indexed
//   bit (0x08 / 0o10) is present right after OpenFile populates the OFT, and whether
//   it is still present when FSCNT reads it back. A teammate is separately decompiling
//   S3FS in Ghidra to find the exact OFT slot base; that address (and an optional
//   span) is fed in through the environment variables below.
//
//   It is COMPLETELY INERT unless RETROCORE_ND100_OFTWATCH_ADDR is set, costing a
//   single bool test on the physical read/write path in a normal run. It is a
//   READ-ONLY tracer and NEVER changes emulation behaviour.
//
//     RETROCORE_ND100_OFTWATCH_ADDR = ND-100 physical WORD address to watch.
//                                     Leading '0' => OCTAL (ND convention), '0x' =>
//                                     hex, otherwise decimal. (arms the watch)
//     RETROCORE_ND100_OFTWATCH_SPAN = number of consecutive words to watch, default 1.
//                                     The watched range is [ADDR, ADDR+SPAN).
//
//   Read the collected trail with Nd100OftWatchReport() (e.g. from a test TearDown).
// ============================================================================

using System;
using System.Text;

namespace RetroCore.CPU.ND100
{
    public partial class CpuND100
    {
        // ------------------------------------------------------------------
        // Arming / configuration. All read ONCE at construction time, so the
        // hot path only ever tests the single _oftWatch bool.
        // ------------------------------------------------------------------

        // True when RETROCORE_ND100_OFTWATCH_ADDR is set (any parseable value arms it).
        // Set once by Nd100OftWatchInit() (a constructor helper), then never written again -
        // effectively read-only, but cannot carry the C# 'readonly' keyword because it is
        // assigned from a helper method rather than directly in the constructor body.
        private bool _oftWatch;

        // Inclusive physical-word window [_oftLo, _oftHi] that is actually recorded. Same
        // "assigned once from the init helper" story as _oftWatch above.
        private uint _oftLo;
        private uint _oftHi;

        // ------------------------------------------------------------------
        // Ring buffer. Fixed-size parallel arrays (no List, no LINQ, no foreach)
        // so a whole boot cannot blow memory - the oldest rows are overwritten.
        // The OFT file-type field is touched only a handful of times per connect,
        // so this capacity holds far more than one convert run needs.
        // ------------------------------------------------------------------
        private const int OftWatchCap = 8192;

        private readonly uint[] _oftHitAddr = new uint[OftWatchCap];   // physical word address hit
        private readonly ushort[] _oftHitVal = new ushort[OftWatchCap]; // value read or written
        private readonly bool[] _oftHitWrite = new bool[OftWatchCap];   // true=write, false=read
        private readonly ushort[] _oftHitPc = new ushort[OftWatchCap];  // guest ND-100 PC at the access
        private readonly byte[] _oftHitPil = new byte[OftWatchCap];     // program level of the access
        private readonly long[] _oftHitSeq = new long[OftWatchCap];     // monotonic sequence number

        private int _oftHead;     // index of the next slot to write
        private int _oftCount;    // number of live rows (saturates at OftWatchCap)
        private long _oftSeq;     // monotonic event counter (also survives ring wrap)

        /// <summary>
        /// Reads the two environment variables and arms the OFT watch. Called once from the
        /// CpuND100 constructor (see the call added in CpuND100.cs). Completely inert - and
        /// leaves <see cref="_oftWatch"/> false - when RETROCORE_ND100_OFTWATCH_ADDR is unset.
        /// </summary>
        private void Nd100OftWatchInit()
        {
            // NOTE: field initialisers above already default everything to the disarmed state,
            // so an early return here leaves the probe completely inert.
            string? addrText = Environment.GetEnvironmentVariable("RETROCORE_ND100_OFTWATCH_ADDR");
            if (string.IsNullOrEmpty(addrText)) return;

            // Parse the base address. Bad input disarms the watch rather than throwing, so a
            // typo in the env var can never break an emulation run.
            if (!Nd100OftWatchParse(addrText, out uint addr)) return;

            uint span = 1u;
            string? spanText = Environment.GetEnvironmentVariable("RETROCORE_ND100_OFTWATCH_SPAN");
            if (!string.IsNullOrEmpty(spanText))
            {
                if (Nd100OftWatchParse(spanText, out uint s) && s > 0u) span = s;
            }

            _oftLo = addr;
            _oftHi = addr + span - 1u; // inclusive high bound; range is [addr, addr+span)
            _oftWatch = true;
        }

        /// <summary>
        /// Parses an ND-style number: leading "0x" =&gt; hex, leading '0' =&gt; OCTAL (ND
        /// convention), otherwise decimal. Returns false on any bad input (caller disarms).
        /// </summary>
        private static bool Nd100OftWatchParse(string text, out uint value)
        {
            value = 0u;
            if (text == null) return false;
            text = text.Trim();
            if (text.Length == 0) return false;

            try
            {
                if (text.Length > 2 && (text[0] == '0') && (text[1] == 'x' || text[1] == 'X'))
                {
                    value = Convert.ToUInt32(text.Substring(2), 16);
                    return true;
                }
                if (text.Length > 1 && text[0] == '0')
                {
                    value = Convert.ToUInt32(text, 8); // octal
                    return true;
                }
                value = Convert.ToUInt32(text, 10);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Records one physical read/write that lands in the watched OFT window. Called from the
        /// hot physical read/write paths, guarded by a single <c>if (_oftWatch)</c> at the call
        /// site so it costs one bool test when disarmed. Also returns early when the access is
        /// outside the window (the common case even when armed), so the ring only holds real hits.
        /// </summary>
        /// <param name="write">True for a write, false for a read.</param>
        /// <param name="physicalAddress">The 24-bit physical WORD address accessed.</param>
        /// <param name="value">The value written, or the value just read.</param>
        internal void Nd100OftWatchNote(bool write, uint physicalAddress, ushort value)
        {
            // Defensive second check so the method is safe to call directly, and window filter.
            if (!_oftWatch) return;
            if (physicalAddress < _oftLo || physicalAddress > _oftHi) return;

            int i = _oftHead;
            _oftSeq++;
            _oftHitAddr[i] = physicalAddress;
            _oftHitVal[i] = value;
            _oftHitWrite[i] = write;
            _oftHitPc[i] = (ushort)regs.PC;
            _oftHitPil[i] = (byte)regs.PIL;
            _oftHitSeq[i] = _oftSeq;

            // Advance the ring head; grow the live count until the ring is full.
            _oftHead = i + 1;
            if (_oftHead >= OftWatchCap) _oftHead = 0;
            if (_oftCount < OftWatchCap) _oftCount++;
        }

        /// <summary>
        /// Dumps the whole OFT-watch trail in chronological order (oldest live row first), or a
        /// "not armed / nothing seen" line. Each row shows the sequence number, R/W, the physical
        /// word address (octal), the value (octal AND hex, so the Indexed bit 0o10 / 0x08 is easy
        /// to spot), the guest PC and the program level. Read this from a test TearDown to see
        /// whether the Indexed bit is present after OpenFile and still present at FSCNT read-back.
        /// </summary>
        public string Nd100OftWatchReport()
        {
            if (!_oftWatch)
                return "OFTWATCH: not armed (set RETROCORE_ND100_OFTWATCH_ADDR to enable)";
            if (_oftCount == 0)
                return $"OFTWATCH: armed on [0o{Convert.ToString((long)_oftLo, 8)}..0o{Convert.ToString((long)_oftHi, 8)}] but no hits seen";

            var sb = new StringBuilder();
            sb.Append("OFTWATCH: ");
            sb.Append(_oftCount);
            sb.Append(" hits on words [0o");
            sb.Append(Convert.ToString((long)_oftLo, 8));
            sb.Append("..0o");
            sb.Append(Convert.ToString((long)_oftHi, 8));
            sb.Append("] (cap ");
            sb.Append(OftWatchCap);
            sb.Append(')');

            // Oldest live row is (_oftHead - _oftCount), wrapped into the ring. Walk forward from
            // there with an index loop (no LINQ/foreach), unwrapping as we go.
            int start = _oftHead - _oftCount;
            if (start < 0) start += OftWatchCap;
            for (int k = 0; k < _oftCount; k++)
            {
                int i = start + k;
                if (i >= OftWatchCap) i -= OftWatchCap;

                sb.Append('\n');
                sb.Append(_oftHitSeq[i]);
                sb.Append(' ');
                sb.Append(_oftHitWrite[i] ? "W" : "R");
                sb.Append(" a=0o");
                sb.Append(Convert.ToString((long)_oftHitAddr[i], 8));
                sb.Append(" v=0o");
                sb.Append(Convert.ToString(_oftHitVal[i], 8));
                sb.Append(" (0x");
                sb.Append(_oftHitVal[i].ToString("X4"));
                sb.Append(") indexed=");
                // Indexed bit is 0o10 / 0x08 in the OFT file-type word.
                sb.Append((_oftHitVal[i] & 0x08) != 0 ? "1" : "0");
                sb.Append(" pc=0o");
                sb.Append(Convert.ToString(_oftHitPc[i], 8));
                sb.Append(" pil=");
                sb.Append(_oftHitPil[i]);
            }
            return sb.ToString();
        }
    }
}
