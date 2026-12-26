//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Named Mac IIci ROM-offset landmarks so boot tests can report progress by name
    /// instead of bare hex (e.g. <c>MacIIciRom.DiagGate</c> instead of <c>0x4293A</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Names match the renamed symbols in the Ghidra database for the <c>368CADFE</c>
    /// ROM. Values are OFFSETS into the 512 KB ROM image; the running emulator mirrors
    /// the ROM at <c>0x40800000</c>, so the live PC is <see cref="Live"/><c>(offset)</c>.
    /// Boot tests typically mask the live PC with <c>0x7FFFF</c> to recover the offset.
    /// </para>
    /// <para>See <c>DOCS/MacIIci_BIOS_POST_BootFlow.md</c> for the full boot flow and the
    /// mermaid diagrams that reference these landmarks.</para>
    /// </remarks>
    internal static class MacIIciRom
    {
        /// <summary>The high-half ROM mirror the 68030 actually executes from.</summary>
        public const uint MirrorBase = 0x40800000u;

        /// <summary>Convert a ROM offset to the live mirrored PC the CPU runs at.</summary>
        /// <param name="romOffset">Offset into the 512 KB ROM.</param>
        /// <returns>The live program-counter value (<see cref="MirrorBase"/> + offset).</returns>
        public static uint Live(uint romOffset) => MirrorBase + romOffset;

        // ── Early boot / POST ──────────────────────────────────────────────
        /// <summary>POST entry.</summary>
        public const uint PostStart = 0x0008Cu;
        /// <summary>POST main dispatch.</summary>
        public const uint PostMain = 0x02E00u;
        /// <summary>RAM-size / bank detection.</summary>
        public const uint PostRamSizeDetect = 0x04538u;
        /// <summary>POST diagnostic self-test gauntlet dispatch (D7=test#, D6=result).</summary>
        public const uint PostDiagnosticSelfTest = 0x431C0u;
        /// <summary><c>POST_RouteResult</c> — POST routing decision (normal boot vs diagnostic).</summary>
        public const uint PostRouteResult = 0x008E0u;
        /// <summary><c>POST_InitSlotMgr</c> — Slot Manager init.</summary>
        public const uint PostInitSlotMgr = 0x00A70u;
        /// <summary>POST all-pass marker.</summary>
        public const uint PostAllPass = 0x43914u;
        /// <summary>Terminal POST failure entry (D7.w = failing test).</summary>
        public const uint DiagMonFailureEntry = 0x4391Au;

        // ── Machine classifier ─────────────────────────────────────────────
        /// <summary><c>GetHardwareInfo_ClassifyMachine</c> — returns the machine box-ID in D2.w.</summary>
        public const uint ClassifyMachine = 0x02F18u;
        /// <summary><c>BuildHardwareSignature</c> — folds VIA reads into the 32-bit signature D1.</summary>
        public const uint BuildHardwareSignature = 0x0321Au;
        /// <summary><c>VIA_IER_WalkingBitProbe</c> — VIA1 IER address-decode aliasing probe.</summary>
        public const uint IerWalkingBitProbe = 0x03124u;
        /// <summary><c>HwDescriptorTable_VideoSelector</c> — 8 box-ID/class/flags records (stride 0x40).</summary>
        public const uint DescriptorTable = 0x035C0u;
        /// <summary><c>DiagBoxIdMask_3900</c> — 0x3900 mask of diagnostic box-IDs.</summary>
        public const uint DiagBoxIdMask = 0x00908u;
        /// <summary><c>DIAG_GATE</c> — moveq #0,D2 ; jmp classifier.</summary>
        public const uint DiagGate = 0x42930u;
        /// <summary>The btst inside the gate: bit = box-ID + 3, tested in <see cref="DiagBoxIdMask"/>.</summary>
        public const uint DiagGateBtst = 0x4293Au;
        /// <summary>NORMAL-boot path (clears D6/D7, jmp 0x4132E).</summary>
        public const uint NormalBootPath = 0x4295Au;
        /// <summary>DIAGNOSTIC entry — jmp to the SCC Test-Manager monitor.</summary>
        public const uint DiagMonEntry = 0x43D94u;
        /// <summary>DiagMon monitor anchor (the permanent diagnostic poll loop).</summary>
        public const uint DiagMonMonitor = 0x43D98u;

        // ── 68030 MMU / page-table build ───────────────────────────────────
        /// <summary><c>MMU_Init_68030_AddressTranslation</c> — pmove CRP.</summary>
        public const uint MmuInit = 0x042FEu;
        /// <summary><c>MMU_LoadCrpTcAndEnable</c> — pmove CRP/TC, translation goes live.</summary>
        public const uint MmuLoadCrpTcEnable = 0x04B86u;
        /// <summary><c>VmBuild_WalkInstalledRamDescriptors</c> — RAM (addr,size) list, MMU off.</summary>
        public const uint VmWalkInstalledRam = 0x04508u;
        /// <summary><c>VmBuild_BumpAlloc</c> — page-table pool allocator.</summary>
        public const uint VmBumpAlloc = 0x048D6u;
        /// <summary><c>VmBuild_AppendFrameListEntry</c> — frame-list builder.</summary>
        public const uint VmAppendFrameList = 0x04914u;
        /// <summary><c>VmBuild_WritePageDescriptorFromFrameList</c> — leaf descriptor writer.</summary>
        public const uint VmWritePageDescriptor = 0x04AD4u;

        // ── Slot Manager / built-in video ──────────────────────────────────
        /// <summary><c>Slot_FindAndExecSExecBlock</c> — Slot Manager sExec for built-in video.</summary>
        public const uint SlotFindExecSExec = 0x05C3Au;
        /// <summary>The _SlotManager trap (A06E sel 5) call site.</summary>
        public const uint SlotMgrTrap = 0x05C44u;
        /// <summary>JSR (A2) into the built-in-video sExec block.</summary>
        public const uint SlotJsrSExec = 0x05C58u;
        /// <summary><c>BuiltinVideo_sExec_Main</c> — built-in-video init.</summary>
        public const uint BuiltinVideoSExec = 0x7ECA2u;
        /// <summary>The montype decode (reads the 3-bit sense from low-mem global 0x0CB3).</summary>
        public const uint MontypeDecode = 0x7ED42u;

        // ── Built-in video init (Phase 6) ──────────────────────────────────
        /// <summary><c>Phase40_VideoInit</c> — video init phase.</summary>
        public const uint Phase40VideoInit = 0x05DE0u;
        /// <summary><c>Video_ScanNuBusSlots</c> — scan slots for video.</summary>
        public const uint VideoScanNuBusSlots = 0x05E48u;
        /// <summary><c>Video_ConfigureDisplay</c> — configure the display.</summary>
        public const uint VideoConfigureDisplay = 0x061A0u;
        /// <summary><c>Video_SetupFramebuffer</c> — set up the framebuffer.</summary>
        public const uint VideoSetupFramebuffer = 0x0680Au;

        // ── OS boot + the Mac icons (Phase 2) ──────────────────────────────
        /// <summary><c>Boot_AttemptBoot</c> — entry to the OS-boot attempt (the goal gate).</summary>
        public const uint BootAttempt = 0x002FCu;
        /// <summary><c>Boot_SCSIDeviceScan</c> — scan the SCSI bus for boot devices.</summary>
        public const uint BootSCSIDeviceScan = 0x01350u;
        /// <summary><c>Boot_MountStartupVolume</c> — mount the startup volume.</summary>
        public const uint BootMountStartupVolume = 0x01460u;
        /// <summary><c>Boot_DrawWelcomeIcon</c> — draw the HAPPY MAC.</summary>
        public const uint BootDrawWelcomeIcon = 0x017DAu;
        /// <summary><c>Boot_DrawSadMacIcon</c> — draw the SAD MAC (failure + error code).</summary>
        public const uint BootDrawSadMacIcon = 0x02240u;
        /// <summary><c>Boot_LaunchSystemFile</c> — hand off to the OS.</summary>
        public const uint BootLaunchSystemFile = 0x020A4u;

        // ── SCC Universal Test-Manager (the FAILURE sink) ──────────────────
        /// <summary><c>U_TESTMANAGER</c> — Universal/serial Test-Manager main procedure.</summary>
        public const uint TestManager = 0x42790u;
        /// <summary><c>U_TMCommandLoop</c> — the SCC Test-Manager command loop the emulator stalls in.</summary>
        public const uint TestManagerCommandLoop = 0x42AA0u;

        // ── Ordered expected cold-boot sequence ────────────────────────────
        // The waypoints a HEALTHY IIci cold boot passes, IN EXECUTION ORDER (not address
        // order — the boot JMPs around). Apple MPW ROM.List names where known (see
        // DOCS/ROM_SYMBOL_MAP.md); descriptive names otherwise. The milestone tracker marks
        // each as reached on the first exact-offset match and reports the FIRST one never
        // reached as the deviation point. Sourced from DOCS/MacIIci_POST_Sequence.md +
        // DOCS/ROM_SYMBOL_MAP.md + DOCS/MacIIci_BIOS_POST_BootFlow.md.

        /// <summary>
        /// One expected cold-boot waypoint: a ROM offset plus the phase / name / role used
        /// by the milestone-sequence tests to report progress and the first deviation.
        /// </summary>
        internal readonly struct BootMilestone
        {
            /// <summary>ROM offset (live PC = <see cref="MacIIciRom.Live(uint)"/>).</summary>
            public readonly uint Offset;

            /// <summary>Boot phase label (Phase1..Phase5).</summary>
            public readonly string Phase;

            /// <summary>Apple MPW ROM.List name (or a descriptive name when none exists).</summary>
            public readonly string Name;

            /// <summary>What the routine does and its role in the boot.</summary>
            public readonly string Description;

            /// <summary>Construct a boot milestone.</summary>
            /// <param name="offset">ROM offset of the waypoint.</param>
            /// <param name="phase">Boot phase label.</param>
            /// <param name="name">Apple / descriptive symbol name.</param>
            /// <param name="description">Role of the waypoint in the boot.</param>
            public BootMilestone(uint offset, string phase, string name, string description)
            {
                Offset = offset;
                Phase = phase;
                Name = name;
                Description = description;
            }
        }

        /// <summary>
        /// The expected cold-boot waypoint sequence (in execution order). The first entry not
        /// reached during a real boot is the deviation point.
        /// </summary>
        // ORDER VERIFIED EMPIRICALLY by MilestoneSequence_FullDiagnostic (2026-06-11):
        // the steps below are the true execution order against the real ROM (a ~7.6M-instr
        // memory test sits between BuildHardwareSignature and MMU_Init; MMU translation goes
        // live at ~19.8M; Boot_AttemptBoot at ~19.94M). DIAG_GATE / U_TMENTRY0 / the 0x35C0
        // descriptor TABLE are deliberately NOT here — they are the diagnostic branch / data,
        // hit only AFTER a boot failure, and live in FailureMarkers / the rom-offset consts.
        public static readonly BootMilestone[] ExpectedBootSequence =
        {
            // ── Phase 1 — reset + POST entry ──
            new BootMilestone(0x0002Au, "Phase1", "ResetEntry",      "CPU reset vector entry; JMP into POST_Start."),
            new BootMilestone(PostStart, "Phase1", "POSTSTART",       "POST proper begins: SR=0x2700, bus RESET, CACR test, MMU disabled."),
            new BootMilestone(PostMain,  "Phase1", "UNIVERSAL",       "Main POST entry / VBR init (was POST_Main)."),

            // ── Phase 2 — machine classification ──
            new BootMilestone(ClassifyMachine,       "Phase2", "GETHARDWAREINFO",        "POST descriptor dispatch / machine classifier (returns box-ID)."),
            new BootMilestone(IerWalkingBitProbe,    "Phase2", "VIA_IER_WalkingBitProbe","VIA1 IER address-decode aliasing probe (boot-capability input)."),
            new BootMilestone(BuildHardwareSignature,"Phase2", "BuildHardwareSignature", "Folds VIA reads into the 32-bit hardware signature."),

            // ── Phase 3 — POST result routing (normal-boot branch taken here) ──
            new BootMilestone(PostRouteResult, "Phase3", "RUNDIAGS",      "POST result router: takes the NORMAL-boot branch (→ memory test, MMU)."),

            // ── Phase 4 — 68030 MMU / page-table build + enable (after the ~7.6M memory test) ──
            new BootMilestone(MmuInit,             "Phase4", "MMU_Init",                 "68030 PMMU init (pmove CRP)."),
            new BootMilestone(VmWritePageDescriptor,"Phase4", "VmBuild_WritePageDescriptor","Leaf page-descriptor writer."),
            new BootMilestone(MmuLoadCrpTcEnable,  "Phase4", "MMU_LoadCrpTcAndEnable",   "pmove CRP/TC — address translation goes LIVE."),

            // ── Phase 5 — OS boot attempt + Happy Mac ──
            // STATUS (2026-06-12): the old "derail to 0x55555555 just after MMU-enable" claim is
            // DISPROVEN. The PMMU page-table + PLOAD-ATC fixes landed, and the boot now runs ~19.5M
            // instructions of healthy late init: MMU-enable, the ~7.6M memory test, the Memory/Device
            // Manager, and the .Sony floppy-driver OPEN (reached via `jsr (A2,D1)` with A2=0x0086C3E0,
            // the .Sony DRVR in the 24-bit ROM window at logical 0x00800000+0x6C3E0). It then PARKS in
            // a tight poll loop in MMU-mapped RAM code at LOGICAL 0x000056D6 (entered ~step 19.5M;
            // last good ROM PC before the RAM code = the .Sony jsr at ROM+0x0B69A; A0=0x50F26002 = the
            // RBV). The loop never exits — the NEW blocker is whatever RBV/IO condition that RAM code
            // waits on. The Phase-5 offsets below are stale GUESSES (e.g. MMU_LoadCrpTcAndEnable=0x4B86
            // is the wrong twin — our boot runs the 0x4BD8..0x4C1E variant) and are NOT reliably hit;
            // do not treat their "NOT REACHED" as the deviation point. See memory note
            // project_maciici_scc_irq_first_divergence for the full corrected chain.
            new BootMilestone(BootAttempt,         "Phase5", "Boot_AttemptBoot",      "Entry to the OS-boot attempt — the goal gate (offset is a stale guess; boot parks at RBV poll loop logical 0x56D6 first)."),
            new BootMilestone(BootSCSIDeviceScan,  "Phase5", "FINDSTARTUPDEVICE",     "Scan the SCSI bus for a boot device."),
            new BootMilestone(BootMountStartupVolume,"Phase5","Boot_MountStartupVolume","Mount the startup volume."),
            new BootMilestone(BootDrawWelcomeIcon, "Phase5", "HAPPYMAC",              "Draw the Happy Mac — successful boot."),
        };

        /// <summary>
        /// Boot FAILURE sinks — if the CPU reaches any of these, the boot has gone wrong.
        /// Reported alongside the expected-sequence progress to classify the deviation.
        /// </summary>
        public static readonly BootMilestone[] FailureMarkers =
        {
            // DiagMonFailureEntry: a POST gauntlet test FAILED (tst.l D6; bne here). D7.w holds
            // the failing test number (the ROM's own checkpoint). Listed FIRST so the milestone
            // diagnostic snapshots D7 here — that names the exact failing hardware test.
            // Landmarks (not failures) to verify the gauntlet path: 0x434E4 = STARTTEST1 (the
            // diagnostic POST gauntlet entry POST_RouteResult jumps to for board-byte 5);
            // 0x431C0 = an early gauntlet test target.
            new BootMilestone(0x434E4u,                "Land", "GauntletEntry_434E4",   "STARTTEST1 — diagnostic POST gauntlet entry (POST_RouteResult target)."),
            new BootMilestone(PostDiagnosticSelfTest,  "Land", "GauntletTest_431C0",    "Early gauntlet test target (0x431C0)."),
            new BootMilestone(DiagMonFailureEntry,     "Fail", "DiagMonFailureEntry",   "A diagnostic POST test failed (D6!=0); D7.w = failing test number."),
            new BootMilestone(DiagMonEntry,            "Fail", "DiagMonEntry",          "Routed into the diagnostic monitor (non-boot-capable box-ID)."),
            new BootMilestone(DiagMonMonitor,          "Fail", "DiagMonMonitor",        "Permanent diagnostic poll loop."),
            new BootMilestone(TestManagerCommandLoop,  "Fail", "U_TMCommandLoop",       "SCC Test-Manager command loop (serial monitor stall, no screen)."),
            new BootMilestone(BootDrawSadMacIcon,      "Fail", "Boot_DrawSadMacIcon",   "Sad Mac (boot failure + error code)."),
        };
    }
}
