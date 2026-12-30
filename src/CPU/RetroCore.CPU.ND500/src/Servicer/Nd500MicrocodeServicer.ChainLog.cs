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
        /// <summary>What the walk along the message chain met: each message visited, and every state it was seen in.</summary>
        private sealed class ChainLog
        {
            /// <summary>
            /// Every node the mailbox chain walk VISITS, whether or not it was served.
            /// </summary>
            /// <remarks>
            /// <para><b>The question it exists to answer</b></para>
            /// On the octobus lane <c>recover-domain</c> prints "&gt; Loading Swapper" and never
            /// returns, while the servicer's own message log shows only two message slots all run and
            /// a separate queue walk reports a third node carrying <c>MICFU=0o23</c> (3START). Those
            /// two accounts cannot both be complete, and the difference matters: a node VISITED AND
            /// DECLINED is a servicer defect, a node NEVER IN THE CHAIN is a SINTRAN-side or linking
            /// defect, and they need opposite fixes.
            /// <para>
            /// Nothing recorded that difference. <see cref="ProcessMessage"/> returns false without a
            /// trace when <c>N5STA</c> is not <c>ToNd500</c> - its only account of the decision is
            /// behind <c>DEBUG_DETAIL</c>, a compile-time flag no ordinary run defines. So a skipped
            /// node and an absent node produced identical output, and three separate attempts to tell
            /// them apart from the existing dumps produced three different wrong answers.
            /// </para>
            /// <para><b>A RING, and always on</b></para>
            /// Same reasoning as <see cref="MessageLog"/>: the interesting event is LATE, so a
            /// first-N cap fills with the healthy bring-up and records nothing of the stall. Kept
            /// unconditional rather than behind a switch because the whole point is that the failure
            /// leaves no trace by default - a diagnostic you have to enable in advance cannot catch
            /// the run you did not know would fail.
            /// </remarks>
            public readonly System.Collections.Generic.List<string> ChainVisitLog =
                new System.Collections.Generic.List<string>();

            /// <summary>Cap on <see cref="ChainVisitLog"/>, kept as a RING.</summary>
            private const int ChainVisitLogMax = 400;

            /// <summary>Nodes visited by the chain walk, in total, across the whole run.</summary>
            private int _chainNodesVisited;

            /// <summary>Nodes the walk visited that <see cref="ProcessMessage"/> did NOT serve.</summary>
            private int _chainNodesDeclined;

            /// <summary>
            /// Nodes ACCEPTED and left WAITING(2) for the started process's next stop to answer.
            /// </summary>
            /// <remarks>
            /// Counted separately from a refusal because the two look identical from
            /// <see cref="ProcessMessage"/>'s return value and mean opposite things. A run where this
            /// is non-zero and never falls back to zero has a process that was started and never
            /// stopped - which is a CPU-side stall, not a servicer one.
            /// </remarks>
            private int _chainNodesTakenPendingStop;

            /// <summary>
            /// Records one visited chain node.
            /// </summary>
            /// <param name="hop">Zero-based position in this walk.</param>
            /// <param name="msgBase">Byte address of the node.</param>
            /// <param name="sta">N5STA as READ BEFORE the node was served.</param>
            /// <param name="micfu">MICFU as read before the node was served.</param>
            /// <param name="link">The node's link word.</param>
            /// <param name="served">Whether <see cref="ProcessMessage"/> accepted it.</param>
            /// <param name="afterSta">N5STA as read after the node was served.</param>
            public void NoteChainVisit(
                int hop, uint msgBase, ushort sta, ushort micfu, uint link, bool served, ushort afterSta)
            {
                _chainNodesVisited++;
                if (!served)
                    _chainNodesDeclined++;

                NoteChainNodeState(msgBase, sta, micfu);

                // `served` IS NOT ENOUGH, AND THE FIRST VERSION OF THIS LOG GOT IT WRONG.
                //
                // ProcessMessage returns FALSE for two OPPOSITE outcomes. One is a refusal. The other
                // is the 3START answer-at-stop model: when a ProcessHost takes the start, the servicer
                // deliberately leaves the message WAITING(2) and returns false meaning "nothing
                // ANSWERED yet" - the process's next stop answers it (see the StartProcess arm, "Return
                // FALSE = nothing ANSWERED"). Labelling that a refusal points the reader at the
                // servicer when the truth is that the CPU was started and never stopped.
                //
                // The machine's own state separates them, so ask it rather than guessing: read N5STA
                // again AFTER the call. A taken start has moved it to WAITING(2); a refusal leaves it
                // at ToNd500(1), untouched.
                string why;
                if (served)
                {
                    why = "SERVED";
                }
                else if ((N5MessageStatus)(sta & 0x1FFF) != N5MessageStatus.ToNd500)
                {
                    why = "SKIPPED - N5STA is not ToNd500(1), so this node is not addressed to us";
                }
                else if ((N5MessageStatus)(afterSta & 0x1FFF) == N5MessageStatus.Waiting)
                {
                    _chainNodesTakenPendingStop++;
                    why = "TAKEN - accepted and left WAITING(2) on purpose; it is answered by the "
                        + "process's next STOP, so if it never leaves WAITING the CPU never stopped";
                }
                else
                {
                    why = $"REFUSED - it WAS ours and the servicer did not take it (N5STA still {afterSta:X4})";
                }

                ChainVisitLog.Add(
                    $"hop {hop} @0x{msgBase:X8} N5STA={sta:X4} MICFU={micfu:X4} link=0x{link:X8} {why}");
                if (ChainVisitLog.Count > ChainVisitLogMax)
                    ChainVisitLog.RemoveAt(0);
            }

            /// <summary>
            /// One-line census of the chain walk, plus the visit ring.
            /// </summary>
            /// <returns>A multi-line report for a harness transcript.</returns>
            /// <remarks>
            /// The counts come FIRST and are a pair on purpose: a single "nodes visited" number can
            /// only be believed, never checked. Visited-against-declined can be read against the
            /// servicer's own message count, and the three have to agree.
            /// </remarks>
            public string ChainWalkReport()
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append("chain nodes visited: ").Append(_chainNodesVisited)
                  .Append(", not-answered: ").Append(_chainNodesDeclined)
                  .Append(" (of which TAKEN-pending-stop: ").Append(_chainNodesTakenPendingStop)
                  .Append("), served: ").Append(_chainNodesVisited - _chainNodesDeclined);

                if (_chainNodesVisited == 0)
                {
                    sb.Append(" - THE WALK NEVER RAN. No mailbox chain was walked at all, so every ")
                      .Append("statement below about which nodes were skipped is vacuous. Look at the ")
                      .Append("doorbell/activation path, not at the servicer.");
                    return sb.ToString();
                }

                AppendChainNodeHistogram(sb);

                for (int i = 0; i < ChainVisitLog.Count; i++)
                    sb.Append("\n  ").Append(ChainVisitLog[i]);

                return sb.ToString();
            }

            // ── PER-NODE STATE HISTOGRAM ───────────────────────────────────────────
            // WHY THIS EXISTS, AND WHAT IT FIXES ABOUT THE RING ABOVE.
            //
            // The ring answers "what was the chain doing at the end". It cannot answer "did this node
            // EVER hold state X", because it keeps only the last ChainVisitLogMax entries - and that
            // is exactly the question the octobus swapper standoff turned on (2026-08-28): the node at
            // SWPINFO sits at SWPPING(6) carrying 3SWMESS, and whether it ever passed through ANSWER(3)
            // decides whether SINTRAN's MSWSTART tail completed once and stalled on a LATER attempt, or
            // never completed at all. The run that raised the question visited 609 nodes and the ring
            // held 400, so the first ~50 walks - the only place the transition could be - were gone.
            //
            // A bigger ring is the wrong fix: it makes the blind spot smaller without removing it, and
            // the answer would still be "none of the visits I happened to keep". A histogram is
            // UNCAPPED and answers "ever" exactly, in fixed space. Same reasoning as the DMEMRD ends
            // below, arriving at a different shape because the question is different: DMEMRD needs the
            // onset and the tail of a sequence, this needs set membership over the whole run.
            //
            // Fixed slots, linear scan, no allocation and no dictionary: the chain has four nodes.
            // If a run ever exceeds the slots the overflow is REPORTED rather than silently dropped,
            // because a histogram that quietly stopped counting is worse than no histogram.
            private const int ChainNodeSlots = 8;

            /// <summary>Distinct node addresses seen by the walk, in first-seen order.</summary>
            private readonly uint[] _chainNodeAddr = new uint[ChainNodeSlots];

            /// <summary>Per node, how often each low N5STA value (0-15) was observed.</summary>
            private readonly int[,] _chainNodeStaCounts = new int[ChainNodeSlots, 16];

            /// <summary>Per node, observations whose N5STA fell outside 0-15.</summary>
            private readonly int[] _chainNodeStaOther = new int[ChainNodeSlots];

            /// <summary>Per node, the MICFU seen on its most recent visit.</summary>
            private readonly ushort[] _chainNodeLastMicfu = new ushort[ChainNodeSlots];

            /// <summary>How many node slots are in use.</summary>
            private int _chainNodeCount;

            /// <summary>Set when the walk saw more distinct nodes than there are slots.</summary>
            private bool _chainNodeSlotsOverflowed;

            /// <summary>
            /// Record one observation of a chain node's status, uncapped.
            /// </summary>
            /// <param name="msgBase">Byte address of the node.</param>
            /// <param name="sta">N5STA as read before the node was served.</param>
            /// <param name="micfu">MICFU as read before the node was served.</param>
            private void NoteChainNodeState(uint msgBase, ushort sta, ushort micfu)
            {
                int slot = -1;
                for (int i = 0; i < _chainNodeCount; i++)
                {
                    if (_chainNodeAddr[i] == msgBase)
                    {
                        slot = i;
                        break;
                    }
                }

                if (slot < 0)
                {
                    if (_chainNodeCount >= ChainNodeSlots)
                    {
                        _chainNodeSlotsOverflowed = true;
                        return;
                    }
                    slot = _chainNodeCount++;
                    _chainNodeAddr[slot] = msgBase;
                }

                _chainNodeLastMicfu[slot] = micfu;

                int value = sta & 0x1FFF;
                if (value < 16)
                    _chainNodeStaCounts[slot, value]++;
                else
                    _chainNodeStaOther[slot]++;
            }

            /// <summary>
            /// Name one N5STA value across BOTH status spaces that share the field.
            /// </summary>
            /// <param name="value">The masked N5STA value.</param>
            /// <returns>A short name, or the number when nothing claims it.</returns>
            /// <remarks>
            /// 0-4 are the ND-500 statuses the microcode understands. 5, 6, 7 and 0o15 are SINTRAN's
            /// OWN swapper states, written and read only on the ND-100 side - carved from
            /// MP-P2-N500.NPL, where SWPPING has three writers (133645, 134107, 145022, all into a
            /// process message) and PSWWAIT exactly one (135747 SWPD4, into SWMSG). Naming them here
            /// is what stops a reader seeing "N5STA=6" and hunting for a microcode arm that does not
            /// exist.
            /// </remarks>
            private static string ChainStatusName(int value)
            {
                switch (value)
                {
                    case 0: return "free";
                    case 1: return "ToNd500";
                    case 2: return "WAITING";
                    case 3: return "ANSWER";
                    case 4: return "ERRANSWER";
                    case 5: return "SWPWAIT(nd100)";
                    case 6: return "SWPPING(nd100)";
                    case 7: return "PSWWAIT(nd100)";
                    case 13: return "PSW1WAIT(nd100)";
                    default: return value.ToString();
                }
            }

            /// <summary>
            /// Render the per-node status histogram.
            /// </summary>
            /// <param name="sb">Destination.</param>
            private void AppendChainNodeHistogram(System.Text.StringBuilder sb)
            {
                sb.Append("\n  per-node N5STA histogram (UNCAPPED - this is what answers \"did it EVER\"):");
                for (int i = 0; i < _chainNodeCount; i++)
                {
                    sb.Append("\n    @0x").Append(_chainNodeAddr[i].ToString("X8"))
                      .Append(" lastMICFU=0o")
                      .Append(System.Convert.ToString(_chainNodeLastMicfu[i], 8))
                      .Append(" :");

                    int distinct = 0;
                    for (int v = 0; v < 16; v++)
                    {
                        int c = _chainNodeStaCounts[i, v];
                        if (c == 0)
                            continue;
                        distinct++;
                        sb.Append(' ').Append(ChainStatusName(v)).Append('=').Append(c);
                    }
                    if (_chainNodeStaOther[i] != 0)
                        sb.Append(" other=").Append(_chainNodeStaOther[i]);

                    // A node observed in exactly ONE state for the whole run never moved. That is the
                    // single most useful thing this histogram says, so it says it in words rather than
                    // leaving the reader to notice a list of length one.
                    if (distinct == 1 && _chainNodeStaOther[i] == 0)
                        sb.Append("   <- NEVER CHANGED for the whole run");
                }

                if (_chainNodeSlotsOverflowed)
                {
                    sb.Append("\n    WARNING: more than ").Append(ChainNodeSlots)
                      .Append(" distinct nodes were walked, so some are MISSING from this histogram. ")
                      .Append("Raise ChainNodeSlots - do not read the list above as complete.");
                }
            }
        }
    }
}
