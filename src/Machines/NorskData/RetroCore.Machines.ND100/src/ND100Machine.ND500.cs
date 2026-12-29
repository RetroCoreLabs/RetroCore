//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100Machine.ND500Classic.cs  (partial class - PURELY ADDITIVE)
// PURPOSE: Production wiring that couples a real ND-500 CPU onto the ND500
//          3022 bus interface (NDBusND500IF) of a running ND-100 machine - the
//          counterpart to ND100Machine.ND5000.cs, which does the same for the
//          octobus/SAMSON (ND-5000) generation.
//
// WHY A SEPARATE CALL (mirrors the octobus file's reasoning): attaching a real
// CPU flips the interface from the emulated-SINTRAN MON layer to the real
// microcode servicer + bridge, so it MUST be an explicit opt-in, not something
// that happens on device-add (which the TPE/bus-interface tests rely on staying
// in its bare state).
//
// DIFFERENCES FROM THE OCTOBUS PATH (verified against NDBusND500IF, 2026-08-02):
//  * SYNCHRONOUS threading: the ND500 ACT50 activate runs the servicer on the
//    ND-100 (IOX) thread - there is NO doorbell ring, no mailbox self-discovery,
//    no ConfigureMailbox/EnableKicks. AttachRealCpu is the whole HW-layer recipe.
//  * The 3022 card creates its 5MPM shared memory in its OWN constructor
//    (InitializeSharedMemory, DEFAULT_SHARED_MEMORY_START = 0x00420000) and
//    AttachCpu forwards it to the CPU's Port B (SetMpmMemory). So this method
//    does not touch shared memory at all - it only builds/attaches the CPU.
//  * ONE ND-500 CPU per 3022 interface (the card holds a single nd500Cpu ref),
//    so this machine keeps a single ND500 attachment (_nd500Cpu).
//
// The configured ND-500 identity (3RMICV MicroVersion / CpuParameter - Task #9)
// is applied to the card's servicer here, reusing ApplyNd500IdentityToServicer
// from ND100Machine.ND5000.cs so octobus and 3022 share one code path.
// ============================================================================

using System;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;      // SystemBusAdapter
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;     // GenericMachineMemory
using RetroCore.Buses.NDBus;      // NDBusND500IF
using RetroCore.CPU.ND500;      // CpuND500, Registers
using RetroCore.CPU.ND500.Servicer; // Nd500CpuProcessBridge, Nd500MicrocodeServicer
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;                  // Logger

namespace RetroCore.Machines.ND100
{
    public partial class ND100Machine
    {
        // The single ND-500 CPU coupled onto the ND500 3022 interface, or null. One per interface
        // (the card holds a single CPU reference); a second AttachNd500Cpu without a detach throws.
        private Nd500CpuAttachment _nd500Cpu;

        /// <summary>
        /// Read-only view of the ND500-3022 ND-500 CPU currently attached, or null if none.
        /// </summary>
        public Nd500CpuAttachment Nd500Cpu => _nd500Cpu;

        /// <summary>
        /// Couple a real ND-500 CPU onto the given ND500 3022 interface card. The CPU executes
        /// ND-500 macro code, shares the card's 5MPM window (created by the card's own constructor and
        /// forwarded to Port B by AttachCpu), and answers activate/MON/trap traffic via the microcode
        /// servicer + bridge - the production equivalent of the unit tests' AttachRealCpu recipe.
        ///
        /// OPT-IN by design (see file header): creating the ND-500 device does NOT attach a CPU.
        /// </summary>
        /// <param name="card">The 3022 interface card (NDBusND500IF).</param>
        /// <param name="startRunThread">Start the CPU's own run thread parked on IDLE/WAIT (true), or
        ///   leave it for deterministic single-thread test driving (false).</param>
        /// <param name="cpu">An already-constructed ND-500 CPU to attach (lets the caller size the CPU's
        ///   local bus for a full bring-up). Null builds a default 64 KB-scratch-bus CPU; the real code
        ///   and mailbox live in the shared 5MPM window anyway.</param>
        /// <returns>The attachment handle (CPU + card + bridge), also stored in Nd500Cpu.</returns>
        public Nd500CpuAttachment AttachNd500Cpu(
            NDBusND500IF card,
            bool startRunThread = true,
            CpuND500 cpu = null)
        {
            if (card == null)
                throw new ArgumentNullException(nameof(card));
            if (_nd500Cpu != null)
                throw new InvalidOperationException("An ND-500 CPU is already attached to the ND500 3022 interface of this machine.");

            // 1. The ND-500 CPU. If the caller did not supply one, build a default with a small LOCAL
            //    scratch bus; the real program and mailbox live in the shared 5MPM window (reached via
            //    Port B once AttachRealCpu -> AttachCpu forwards SetMpmMemory). A full bring-up passes
            //    its own CPU with a larger bus.
            if (cpu == null)
            {
                // (old: a bus adapter around the old plain memory class with 64 KB of RAM. Here the
                // bus builder makes the same: one bus with 64 KB of RAM and nothing else on it.)
                var localBus = new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 64 * 1024 - 1, "RAM").Build();
                cpu = new CpuND500(new Registers(), localBus);
            }

            // 2. HW-layer wiring: AttachCpu (TAG-OUT + Port B/SetMpmMemory) + the process bridge, then
            //    optionally start the CPU parked on IDLE (WAIT). This is the ND500 card's whole recipe
            //    - synchronous, no doorbell/mailbox (see file header).
            Nd500CpuProcessBridge bridge = card.AttachRealCpu(cpu, startRunThread);
            RegisterNd500PageWaitClock(Nd500CpuProcessBridge.PageWaitTrialIsOn);

            // 3. Push any operator-configured 3RMICV identity onto the card's servicer (Task #9/#10).
            //    Unconfigured fields leave the servicer constructor default in place.
            ApplyNd500IdentityToServicer(card.Servicer);

            var attachment = new Nd500CpuAttachment(cpu, card, bridge);
            _nd500Cpu = attachment;

            Logger.Log(
                $"[ND100] ND-500 CPU attached on ND500 3022 interface (IOX base 0x{card.NDBusAddressBase:X}), runThread={startRunThread}",
                Logger.LogLevel.Machine);

            return attachment;
        }

        /// <summary>
        /// Convenience overload: find the (single) registered ND500 3022 interface card and attach an
        /// ND-500 CPU to it. Throws if no 3022 card is present.
        /// </summary>
        public Nd500CpuAttachment AttachNd500Cpu(bool startRunThread = true)
        {
            NDBusND500IF card = FindNd500IfCard()
                ?? throw new InvalidOperationException("No ND500 3022 (ND-500) interface card is registered on this machine - add one first.");
            return AttachNd500Cpu(card, startRunThread);
        }

        /// <summary>
        /// Locate the ND500 3022 ND-500 interface card among the registered IO devices, or null if
        /// none. Same walk as FindOctobusCard - explicit loop, no LINQ.
        /// </summary>
        public NDBusND500IF FindNd500IfCard()
        {
            var deviceList = systemBus.GetIODevices16();
            if (deviceList != null)
            {
                for (int i = 0; i < deviceList.Count; i++)
                {
                    if (deviceList[i] is NDBusND500IF ifCard)
                        return ifCard;
                }
            }
            return null;
        }

        /// <summary>
        /// Cooperatively stop and detach the ND500-3022 ND-500 CPU, if one is attached. Safe to call
        /// in machine teardown/reset (no-op when nothing is attached).
        /// </summary>
        public void DetachNd500Cpu()
        {
            if (_nd500Cpu == null) return;
            _nd500Cpu.Stop();
            _nd500Cpu = null;
        }
    }

    /// <summary>
    /// Handle for the ND-500 CPU coupled onto the ND500 3022 interface: the CPU, its interface card,
    /// and the process bridge. Counterpart to Nd5000CpuAttachment (octobus).
    /// </summary>
    public sealed class Nd500CpuAttachment
    {
        /// <summary>The ND-500 macrocode CPU.</summary>
        public CpuND500 Cpu { get; }

        /// <summary>The ND500 3022 interface card servicing this CPU.</summary>
        public NDBusND500IF Card { get; }

        /// <summary>The CPU&lt;-&gt;servicer bridge (MON exit / restart / trap sinks).</summary>
        public Nd500CpuProcessBridge Bridge { get; }

        /// <summary>The microcode servicer behind the card (identity / 3RMICV lives here).</summary>
        public Nd500MicrocodeServicer Servicer => Card?.Servicer;

        internal Nd500CpuAttachment(CpuND500 cpu, NDBusND500IF card, Nd500CpuProcessBridge bridge)
        {
            Cpu = cpu;
            Card = card;
            Bridge = bridge;
        }

        /// <summary>
        /// Cooperatively stop this CPU's run thread and detach its bridge (mirrors the unit tests'
        /// TearDown: bridge.Detach + clear park hook + StopRunThread).
        /// </summary>
        public void Stop()
        {
            Bridge?.Detach();
            Cpu.OnRunThreadPark = null;
            Cpu.StopRunThread(); // cooperative flag+wake+join, per the run-thread contract
        }
    }
}
