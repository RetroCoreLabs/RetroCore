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
    // The control store the ND-100 loads over the octobus: writing it, and reading it back with its checksum.
    public partial class OctobusND5000Station
    {
        // Modeled control store: 16384 microwords x 128-bit = 8 halfwords each = 256 KB.
        // We do NOT emulate microcode; this exists ONLY so the CS-load round-trip
        // (CMWWC MPM->store, CMRWC store->MPM) makes SINTRAN's ND-100-side read-back
        // checksum self-consistent [carve CS-load-CHECKSUM 2026-07-19]. Allocated lazily
        // on the first CMWWC pulse.
        private const int ControlStoreHalfwords = 16384 * 8;

        // The microwords the EMULATED ACCP path staged, as halfwords. Filled by
        // ServiceControlStoreWrite (the CMWWC command SINTRAN sends over the octobus) and
        // used for the DUCS read-back checksum. This is a staging buffer, not the machine's
        // control store.
        private ushort[]? _controlStore;

        // The ND-5000's REAL control store, when one is attached. Preferred over the staging
        // buffer for every read.
        //
        // WHY: the station used to read its own array for the mailbox base, the MMS pointers
        // and the CPU identity, while the real firmware loads a genuine ControlStore through
        // Nd5000ControlStoreSink. That is two control stores, and the config values the
        // station hands the servicer would come from whichever one happened to be filled.
        // Same defect shape as the AOB/AFLAG duplication: one piece of hardware, two models.
        private RetroCore.CPU.Microcode.ND5000UC.ControlStore? _realControlStore;

        // Short read-capture window armed by CMRWC(0x15): logs the next few MPM reads so we
        // can see where JRWCS reads the control-store dump (region 25) + addend (region 23).
        private int _captureReadsRemaining;

        // Block-coverage detector for JRWCS's read-back (030-S3SM5:045771). The sum loop
        // (046036-046045) reads N*8 words from region-25, but a CONCURRENT reader interleaves
        // (observed 0x45D8xx reads spliced with 0xB9xxxx), so a naive consecutive-run detector
        // never completes. Instead we record every captured word address into a set (armed per
        // CMRWC) and emit any 8-word-aligned block once ALL 8 words have been seen - that block
        // is one 128-bit microword of region-25 (the read-back dump). The ND-100 is WORD-
        // addressed, so a microword's 8 halfwords are 8 consecutive word addresses B..B+7.
        private System.Collections.Generic.Dictionary<uint, byte>? _capSeen;      // word addr -> 1
        private System.Collections.Generic.HashSet<uint>? _capBlocksEmitted;      // 8-aligned bases already logged

        /// <summary>Called from the ND-100 read path for every MPM read; after a CMRWC(0x15)
        /// this records each read and emits any fully-covered 8-word block (a region-25 read-back
        /// microword) so we learn the runtime read-back buffer address despite interleaving.</summary>
        public void NoteMpmRead(uint addr, ushort val)
        {
            if (_captureReadsRemaining <= 0)
                return;
            _captureReadsRemaining--;

            // Tag every read with the ND-100 logical PC of the instruction doing it. DiagCurrentPC
            // is set to regs.PC at the top of each instruction's execution, so during this read it
            // identifies the SINTRAN routine reading the MPM. This is the ONLY reliable way to tell
            // JRWCS's region-25 sum loop (PC in the 030-S3SM5 CS-load range, ~046xxx octal) apart
            // from the CONCURRENT reader that interleaves byte-for-byte in the same window
            // [user-chosen PC-tagged capture 2026-07-19]. PIL disambiguates interrupt level too.
            ushort pc = RetroCore.CPU.ND100.CpuND100.DiagCurrentPC;
            byte pil = RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL;

            if (_capSeen == null) _capSeen = new System.Collections.Generic.Dictionary<uint, byte>(512);
            if (_capBlocksEmitted == null) _capBlocksEmitted = new System.Collections.Generic.HashSet<uint>();
            _capSeen[addr] = 1;

            // Is the 8-word-aligned block containing addr now fully covered?
            uint baseAddr = addr & ~7u;
            if (!_capBlocksEmitted.Contains(baseAddr))
            {
                bool full = true;
                for (uint i = 0; i < 8; i++)
                    if (!_capSeen.ContainsKey(baseAddr + i)) { full = false; break; }
                if (full)
                {
                    _capBlocksEmitted.Add(baseAddr);
                    if (_accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                        _accpExchangeLog.Add($"REGION-25? full 8-word block base=0x{baseAddr:X8} lastPC={System.Convert.ToString(pc, 8)}o PIL={pil} (candidate read-back microword)");
                }
            }

            if (_accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                _accpExchangeLog.Add($"POST-CMRWC read PC={System.Convert.ToString(pc, 8)}o PIL={pil} 0x{addr:X8}=0x{val:X4}");
        }

        // ---- CS-load read-back INTERCEPTION (functional, not diagnostic) ----
        // The DUCS/CMRWC read-back checksum, as executed by JRWCS (030-S3SM5:045771) and verified
        // instruction-by-instruction on 2026-07-19:
        //   ABSRE @044613 block-moves N*8 control-store halfwords out of the parameter field into a
        //   local buffer; JRWCS sums them (@046036-046045); ABSLD @044656 then fetches the checksum
        //   ADDEND and the compare @046053 (`SKP IF DA UEQ ST`) requires addend == sum mod 2^16,
        //   else error code 4 = EILOCS "Checksum error".
        // The crucial (and long-missed) point: the addend is NOT a separate "region-23" buffer at
        // some private runtime address. ABSLD resolves the SAME LDDTX base as ABSRE and then adds
        // mem[B+100], which ABSRE's own epilogue (@044642-044644: index += count) has just advanced
        // to N*8. So the addend is simply THE WORD IMMEDIATELY AFTER the N*8 microword halfwords, in
        // the one parameter field the LPARP pointer designates - exactly as manual ND-05.020.01
        // sec 5.3.20 states: "the dumped N x (8 x 16b) microwords + checksum addend".
        // We therefore serve, at pb = MPM start + LPARP parameter pointer:
        //   halfwords [0 .. N*8-1] = the modeled control-store microwords
        //   halfword  [N*8]        = their 16-bit wrapping sum (the addend)
        // making the read-back self-consistent by construction. This is emulator-legitimate: we
        // model the ACCP's DMA effect on the parameter field, not its (never-dumped) firmware.
        private bool _ducsActive;             // a DUCS read-back is in progress
        private uint _ducsCsWord;             // control-store address of this read-back
        private int _ducsBlockBytes;          // served length = (N*8 + 1) halfwords * 2 bytes
        private uint _ducsR25BaseByte;        // read-back base = pb (MOVEW-verified, fixed)
        private int _ducsWords;               // N * 8 = number of microword halfwords read back
        private ushort _ducsAddend;           // checksum addend served at halfword index _ducsWords
        private int _ducsOverrideCount;       // DIAGNOSTIC: overrides served this DUCS
        private int _ducsCallCount;           // DIAGNOSTIC: DUCS activations seen

        /// <summary>
        /// Attach the ND-5000's real control store, making it the source for every
        /// control-store read this station does.
        /// </summary>
        /// <param name="store">
        /// The store a CpuND5000UC executes from - the same object
        /// <see cref="Nd5000ControlStoreSink"/> hands to the ACCP link.
        /// </param>
        /// <remarks>
        /// Optional. With nothing attached the station falls back to the staging buffer the
        /// emulated ACCP path fills, which is what the functional and unit-test setups use.
        /// </remarks>
        public void AttachControlStore(RetroCore.CPU.Microcode.ND5000UC.ControlStore store)
        {
            if (store == null)
            {
                throw new ArgumentNullException(nameof(store));
            }

            _realControlStore = store;
        }

        /// <summary>
        /// True when a control store of either kind is available to read.
        /// </summary>
        private bool HaveControlStore => _realControlStore != null || _controlStore != null;

        /// <summary>
        /// Read one 16-bit slice of a 128-bit microword, from the real control store when one
        /// is attached and otherwise from the staging buffer.
        /// </summary>
        /// <param name="csWord">
        /// Microword address.
        /// </param>
        /// <param name="halfword">
        /// Slice index 0-7, where 0 is bits 127-112 and 7 is bits 15-0.
        /// </param>
        /// <returns>
        /// The slice, or zero when it is out of range or nothing has been loaded.
        /// </returns>
        /// <remarks>
        /// The word order (slice 0 = most significant) is confirmed three ways and is the same
        /// order the ACCP shifts halfwords in.
        /// </remarks>
        private ushort ReadCsHalfword(uint csWord, uint halfword)
        {
            if (halfword > 7)
            {
                return 0;
            }

            if (_realControlStore != null)
            {
                if (csWord >= RetroCore.CPU.Microcode.ND5000UC.ControlStore.WordCount)
                {
                    return 0;
                }

                // Slices 0-3 come out of the high 64 bits, 4-7 out of the low 64.
                ulong part = halfword < 4
                    ? _realControlStore.Hi[csWord]
                    : _realControlStore.Lo[csWord];
                int shift = 48 - (int)((halfword & 3u) * 16u);
                return (ushort)((part >> shift) & 0xFFFF);
            }

            if (_controlStore == null)
            {
                return 0;
            }

            uint idx = csWord * 8u + halfword;
            return idx < ControlStoreHalfwords ? _controlStore[idx] : (ushort)0;
        }

        /// <summary>Read-back interception for DUCS/CMRWC. While a DUCS is active, supply what
        /// JRWCS expects out of the parameter field: the control-store microwords, then their sum
        /// as the checksum addend in the word straight after them. Returns false (no override)
        /// for any address outside that block. ND-100 is big-endian, so
        /// ConvertToEndianWord(lo,hi)=(lo&lt;&lt;8)|hi => byte@even = high byte, byte@odd = low byte.</summary>
        public bool TryOverrideMpmRead(uint byteAddr, bool isByte, ref ushort value)
        {
            if (!_ducsActive || !HaveControlStore)
                return false;

            // The read-back block is the FIXED parameter-area base pb (MOVEW-verified: ABSRE's
            // block-move source is physical word 0x210400 = byte 0x420800 = pb). Halfword i sits at
            // pb + i*2; the block runs one word PAST the microwords to cover the addend.
            if (byteAddr >= _ducsR25BaseByte && byteAddr < _ducsR25BaseByte + (uint)_ducsBlockBytes)
            {
                uint k = byteAddr - _ducsR25BaseByte;   // byte offset within the served block
                uint wi = k >> 1;                        // halfword index
                ushort w;
                if (wi >= (uint)_ducsWords)
                {
                    // THE CHECKSUM ADDEND - the word right after the microwords (see the block
                    // comment on these fields for why it is here and not in a separate buffer).
                    // Verified failing case before this was served: ABSLD read a stale 0x0080
                    // (= N=128, left behind by the preceding CMWWC) against a correct sum 0xC7EA.
                    w = _ducsAddend;
                }
                else
                {
                    // The modeled control-store microword for this csWord, captured at CMWWC time.
                    // (The ND-100's own write-source staging buffer cannot be used as the source
                    // here: by DUCS time the parameter area has been reused and it is stale.)
                    w = ReadCsHalfword(_ducsCsWord, wi);
                }
                value = isByte ? (ushort)((byteAddr & 1) == 0 ? (w >> 8) : (w & 0xFF)) : w;
                _ducsOverrideCount++;
                if (_ducsOverrideCount <= 20 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                    _accpExchangeLog.Add($"DUCS-OVR #{_ducsOverrideCount} addr=0x{byteAddr:X8} wi={wi} cs=0x{w:X4} val=0x{value:X4} isByte={isByte}");
                return true;
            }
            return false;
        }

        /// <summary>
        /// Reads the 32-bit LARG constant out of a control-store word.
        /// </summary>
        /// <param name="csWord">Control-store word index.</param>
        /// <returns>The LARG constant, or 0 if the store is not loaded.</returns>
        /// <remarks>
        /// The 128-bit microword is stored as 8 halfwords: hi = halfwords 0-3, lo = 4-7. LARG is
        /// the low 32 bits of lo, i.e. halfwords 6 and 7. Anything reading only halfword 7 is
        /// truncating, and will silently return a wrong-but-plausible value for any constant
        /// above 0xFFFF.
        /// </remarks>
        private uint ReadControlStoreLarg(int csWord)
        {
            if (!HaveControlStore)
            {
                return 0;
            }
            return ((uint)ReadCsHalfword((uint)csWord, 6) << 16) | ReadCsHalfword((uint)csWord, 7);
        }

        /// <summary>DIAGNOSTIC: the 8 halfwords of control-store microword <paramref name="microword"/>
        /// AS LOADED (filled by the LCS0/CMWWC writes during CS-load). Lets the harness read the page-0
        /// system-parameter words SINTRAN patches before the ACCP burns the CS - notably SAMSON_CPU
        /// (word 025) and START_MESS (word 026) - the way the real microcode reads its own store.
        /// Returns null if no CS is loaded yet.</summary>
        public ushort[]? ControlStoreWord(int microword)
        {
            if (!HaveControlStore || microword < 0)
                return null;
            var w = new ushort[8];
            for (int i = 0; i < 8; i++)
            {
                w[i] = ReadCsHalfword((uint)microword, (uint)i);
            }
            return w;
        }

        /// <summary>
        /// CMWWC (023B / 0x13): DMA one control-store page MPM -> modeled control store.
        ///
        /// The staging block lives at the LPARP pointer (window offset, so absolute
        /// = _mpm.Start + _accpParameterPointer). Layout [V empirical + manual §5.3.18]:
        ///   word0 = N   (microword count for this pulse, observed 128)
        ///   word1 = CS microword address (0, 128, 256, ... +N per pulse)
        ///   +4    = N x 8 halfwords of 128-bit microword data
        /// We copy the N microwords into the modeled store at the CS address. No microcode
        /// is executed - this only enables the read-back checksum round-trip.
        /// </summary>
        private void ServiceControlStoreWrite()
        {
            if (!_accpParameterPointerSet)
                return;
            uint pb = ResolveNd500Byte(_accpParameterPointer);   // the parameter block, at ADRZERO + pointer
            int n = ReadNd100Word(pb);                      // word0 = microword count
            uint csWord = ReadNd100Word(pb + 2);            // word1 = CS microword address
            if (n <= 0)
                return;
            if (_controlStore == null)
                _controlStore = new ushort[ControlStoreHalfwords];
            uint dst = csWord * 8u;                          // 8 halfwords per 128-bit microword
            uint src = pb + 4;                               // data region
            int halfwords = n * 8;
            for (int i = 0; i < halfwords; i++)
            {
                if (dst + (uint)i >= ControlStoreHalfwords)
                    break;
                _controlStore[dst + (uint)i] = ReadNd100Word(src + (uint)(i * 2));
            }

            // Push the completed microwords into the real control store, when one is attached,
            // so what SINTRAN loaded is what a CpuND5000UC would execute. Without this the
            // emulated CS-load only ever fed the read-back checksum - the store the CPU runs
            // from stayed empty, and the round trip still agreed with itself.
            PushLoadedMicrowordsToRealStore(csWord, n);
            // DIAGNOSTIC: what did CMWWC actually read from pb+4? If this is the repeating param
            // fill (0040 0000 0001 8000 ...) rather than CS microwords, the data source/timing is
            // wrong and the read-back checksum can never match.
            if (_cmwwcLogCount < 6 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
            {
                _cmwwcLogCount++;
                var sb = new System.Text.StringBuilder(120);
                sb.Append("CMWWC N=").Append(n).Append(" csWord=0x").Append(csWord.ToString("X4")).Append(" pb+4=[");
                for (int i = 0; i < 12; i++) { if (i != 0) sb.Append(' '); sb.Append(ReadNd100Word(src + (uint)(i * 2)).ToString("X4")); }
                sb.Append(']');
                _accpExchangeLog.Add(sb.ToString());
                // Also to the diagnostic FILE. The exchange log only comes out through the
                // debugger CLI, and an interactive RetroCore started with a redirected stdin has
                // no CLI - which is exactly the case where the control-store load has to be
                // diagnosed. Without this the first pulses are invisible in the one place a live
                // operator can actually read.
                AppendAccpDiagnostic(sb.ToString());
            }
            else
            {
                // After the first few payload dumps, keep a ONE-LINE-PER-PULSE trail with no
                // payload. The cap on the dumps above exists so the exchange log is not drowned
                // in microcode staging traffic - but with only the capped dumps in the file there
                // is no way to tell "the load stopped after six pulses" from "the LOG stopped
                // after six pulses", and those have completely different causes. The counter is
                // the denominator that makes the trail checkable.
                _cmwwcLogCount++;
                AppendAccpDiagnostic($"CMWWC pulse {_cmwwcLogCount} N={n} csWord=0x{csWord:X4}");
            }
        }
        /// <summary>
        /// Copy microwords the emulated CS-load staged into the real control store.
        /// </summary>
        /// <param name="firstCsWord">
        /// Address of the first microword staged by this pulse.
        /// </param>
        /// <param name="count">
        /// How many microwords the pulse carried.
        /// </param>
        /// <remarks>
        /// No-op when no real store is attached. Each 128-bit microword is reassembled from
        /// its eight halfwords, slice 0 being bits 127-112, which is the order the staging
        /// buffer holds them in and the order the ACCP shifts them.
        /// </remarks>
        private void PushLoadedMicrowordsToRealStore(uint firstCsWord, int count)
        {
            if (_realControlStore == null || _controlStore == null)
            {
                return;
            }

            for (int m = 0; m < count; m++)
            {
                uint csWord = firstCsWord + (uint)m;
                if (csWord >= RetroCore.CPU.Microcode.ND5000UC.ControlStore.WordCount)
                {
                    break;
                }

                uint baseIdx = csWord * 8u;
                if (baseIdx + 7 >= ControlStoreHalfwords)
                {
                    break;
                }

                ulong hi = 0;
                ulong lo = 0;
                for (int i = 0; i < 4; i++)
                {
                    hi = (hi << 16) | _controlStore[baseIdx + (uint)i];
                    lo = (lo << 16) | _controlStore[baseIdx + 4u + (uint)i];
                }

                _realControlStore.WriteWord((int)csWord, hi, lo);
            }
        }

        private int _cmwwcLogCount;

        /// <summary>
        /// CMRWC (025B / 0x15) = DUCS "Dump Control Store Via Memory". The real ACCP dumps N
        /// microwords from the control store into the LPARP parameter field, followed by their
        /// checksum addend; JRWCS (030-S3SM5:045771) then reads that block back and requires
        /// addend == Sigma(microwords) mod 2^16, else EILOCS "Checksum error".
        /// The command carries only {N, CS-address} - the buffer address came out-of-band from
        /// LPARP - so here we arm read-back interception at pb and let TryOverrideMpmRead supply
        /// both the microwords and the trailing addend, making the checksum self-consistent by
        /// construction. See the block comment on the _ducs* fields for the byte-verified layout.
        /// </summary>
        private void ServiceControlStoreReadback()
        {
            if (!_accpParameterPointerSet || _controlStore == null)
                return;
            uint pb = ResolveNd500Byte(_accpParameterPointer);
            int n = ReadNd100Word(pb);          // region-24 param word0 = microword count
            uint csWord = ReadNd100Word(pb + 2); // region-24 param word1 = control-store address
            if (n <= 0)
                return;

            // Arm interception for JRWCS's imminent read-back: N microwords * 8 halfwords, then the
            // addend = their 16-bit wrapping sum (matching JRWCS's plain ADD loop at 046036-046045).
            _ducsActive = true;
            _ducsCsWord = csWord;
            _ducsOverrideCount = 0;
            _ducsCallCount++;
            // THE CHECKSUM MUST COME FROM THE SAME STORE THE READ-BACK WILL SERVE.
            //
            // This loop used to sum _controlStore (the staging buffer) directly while the
            // read-back it is meant to match is supplied by TryOverrideMpmRead -> ReadCsHalfword,
            // which PREFERS _realControlStore when a CPU is attached. Two sources for one
            // quantity - the same "one piece of hardware, two models" defect called out on the
            // _realControlStore field itself.
            //
            // It could not bite on the macro round: with no CPU attached _realControlStore is
            // null, ReadCsHalfword falls back to the staging buffer, and the two agree by
            // accident. Attach the real microword CPU and they can disagree for any word SINTRAN
            // has not written yet - staging reads 0 while the read-back serves whatever the store
            // already holds - so JRWCS's sum fails and SINTRAN prints "Error when loading Control
            // Store". [root-caused 2026-08-30, hw-cpu round vs macro round]
            int cssum = 0;
            for (int i = 0; i < n * 8; i++)
            {
                cssum = (cssum + ReadCsHalfword(csWord + (uint)(i / 8), (uint)(i % 8))) & 0xFFFF;
            }
            if (_ducsCallCount <= 8 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                _accpExchangeLog.Add($"DUCS-ARM #{_ducsCallCount} N={n} csWord=0x{csWord:X4} SigmaR25=0x{cssum:X4} cs[0..7]={_controlStore[csWord * 8]:X4},{_controlStore[csWord * 8 + 1]:X4},{_controlStore[csWord * 8 + 2]:X4},{_controlStore[csWord * 8 + 3]:X4},{_controlStore[csWord * 8 + 4]:X4},{_controlStore[csWord * 8 + 5]:X4},{_controlStore[csWord * 8 + 6]:X4},{_controlStore[csWord * 8 + 7]:X4}");
            int words = n * 8;

            // Read-back interception setup. MOVEW ground truth: ABSRE @044641 reads the block from
            // physical word 0x210400 = byte pb = 0x420800, i.e. the LPARP "parameter field" of
            // manual sec 5.3.20 - NOT a runtime-private buffer.
            _ducsR25BaseByte = pb;                 // read-back base = parameter-area base (FIXED)
            _ducsWords = words;                    // N*8 microword halfwords ...
            _ducsAddend = (ushort)cssum;           // ... then the checksum addend as the NEXT word
            // +1 word: the addend directly follows the microwords in the same parameter field, and
            // ABSLD fetches it at base + N*8 (instruction-trace verified 2026-07-19). Serving it here
            // makes the read-back self-consistent regardless of what stale data the param area holds.
            _ducsBlockBytes = (words + 1) * 2;     // N*8 halfwords + 1 addend halfword, in bytes
        }
    }
}
