//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using RetroCore.Chips.Amd;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.ND500.Configuration;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.MC68K;
using RetroCore.Chips.Motorola.MFP.MC68901;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Buses.NDBus.EthernetII;

namespace RetroCore.Buses.NDBus
{
    public partial class NDEthernetMemory
    {
        /// <summary>
        /// High-signal, PRODUCTION-decoded tracer for the SINTRAN &lt;-&gt; ND-Ethernet-II
        /// controller mailbox traffic in shared DRAM, in BOTH directions.
        ///
        /// Why this exists: the previous logger emitted one Device line per watched byte
        /// access and labelled the cells with the TPE/bank-0 DIAGNOSTIC field names
        /// (0x400/0x440/0x880). During START-NETWORK-SERVER the firmware reposts
        /// monitor_code=2 and the ND-100 polls, so that produced a flood the debugger LLM
        /// could not read through. This tracer instead:
        ///   - watches ONLY the confirmed PRODUCTION ENCOS-server fields,
        ///   - edge-coalesces writes (identical reposts collapse to "(+N identical)"),
        ///   - counts reads silently and surfaces them in the grouped snapshot,
        ///   - on each doorbell dumps ONE decoded block = the complete "mail" that
        ///     just changed hands, in the correct direction.
        ///
        /// Field map sources (NDInsight):
        ///   Installation/Communication/Ethernet/x/stripped/protocode/FirmwareConstants.cs
        ///   Installation/Communication/Ethernet/x/stripped/protocode/Mailboxes.cs
        ///   + the 2026-07-07 Ghidra trace of the OPCOM handler @68K 0x1B00.
        /// The monitor postbox at 0x40A, request block 0x406/0x408 and started flag 0x4C0
        /// are CONFIRMED; the LANCE ring headers are confirmed bases with standard-Am7990
        /// header detail. The XMSG postbox ring (68K 0xEACC) has NO fixed DRAM base in the
        /// static image, so it is surfaced only as the SCIP-mirror doorbell tag, not a
        /// watched cell - flagged "(unconfirmed)".
        /// </summary>
        public sealed class EthMailboxTracer
        {
            private readonly Func<uint, byte> _readByte;   // raw DRAM byte read (low 68K offset, no re-logging)
            private readonly Action<string> _log;          // Device-level log sink

            // word address -> production field name
            private static readonly Dictionary<uint, string> _fields = BuildFields();

            // read-coalescing: watched word -> number of reads since the last grouped flush
            private readonly Dictionary<uint, int> _readCounts = new Dictionary<uint, int>();
            // write-coalescing: (word|side|lane) -> last byte value written, plus identical-repeat count
            private readonly Dictionary<uint, byte> _lastWrite = new Dictionary<uint, byte>();
            private readonly Dictionary<uint, int> _writeRepeat = new Dictionary<uint, int>();

            // card->host doorbell coalescing (firmware reposts monitor_code=2 while it waits)
            private uint _lastCardSig = 0xFFFFFFFF;
            private int _cardRepeat = 0;

            /// <summary>Master on/off. On by default; still gated by Device log level upstream.</summary>
            public bool Enabled { get; set; } = true;

            public EthMailboxTracer(Func<uint, byte> readByte, Action<string> log)
            {
                _readByte = readByte;
                _log = log;
            }

            private static Dictionary<uint, string> BuildFields()
            {
                var d = new Dictionary<uint, string>();
                // ---- OPCOM request block (ND-100 -> 68000). CONFIRMED (OPCOM handler @68K 0x1B00) ----
                d[0x0406] = "REQUEST";        // non-zero = valid; zero -> firmware returns D0=-5
                d[0x0408] = "SUBFUNCTION";    // 0 = start-network-server
                // ---- Monitor postbox (68000 -> ND-100). CONFIRMED (post_and_signal_nd100_scip 0x1A48) ----
                d[0x040A] = "MON_COUNTER";    // bumped on each post
                d[0x040C] = "MON_CODE";       // 2=sync/wait, 3=ready, 4=warm-boot
                d[0x040E] = "MON_PARAM";
                d[0x0410] = "MON_COUNTER2";   // second counter, bumped on each post
                d[0x0412] = "MON_REQFLAG";    // set to 1 by nd_monitor_set_flag
                // ---- Started flag (68000 -> ND-100). CONFIRMED ----
                d[0x04C0] = "STARTED_FLAG";   // firmware sets 1 when the server is up
                // ---- Trap / warm-boot (68000 -> ND-100). CONFIRMED ----
                d[0x0454] = "REGDUMP_FRAME";      // CPU register frame saved on every trap
                d[0x04BA] = "WARMBOOT_MAGIC";     // 0x55555555 after a caught trap
                d[0x04BE] = "WARMBOOT_RESTARTS";  // warm-boot restart counter
                // ---- LANCE rings. Confirmed bases; header field detail is standard Am7990 ----
                d[0x18000] = "LANCE_RX_FREE";
                d[0x18002] = "LANCE_RX_PROD";
                d[0x18004] = "LANCE_RX_CONS";
                d[0x18408] = "LANCE_TX_COUNT";
                d[0x1840A] = "LANCE_TX_PROD";
                // ---- MAC address written by the host at bring-up (ND-100 -> card). CONFIRMED source ----
                d[0x1885E] = "MAC_ADDR";
                return d;
            }

            /// <summary>Big-endian 16-bit DRAM word read (68000 host byte order).</summary>
            private ushort W(uint word) => (ushort)((_readByte(word) << 8) | _readByte(word + 1));

            private static string MonCodeName(ushort code)
            {
                switch (code & 0xFF)
                {
                    case 2: return "sync/wait";
                    case 3: return "READY";
                    case 4: return "warm-boot";
                    default: return "?";
                }
            }

            /// <summary>
            /// Record one watched DRAM byte access. Writes are edge-coalesced and logged;
            /// reads are counted silently and reported in the next grouped doorbell dump.
            /// </summary>
            public void Record(uint off, byte value, bool isWrite, bool fromNd100)
            {
                if (!Enabled) return;
                uint word = off & 0xFFFFFFFE;
                if (!_fields.TryGetValue(word, out string name)) return;

                if (!isWrite)
                {
                    // Poll/consume read - collapse into a count, surfaced by the grouped dump.
                    _readCounts[word] = (_readCounts.TryGetValue(word, out int rc) ? rc : 0) + 1;
                    return;
                }

                bool laneHi = (off & 1) == 0; // even address = high byte on big-endian 68000
                uint key = (word << 2) | (fromNd100 ? 2u : 0u) | (laneHi ? 1u : 0u);
                if (_lastWrite.TryGetValue(key, out byte prev) && prev == value)
                {
                    // Identical repost (e.g. firmware rewriting the same monitor field) - stay silent.
                    _writeRepeat[key] = (_writeRepeat.TryGetValue(key, out int c) ? c : 0) + 1;
                    return;
                }

                int rep = _writeRepeat.TryGetValue(key, out int rc2) ? rc2 : 0;
                string tail = rep > 0 ? $" (+{rep} identical)" : "";
                _lastWrite[key] = value;
                _writeRepeat[key] = 0;

                string arrow = fromNd100 ? "ND100->68K" : "68K->ND100";
                _log($"[MBX] {arrow} W {name}[{(laneHi ? "hi" : "lo")}] @0x{off:X4} = 0x{value:X2}{tail}");
            }

            /// <summary>
            /// 68000 -> ND-100 completion doorbell (SCIP -> INT12). Dumps the monitor postbox
            /// + started flag as ONE grouped, decoded record. Reposts with no state change are
            /// coalesced so the firmware's monitor_code=2 wait-loop does not flood.
            /// </summary>
            public void FlushCardToHost(byte scipValue)
            {
                if (!Enabled) return;

                ushort counter = W(0x040A);
                ushort counter2 = W(0x0410);
                ushort code = W(0x040C);
                ushort started = W(0x04C0);

                // Signature over the state that matters for "did anything actually change".
                uint sig = (uint)(counter + counter2 * 7 + code * 131 + started * 977);
                if (sig == _lastCardSig)
                {
                    _cardRepeat++;
                    return; // identical repost - silent (count carried until the next real change)
                }

                string rep = _cardRepeat > 0 ? $"  [+{_cardRepeat} identical reposts]" : "";
                _lastCardSig = sig;
                _cardRepeat = 0;

                // The XMSG postbox ring producer signals through the 0xEF0180 mirror as a
                // value-0 clr.w; the monitor postbox uses the direct 0xEF0080 with value 1.
                string chan = scipValue == 0 ? "XMSG-ring doorbell (unconfirmed base)" : "monitor postbox";
                _log($"[MBX] === MAIL  68K -> ND100  (SCIP INT12, {chan}){rep} ===");
                _log($"[MBX]     MON_COUNTER=0x{counter:X4} CODE=0x{code:X4} ({MonCodeName(code)}) PARAM=0x{W(0x040E):X4} COUNTER2=0x{counter2:X4} REQFLAG=0x{W(0x0412):X4}");
                _log($"[MBX]     STARTED_FLAG=0x{started:X4}  (host polled it {TakeReads(0x04C0)}x since last mail)");
                DumpReadSummary();
            }

            /// <summary>
            /// ND-100 -> 68000 command doorbell (control bit 2 = GPIP I6, or OPCOM level 6).
            /// Dumps the request block as ONE grouped, decoded record.
            /// </summary>
            public void FlushHostToCard(string cause)
            {
                if (!Enabled) return;
                ushort req = W(0x0406);
                _log($"[MBX] === MAIL  ND100 -> 68K  ({cause}) ===");
                _log($"[MBX]     REQUEST=0x{req:X4} SUBFUNCTION=0x{W(0x0408):X4}  ({(req != 0 ? "valid" : "ZERO -> firmware returns D0=-5")})");
                DumpReadSummary();
            }

            /// <summary>Take and reset the read-poll count for one field.</summary>
            private int TakeReads(uint word)
            {
                if (_readCounts.TryGetValue(word, out int c)) { _readCounts[word] = 0; return c; }
                return 0;
            }

            /// <summary>Report any other watched fields the peer polled since the last mail, then reset all.</summary>
            private void DumpReadSummary()
            {
                var e = _readCounts.GetEnumerator();
                while (e.MoveNext())
                {
                    var kv = e.Current;
                    if (kv.Value > 0 && _fields.TryGetValue(kv.Key, out string nm))
                        _log($"[MBX]     (peer polled {nm} {kv.Value}x since last mail)");
                }
                _readCounts.Clear();
            }
        }
    }
}
