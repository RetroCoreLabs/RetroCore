//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// What the MICROCODE owes a given MON number, as opposed to what SINTRAN owes it.
    ///
    /// THE DEFAULT AND THE GOAL IS <see cref="Forwarded"/>. Almost every MON call is an
    /// ordinary stop that real SINTRAN on the ND-100 answers over the mailbox, and nothing
    /// in this engine may synthesise an answer for one — that is the whole project bar
    /// ("WHO ANSWERED THE MON CALLS?"). The handful of non-Forwarded values below are NOT
    /// answers; they are extra work the real microcode does BEFORE it stops, which SINTRAN
    /// then depends on having been done.
    /// </summary>
    public enum Nd500MonMicrocodeRole
    {
        /// <summary>
        /// No microcode obligation at all. Stop, hand the message to the ND-100, let real
        /// SINTRAN answer. This is correct for the overwhelming majority of MON numbers and
        /// is what happens when nothing else in this table matches.
        /// </summary>
        Forwarded = 0,

        /// <summary>
        /// The microcode copies the user's buffer INTO the message before stopping, and the
        /// operand layout for this MON has been MEASURED on a live run — not inferred.
        /// Only 504B is in this state.
        /// </summary>
        InlineCopyMeasured = 1,

        /// <summary>
        /// Same inline-copy obligation, but the operand layout is INFERRED from a shared NPL
        /// routine rather than measured. Implemented, and every occurrence is logged as
        /// [INFERRED] so the first real program to exercise it either confirms the layout or
        /// shows us it is wrong. Do not promote to Measured without a live datapoint.
        /// </summary>
        InlineCopyInferred = 2,

        /// <summary>
        /// Same inline-copy obligation, and the operand layout is VERIFIED BY READING THE
        /// MICROCODE rather than by a live datapoint. Stronger than Inferred and independent of
        /// Measured: it does not need a program to exercise it, because the control store shows
        /// the layout cannot differ per MON number.
        ///
        /// The proof is structural, not a resemblance (CONT-STORE-10611):
        ///   * The screen at 010511 / 010657 / 010660 / 010661 decides only WHETHER to enter the
        ///     copy routine at 010662. It passes nothing else along.
        ///   * Inside the routine the MON number is DEAD. It lives in AL#35, and 010705 and
        ///     010713 both overwrite AL#35 (:= AL#20) before 010714, which is on the only path to
        ///     the rest of the routine. Nothing reads it again.
        ///   * So one routine, one layout, for all three numbers. There is no per-MON arm to
        ///     guess at.
        /// </summary>
        InlineCopyMicrocodeVerified = 5,

        /// <summary>
        /// Looks like it belongs to the inline-copy family and DOES NOT. 513B shares the
        /// ND-100 handler body with 512B (both reach 142053) and is the family's heaviest
        /// user, but sharing a SINTRAN handler is not sharing a microcode obligation. The
        /// 5MPM reference says so in as many words: "An emulator that treats 512B and 513B
        /// alike will be wrong on the ND-5000 side."
        ///
        /// Kept as its own value rather than folded into Forwarded so that the day someone
        /// "fixes" 513B by adding it to the inline set, this comment is what they hit first.
        /// The behaviour IS Forwarded — only the label differs.
        /// </summary>
        ExcludedByCarve = 3,

        /// <summary>
        /// A MON that some source claims has a microcode-local assist, but which was measured
        /// to have ZERO users across all ten ND-500 vendor programs. We do NOT implement it —
        /// implementing an assist no program asks for is how you get code that fails by
        /// working. Every occurrence is logged loudly, because ONE occurrence turns a claim
        /// with no users into a claim with a datapoint, and that is the only thing that could
        /// justify writing the code.
        /// </summary>
        AssistClaimedUnused = 4,
    }

    /// <summary>
    /// The MON-number → microcode-obligation table, and the counters that let a run say which
    /// assumptions it actually exercised.
    ///
    /// WHY THIS EXISTS AS A TABLE RATHER THAN AN `if` IN THE SERVICER: the inline-copy set and
    /// the "claimed but unused" list are CARVED FACTS with citations, and they were each got
    /// wrong at least once by reasoning about MON numbers instead of reading the microcode.
    /// Keeping them in one place with the citation attached means the next person to doubt one
    /// reads the evidence instead of re-deriving it.
    ///
    /// SOURCE OF RECORD (ND500 store, CONT-STORE-10611, 8192 words x 18 bytes):
    ///   E:\Dev\Ronny\ND5000UC\docs\ND500-STORE-MON-SCREENING-CARVE-2026-08-25.md
    /// The screening chain is 010511 / 010657 / 010660 / 010661 F,POPRET. It is
    /// SINGLE-ENTRY (exactly one word, 010507, reaches 010511; 010660 and 010661 have zero
    /// inbound jumps) and it ENDS at the POPRET, so there is structurally no fourth compare.
    /// That is what "the set is CLOSED at {504B, 511B, 512B}" means - not "we found three",
    /// but "a fourth cannot exist in this store".
    ///
    /// SECOND, INDEPENDENT PROOF (census, 2026-08-26). The structural argument above is about
    /// ONE chain; it cannot rule out a compare somewhere else in the store. So every word of
    /// all 8192 was scanned for an immediate in the MON range 0o400-0o777 taking part in a
    /// compare. The whole result:
    ///     000643  ALU,ADIR A,XD,SARG D,TE      0o400   &lt;- a plain LOAD into TE, not a compare
    ///     010511  ALU,XOR A,XD,SARG B,AL#35    0o504   &lt;- the screen
    ///     010657  ALU,XOR A,XD,SARG B,AL#35    0o511   &lt;- the screen
    ///     010660  ALU,XOR A,XD,SARG B,AL#35    0o512   &lt;- the screen
    ///     011212  ALU,ADIR A,XD,SARG D,AL#20   0o400   &lt;- a plain LOAD into AL#20, not a compare
    /// And ALU,XOR-against-an-immediate occurs 19 times in the entire store; only those three
    /// use AL#35, which is where 010505 puts the MON number (AL#35 := AM#31 as a halfword - the
    /// low halfword of the segment-31 trampoline target, exactly as the mailbox spec says).
    ///
    /// So: two instruments, one structural and one exhaustive, agreeing. The microcode
    /// special-cases THREE MON numbers and nothing else. Everything else stops and goes to real
    /// SINTRAN on the ND-100 untouched - which is the point of the project, not a gap in it.
    /// </summary>
    public static class Nd500MonRoles
    {
        // MON numbers as the trampoline carries them: the low halfword of the segment-31
        // target 0xF80000nn, in HEX. The octal name is in the comment because every document
        // and every console message calls them by octal, and mixing the two radices is how
        // 0o600 and 0x600 got confused before.
        private const ushort Mon201B_TrapEnable = 0x081;
        private const ushort Mon270B = 0x0B8;
        private const ushort Mon271B = 0x0B9;
        private const ushort Mon333B = 0x0DB;
        private const ushort Mon335B = 0x0DD;
        private const ushort Mon500B = 0x140;
        private const ushort Mon501B = 0x141;
        private const ushort Mon502B = 0x142;
        private const ushort Mon504B_NOUTS = 0x144;
        private const ushort Mon511B_DVIO = 0x149;
        private const ushort Mon512B_A5XMSG = 0x14A;
        private const ushort Mon513B = 0x14B;
        private const ushort Mon600B = 0x180;

        /// <summary>
        /// Largest MON number the counters cover. 600B = 0x180 is the highest number in any
        /// table here; the array is rounded up so an out-of-range number is a bounds check
        /// rather than a resize.
        /// </summary>
        public const int MonNumberSpan = 0x200;

        /// <summary>
        /// Classify one MON number. Pure lookup, no state — safe to call on every stop.
        /// </summary>
        /// <param name="monNumber">MON number in hex, as taken from the trampoline target.</param>
        /// <param name="generation">
        /// Which control store is loaded. The ND500 carve is the measured one; the
        /// ND-5000/B30 claims about 501B/502B/600B come from a RENDERED pseudocode decode and
        /// have never been measured, so they get the same treatment: not implemented, loudly
        /// reported if they ever occur.
        /// </param>
        public static Nd500MonMicrocodeRole Classify(ushort monNumber, Nd500Generation generation)
        {
            switch (monNumber)
            {
                // ---- the inline-copy set: the microcode's ENTIRE MON obligation ----
                // For these the microcode copies the user's buffer into the message BEFORE
                // stopping, so the ND-100 never needs a second fetch to see the text.
                case Mon504B_NOUTS:
                    // MEASURED live: arg1 = byte count, arg2's ADDRESS = the buffer, e.g.
                    //   MON 504B argc=3 | [0] @0xC8=1 | [1] @0xCC=0x13 | [2] @0x1000103A="CPU "
                    return Nd500MonMicrocodeRole.InlineCopyMeasured;

                case Mon511B_DVIO:
                    // MP-P2-N500.NPL:140627 is `SUBR DVIO,NOUTSTR` with BOTH LABELS ON ONE
                    // ADDRESS, so the outbound copy, the byte count and the 4000B ceiling are
                    // identical to 504B's. INFERRED from that sharing, not measured.
                    // NOTE 141016: DVIO is BIDIRECTIONAL and reads bytes back afterwards via
                    // the DVINST path. Only the OUTBOUND leg is done; whether the return leg
                    // needs anything from us is UNVERIFIED - that part is unchanged.
                    //
                    // 2026-08-26: the OUTBOUND layout is no longer inferred. Reading the copy
                    // routine (see InlineCopyMicrocodeVerified) shows the MON number is dead
                    // inside it, so 511B cannot have a layout of its own to get wrong.
                    return Nd500MonMicrocodeRole.InlineCopyMicrocodeVerified;

                case Mon512B_A5XMSG:
                    // In the carved set. Layout was "inferred like 511B's" until the copy
                    // routine was read out; it is now verified the same way, for the same
                    // structural reason.
                    return Nd500MonMicrocodeRole.InlineCopyMicrocodeVerified;

                // ---- the one that looks like it belongs and does not ----
                case Mon513B:
                    return Nd500MonMicrocodeRole.ExcludedByCarve;

                // ---- assist families with a claim and no users ----
                // Measured across all ten ND-500 vendor programs: ZERO call sites for any of
                // these. On the ND500 store the screening chain cannot reach them at all
                // (it ends at POPRET after the third compare). On the ND-5000/B30 the
                // pseudocode claims 501B/502B/600B have microcode-local assists — a [D] claim
                // off a rendered decode, never measured, and nothing in the program corpus
                // exercises it either way.
                case Mon500B:
                case Mon501B:
                case Mon502B:
                case Mon600B:
                case Mon270B:
                case Mon271B:
                case Mon333B:
                case Mon335B:
                case Mon201B_TrapEnable:
                    return Nd500MonMicrocodeRole.AssistClaimedUnused;

                default:
                    // Everything else: stop, forward, let real SINTRAN answer. This is the
                    // path the project is FOR.
                    return Nd500MonMicrocodeRole.Forwarded;
            }
        }

        /// <summary>
        /// Does this role mean "the microcode copies the user's buffer into the message before
        /// stopping"? Ask HERE, never by listing enum values at the call site.
        ///
        /// WHY THIS HELPER EXISTS: the call site used to spell the test out as
        /// `role == InlineCopyMeasured || role == InlineCopyInferred`. When 511B and 512B were
        /// promoted from Inferred to MicrocodeVerified the classification got better and the
        /// BEHAVIOUR SILENTLY STOPPED - those two calls kept being answered, just without their
        /// buffer, which is the failure shape that looks like success. A predicate that lives
        /// next to the enum cannot drift away from it: add a role, decide here, and every call
        /// site follows.
        /// </summary>
        public static bool RequiresInlineCopy(Nd500MonMicrocodeRole role)
            => role == Nd500MonMicrocodeRole.InlineCopyMeasured
            || role == Nd500MonMicrocodeRole.InlineCopyInferred
            || role == Nd500MonMicrocodeRole.InlineCopyMicrocodeVerified;

        /// <summary>
        /// One-line human reason for a role, used in the first-sighting log so a run's output
        /// carries the evidence rather than just a label.
        /// </summary>
        public static string Describe(ushort monNumber, Nd500MonMicrocodeRole role)
        {
            switch (role)
            {
                case Nd500MonMicrocodeRole.InlineCopyMeasured:
                    return "[MEASURED] microcode inline-copies the user buffer before stopping; layout confirmed live";
                case Nd500MonMicrocodeRole.InlineCopyInferred:
                    return monNumber == Mon511B_DVIO
                        ? "[INFERRED] outbound leg only, layout taken from `SUBR DVIO,NOUTSTR` sharing 504B's address - RETURN LEG UNVERIFIED"
                        : "[INFERRED] inline-copy layout inferred from the shared NPL routine, not measured";
                case Nd500MonMicrocodeRole.InlineCopyMicrocodeVerified:
                    return monNumber == Mon511B_DVIO
                        ? "[V-MICROCODE] outbound copy shares the ONE routine at 010662 (MON number dead after the screen) - RETURN LEG STILL UNVERIFIED"
                        : "[V-MICROCODE] inline-copy layout read out of the copy routine at 010662; the MON number is dead inside it, so no per-MON layout exists";
                case Nd500MonMicrocodeRole.ExcludedByCarve:
                    return "shares SINTRAN's 512B handler but NOT the microcode obligation - forwarded on purpose, do not add to the inline set";
                case Nd500MonMicrocodeRole.AssistClaimedUnused:
                    return "an assist is CLAIMED for this MON but it had ZERO users in all ten vendor programs - forwarding, and this sighting is the first evidence it is reachable at all";
                default:
                    return "no microcode obligation - forwarded to real SINTRAN";
            }
        }
    }

    /// <summary>
    /// Per-run tracker: counts MON stops by number and reports each number's microcode role the
    /// FIRST time it is seen.
    ///
    /// The point is not the counts. It is that a run now SAYS which of our assumptions it
    /// exercised. Three things we currently believe are only believed:
    ///   - 511B/512B's inline layout is inferred, so a program that uses one is a test of it;
    ///   - 513B is deliberately excluded, so if a 513B-heavy program misbehaves we know where
    ///     to look without re-arguing the adjacency;
    ///   - the assist families have zero users, and a single sighting refutes that.
    /// Before this, all three were invisible in a log — the run just worked or did not.
    /// </summary>
    public sealed class Nd500MonRoleTracker
    {
        // Fixed-size counters, no allocation per stop and no dictionary lookup on a path that
        // runs on every monitor call. 512 ushorts = 1 KB, allocated once.
        private readonly ushort[] _counts = new ushort[Nd500MonRoles.MonNumberSpan];
        private readonly bool[] _reported = new bool[Nd500MonRoles.MonNumberSpan];

        /// <summary>Total MON stops observed, including numbers outside the counter range.</summary>
        public uint TotalStops { get; private set; }

        /// <summary>
        /// MON stops whose number fell outside <see cref="Nd500MonRoles.MonNumberSpan"/>. Not an
        /// error — just uncounted — but a non-zero value means the span needs widening before
        /// anyone reads the histogram as complete.
        /// </summary>
        public uint OutOfRangeStops { get; private set; }

        /// <summary>How many times a given MON number has been seen this run.</summary>
        public ushort CountOf(ushort monNumber)
            => monNumber < Nd500MonRoles.MonNumberSpan ? _counts[monNumber] : (ushort)0;

        /// <summary>
        /// Record one MON stop and, on the first sighting of that number, log what the microcode
        /// owes it. Called before the inline-copy work so the log line orders correctly with
        /// whatever that work then reports.
        /// </summary>
        /// <returns>The role, so the caller can drive behaviour off the same single source.</returns>
        public Nd500MonMicrocodeRole Observe(ushort monNumber, Nd500Generation generation, IServicerHost host)
        {
            TotalStops++;

            Nd500MonMicrocodeRole role = Nd500MonRoles.Classify(monNumber, generation);

            if (monNumber >= Nd500MonRoles.MonNumberSpan)
            {
                OutOfRangeStops++;
                return role;
            }

            if (_counts[monNumber] < ushort.MaxValue)
                _counts[monNumber]++;

            // First sighting only. A program that makes 132,042 identical calls must not put
            // 132,042 identical lines in the log — that is exactly how the DMEMRD stall buried
            // its own evidence in a 12 MB monlog.
            if (!_reported[monNumber] && host != null)
            {
                _reported[monNumber] = true;

                // Forwarded is the normal case and the common case; logging every ordinary MON
                // number once is cheap and makes the interesting lines findable by contrast.
                host.ServicerLog(
                    "MON-ROLE " + System.Convert.ToString(monNumber, 8) + "B"
                    + " (0x" + monNumber.ToString("X3") + ")"
                    + " gen=" + generation
                    + " role=" + role
                    + " : " + Nd500MonRoles.Describe(monNumber, role));
            }

            return role;
        }

        /// <summary>
        /// One-line summary for the end of a run: which MON numbers were seen, and which of the
        /// non-Forwarded assumptions were actually exercised. Allocates — call it once, not per
        /// stop.
        /// </summary>
        public string Summarise(Nd500Generation generation)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("MON-ROLE SUMMARY: ").Append(TotalStops).Append(" stops");
            if (OutOfRangeStops != 0)
                sb.Append(" (").Append(OutOfRangeStops).Append(" outside the counted span)");

            int distinct = 0;
            int verifiedUses = 0;
            int inferredUses = 0;
            int excludedUses = 0;
            int assistUses = 0;
            for (int i = 0; i < _counts.Length; i++)
            {
                if (_counts[i] == 0) continue;
                distinct++;
                switch (Nd500MonRoles.Classify((ushort)i, generation))
                {
                    case Nd500MonMicrocodeRole.InlineCopyMicrocodeVerified: verifiedUses += _counts[i]; break;
                    case Nd500MonMicrocodeRole.InlineCopyInferred: inferredUses += _counts[i]; break;
                    case Nd500MonMicrocodeRole.ExcludedByCarve: excludedUses += _counts[i]; break;
                    case Nd500MonMicrocodeRole.AssistClaimedUnused: assistUses += _counts[i]; break;
                }
            }

            sb.Append(", ").Append(distinct).Append(" distinct MONs");
            sb.Append("; microcode-verified inline-copy calls=").Append(verifiedUses);
            sb.Append("; inferred-layout calls=").Append(inferredUses);
            sb.Append("; 513B (excluded-by-carve) calls=").Append(excludedUses);
            sb.Append("; claimed-unused-assist calls=").Append(assistUses);
            if (assistUses != 0)
                sb.Append("  <== A 'ZERO USERS' CLAIM JUST GOT A USER. Go read which one above.");
            return sb.ToString();
        }
    }
}
