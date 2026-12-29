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
    // The parameter area of the control processor (ACCP): where it is, and the check that both sides mean the same place.
    public partial class OctobusND5000Station
    {
        // ---- ACCP control-store-load state [V CARVE-ANSWER-OCTOBUS-CSLOAD-MICROSTART-2026-07-18.md] ----
        // LPARP (021B) loads a 4-byte MFbus parameter-area pointer; VPARP (022B) must
        // read the 32-bit word SINTRAN wrote there and echo it back (self-consistency
        // check) - the ONE ACCP command a canned Messack cannot satisfy.
        private uint _accpParameterPointer;
        private bool _accpParameterPointerSet;

        // ND-100 physical BYTE address of ND-500 physical address 0 - what SINTRAN calls ADRZERO,
        // set by the ND-500 monitor command DEFINE-MEMORY-CONFIGURATION and reported by
        // MEMORY-CONFIGURATION as "ND-500 address zero".
        //
        // IT IS NOT A CONSTANT AND IT IS NOT THE WINDOW BASE. Measured live 2026-08-27 on two
        // machines booting the SAME pack:
        //     ND-100 memory 2048 KB -> "ND-500 address zero: 004100" = page 2112 = 0x00420000
        //     ND-100 memory 4096 KB -> "ND-500 address zero: 010000" = page 4096 = 0x00800000
        // Resolving an ACCP parameter pointer as _mpm.Start + pointer therefore reads the right
        // cell on the first machine and a cell 0x3E0000 too low on the second - which is exactly
        // "Verification of ACCP parameter pointer failed", with a pointer value that looks
        // perfectly sensible in the log. Zero means "not calibrated yet"; the window base is used
        // until CalibrateNd500Zero finds the real one.
        private uint _nd500ZeroByte;

        /// <summary>
        /// ND-100 physical byte address of ND-500 physical address 0 (ADRZERO), or the window base
        /// while it is still uncalibrated.
        /// </summary>
        public uint Nd500ZeroByte => _nd500ZeroByte != 0 ? _nd500ZeroByte : _mpm.Start;

        /// <summary>
        /// Resolve an ND-500-relative byte offset to an ND-100 physical byte address.
        /// </summary>
        /// <param name="nd500ByteOffset">
        /// The offset as the ND-500 side sees it, with ND-500 physical address 0 as zero.
        /// </param>
        /// <returns>
        /// The ND-100 physical byte address of that cell.
        /// </returns>
        private uint ResolveNd500Byte(uint nd500ByteOffset) => Nd500ZeroByte + nd500ByteOffset;

        /// <summary>
        /// VPARP (022B / §5.3.16): the ACCP reads the 32-bit word SINTRAN wrote into the
        /// MFbus parameter area at the LPARP pointer and echoes it in a Messack, so
        /// SINTRAN can verify the two sides agree on the parameter-area address. This is a
        /// pure echo of shared MPM memory - the ONE ACCP command a canned answer cannot
        /// pass ("Verification of ACCP parameter pointer failed"). If no pointer was
        /// loaded, reply Messnak 1 (no parameter pointer).
        /// </summary>
        /// <summary>Diagnostic snapshot of the last VPARP echo (pointer + candidate reads),
        /// so the boot harness can pin the pointer→MPM address scaling (carve §4 OPEN).</summary>
        public string LastVparpDebug { get; private set; } = "";

        // ND 32-bit double read - delegates to the shared MpmWindow double so the
        // big-endian order has ONE definition (no copied (hi<<16)|lo).
        private uint ReadMpm32(uint byteAddr) => _mpm.ReadDouble(byteAddr);

        /// <summary>
        /// The 32-bit pattern SINTRAN writes into the parameter area before VPARP.
        /// </summary>
        /// <remarks>
        /// Carved from SINTRAN's own ND-500 System Monitor (segment 030-S3SM5, base 40000B).
        /// The CS-load sequencer at 052262 loads the pair and calls VPARP @045531:
        ///  - 052262 <c>LDA 24</c> -> A := 115511B, 052263 <c>RADD CLD SA DD</c> -> D := A.
        ///  - 052264 <c>LDA 23</c> -> A := 062626B. Then 052265 calls VPARP.
        /// On return it compares 052270 <c>SKP IF DD EQL ST</c> (D vs 115511B) and 052273
        /// <c>SKP IF DA UEQ ST</c> (A vs 062626B); either mismatch falls to 052275
        /// <c>LDA 14</c> = 002174B - error 2174B "Verification of ACCP parameter pointer
        /// failed". So the wire value is A:D = 062626B:115511B = 0x6596_9B49, high word first.
        /// </remarks>
        public const uint VparpTestPattern = 0x65969B49;

        /// <summary>
        /// Search the whole MPM window for <see cref="VparpTestPattern"/> and report every hit.
        /// </summary>
        /// <param name="expectedAt">
        /// The address the LPARP pointer resolved to, so each hit can be reported as a delta.
        /// </param>
        /// <returns>
        /// A short text naming each hit address and its distance from <paramref name="expectedAt"/>.
        /// </returns>
        /// <remarks>
        /// The delta IS the diagnosis. SINTRAN computes the pointer it sends as
        /// <c>2*(paramWordAddress) - ADRZERO_page*2048</c> (S3SM5 052250-052257: the base
        /// double from CPUDESC+21, +16 words, shifted left 6, minus the page cell at B-5,
        /// shifted right 5). We resolve it as <c>_mpm.Start + pointer</c>, which is only the
        /// same address when <c>ADRZERO_page*2048 == _mpm.Start</c>. A non-zero delta here
        /// means the pack's ADRZERO does not match our hardcoded window base, and names the
        /// exact correction.
        /// </remarks>
        private string HuntVparpPattern(uint expectedAt)
        {
            if (!_mpm.IsConfigured || _mpm.Size == 0)
                return "window not configured";

            ushort hi = (ushort)(VparpTestPattern >> 16);
            ushort lo = unchecked((ushort)VparpTestPattern);
            var sb = new System.Text.StringBuilder(160);
            int hits = 0;
            uint end = _mpm.Start + _mpm.Size - 4;
            for (uint a = _mpm.Start; a < end; a += 2)
            {
                if (_mpm.ReadWord(a) != hi || _mpm.ReadWord(a + 2) != lo)
                    continue;
                hits++;
                if (hits > 6)
                    continue;
                if (sb.Length != 0) sb.Append(" | ");
                long delta = (long)a - expectedAt;
                sb.Append("0x").Append(a.ToString("X8"))
                  .Append(" delta=").Append(delta >= 0 ? "+" : "-")
                  .Append("0x").Append(System.Math.Abs(delta).ToString("X"));
            }
            if (hits == 0)
                return "pattern 0x65969B49 NOT ANYWHERE IN THE WINDOW - SINTRAN's write did not reach this RAM";
            return sb.Append("  (hits=").Append(hits).Append(')').ToString();
        }

        // How many VPARP calls still get the expensive whole-window survey below.
        private int _vparpSurveysLeft = 4;

        /// <summary>
        /// Survey the WHOLE MPM window for non-zero words and describe where they are.
        /// </summary>
        /// <returns>
        /// A short text listing the first few non-zero runs as
        /// <c>0xADDR..0xADDR(n words) first=XXXX</c>, or a note that the window is all zero.
        /// </returns>
        /// <remarks>
        /// This exists because the VPARP echo reads zero and there are two completely
        /// different reasons it can: the pointer scaling is wrong (SINTRAN's test word is
        /// in the window but at another address), or SINTRAN never reaches this RAM at all
        /// (the window is not where SINTRAN's parameter area lives). A survey separates
        /// them in one run - a targeted read of either candidate cell can only ever confirm
        /// or deny the cell you already guessed, and cannot show the address you did not
        /// think of. See global rule 0b.
        /// </remarks>
        private string SurveyNonZeroWindow()
        {
            if (!_mpm.IsConfigured || _mpm.Size == 0)
                return "window not configured";

            var sb = new System.Text.StringBuilder(200);
            int runs = 0;
            uint end = _mpm.Start + _mpm.Size;
            uint a = _mpm.Start;
            uint totalNonZero = 0;
            while (a + 1 < end)
            {
                ushort w = _mpm.ReadWord(a);
                if (w == 0) { a += 2; continue; }

                uint runStart = a;
                ushort first = w;
                uint zeroGap = 0;
                // Walk forward, tolerating short zero gaps so one region reads as one run.
                while (a + 1 < end && zeroGap < 64)
                {
                    ushort v = _mpm.ReadWord(a);
                    if (v == 0) { zeroGap += 2; }
                    else { zeroGap = 0; totalNonZero += 2; }
                    a += 2;
                }
                if (runs < 8)
                {
                    if (runs != 0) sb.Append(" | ");
                    sb.Append("0x").Append(runStart.ToString("X8"))
                      .Append("..0x").Append((a - 2).ToString("X8"))
                      .Append(" first=").Append(first.ToString("X4"));
                }
                runs++;
            }
            if (runs == 0)
                return "WHOLE WINDOW IS ZERO - SINTRAN never wrote into this RAM";
            sb.Append("  (runs=").Append(runs).Append(", nonzeroBytes=").Append(totalNonZero).Append(')');
            return sb.ToString();
        }

        /// <summary>
        /// Work out ADRZERO from the test word SINTRAN wrote, and remember it.
        /// </summary>
        /// <param name="pointer">
        /// The pointer LPARP delivered, an ND-500-relative byte offset.
        /// </param>
        /// <returns>
        /// True when a new base was established, false when nothing usable was found.
        /// </returns>
        /// <remarks>
        /// <para><b>Why calibrate rather than configure</b></para>
        /// ADRZERO is SINTRAN's, not ours: it is chosen by the ND-500 monitor's
        /// DEFINE-MEMORY-CONFIGURATION and it moves with the machine's memory size (measured
        /// 2026-08-27: page 2112 on a 2 MB ND-100, page 4096 on a 4 MB one, SAME pack). Nothing in
        /// the ACCP command stream announces it, so the station cannot be told it at attach time
        /// and a hardcoded window base is wrong on any machine that picked a different one.
        ///
        /// <para><b>What makes this a measurement and not a guess</b></para>
        /// VPARP is the one exchange that carries a value we know independently: SINTRAN writes
        /// <see cref="VparpTestPattern"/> at the pointer and compares the echo against it
        /// (S3SM5 052262-052275). So finding that exact 32-bit pattern in the window at address A
        /// means SINTRAN's parameter area is at A, and ADRZERO is A minus the pointer. Two guards
        /// keep a coincidence from being adopted:
        ///  - the derived base must be 2048-byte aligned, because ADRZERO is an ND-100 PAGE number.
        ///  - exactly one candidate must survive; several equally-plausible hits prove nothing and
        ///    are rejected rather than picked between.
        /// </remarks>
        private bool CalibrateNd500Zero(uint pointer)
        {
            if (!_mpm.IsConfigured || _mpm.Size < 4)
                return false;

            ushort hi = (ushort)(VparpTestPattern >> 16);
            ushort lo = unchecked((ushort)VparpTestPattern);

            uint found = 0;
            int hits = 0;
            uint end = _mpm.Start + _mpm.Size - 4;
            for (uint a = _mpm.Start; a < end; a += 2)
            {
                if (_mpm.ReadWord(a) != hi || _mpm.ReadWord(a + 2) != lo)
                    continue;
                if (a < pointer)
                    continue;                       // would put ADRZERO below zero
                uint candidate = a - pointer;
                if ((candidate & 0x7FF) != 0)
                    continue;                       // ADRZERO is a PAGE number: 2048-byte aligned
                if (hits == 0) { found = candidate; hits = 1; }
                else if (candidate != found) { hits++; }
            }

            if (hits != 1)
            {
                AppendAccpDiagnostic(hits == 0
                    ? "ADRZERO calibration: pattern 0x65969B49 not found at any page-aligned offset - "
                      + "leaving the base at the window start."
                    : $"ADRZERO calibration: {hits} different page-aligned candidates - ambiguous, "
                      + "refusing to pick one.");
                return false;
            }

            if (found == Nd500ZeroByte)
                return false;                       // already right; nothing to change

            AppendAccpDiagnostic(
                $"ADRZERO calibration: ND-500 address zero is 0x{found:X8} "
                + $"(ND-100 page {System.Convert.ToString(found / 2048, 8)}B), not the window base "
                + $"0x{_mpm.Start:X8}. Correcting by 0x{found - _mpm.Start:X}.");
            Log($"ADRZERO calibrated to 0x{found:X8} from the VPARP test pattern.");
            _nd500ZeroByte = found;
            return true;
        }

        private void SendVparpEcho(int replyOmd)
        {
            if (Fabric == null)
                return;

            if (!_accpParameterPointerSet)
            {
                LastVparpDebug = "VPARP: no parameter pointer set -> Messnak 1";
                AppendAccpDiagnostic(LastVparpDebug);
                SendAccpMessnak(replyOmd, errorCode: 1); // 1 = no parameter pointer
                return;
            }

            // The LPARP pointer is a plain BYTE offset - no 16-bit-word index, no MAR scaling.
            // Carved from SINTRAN's own arithmetic (S3SM5 052250-052257: the parameter-area base
            // from the CPU descriptor, +16 WORDS, shifted left 6, minus the ADRZERO page cell,
            // shifted right 5 - the net is 2*(base+16) - ADRZERO_page*2048, and the *2 is the
            // word-to-byte conversion). It is relative to ADRZERO, NOT to the window base, which
            // is why this resolves through ResolveNd500Byte.
            //
            // If we are not calibrated yet and the value does not match, CalibrateNd500Zero
            // finds the real ADRZERO from the pattern SINTRAN itself wrote, and we answer from
            // the corrected address - so the first VPARP after a memory reconfiguration still
            // passes instead of failing the whole control-store load.
            uint addr = ResolveNd500Byte(_accpParameterPointer);
            uint echo = ReadMpm32(addr);
            if (echo != VparpTestPattern && CalibrateNd500Zero(_accpParameterPointer))
            {
                addr = ResolveNd500Byte(_accpParameterPointer);
                echo = ReadMpm32(addr);
            }
            uint sz = _mpm.Size > 0 ? _mpm.Size : 1;

            // DIAGNOSTIC (carve §4 OPEN - pointer scaling): the self-consistency check
            // fails when we echo the WRONG cell. ptr=0x800 as a byte offset lands in the
            // CS-staging region (stale microcode data), so the real param cell may be at a
            // different scaling. Read BOTH candidate cells so one run pins which holds the
            // word SINTRAN actually wrote (correlate with the ring access-trace writes):
            //   - byte offset (current):  base + ptr
            //   - 16-bit word index:      base + ptr*2
            uint addrWordScaled = _mpm.Start + ((_accpParameterPointer * 2u) % sz);
            uint echoWordScaled = ReadMpm32(addrWordScaled);
            LastVparpDebug =
                $"VPARP ptr=0x{_accpParameterPointer:X8} " +
                $"byte@0x{addr:X8}=0x{echo:X8} " +
                $"word@0x{addrWordScaled:X8}=0x{echoWordScaled:X8}";

            // RECORD IT NOW, not at a checkpoint. When VPARP does not satisfy SINTRAN the control
            // store never loads and the monitor retries forever, so the harness checkpoint that
            // prints LastVparpDebug is never reached - the failure prevents its own report.
            // Measured 2026-08-27: 25+ minutes at one core pinned, zero output.
            //
            // The echo value is the whole question: a byte read of 0x00000000 here means the cell
            // SINTRAN is supposed to have written is untouched, which points at the pointer
            // semantics or at ordering, NOT at this method.
            AppendAccpDiagnostic(LastVparpDebug);

            // When the echo is zero we do not yet know WHY. Survey the whole window once
            // (a few times at most) so the address SINTRAN actually wrote shows itself
            // instead of us testing one guessed cell after another.
            if (echo != VparpTestPattern && _vparpSurveysLeft > 0)
            {
                _vparpSurveysLeft--;
                AppendAccpDiagnostic("VPARP hunt: " + HuntVparpPattern(addr));
                AppendAccpDiagnostic("VPARP survey: " + SurveyNonZeroWindow());
            }

            // Messack body = [ack byte 0][4-byte test pattern, MS byte first].
            byte[] body =
            {
                0x00,
                (byte)(echo >> 24), (byte)(echo >> 16), (byte)(echo >> 8), (byte)echo,
            };
            RecordAccpExchange(outbound: true, omd: replyOmd, payload: body, note: "VPARP echo");
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, body);
        }
    }
}
