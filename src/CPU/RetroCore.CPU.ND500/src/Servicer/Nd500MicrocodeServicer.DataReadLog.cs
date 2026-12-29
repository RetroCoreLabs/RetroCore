//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>The "read data memory" messages of a run: how many, and the first and last of them.</summary>
        private sealed class DataReadLog
        {
            // ── DMEMRD ENDS ────────────────────────────────────────────────────────
            // Deliberately NOT a ring and NOT a first-N cap - both were wrong here before. A ring
            // holds the tail and cannot show the onset; a first-N cap fills during boot and never
            // reaches the failure. Keeping the first three AND the last three costs six slots and
            // answers both ends, and the COUNT says how much was skipped between them so the gap is
            // never mistaken for "that is all there was".
            private const int DmemrdEnds = 3;
            private readonly uint[] _dmemrdFirstSrc = new uint[DmemrdEnds];
            private readonly uint[] _dmemrdFirstDst = new uint[DmemrdEnds];
            private readonly ushort[] _dmemrdFirstLen = new ushort[DmemrdEnds];
            private readonly uint[] _dmemrdLastSrc = new uint[DmemrdEnds];
            private readonly uint[] _dmemrdLastDst = new uint[DmemrdEnds];
            private readonly ushort[] _dmemrdLastLen = new ushort[DmemrdEnds];
            private long _dmemrdCount;
            // Distinct source addresses seen, capped. If this stays at 1 across a six-figure count,
            // "stuck pointer" is settled without reading the ends at all.
            private uint _dmemrdFirstEverSrc;
            private bool _dmemrdAllSameSrc = true;

            /// <summary>Record one serviced ND500 DMEMRD. Six slots, no allocation, no growth.</summary>
            public void NoteDmemrd(uint src, uint dst, ushort len)
            {
                if (_dmemrdCount == 0) _dmemrdFirstEverSrc = src;
                else if (src != _dmemrdFirstEverSrc) _dmemrdAllSameSrc = false;

                if (_dmemrdCount < DmemrdEnds)
                {
                    int i = (int)_dmemrdCount;
                    _dmemrdFirstSrc[i] = src; _dmemrdFirstDst[i] = dst; _dmemrdFirstLen[i] = len;
                }
                // Rolling last-three: shift down, newest at the end.
                for (int i = 0; i < DmemrdEnds - 1; i++)
                {
                    _dmemrdLastSrc[i] = _dmemrdLastSrc[i + 1];
                    _dmemrdLastDst[i] = _dmemrdLastDst[i + 1];
                    _dmemrdLastLen[i] = _dmemrdLastLen[i + 1];
                }
                _dmemrdLastSrc[DmemrdEnds - 1] = src;
                _dmemrdLastDst[DmemrdEnds - 1] = dst;
                _dmemrdLastLen[DmemrdEnds - 1] = len;
                _dmemrdCount++;
            }

            /// <summary>
            /// Whole-run DMEMRD report: how many, whether the source ever moved, and both ends.
            /// </summary>
            public string DmemrdReport()
            {
                if (_dmemrdCount == 0)
                    return "DMEMRD (whole run): none serviced";

                var sb = new System.Text.StringBuilder(192);
                sb.Append("DMEMRD (whole run): ").Append(_dmemrdCount).Append(" serviced");
                sb.Append(_dmemrdAllSameSrc
                    ? "  *** SOURCE NEVER MOVED - one address for every request ***"
                    : "  source varies");
                int shown = (int)(_dmemrdCount < DmemrdEnds ? _dmemrdCount : DmemrdEnds);
                sb.Append(" | first:");
                for (int i = 0; i < shown; i++)
                    sb.Append($" src=0x{_dmemrdFirstSrc[i]:X8}->dst=0x{_dmemrdFirstDst[i]:X8}/{_dmemrdFirstLen[i]}");
                if (_dmemrdCount > DmemrdEnds * 2)
                    sb.Append(" | ...").Append(_dmemrdCount - DmemrdEnds * 2).Append(" not shown...");
                sb.Append(" | last:");
                int from = (int)(_dmemrdCount < DmemrdEnds ? DmemrdEnds - _dmemrdCount : 0);
                for (int i = from; i < DmemrdEnds; i++)
                    sb.Append($" src=0x{_dmemrdLastSrc[i]:X8}->dst=0x{_dmemrdLastDst[i]:X8}/{_dmemrdLastLen[i]}");
                return sb.ToString();
            }
        }
    }
}
