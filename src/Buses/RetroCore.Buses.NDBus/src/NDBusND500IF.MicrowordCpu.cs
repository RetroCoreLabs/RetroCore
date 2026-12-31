//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The microcode processor, when that one is attached to the card.
    public partial class NDBusND500IF
    {
        // ── Milestone 4: the MICROWORD engine behind this 3022 ──────────────
        // When a CpuND500UCAdapter is attached, the ND-100 activate drives the
        // REAL CONT-STORE-10611 microcode instead of the C# servicer: the
        // adapter implements the UC package's ITagOutSink against the seams
        // below, and ExecuteND500Operation delegates to it. The servicer and
        // the SimulatedND500 stay constructed but inert (nothing routes
        // activates to them while the adapter is attached).
        private RetroCore.Buses.NDBus.CpuND500UCAdapter microwordAdapter;

        /// <summary>The attached microword adapter, or null (servicer mode).</summary>
        public RetroCore.Buses.NDBus.CpuND500UCAdapter MicrowordAdapter => microwordAdapter;

        /// <summary>
        /// ONE-CALL wiring for the MICROWORD engine (milestone 4): attach a
        /// <c>CpuND500UC</c> (loaded with its control-store image) behind this
        /// 3022. The adapter implements the engine's TAG-OUT dataway against
        /// this card's real MAR/STATUS/CONTROL + ND-100 memory path, and the
        /// activate (LCON5 bit 2) wakes the real microcode, which runs in the
        /// clocks of the card (<see cref="Clock()"/>).
        /// MCLR5 / programmed clear / RETG5 micro-start rerun the init path.
        /// </summary>
        /// <param name="cpu">The microword engine (control store loaded).</param>
        /// <param name="runInitToIdle">
        /// True (default) = run the real power-on init path to IDLE now (61
        /// ticks on CONT-STORE-10611); false = leave the engine at CS 0 and let
        /// the caller clock it.
        /// </param>
        /// <returns>The adapter (trace hook, engine access, diagnostics).</returns>
        public RetroCore.Buses.NDBus.CpuND500UCAdapter AttachMicrowordCpu(
            RetroCore.CPU.Microcode.ND500UC.CpuND500UC cpu, bool runInitToIdle = true)
        {
            microwordAdapter = new RetroCore.Buses.NDBus.CpuND500UCAdapter(cpu, this);
            // An EMPTY control store attaches with STATUS = 0, NOT with 5CLOST
            // (bit 9) set. MEASURED (milestone 16, 2026-08-17): booting the
            // SINTRAN-L BIGDISK0 image with bit 9 up at power-on makes @ND-500
            // answer NO SUCH FILE NAME - SINTRAN treats it as "no usable
            // ND-500" before ever reaching the ECSLOAD path. The servicer
            // world always presented 0 here and SINTRAN performs its CS load
            // on first monitor contact regardless (A1 rung, mon-ladder
            // captures), so 0 is the boot-compatible truth; 5CLOST keeps its
            // documented role on the RETG5 stop/start path only. The MicroStart
            // guard below simply skips running an unloaded store.
            if (microwordAdapter.ControlStoreLoaded && runInitToIdle)
            {
                microwordAdapter.MicroStart();
            }
            return microwordAdapter;
        }

        private const int NanosecondsPer20Ms = 20_000_000;

        private int _clockRemainder;    // of the division by the clocks in 20 ms

        /// <summary>
        /// One clock of the card. The microcode CPU, when it runs, gets the time that the clock stands for.
        /// </summary>
        /// <remarks>
        /// <para>The CPU has its own clock and works beside the ND-100. Here both share one thread, so the ND-100 does one instruction, and
        /// then the CPU does the words that fit in the time of that instruction.</para>
        /// <para>The host time that the CPU takes is hidden from a real-time clock that follows the host
        /// (<see cref="PauseHostClock"/>): on the original machine it is no time of the ND-100.</para>
        /// </remarks>
        public override void Clock()
        {
            base.Clock();
            if (microwordAdapter == null || !microwordAdapter.Running || MicrowordClockStopped)
            {
                return;
            }

            int time = NanosecondsPer20Ms + _clockRemainder;
            _clockRemainder = time % NDBusRTC.TicksPer20Ms;
            PauseHostClock?.Invoke();
            try
            {
                microwordAdapter.GiveTime(time / NDBusRTC.TicksPer20Ms);
            }
            catch (Exception ex)
            {
                // Something the CPU does not have yet. It must not stop the ND-100: the CPU stands where it was, and the trace says why.
                microwordAdapter.Running = false;
                Trace3022($"  MICROWORD CPU THREW: {ex.GetType().Name}: {ex.Message} " +
                          $"(engine parked at Mpc={Convert.ToString(microwordAdapter.Cpu.State.Mpc, 8)}B)");
            }
            finally
            {
                ResumeHostClock?.Invoke();
            }
        }

        // ── milestone 16 gate 1: make SINTRAN's own CS load reach the engine ──
        // The 5015 (ND500ControlII) accumulates SINTRAN's WA/BREAK/CNTCLK load
        // strobes in its part store; a MICRO-START (MCLR5, programmed clear, or
        // RETG5 restart) is the hardware edge where the freshly written store
        // takes effect. Track the 5015's load counter so the sync only runs
        // when SINTRAN actually wrote new content (a plain master-clear during
        // boot must NOT wipe a preloaded engine image with the empty part store).
        private long microwordCsSyncedLoadCount;

        /// <summary>
        /// Micro-start an attached microword engine, first making the 5015's
        /// control-store content live in the engine when SINTRAN has (re)loaded
        /// it since the last start. Part order MEASURED off a real SINTRAN load
        /// (P6v3, 2026-08-18): part index == CS index, so part 0 = CS0 = bits 15-0
        /// (the microcode version halfword 2973B) ... part 8 = CS8 = bits 143-128.
        /// This is the REVERSE of the file's PACKED18 byte order, which is CS8
        /// first - the loader walks the 9 halfwords from the low end. When the engine still
        /// has no microcode after the sync, 5CLOST is re-asserted - a clock
        /// "running" on an empty store is meaningless and SINTRAN's ECSLOAD gate
        /// keys off that bit.
        /// </summary>
        /// <summary>
        /// The guest's Physical Segment Table base, read out of the SINTRAN-PATCHED
        /// control store (<see cref="IServicerHost.TryGetPhysicalSegmentTableBase"/>
        /// carries the full evidence).
        /// <para>Word <c>007771B</c>'s LARG field is bits 31-0 of the 144-bit
        /// microword, which in this store's part layout is part 1 (bits 31-16)
        /// and part 0 (bits 15-0) - the same composition
        /// <see cref="MicrowordMicroStart"/> uses to build <c>mid</c>/<c>arg</c>.
        /// Verified against a measured dump: mid low halfword 0x0003, arg 0x5000,
        /// giving 0x00035000.</para>
        /// <para>Returns false until SINTRAN has actually downloaded a store, so
        /// a caller cannot mistake "not loaded yet" for "the table is at 0".</para>
        /// </summary>
        public bool TryGetPhysicalSegmentTableBase(out uint byteBase)
        {
            return TryReadPatchedLarg(0xFF9, out byteBase);     // 007771B = 4089
        }

        /// <summary>
        /// The ND-500 register block base, patched by SINTRAN into control-store
        /// word <c>007773B</c> (see
        /// <see cref="IServicerHost.TryGetContextBlockAreaBase"/>).
        /// </summary>
        public bool TryGetContextBlockAreaBase(out uint byteBase)
        {
            return TryReadPatchedLarg(0xFFB, out byteBase);     // 007773B = 4091
        }

        /// <summary>
        /// Reads the LARG literal (bits 31-0 = parts 1 and 0) out of one loaded
        /// control-store word. Returns false when no store has been downloaded or
        /// the word is still unpatched, so a caller can never mistake "not ready"
        /// for "the answer is 0".
        /// </summary>
        private bool TryReadPatchedLarg(int word, out uint larg)
        {
            larg = 0;
            if (controlII == null || controlII.ControlStoreLoadCount == 0)
            {
                return false;
            }

            uint value = ((uint)controlII.ReadControlStorePart(word, 1) << 16)
                       | controlII.ReadControlStorePart(word, 0);
            if (value == 0)
            {
                return false;
            }

            larg = value;
            return true;
        }

        private void MicrowordMicroStart()
        {
            if (microwordAdapter == null)
            {
                return;
            }

            if (controlII.ControlStoreLoadCount != microwordCsSyncedLoadCount)
            {
                // VALIDATE BEFORE COMMIT (milestone 16, measured 2026-08-18):
                // the SINTRAN-L BIGDISK packs ship (SYSTEM)CONTROL-STORE:DATA
                // that is byte-identical to MICRO-5800-B30 - the 128-bit
                // ND-5000 microcode (262144 bytes = 16384 x 16, loads run to
                // WA $38E3). Feeding that into the 144-bit engine put garbage
                // at CS 0 and the init run threw on the ND-100 IOX thread.
                // Every REAL ND500 word carries odd parity over its 144
                // bits (proven for all of CONT-STORE-10611), so a store where
                // most words FAIL odd parity is a foreign image: refuse the
                // sync, leave the engine's current store untouched, and trace
                // the refusal. The engine then keeps answering with whatever
                // it already runs - it must never execute foreign microcode.
                int words = RetroCore.CPU.Microcode.ND500UC.ControlStore.WordCount;
                int parityFails = 0;
                for (int w = 0; w < words; w++)
                {
                    int pop = 0;
                    for (int p = 0; p < ND500ControlII.CS_PARTS_PER_WORD; p++)
                    {
                        pop += System.Numerics.BitOperations.PopCount(controlII.ReadControlStorePart(w, p));
                    }
                    if ((pop & 1) == 0)
                    {
                        parityFails++;
                    }
                }

                microwordCsSyncedLoadCount = controlII.ControlStoreLoadCount;

                if (parityFails > words / 16)
                {
                    Trace3022($"  MICROWORD CS SYNC REFUSED: {parityFails}/{words} words fail 144-bit odd parity " +
                              $"- the loaded image is not ND500 microcode (SINTRAN-L packs carry the " +
                              $"128-bit MICRO-5800-B30 here); engine store left untouched");
                }
                else
                {
                    var cs = microwordAdapter.Cpu.Cs;
                    for (int w = 0; w < words; w++)
                    {
                        // PART INDEX == CS INDEX (MEASURED 2026-08-18, P6v3, from a
                        // real SINTRAN load of CONT-STORE-10611 off
                        // BIGDISK0-L-JULY.IMG). The file's PACKED18 word 0 is
                        // CS8-first: 0000 0000 0000 000C 7000 9000 0000 0198 2973.
                        // The strobes arrived at the 5015 in the REVERSE of that
                        // order - part 0 held 2973B, the microcode version word,
                        // which is CS0 (bits 15-0). So SINTRAN's loader numbers its
                        // parts the same way the hardware numbers the CS halfwords:
                        // part p = CS p. Reading parts 0..8 into hi..arg (the old
                        // code) put the version word in the TOP of hi, i.e. garbage
                        // at CS 0, and micro-start threw
                        // "COND code 0B tested at CS 0B not implemented yet".
                        // Correct word 0 after this mapping: Hi=000000000000000C,
                        // Mid=7000900000000198, Arg=2973.
                        ulong hi = ((ulong)controlII.ReadControlStorePart(w, 8) << 48)
                                 | ((ulong)controlII.ReadControlStorePart(w, 7) << 32)
                                 | ((ulong)controlII.ReadControlStorePart(w, 6) << 16)
                                 | controlII.ReadControlStorePart(w, 5);
                        ulong mid = ((ulong)controlII.ReadControlStorePart(w, 4) << 48)
                                  | ((ulong)controlII.ReadControlStorePart(w, 3) << 32)
                                  | ((ulong)controlII.ReadControlStorePart(w, 2) << 16)
                                  | controlII.ReadControlStorePart(w, 1);
                        ushort arg = controlII.ReadControlStorePart(w, 0);
                        cs.WriteWord(w, hi, mid, arg);
                    }
                    Trace3022($"  MICROWORD CS SYNC: {microwordCsSyncedLoadCount} load strobes, " +
                              $"maxWA={controlII.ControlStoreMaxLoadedWa} (0x{controlII.ControlStoreMaxLoadedWa:X4}), " +
                              $"word0 CS0 (version) = {Convert.ToString(microwordAdapter.Cpu.Cs.Arg[0], 8)}B");
                }
            }

            if (!microwordAdapter.ControlStoreLoaded)
            {
                // Still no microcode - nothing to start. STATUS stays as the
                // surrounding strobe left it (NOT bit 9: presenting 5CLOST at
                // boot makes SINTRAN drop the ND-500 outright - see
                // AttachMicrowordCpu's measured note).
                return;
            }

            try
            {
                microwordAdapter.MicroStart();
            }
            catch (Exception ex)
            {
                // An engine decode gap on a freshly synced store must NOT kill
                // the ND-100 thread (measured: it propagated into the SINTRAN
                // run loop as "Unexpected ND100 CPU exception" and froze the
                // whole boot). Trace it and leave the engine parked where it
                // stopped - the harness reads State.Mpc/TickCount to diagnose.
                Trace3022($"  MICROWORD MICRO-START THREW: {ex.GetType().Name}: {ex.Message} " +
                          $"(engine parked at Mpc={Convert.ToString(microwordAdapter.Cpu.State.Mpc, 8)}B)");
            }
        }

        #region Microword-engine register seams (used only by CpuND500UCAdapter)

        // These expose the 3022's registers to the adapter's TAG-OUT strobes
        // with the CARVED semantics (ND500-5015-MICROCODE-INTEGRATION.md §3).
        // All run on the thread of the ND-100 (IOX and Clock); STATUS
        // mutations still take _statusLock because the M1 async stop path of
        // the servicer world shares the same register (R2-1).

        /// <summary>The 24-bit MAR as an ND-100 WORD address (TAG 0/1 target).</summary>
        internal uint MicrowordMar
        {
            get => mar;
            set => mar = value & 0xFFFFFF;
        }

        /// <summary>STATUS as the microcode's TAG 2 reads it.</summary>
        internal ushort MicrowordReadStatus() => (ushort)statusRegister;

        /// <summary>
        /// STATUS as the microcode's TAG 3 writes it. A write that RAISES bit 3
        /// (ND500Finished) is the completion edge - it latches the level-12
        /// request exactly like the servicer path's SetOperationComplete, so
        /// the interrupt protocol (R2-8/R2-9 latch, IDENT clear) is identical
        /// in both modes.
        /// </summary>
        internal void MicrowordWriteStatus(ushort value)
        {
            bool finishedRose;
            lock (_statusLock)
            {
                finishedRose = (statusRegister & StatusRegisterBits.ND500Finished) == 0
                    && (value & (ushort)StatusRegisterBits.ND500Finished) != 0;
                statusRegister = (StatusRegisterBits)value;
            }
            if (finishedRose)
            {
                LatchLevel12Request();
            }
        }

        /// <summary>CONTROL as the microcode's TAG 4 reads it.</summary>
        internal ushort MicrowordReadControl() => (ushort)controlRegister;

        /// <summary>
        /// TAG 5 reset-activate: drop the CONTROL activate condition ONLY (the
        /// 2026-08-11 carve - the interface lock is NOT touched; it drops via
        /// TERM5/UNLC5 or <see cref="MicrowordUnlock"/>).
        /// </summary>
        internal void MicrowordResetActivate()
        {
            controlRegister &= ~ControlWordBits.ActivateND500Operation;
        }

        /// <summary>
        /// The pulse UNLOCK from the ND-500: it clears the flip-flop LOCKED and nothing else (3022 sheet 3, 18A), and gives no interrupt
        /// (sheet 4, 23G).
        /// </summary>
        internal void MicrowordUnlock()
        {
            ClearStatusBits(StatusRegisterBits.InterfaceLocked);
        }

        /// <summary>
        /// TAG 6: DMA-read ONE 16-bit ND-100 word (MAR convention: word
        /// address; byte = word &lt;&lt; 1, same as the servicer host seam).
        /// </summary>
        internal ushort MicrowordDmaReadWord(uint wordAddress) => ReadNd100Word(wordAddress << 1);

        /// <summary>TAG 7: DMA-write ONE 16-bit ND-100 word (word address).</summary>
        internal void MicrowordDmaWriteWord(uint wordAddress, ushort value) => WriteNd100Word(wordAddress << 1, value);

        /// <summary>STATUS bit 9 (5CLOST) - gates the activate (CS-load window).</summary>
        internal bool MicrowordClockStopped =>
            (statusRegister & StatusRegisterBits.ND500MicroClockStopped) != 0;

        #endregion
    }
}
