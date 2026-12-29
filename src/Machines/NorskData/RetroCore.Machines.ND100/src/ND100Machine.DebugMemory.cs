//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using DapMemoryReference = RetroCore.Debugger.Abstractions.DebugMemoryReference;
using DapAddressSpace = RetroCore.Debugger.Abstractions.DebugAddressSpace;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Chips.Terminal.Terminals;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND100;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileLoader;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.Machines.ND100
{
    // Memory as the debugger sees it: physical, instruction or data space, at one interrupt level.
    public partial class ND100Machine
    {
        #region DAP address-space / PIL aware memory access

        // ═══════════════════════════════════════════════════════════════════
        // The ND-100 is WORD addressed and paged per program level, so the flat byte-addressed
        // MachineBase.ReadMemory() the base DAP handler uses is doubly wrong here: it reads the
        // physical bus at the raw address (no MMU at all) AND it treats a word address as a byte
        // address, landing at half the intended offset.
        //
        // These overrides give ND-100 the same DAP memory model as the C reference emulator nd100x:
        //
        //   * memoryReference is a WORD address. There is no *2 / /2 anywhere -- only the base64
        //     payload is bytes. (nd100x src/debugger/debugger.c:4022)
        //   * Words are serialized BIG ENDIAN, which is what the ND-100 is.
        //   * The address space is selected by prefix: phys: bypasses the MMU; ispace: uses the PT
        //     field of the level's PCR; dspace: uses the APT field. A bare address means I-space --
        //     NOT "whatever STS.PTM currently says" -- because that is what a debugger user means.
        //   * @N selects program level N's page table, so you can inspect PIL 3's view of an address
        //     while the CPU is stopped on PIL 12.
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// ND-100 honours phys:/ispace:/dspace: prefixes and the @PIL suffix.
        /// </summary>
        public bool SupportsDapAddressSpaces => true;

        /// <summary>
        /// Debug-only access to the ND-100 CPU, for tests and SINTRAN carving harnesses that need
        /// MMU-translated reads (<see cref="CpuND100.Dbg_ReadVirtualWord"/>) or safe physical reads
        /// (<see cref="CpuND100.ReadPhysicalWordSafe"/>).
        /// </summary>
        /// <remarks>
        /// The DAP readers above are protected, and reading SINTRAN resident symbols RAW does not
        /// work: symbol-table addresses such as those in SYMBOL-1-LIST/SYMBOL-2-LIST describe the
        /// PIT-mapped resident image, not physical memory, so a physical read of them returns zeros
        /// that look exactly like "this variable is zero". Carving code must translate.
        /// Do NOT use this for emulation logic - it bypasses normal access checks.
        /// </remarks>
        public CpuND100 Dbg_Cpu => NDcpu;

        // REAL-TIME CLOCK TIME BASE - the "rtc" setting ("Config rtc wall|ticks", or
        // "cpu config ... --rtc=wall|ticks" in a machine script).
        //
        //   wall   one clock pulse per 20 ms of host time. SINTRAN keeps real time and every wait it
        //          counts in clock pulses takes that long for the person at the terminal.
        //   ticks  one clock pulse per fixed number of CPU clock ticks, however fast the host is.
        //          Repeatable from run to run; SINTRAN's clock then runs as fast as the emulation.
        //
        // null = never configured. The clock device then keeps what ND100Memory gave it when it
        // was built: wall everywhere except MachineEnvironment.Test, where the headless tests
        // rely on tick pacing to repeat exactly.
        private bool? _rtcWallClock;

        /// <summary>The machine's real-time clock device, or null if the bus has none.</summary>
        private NDBusRTC FindRtc()
        {
            var devs = systemBus?.GetIODevices16();
            if (devs == null) return null;
            for (int i = 0; i < devs.Count; i++)
                if (devs[i] is NDBusRTC r) return r;
            return null;
        }

        /// <summary>Put the configured "rtc" time base on the live clock device, if one was configured.</summary>
        private void ApplyRtcPacing()
        {
            if (!_rtcWallClock.HasValue) return;
            NDBusRTC rtc = FindRtc();
            if (rtc != null && rtc.WallClockPacing != _rtcWallClock.Value)
                rtc.WallClockPacing = _rtcWallClock.Value;
        }

        // Task #55: opt in to DETERMINISTIC IDLE FAST-FORWARD for this machine (headless/test use
        // only). Finds the RTC on the system bus, wires the CPU's level-0 idle hook to fire the RTC
        // pulse directly, and arms the CPU flag. Everything stays default-off unless this is called,
        // so it changes behaviour ONLY for callers that opt in (the ND-5000 microword boot probe).
        // Returns false if the CPU/RTC are not available. See CpuND100.ExecuteOneClockCycleImpl and
        // NDBusRTC.TryDeterministicIdlePulse.
        public bool TryEnableDeterministicIdleSkip()
        {
            if (NDcpu == null || systemBus == null) return false;
            var devs = systemBus.GetIODevices16();
            if (devs == null) return false;
            NDBusRTC rtc = null;
            for (int i = 0; i < devs.Count; i++)
                if (devs[i] is NDBusRTC r) { rtc = r; break; }
            if (rtc == null) return false;
            NDcpu.OnIdleFastForward = () => rtc.TryDeterministicIdlePulse();
            NDcpu.IdleSkipEnabled = true;
            // Also enable the MICROWORD idle-skip (task #55) on any attached ND-5000 microword station:
            // a slow ND-500 monitor command otherwise burns ~694M idle microword ticks polling SCAN_ACCP
            // while SINTRAN prepares each octobus frame. Turning it on together with the ND-100 idle-skip
            // keeps a single opt-in switch for the boot-probe harness. No-op if no microword CPU attached.
            if (_nd5000MicrocodeCpus.Count > 0)
            {
                // RETROCORE_ND5000_UIDLESKIP=0 turns the MICROWORD idle-skip off while leaving the
                // ND-100 one alone.
                //
                // WHY (2026-09-07): on the microword round SINTRAN dies at the first `status` with
                // "Error when loading Control Store" + "ND-500(0) timeout", while the counters say
                // the transport is healthy - 256 ACCP commands, ALL answered, microprogram running,
                // microcode executing at Mpc=0o24720. That Mpc is the IDLE ANCHOR (0x29D0, the top
                // of the 0x29B8..0x29D0 range in IsMicrowordIdleAnchor), so the microcode is
                // idle-polling rather than stuck - it is simply not picking the work up in time.
                //
                // The throttle is the obvious suspect and its OWN comment records this exact
                // failure once before: "with only an AFLAG guard, status hung >13min because the
                // 3RMICV watchdog activates via X5ACT - NOT an AFLAG bit - and got answered up to a
                // divisor late". The guard was extended for that, but a watchdog timeout on a
                // throttled idle poll is the same shape, so it must be ruled in or out by
                // measurement rather than by re-reading the guard.
                // NOTE: `Environment` is a MachineEnvironment in this class, so the BCL type must be
                // fully qualified here.
                bool uIdleSkip = System.Environment.GetEnvironmentVariable("RETROCORE_ND5000_UIDLESKIP") != "0";
                var uItems = new Nd5000MicrocodeCpuAttachment[_nd5000MicrocodeCpus.Count];
                _nd5000MicrocodeCpus.Values.CopyTo(uItems, 0);
                for (int i = 0; i < uItems.Length; i++)
                    if (uItems[i]?.Station != null)
                        uItems[i].Station.MicrowordIdleSkipEnabled = uIdleSkip;
            }
            return true;
        }

        /// <summary>
        /// Address wrap mask for a DAP memory reference: physical addresses are 24 bits
        /// (bank &lt;&lt; 16 | offset), while the virtual spaces (ispace/dspace/bare) are the
        /// 16-bit logical address a page table translates. Using 0xFFFF for phys: silently
        /// wrapped every bank &gt; 0 read back into bank 0 (e.g. phys:0x3F400 read 0xF400).
        /// </summary>
        /// <param name="reference">Decoded memory reference.</param>
        /// <returns>0xFFFFFF for phys:, 0xFFFF for the virtual spaces.</returns>
        private static uint DapAddressMask(DapMemoryReference reference)
        {
            return reference.Space == DapAddressSpace.Physical ? 0xFFFFFFu : 0xFFFFu;
        }

        /// <summary>
        /// Read one word for DAP, resolving the address space and program level.
        /// </summary>
        /// <param name="reference">Decoded memory reference.</param>
        /// <param name="wordAddress">Word address to read.</param>
        /// <returns>The word, or null if unmapped / unreadable.</returns>
        private ushort? DapReadWord(DapMemoryReference reference, uint wordAddress)
        {
            switch (reference.Space)
            {
                case DapAddressSpace.Physical:
                    return NDcpu.ReadPhysicalWordSafe(wordAddress);

                case DapAddressSpace.DSpace:
                    return NDcpu.Dbg_ReadVirtualWord(wordAddress, useAPT: true, pil: reference.Pil);

                case DapAddressSpace.ISpace:
                case DapAddressSpace.Virtual:
                default:
                    // Default (bare) address resolves to I-space, matching nd100x.
                    return NDcpu.Dbg_ReadVirtualWord(wordAddress, useAPT: false, pil: reference.Pil);
            }
        }

        /// <summary>
        /// Read memory through the requested address space / program level.
        /// </summary>
        /// <param name="reference">Decoded memory reference (space, PIL, word address).</param>
        /// <param name="byteCount">Bytes requested by the client.</param>
        /// <param name="unreadableBytes">Receives the number of bytes that could not be read.</param>
        /// <returns>Big-endian bytes of the words read.</returns>
        protected byte[] DapReadMemorySpace(DapMemoryReference reference, int byteCount, out int unreadableBytes)
        {
            if (byteCount < 0) byteCount = 0;

            byte[] data = new byte[byteCount];
            unreadableBytes = 0;

            int wordCount = byteCount / 2; // two bytes per ND-100 word; an odd trailing byte stays 0

            for (int i = 0; i < wordCount; i++)
            {
                // phys: addresses are 24-bit (bank<<16 | offset); only the virtual spaces are
                // 16-bit. Masking physical reads to 16 bits silently wrapped e.g. phys:0x3F400
                // to 0xF400 and returned the wrong memory - a debugger lying is worse than an error.
                uint addr = (uint)((reference.Address + i) & DapAddressMask(reference));
                ushort? word = DapReadWord(reference, addr);

                if (word == null)
                {
                    // Unmapped page. Leave the bytes zero and report them as unreadable, rather than
                    // failing the whole request -- a partially mapped range is normal under SINTRAN.
                    unreadableBytes += 2;
                    continue;
                }

                data[i * 2] = (byte)(word.Value >> 8);   // ND-100 is BIG ENDIAN
                data[i * 2 + 1] = (byte)(word.Value & 0xFF);
            }

            // An odd byteCount cannot be satisfied from whole words.
            if ((byteCount & 1) != 0) unreadableBytes++;

            return data;
        }

        /// <summary>
        /// Write memory through the requested address space / program level.
        /// </summary>
        /// <param name="reference">Decoded memory reference (space, PIL, word address).</param>
        /// <param name="data">Big-endian bytes to write.</param>
        /// <param name="bytesWritten">Receives the number of bytes actually written.</param>
        /// <returns>True if at least one word was written.</returns>
        protected bool DapWriteMemorySpace(DapMemoryReference reference, byte[] data, out int bytesWritten)
        {
            bytesWritten = 0;
            if (data == null || data.Length == 0) return false;

            int wordCount = data.Length / 2; // a trailing odd byte is dropped: a half word is not writable

            for (int i = 0; i < wordCount; i++)
            {
                ushort word = (ushort)((data[i * 2] << 8) | data[i * 2 + 1]); // BIG ENDIAN
                // Same 24-bit rule as DapReadMemorySpace: phys: must not wrap at 64KW.
                uint addr = (uint)((reference.Address + i) & DapAddressMask(reference));

                bool ok;
                switch (reference.Space)
                {
                    case DapAddressSpace.Physical:
                        ok = NDcpu.Dbg_WritePhysicalWord(addr, word);
                        break;

                    case DapAddressSpace.DSpace:
                        ok = NDcpu.Dbg_WriteVirtualWord(addr, word, useAPT: true, pil: reference.Pil);
                        break;

                    case DapAddressSpace.ISpace:
                    case DapAddressSpace.Virtual:
                    default:
                        ok = NDcpu.Dbg_WriteVirtualWord(addr, word, useAPT: false, pil: reference.Pil);
                        break;
                }

                if (!ok) break; // unmapped page - stop here and report how far we got
                bytesWritten += 2;
            }

            return bytesWritten > 0;
        }

        /// <summary>
        /// Disassemble through the requested address space / program level.
        ///
        /// Instructions are fetched word by word through the selected page table rather than through
        /// the CPU's own fetch path, because the CPU fetch path translates via the CURRENT level and
        /// raises page faults -- neither of which is acceptable while merely inspecting code.
        /// </summary>
        /// <param name="reference">Decoded memory reference (space, PIL, word address).</param>
        /// <param name="instructionCount">Number of instructions to decode.</param>
        /// <returns>Word-address-to-text map of decoded instructions.</returns>
        protected Dictionary<uint, string> DapDisassembleSpace(DapMemoryReference reference, int instructionCount)
        {
            var result = new Dictionary<uint, string>();
            if (instructionCount <= 0) return result;

            for (int i = 0; i < instructionCount; i++)
            {
                // Same 24-bit rule as DapReadMemorySpace: phys: must not wrap at 64KW.
                uint addr = (uint)((reference.Address + i) & DapAddressMask(reference));

                ushort? word = DapReadWord(reference, addr);
                if (word == null)
                {
                    result[addr] = "<unmapped>";
                    continue;
                }

                result[addr] = NDcpu.DisassembleWord(addr, word.Value);
            }

            return result;
        }

        // The shared debugger (IMachineDebugMemory) hands every memory read, write and disassembly to
        // this machine, with the address space and the program level it was asked for.

        /// <inheritdoc/>
        public byte[] ReadDebugMemory(DapMemoryReference reference, int byteCount, out int unreadableBytes)
        {
            return DapReadMemorySpace(reference, byteCount, out unreadableBytes);
        }

        /// <inheritdoc/>
        public bool WriteDebugMemory(DapMemoryReference reference, byte[] data, out int bytesWritten)
        {
            return DapWriteMemorySpace(reference, data, out bytesWritten);
        }

        /// <inheritdoc/>
        public Dictionary<uint, string> DisassembleDebugMemory(DapMemoryReference reference, int instructionCount)
        {
            return DapDisassembleSpace(reference, instructionCount);
        }

        #endregion
    }
}
