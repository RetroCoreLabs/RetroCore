//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Named sites that bail out of a macro-instruction because
    /// <see cref="CpuND500.InstructionAborted"/> was set by a mid-instruction memory fault.
    /// One entry per instruction that carries an abort guard, so a run can say WHICH guard fired
    /// and not merely that one did - the difference between "CHAIN caught a page fault" and
    /// "RETB caught one" is the difference between two completely different defects.
    /// </summary>
    public enum AbortGuardSite
    {
        Rett = 0,
        Retk,
        Retb,
        Retbk,
        Entm,
        Chain,
        Init,
        Entt,
        Ret,
        Count      // sentinel - array length, never a real site
    }

    public partial class CpuND500
    {
        /// <summary>
        /// WHOLE-RUN hit count per abort-guard site. Deliberately a plain array indexed by
        /// <see cref="AbortGuardSite"/> and NOT a ring buffer: every negative trusted during the
        /// 2026-08-25 session that came from a capped instrument turned out to be wrong (a 52-entry
        /// per-stage MICFU ring was read as a whole-run tally and "proved" an absence that was
        /// simply outside the window). A counter that cannot answer "did this ever happen" is worse
        /// than no counter, because it answers confidently.
        /// </summary>
        private readonly int[] _abortGuardHits = new int[(int)AbortGuardSite.Count];

        /// <summary>
        /// Record that an abort guard stopped an instruction before it committed state.
        ///
        /// COST IS ZERO ON THE NORMAL PATH. This is only ever called from inside a guard whose
        /// condition is already <c>InstructionAborted</c>, i.e. on a path where a non-ignorable
        /// trap has already been raised and the instruction is being abandoned. It is one array
        /// increment on an execution path that is by definition rare, so there is no switch gating
        /// the counting itself - only the reporting is on demand.
        /// </summary>
        public void CountAbortGuard(AbortGuardSite site)
        {
            int i = (int)site;
            if ((uint)i < (uint)_abortGuardHits.Length)
                _abortGuardHits[i]++;
        }

        /// <summary>
        /// Hits recorded for one site since the last <see cref="ResetAbortGuardCounts"/>.
        /// </summary>
        public int AbortGuardHits(AbortGuardSite site)
        {
            int i = (int)site;
            return (uint)i < (uint)_abortGuardHits.Length ? _abortGuardHits[i] : 0;
        }

        /// <summary>
        /// Total across every site. ZERO IS THE LOAD-BEARING RESULT, and it is worth being precise
        /// about what it proves. An abort guard is a CONDITIONAL EARLY RETURN: it can only change
        /// behaviour on a path where <see cref="InstructionAborted"/> is already true at that point.
        /// So a whole-run total of zero is not "the guards probably did not matter" - it is proof
        /// that the guarded instructions behaved identically with and without them for that run,
        /// which makes any behaviour change in the same run attributable to something else.
        /// That is what makes this cheaper than bisecting two sessions' changes apart.
        /// </summary>
        public int AbortGuardTotal
        {
            get
            {
                int total = 0;
                for (int i = 0; i < _abortGuardHits.Length; i++)
                    total += _abortGuardHits[i];
                return total;
            }
        }

        /// <summary>
        /// Clear every count. Call at the start of a measured run so the numbers describe that run.
        /// </summary>
        public void ResetAbortGuardCounts()
        {
            Array.Clear(_abortGuardHits, 0, _abortGuardHits.Length);
        }

        /// <summary>
        /// One-line whole-run report, shaped like the MICFU tally so the two read the same way in a
        /// log: sites with a non-zero count, in enum order, then the total.
        ///
        /// Reading it:
        ///   "ABORT GUARDS (whole run): none"  - no guarded instruction ever hit a mid-instruction
        ///       fault. The guards were inert for this run (see <see cref="AbortGuardTotal"/>).
        ///   "ABORT GUARDS (whole run): Chain:3 total:3" - a page fault landed inside CHAIN's link
        ///       walk three times. Without the guard each of those would have been reported as an
        ///       ILLEGAL OPERAND VALUE trap instead, because a faulted read returns 0 and 0 is
        ///       CHAIN's documented end-of-chain sentinel (ND-500 Reference Manual 15.7).
        /// </summary>
        public string AbortGuardReport()
        {
            var sb = new StringBuilder(96);
            sb.Append("ABORT GUARDS (whole run): ");

            int total = 0;
            for (int i = 0; i < _abortGuardHits.Length; i++)
            {
                int n = _abortGuardHits[i];
                if (n == 0) continue;
                total += n;
                sb.Append((AbortGuardSite)i).Append(':').Append(n).Append(' ');
            }

            if (total == 0)
                sb.Append("none");
            else
                sb.Append("total:").Append(total);

            return sb.ToString();
        }
    }
}
