//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// The M1 bridge: ties ONE CpuND500 to ONE Nd500MicrocodeServicer so that
    /// real code can be downloaded AND run (phase R1/M1 of the integration
    /// architecture). It plays the microcode's role at both seams:
    ///
    ///   servicer -> CPU (INd500ProcessHost): a start-class MICFU loads the
    ///   process context from the 21B (3WREG) register image the servicer
    ///   stashed (the LOAD-SWAPPER chain is 21B regs -> 23B 3START, catalog
    ///   7c/7d) and arms/wakes the CPU. The activation message stays WAITING -
    ///   the microcode's CNTXTLOAD -> EXECUTE, answer at the next stop.
    ///
    ///   CPU -> servicer (IMonitorCallSink): a segment-31 CALLG (MON call)
    ///   reads the parameter VALUES from CPU virtual memory (the microcode's
    ///   inline arg copy [V pseudocode 3.8]) and answers the process's own
    ///   activation message with the MOCALL stop record - real SINTRAN on the
    ///   ND-100 then services the call; the emulated MON layer is disabled
    ///   outright while this bridge is attached (mode policy 2026-07-17).
    ///
    /// THREADING (architecture §3.2): both callbacks run on the CPU's thread -
    /// OnStartProcess synchronously from the servicer's ProcessMessage (which
    /// the CPU thread drives via the doorbell/park hooks), OnMonitorCall
    /// synchronously from the instruction stream. In non-threaded deterministic
    /// mode (tests), the caller drives RunUntilStop itself after activation.
    /// One bridge per CPU instance; up to 4 such pairs per machine.
    /// </summary>
    public sealed partial class Nd500CpuProcessBridge : INd500ProcessHost, IMonitorCallSink, ITrapSink
    {
        private readonly CpuND500 cpu;
        private readonly Nd500MicrocodeServicer servicer;

        // D4 swapper-mapping: install the swapper's PSEG/DSEG MMU mapping exactly once, on the
        // first ND500 23B 3START. SINTRAN's 21B image sets P but carries no segment descriptor,
        // so without this the CPU fetches unmapped memory (executes 0x55 garbage and traps).
        // The mapping is built from SINTRAN's own page tables (see DeriveSwapperRegions) and is
        // reused for the domain swap-in.
        private bool _swapperMapped = false;

        // Set once the capability tables have been snapshotted at a page fault, so the
        // dump costs one line per run instead of one per repeated fault.
        private bool _capsDumpedAtFirstFault = false;

        // Set once the swap-fifo header scan has run, so it costs one line per run.
        private bool _fifoScanned = false;



        /// <summary>
        /// Wires both directions: servicer.ProcessHost and cpu.MonitorCallSink.
        /// Attaching the sink is what disables the emulated SINTRAN MON layer.
        /// </summary>
        public Nd500CpuProcessBridge(CpuND500 cpu, Nd500MicrocodeServicer servicer)
        {
            this.cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            this.servicer = servicer ?? throw new ArgumentNullException(nameof(servicer));
            servicer.ProcessHost = this;
            cpu.MonitorCallSink = this;
            cpu.TrapSink = this;
            cpu.MessageLock = servicer.MessageLock;
            cpu.OnRunThreadStillParked = () =>
            {
                this.servicer.WriteCurrentProcess(-1);
                ReleaseDeferredMessages();
                if (_walkAgainAtPark)
                {
                    // A walk ended early because it had started a process; that process has
                    // now stopped, so the messages left in the queue are served.
                    _walkAgainAtPark = false;
                    this.servicer.RequestQueueWalk();
                }
            };
            cpu.OnPreempt = PreemptLoadedProcess;

            // RIOM source addresses arriving over the 3022 are treated as ABSOLUTE ND-100 physical
            // word addresses, so the bridge adds no offset. The default `_private` is 0x40000, which
            // would relocate every transfer.
            // Basis: SINTRAN answers the swapper's MON 377B with source pointer 0x00210718, and
            // 0x210718 * 2 = 0x420E30 - the message buffer named in the 3022 MSGHDR link field.
            // CAVEAT [OPEN, 2026-07-20]: that agreement is weaker than it looks. ADRZERO is the
            // ND-100's VIEW of the shared window, so an ND-100 physical address inside 5MPM says
            // nothing about the ND-500 logical mapping - the two numbers are in different address
            // spaces and the match may be coincidence. Nothing in the carve tree establishes whether
            // the swapper's message buffer is private or shared memory (the one doc claiming
            // "private" derives it from the RIOM manual text, i.e. circularly). Treat this as an
            // emulator CONVENTION, not a derived fact; it has also never been observably confirmed,
            // because the source reads zero either way in the runs so far.
            // RESOLVED 2026-07-29 - the CAVEAT above is settled, and the answer is that the
            // convention is TRANSPORT-SPECIFIC, so it must not be a constant here at all.
            //
            // SINTRAN produces every ND-100-side pointer it hands the ND-500 (mailbox LINK,
            // X5BEX, the swapper's HSWPI, and RIOM's <ND-100 addr>) through the SAME converter,
            // CNVWADR. What that converter emits differs by interface:
            //   - ND500 3022 : a 24-bit ND-100 physical WORD address   -> 2 bytes per unit
            //   - octobus/5MPM : a BYTE offset inside the 5MPM window    -> 1 byte per unit
            //
            // The servicer ALREADY encodes exactly this rule for the RESIRD/RESIWR block copies
            // (ResolvePhysicalCopyAddress). Deriving base and scale from that function rather
            // than restating the rule keeps one source of truth: the copy engine and the CPU's
            // RIOM cannot drift apart, and a future third transport only has to be taught once.
            //
            // Only the SCALE comes from that function. The BASE is 0 in both cases, and the
            // difference is a genuine address-space distinction, not an oversight:
            //   - ResolvePhysicalCopyAddress is consumed by the SERVICER, which reads ND-100
            //     memory through IServicerHost, so it needs the emulator byte address of the
            //     window (Nd500AddressBase).
            //   - the CPU reads through its OWN physical path, where "ND-500 address 0 = the MPM
            //     window start" (RouteToMpm). A window-relative offset is ALREADY an ND-500
            //     physical address there, so adding the window base again would overshoot by
            //     4 MB into unbacked local memory - which is exactly the zeros we measured.
            // So: scale is derived (1 octobus / 2 ND500), base is 0.
            uint mapScale = servicer.ResolvePhysicalCopyAddress(1) - servicer.ResolvePhysicalCopyAddress(0);
            // ...and the BASE is derived from the same resolver rather than assumed to be 0.
            //
            // CORRECTION 2026-08-23 (measured). The paragraph above concluded "base is 0 in
            // both cases". That is right for the octobus, where ResolvePhysicalCopyAddress is
            // `Nd500AddressBase + addr` and the raw operand is ALREADY a window-relative byte
            // offset - adding the base again would indeed overshoot. It is WRONG for the
            // ND500 3022, where the resolver is `addr << 1` and the result is an ABSOLUTE
            // ND-100 byte address. The CPU reads through RouteToMpm, where ND-500 address 0 is
            // the window START, so for ND500 the window base has to come OFF, not stay on.
            //
            // Left at 0, the swapper's single RIOM mapped source 0x00210718 to 0x00420E30 -
            // 4 MB into an 8 MB window, backed but never written - so it transferred zeros and
            // SINTRAN printed "Fatal error from Swapper". Correct target: 0x00000E30.
            //
            // One formula covers both transports, so no generation test is needed here:
            //     windowBase = Nd500AddressBase - Resolve(0)
            //   ND500 : 0x420000 - 0        = 0x420000  (subtract the window base)
            //   octobus : 0x420000 - 0x420000 = 0         (subtract nothing - unchanged)
            // Deriving it keeps the copy engine and the CPU's own path from drifting apart,
            // exactly as the scale above already does.
            int mapWindowBase = (int)servicer.Host.Nd500AddressBase - (int)servicer.ResolvePhysicalCopyAddress(0);
            cpu.SetND100AddressMapping(0, mapScale, mapWindowBase);
        }

        /// <summary>
        /// Detach both seams (the servicer falls back to the pre-CPU
        /// immediate-answer placeholder; the CPU falls back to the emulated
        /// MON layer where compiled in).
        /// </summary>
        public void Detach()
        {
            if (ReferenceEquals(servicer.ProcessHost, this))
                servicer.ProcessHost = null;
            if (ReferenceEquals(cpu.MonitorCallSink, this))
                cpu.MonitorCallSink = null;
            if (ReferenceEquals(cpu.TrapSink, this))
                cpu.TrapSink = null;
        }

        /// <summary>
        /// 17B (3DEPR): deposit one register into the live register file.
        /// </summary>
        /// <param name="regNum">0-based ND-500 register-block index (0 = P).</param>
        /// <param name="value">The 32-bit value.</param>
        /// <returns>Always <c>true</c> - the CPU is present, so the value lands.</returns>
        /// <remarks>
        /// Goes through the SAME mapping as the 21B block image
        /// (CpuND500.DepositRegisterBlockValue -> ApplyRegisterBlockValue), so a single
        /// deposit and a block image can never disagree about what "register n" means.
        /// </remarks>
        public bool OnDepositRegister(int regNum, uint value)
        {
            cpu.DepositRegisterBlockValue(regNum, value);
            return true;
        }

        /// <summary>
        /// 20B (3RREG): read one register from the live register file. Task #14. Goes through the
        /// SAME mapping as the 21B block image / 17B deposit (CpuND500.ExtractRegisterBlockValue is
        /// the exact inverse of ApplyRegisterBlockValue), so a live read and a block write can never
        /// disagree about what "register n" means.
        /// </summary>
        /// <param name="regNum">0-based ND-500 register-block index (0 = P).</param>
        /// <param name="value">The register's current 32-bit value.</param>
        /// <returns>Always <c>true</c> - the CPU is present, so the read is live.</returns>
        public bool OnExamineRegister(int regNum, out uint value)
        {
            value = cpu.ExtractRegisterBlockValue(regNum);
            return true;
        }

        /// <summary>
        /// Which process's registers the CPU is currently holding - the microcode's AM#10.
        /// -1 until the first start, so the first switch has nothing to save.
        /// </summary>
        private int _loadedX5Cpu = -1;
    }
}
