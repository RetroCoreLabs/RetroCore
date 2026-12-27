//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100PageTableTrace.cs
// PURPOSE: OPT-IN diagnostic trace of every write that lands in (or is aimed at)
//          the MMS shadow page-table window, so a mis-built page table can be
//          attributed to the exact instruction / PC / PIL that built it.
//
//   This exists because of ledger item B26 (the ND-110/CX SINTRAN boot live-lock):
//   the guest faults forever on a page-table entry that was never written, and the
//   only way to find WHICH write built the table wrong is to see every write into
//   the window together with the writer's PC.
//
//   It is COMPLETELY INERT unless the environment variable ND100_PT_TRACE is set to
//   an output file path, so it costs one static bool test on the shadow-write path
//   in a normal run. Optional filters:
//
//     ND100_PT_TRACE       = <path to the output file>          (enables tracing)
//     ND100_PT_TRACE_LO    = octal/decimal first shadow address (default 0)
//     ND100_PT_TRACE_HI    = octal/decimal last  shadow address (default 0177777)
//     ND100_PT_TRACE_MAX   = maximum number of lines to emit    (default 2000000)
//
//   Addresses starting with '0' are parsed as OCTAL, matching ND convention, e.g.
//   ND100_PT_TRACE_LO=0176200 / ND100_PT_TRACE_HI=0176377 selects page table 9 in
//   the 16-page-table (MMS-2 extended) layout.
// ============================================================================

using System;
using System.IO;
using System.Text;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// Opt-in diagnostic tracer for writes into the MMS shadow page-table window.
    /// </summary>
    /// <remarks>
    /// Enabled only when the environment variable <c>ND100_PT_TRACE</c> names an output
    /// file. See the file banner for the optional address-window and line-cap variables.
    /// Not thread safe by design - the ND-100 emulation runs the CPU on one thread and a
    /// lock on this path would distort the timing the live-lock depends on.
    /// </remarks>
    public static class Nd100PageTableTrace
    {
        /// <summary>True when tracing is enabled (ND100_PT_TRACE is set).</summary>
        public static readonly bool Enabled;

        // Inclusive shadow-address window that is actually written to the trace file.
        private static readonly uint _lo;
        private static readonly uint _hi;

        // Hard cap so a live-locked boot cannot fill the disk.
        private static readonly long _max;

        private static StreamWriter _writer;
        private static long _lines;

        /// <summary>Monotonic event counter, so trace lines from two runs can be aligned.</summary>
        private static long _seq;

        static Nd100PageTableTrace()
        {
            string path = Environment.GetEnvironmentVariable("ND100_PT_TRACE");
            if (string.IsNullOrEmpty(path)) { Enabled = false; return; }

            _lo = ParseNum(Environment.GetEnvironmentVariable("ND100_PT_TRACE_LO"), 0u);
            _hi = ParseNum(Environment.GetEnvironmentVariable("ND100_PT_TRACE_HI"), 0xFFFFu);
            _max = (long)ParseNum(Environment.GetEnvironmentVariable("ND100_PT_TRACE_MAX"), 2000000u);

            try
            {
                _writer = new StreamWriter(path, false, Encoding.ASCII, 1 << 20);
                _writer.WriteLine($"# ND100_PT_TRACE lo={Oct(_lo)} hi={Oct(_hi)} max={_max}");
                // A live-locked boot is normally killed by a timeout, so make sure whatever has been
                // collected survives process exit.
                AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
                Enabled = true;
            }
            catch (Exception)
            {
                // A trace that cannot be opened must never break the emulation.
                _writer = null;
                Enabled = false;
            }
        }

        /// <summary>
        /// Records a write that reached the shadow page-table RAM.
        /// </summary>
        /// <param name="address">The 16-bit shadow-window address written.</param>
        /// <param name="value">The value written.</param>
        /// <param name="pc">The program counter of the writing instruction.</param>
        /// <param name="pil">The program level the write happened on.</param>
        public static void ShadowWrite(uint address, ushort value, ushort pc, int pil)
        {
            if (_writer == null) return;
            if (address < _lo || address > _hi) return;
            if (_lines >= _max) return;

            _seq++;
            _lines++;
            // key = (address - 0174000) / 2 in the 16-PT layout: PT = key >> 6, VPN = key & 077.
            uint key = (address - 0xF800u) >> 1;
            _writer.WriteLine($"{_seq} W a={Oct(address)} v={Oct(value)} pt={key >> 6} vpn={key & 0x3F} w{address & 1} pc={Oct(pc)} pil={pil}");
            if ((_lines & 0xFFFF) == 0) _writer.Flush();
        }

        /// <summary>
        /// Records the page-table target an ND-110 segment instruction computed, BEFORE the write.
        /// </summary>
        /// <remarks>
        /// Pairing these with <see cref="ShadowWrite"/> lines shows both the intended target and
        /// whether the write actually reached the shadow RAM (a computed target with no matching
        /// W line went to ordinary memory instead - the shadow window was not decoded).
        /// </remarks>
        /// <param name="instruction">The instruction mnemonic, e.g. <c>ENPT</c>.</param>
        /// <param name="key">The page-table key the instruction derived from its descriptor.</param>
        /// <param name="address">The shadow address the instruction computed from that key.</param>
        /// <param name="value">The value about to be written.</param>
        /// <param name="pc">The program counter of the instruction.</param>
        /// <param name="pil">The program level the instruction runs on.</param>
        public static void Target(string instruction, uint key, uint address, ushort value, ushort pc, int pil)
        {
            if (_writer == null) return;
            if (address < _lo || address > _hi) return;
            if (_lines >= _max) return;

            _seq++;
            _lines++;
            // The address a correctly-decoded key implies in the 16-PT layout.
            uint expected = 0xF800u | ((key << 1) & 0x7FEu);
            _writer.WriteLine($"{_seq} T {instruction} key={Oct(key)} a={Oct(address)} exp={Oct(expected)} v={Oct(value)} pt={(key >> 6) & 0xF} vpn={key & 0x3F} pc={Oct(pc)} pil={pil}{(address != expected ? "  *** MISMATCH ***" : "")}");
            if ((_lines & 0xFFFF) == 0) _writer.Flush();
        }

        /// <summary>Flushes any buffered trace output to disk.</summary>
        public static void Flush()
        {
            if (_writer == null) return;
            _writer.Flush();
        }

        /// <summary>Flushes the trace when the hosting process exits.</summary>
        private static void OnProcessExit(object sender, EventArgs e)
        {
            Flush();
        }

        /// <summary>Formats a value the way the ND tools do - octal with a trailing B.</summary>
        private static string Oct(uint v)
        {
            return Convert.ToString(v, 8) + "B";
        }

        /// <summary>Parses an environment value; a leading '0' selects octal, as on the ND.</summary>
        private static uint ParseNum(string s, uint fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            s = s.Trim();
            try
            {
                if (s.Length > 1 && s[0] == '0') return Convert.ToUInt32(s, 8);
                return Convert.ToUInt32(s, 10);
            }
            catch (Exception)
            {
                return fallback;
            }
        }
    }
}
