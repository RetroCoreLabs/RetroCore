//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The list of messages to and from the control processor (ACCP), for finding faults.
    public partial class OctobusND5000Station
    {
        // ---- Bidirectional ACCP exchange trace (diagnostic) ----
        // The old FrameObserved capture logged ONLY ND-100 -> station frames; our
        // REPLIES (Messack/Messnak/VPARP echo/presence ACK) were never captured, so
        // we could not tell what byte the swapper's CS-load model check actually
        // reads. This ring records BOTH directions as decoded multibyte messages so
        // the harness can pin exactly which command carries the CPU type/model byte
        // that gates "Wrong microprogram" (EWRON) [J04 monitor carve 2026-07-19].
        private readonly List<string> _accpExchangeLog = new List<string>();
        private const int ACCP_EXCHANGE_LOG_CAP = 20000;

        /// <summary>Record one decoded ACCP multibyte exchange (either direction).</summary>
        /// <param name="outbound">true = station -> ND-100 (our reply); false = ND-100 -> station.</param>
        /// <param name="omd">The OMD the message is addressed to (reply-to OMD for outbound).</param>
        /// <param name="payload">The message body bytes (command + params, or reply status + params).</param>
        /// <param name="note">Short human label, e.g. the decoded command name.</param>
        private void RecordAccpExchange(bool outbound, int omd, byte[] payload, string note)
        {
            if (_accpExchangeLog.Count >= ACCP_EXCHANGE_LOG_CAP)
                return;
            // Build a compact hex dump WITHOUT LINQ/foreach allocation churn.
            var sb = new System.Text.StringBuilder(payload.Length * 3 + 32);
            sb.Append(outbound ? "OUT " : "IN  ");
            sb.Append("omd=");
            sb.Append(omd);
            sb.Append(" [");
            for (int i = 0; i < payload.Length; i++)
            {
                if (i != 0) sb.Append(' ');
                sb.Append(payload[i].ToString("X2"));
            }
            sb.Append("] ");
            sb.Append(note);
            _accpExchangeLog.Add(sb.ToString());
        }

        /// <summary>Snapshot the bidirectional ACCP exchange trace (oldest -&gt; newest).</summary>
        public string[] SnapshotAccpExchangeLog()
        {
            return _accpExchangeLog.ToArray();
        }

        /// <summary>Decode an ACCP OMD-3 command byte to its mnemonic (octal/hex in the name).
        /// Codes from N500-SYMBOLS CM* table [V] + ND-05.020.01 §5.3. Unknown codes matter:
        /// the swapper's CPU type/model read that gates "Wrong microprogram" (EWRON) may be
        /// a code we do not yet name - flag it explicitly so a run surfaces it.</summary>
        private static string AccpCommandName(byte command)
        {
            switch (command)
            {
                // Names/codes per manual ND-05.017.01 appendix A.3 "Commands Received by ACCP on
                // the Octobus" - the authoritative table. Several earlier guesses were wrong and
                // are corrected here (notably 033B = RUNSELFT, NOT "STARTMIC"; the real
                // start-microprogram command is 066B STAMIC0).
                case 0x0D: return "RSSYSPAR(015B/ReadSysPar)";
                case 0x0E: return "LSSYSPAR(016B/LoadSysPar)";
                case 0x0F: return "ECHO(017B)";
                case 0x10: return "REOD(020B/ReadEodLevels)";
                case 0x11: return "LPARPNT(021B/LoadParamPtr)";
                case 0x12: return "VERPAP(022B/VerifyParamPtr)";
                case 0x13: return "LCS0(023B/LoadCSviaMPM)";
                case 0x14: return "LCS1(024B/LoadCSdirect)";
                case 0x15: return "DUC0(025B/DumpCSviaMPM)";
                case 0x16: return "DCS1(026B/DumpCSdirect)";
                case 0x1B: return "RUNSELFT(033B/ReadSelftestStatus)";
                case 0x1C: return "STOPMIC(034B)";
                case 0x1D: return "CONTMIC(035B)";
                case 0x1E: return "RESTMIC(036B)";
                case 0x1F: return "ALIVE(037B)";
                case 0x29: return "LMODE(051B/WriteMode)";
                case 0x2A: return "LOON(052B/WriteCon)";
                case 0x2D: return "SETTRAC(055B/SetTraceSel)";
                case 0x30: return "READSELFT(060B/ReadSelftestStatus)";
                case 0x31: return "ENKICK(061B)";
                case 0x32: return "DISKICK(062B)";
                case 0x36: return "STAMIC0(066B/StartMicDirect)";
                case 0x39: return "CPURES(071B/ResetND5000Cpu)";
                case 0x3A: return "TESTMPM(072B/TestMultiport)";
                case 0x3B: return "DCCD(073B/DumpCCdirect)";
                case 0x3C: return "DUCC(074B/DumpCCviaMPM)";
                case 0x3D: return "PRGMVERS(075B/ReadAccpPrgmVersion)";
                case 0x3E: return "CPUMODEL(076B/ReadCpuModel)";
                default: return "UNKNOWN(0x" + command.ToString("X2") + " = " + Numeric.Num2Str(command) + ")";
            }
        }
    }
}
