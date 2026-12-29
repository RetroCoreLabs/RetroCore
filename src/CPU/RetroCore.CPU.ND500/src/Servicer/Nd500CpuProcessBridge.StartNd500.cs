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
    // Starts a process on an ND-500, and gives the swapper its memory map.
    public sealed partial class Nd500CpuProcessBridge
    {
        /// <summary>
        /// Start-class MICFU (23B 3START / 25B 3TRACO): load the stashed 21B
        /// register image and arm the CPU. Returns false (= decline, servicer
        /// answers immediately exactly like pre-CPU) when no register image has
        /// been stashed - nothing is runnable without a context, and declining
        /// keeps every existing no-CPU flow byte-identical.
        /// </summary>
        public bool OnStartProcess(uint msgByteAddress, ushort micfu)
        {
            // A process that an activate took off the processor goes on where it was.
            if (TryResumePreempted(msgByteAddress))
                return true;

            // PAGE-IN COUPLING (HOOK 3): a 3TRACO resume of a process parked on a PS_ASI page the
            // guest swapper has not populated yet is HELD PARKED (answered, not run) instead of
            // resumed into an immediate re-fault that churns SINTRAN into NO SUCH PAGE. The wait is
            // cleared by RecheckPageinWaits once the swapper's late batch populates the PTE, so a
            // later resume proceeds. No-op unless the coupling env var is set and this exact process
            // is registered waiting (PageinGateHoldsResume returns false otherwise).
            if (micfu == (ushort)N5MicroFunction.TrapContinue && (cpu.StopMode & StopMode.WAIT) != 0
                && PageinGateHoldsResume(servicer.Messages.ReadMessageX5Cpu(msgByteAddress)))
            {
                return true;   // answered; the process stays parked until its PTE is present
            }

            // R2-6 (bus R2 review): 25B 3TRACO on a WAIT-parked process is a
            // RESUME, not a fresh start - reloading the 21B image here would
            // reset P to the swapper ENTRY POINT after every trap stop (the
            // swapper would restart from scratch after its first page-fault
            // fix). The live register state was never unloaded; just un-park.
            // ...BUT ONLY FOR THE PROCESS THE MESSAGE NAMES. Measured 2026-08-25 on the
            // gate5R write trail: this fast path un-parked whatever process the CPU happened
            // to hold, without checking X5CPU. SINTRAN sent 25B 3TRACO for the DOMAIN
            // (X5CPU=1, requester block 0x00420E30, seq #422/423) while the process parked on
            // a MON 377B was the SWAPPER (X5CPU=0) - so a trap-continue addressed to cpu-stat
            // resumed the swapper instead.
            //
            // WHY THAT IS A CONTRACT VIOLATION, not a tuning choice: the real microcode's
            // MSG_END (@017412) goes IDLE or moves to the next CHAINED message after a stop -
            // it NEVER continues the stopped process. The only route back is a fresh
            // activation carrying 24B 3MONCO (MSG_CONMC), which delivers FUNCV->X1 and
            // KFLIP->K. Measured consequence: SINTRAN issued 3 restart stamps
            // (3MONCO+3START) while the swapper ran 4 cycles. On the 4th, SINTRAN had taken
            // the EMPTY path (SWMSG HSWPI:=0, SWPIN:=0 at MP-P2-N500.NPL:136057-136062, seq
            // #430-#433) and deliberately did NOT answer - yet the swapper ran anyway, re-read
            // a function cell SINTRAN correctly never refreshed, got reason 0 = MSWFI, and
            // dispatched idx 0, which range-checks a segment id nobody set and returns 0o2067.
            //
            // Same shape as the message-routing bug fixed in 3162853bf: acting on a message
            // that belongs to another process. When the ids differ we fall through to the
            // normal path below, which performs the real context switch.
            if (micfu == (ushort)N5MicroFunction.TrapContinue && (cpu.StopMode & StopMode.WAIT) != 0
                // UNKNOWN IS NOT "DIFFERENT". _loadedX5Cpu stays -1 on paths that never
                // recorded an identity (the Samson start is one), and blocking those broke
                // SamsonTrapContinue_OnParkedProcess_ResumesInPlace_NoStaleReload - it got
                // the stale block P 0x1234 instead of the live 0x3333. So only decline when
                // we KNOW the loaded process and the message names a DIFFERENT one. Same
                // fallback shape as the message-routing fix in 3162853bf, which uses the
                // owned message when identity is known and the global one when it is not.
                // ...AND A 3TRACO NAMING ANOTHER PROCESS IS A SWITCH-AND-RESUME, NOT A DECLINE.
                // Declining outright is as wrong as resuming the wrong process: the fall-through
                // below starts from servicer.LastStartContextAddress - the block of whatever
                // started LAST, not this message's process - and never switches context, so the
                // named process is never resumed at all.
                //
                // MEASURED 2026-08-25 (gate5r-42 deadlock). The page-in COMPLETES: domain faults
                // at 0x08004BD1 (psn 11), SINTRAN serves MSWPFAULT, the swapper issues LSWPAGE
                // for segment 11, the transfer is answered K=0 "Transfer ok", the swapper writes
                // SWPST:=0 (MPM seq #134314), and SINTRAN takes LNEWSWAP's OK arm - stamping the
                // REQUESTER MICFU:=3TRACO (#134338) then N5STA:=MSGN500 (#134340), which is the
                // ND-500 wake path at MP-P2-N500.NPL:980-1006. The wake IS delivered. We ignored
                // it because the message names X5CPU=1 while the swapper (X5CPU=0) was loaded:
                // 1038 faults serviced, then 18 minutes idle with the domain parked on a page
                // that had already arrived.
                //
                // SwitchToProcessIfNeeded saves the loaded process and loads the named one, so
                // the resume lands on the right registers - the same call the monitor-call
                // restart path already makes for this exact reason.
                // (The switch itself returns at once when the named process is loaded AND this
                // CPU was the last to execute it; a copy another CPU has run since is reloaded.)
                && (_loadedX5Cpu < 0
                    || SwitchToProcessIfNeeded(servicer.Messages.ReadMessageX5Cpu(msgByteAddress))))
            {
                // The process becomes active: a trap already pending and enabled in its status
                // is taken before its next instruction. Armed before the WAIT bit is cleared
                // below. (When SwitchToProcessIfNeeded loaded another process just above,
                // StartProcessFromContextBlock has already set the stop mode to NONE.) See
                // CpuND500.TakePendingTrapAtActivation.
                // (Not any more: the switch leaves the CPU stopped - run: false -
                // so clearing WAIT below is what lets it run in both cases.)
                cpu.ArmActivationTrapCheck();
                NoteExecuting();
                cpu.SetStopMode(cpu.StopMode & ~StopMode.WAIT);
                if (cpu.RunThreadActive)
                    cpu.WakeRunThread();
                return true;
            }

            // THE PROCESS STATE COMES FROM THE CONTEXT BLOCK (2026-08-24, measured).
            //
            // SINTRAN fills the context block DIRECTLY with MICFU 14B physical copies - the
            // mechanism model records 14B used 44 times per boot for "swapper delivery + START",
            // and ResiwrLog.Count is 44 in every run - so by the time 3START arrives the block
            // already holds the complete state, P included. Dumped from the MICROWORD lane, which
            // succeeds at place-and-run, the block at phys 0x25100 reads:
            //
            //   0x25100: 08000004 08008245 08024278 08024300   reg0=P reg1=L reg2=B reg3=R
            //   0x25140: 00000002 00000000 48480003 08026198   reg16=ST1 reg18=PS reg19=TOS
            //   0x25200: 08000004                              the NEXT process, same shape
            //
            // reg0 P = 0x08000004 - the FULL virtual address, segment bits and all. There is no
            // missing segment, and nothing to take from a carve: the block has it, for EVERY
            // process. The 21B register image is a smaller, separate thing that carries P as an
            // offset only, which is why deriving the start state from it needed a segment patched
            // in afterwards - and that patch was a swapper-specific constant in a shared path.
            //
            // StartProcessFromContextBlock already exists and the Samson path already uses it;
            // the ND500 path was the odd one out. Same helper, same behaviour, every program.
            // DECLARE THE DIT BASE BEFORE STARTING, IF THE MAILBOX TAUGHT US ONE.
            //
            // [standoff sections 160/161] StartProcessFromContextBlock fills a zero THA from the
            // DIT, but only `if (regs.THA == 0 && regs.DitConfigured)` - and on the octobus lane
            // nothing ever set DitConfigured, so that load could never run and THA stayed 0 with
            // the fix in the binary. The base is not knowable at attach time (PHYSRD/PHYSWR are
            // segment-relative), but it IS knowable once a write into the trap-config block has
            // been resolved, which the servicer now records as ObservedDitBase.
            //
            // The order this depends on is MEASURED, not assumed: cache-clear, thirteen PHYSWR,
            // THEN 3START. All twelve fields are in memory before the process starts.
            //
            // DeclareDitBase, NEVER SetupDIT - SetupDIT zeroes every 256-byte PCB after setting
            // the base, which would erase the twelve fields SINTRAN had just written and
            // reproduce THA=0 exactly, reading as "the fix did nothing" rather than as a new bug.
            // That hazard is pinned by
            // TestND500_DitBaseZeroIsAValidBase.DeclaringTheBase_DoesNotEraseATableTheGuestWrote.
            //
            // Only when the CPU has no base of its own: a lane that already configured one (the
            // classic 3022 path does) keeps it, so this cannot disturb the other generation.
            // GUARD ON THE WRITE COUNT, NOT ON THE BASE VALUE.
            //
            // On the octobus lane the correct base is ZERO - the copy path addresses ND-500
            // physical memory directly, so the trap-config block really does live at 0x96..0xC7
            // of physical 0. Testing `ObservedDitBase != 0` would therefore skip in exactly the
            // case it is meant to serve, and "no base learned" and "the base is 0" are the same
            // value. The write COUNT distinguishes them, which is why it exists.
            if (servicer.ObservedDitWrites > 0 && !cpu.Registers.DitConfigured)
            {
                cpu.DeclareDitBase(servicer.ObservedDitBase);
                NoteMonCall($"  DIT BASE learned from {servicer.ObservedDitWrites} trap-config "
                            + $"write(s): 0x{servicer.ObservedDitBase:X8}");
            }

            if (servicer.LastStartContextAddress != 0
                && cpu.StartProcessFromContextBlock(servicer.LastStartContextAddress, run: false))
            {
                // PS IS THE ONE THAT DECIDES WHETHER TRANSLATION CAN WORK, so record it with the
                // source. MEASURED 2026-08-24 across seven CPU-STAT runs on the real-SINTRAN path:
                // a context-block start gives PS=3, whose process segment (PST[3]=0x00DE -> phys
                // 0x6F000) carries a coherent capability table - segment 1 resolves to PSN 2
                // (program) and PSN 1 (data), and PST[1]/PST[2] are exactly the swapper's page
                // tables at 0x6E000/0x6E800. A register-image start gives PS=10, whose segment
                // (PST[10]=0x01AC -> phys 0xD6000) names PSN 11/12 - and those PST entries do not
                // exist, which is the "PST entry 11 is ZERO" page fault.
                // So the two start paths do NOT agree about PS, and only one of them can be right.
                LastStartSourceReport =
                    $"context block @0x{servicer.LastStartContextAddress:X8} -> P=0x{cpu.regs.PC:X8} " +
                    $"PS={cpu.Registers.PS} CED={cpu.Registers.CED} CAD={cpu.Registers.CAD}";
            }
            else
            {
                // Fallback: no usable context block (StartProcessFromContextBlock returns false
                // when P reads zero, i.e. SINTRAN has not filled it). Use the 21B image, which
                // shares ApplyRegisterBlockValue with every other register path so the two can
                // never disagree about what "register n" means.
                ushort[] image = servicer.ProcessZeroRegisterImage;
                if (image == null)
                    return false;

                ushort firstReg = servicer.ProcessZeroFirstRegister ?? 0;
                if (!cpu.StartProcessFromRegisterImage(firstReg, image, run: false))
                    return false;

                // Print the RAW reg-18 halfwords this PS was decoded from, not just the result.
                // The existing carve note says "reg18 = 0x48480003 -> PS 3" (masked to 13 bits),
                // but the live register-image starts are producing PS=10, so either this image
                // carries a different reg 18 or the decode is wrong - and the derived value alone
                // cannot tell those apart. firstReg + the two halfwords settle it.
                int r18 = 18 - firstReg;
                string raw = (r18 >= 0 && r18 * 2 + 1 < image.Length)
                    ? $"0x{image[r18 * 2]:X4}{image[r18 * 2 + 1]:X4}"
                    : $"(reg 18 not in this image: firstReg={firstReg}, {image.Length} halfwords)";
                LastStartSourceReport =
                    $"21B register image (no context block) -> P=0x{cpu.regs.PC:X8} " +
                    $"PS={cpu.Registers.PS} CED={cpu.Registers.CED} CAD={cpu.Registers.CAD} " +
                    $"firstReg={firstReg} raw reg18={raw}";
            }

            // FUNCTIONAL SWAPPER (D4, 2026-07-19): the swapper (process 0, started with P in
            // SEGMENT 0 = the low logical entry 0x04) is 128-bit control-store MICROCODE on this
            // ND-5800 image - it has NO macro-code image (VERIFIED: the 14B swapper image is page
            // tables + zero data), so running the functional CpuND500 just fetches zeros and traps
            // illegal-instruction. Emulate its EFFECT instead: announce it alive via its MON 377B
            // (N5SWAP, arg VALUE=1) self-announce, which SINTRAN's SWPDECODER turns into
            // "swapper free" (catalog 7d). The real work (running an actual DOMAIN, which IS
            // macro-code in a higher segment) still goes to the CPU below.
            // Map the started process's image into the MMU from SINTRAN's OWN page tables, then run
            // the real code on the CPU. The swapper IS ordinary ND-500 executable code in its own
            // segment (NOT microcode - microcode is what "> Loading Control Store" puts in the CPU's
            // control storage); SINTRAN has already placed it in the MPM window, so there is nothing
            // to fake and nothing to inject - we only have to map it and let the interpreter run.
            // Point the MMU at SINTRAN's OWN segment table BEFORE the shadow
            // mapping, so the guest walk is what translates when it can. The
            // shadow map stays as the fallback for the case where the control
            // store carries no patched base (see InstallGuestSegmentTable).
            InstallGuestSegmentTable(servicer.LastStartContextAddress);

            if (!_swapperMapped && servicer.ResiwrLog.Count > 0)
            {
                InstallSwapperMapping();
                _swapperMapped = true;
            }

            // The CPU now holds THIS process's registers - the microcode's AM#10 := AM#22
            // (011500B). A later restart naming another process needs to know whose context to
            // save, and without this it would have nothing to save from.
            NoteLoadedProcess(servicer.LastStartX5Cpu);
            NoteExecuting();
            // Say so, so "the start path ran" and "the bridge knows a process is loaded" stop
            // being the same assumption. Standoff 256: the run reports startSeen=1 and
            // startTaken=True while the bridge still held _loadedX5Cpu=-1 at the first MON call.
            NoteMonCall($"  PROCESS START recorded: _loadedX5Cpu := {servicer.LastStartX5Cpu}");

            // The process becomes active: a trap already pending and enabled in the status it
            // was started with is taken before its first instruction. Armed here, after every
            // register of the started process is in place. See
            // CpuND500.TakePendingTrapAtActivation.
            cpu.ArmActivationTrapCheck();

            // The last step: from here on the CPU's own thread may run the process.
            cpu.SetStopMode(StopMode.NONE);

            // Threaded mode: ring the doorbell so the parked run thread starts
            // executing. Non-threaded (deterministic test) mode: RunThreadActive
            // is false and the caller drives RunUntilStop itself.
            if (cpu.RunThreadActive)
                cpu.WakeRunThread();

            return true;
        }

        /// <summary>
        /// Derive the just-started swapper's PSEG/DSEG physical extents by READING THE PAGE TABLES
        /// SINTRAN ITSELF BUILT, rather than guessing from the 14B RESIWR transfer extents.
        /// <para>
        /// Why: the earlier extent-based derivation (largest contiguous RESIWR run = PSEG) mis-mapped
        /// the swapper. Live D4 capture 2026-07-19 showed the 44 RESIWR transfers cover
        /// 0x5A000-0x6F7FF and are 40/44 pages ZERO - that is the DSEG plus the tables, NOT the code.
        /// The executable swapper sits at 0x06F800 (19 dense pages, byte-for-byte identical to
        /// SWAPPER-K01.PSEG, 38161 bytes) and was delivered by the separate "> Loading Swapper" path,
        /// so no RESIWR ever names it. But SINTRAN hands us the answer: the RESIWR page at 0x6E800
        /// holds the PROGRAM page table (PFNs 0x00DF, 0x00E0, ... and 0xDF &lt;&lt; 11 = 0x06F800) and
        /// the page at 0x6E000 holds the DATA page table (PFNs 0x0049 ... = 0x24800). So find the
        /// ascending-PFN tables and follow them.
        /// </para>
        /// No LINQ / no foreach (project rule); n is small (~44 transfers).
        /// </summary>
        /// <param name="progBase">Physical byte base of the swapper program segment (PSEG).</param>
        /// <param name="progLen">Byte length of the PSEG (pages named by its page table).</param>
        /// <param name="dataBase">Physical byte base of the swapper data segment (DSEG).</param>
        /// <param name="dataLen">Byte length of the DSEG.</param>
        /// <returns><c>true</c> when both page tables were located and classified.</returns>
        private bool DeriveSwapperRegions(out uint progBase, out uint progLen, out uint dataBase, out uint dataLen)
        {
            progBase = 0; progLen = 0; dataBase = 0; dataLen = 0;
            var log = servicer.ResiwrLog;
            int n = log.Count;
            if (n == 0) return false;

            // Walk every RESIWR page looking for a PFN TABLE: 16-bit big-endian words forming a
            // strictly ascending run w[i+1] == w[i]+1 starting at a non-zero PFN. Observed live
            // (D4 capture 2026-07-19): dest 0x6E000 = 0049 004A 004B ... and dest 0x6E800 =
            // 00DF 00E0 00E1 ... - SINTRAN builds exactly two such tables, one per segment.
            uint[] tblBase = new uint[2];    // physical byte base = pfn0 << PGSHIFT
            uint[] tblLen = new uint[2];     // pages in the ascending run << PGSHIFT
            int tblCount = 0;
            for (int i = 0; i < n && tblCount < 2; i++)
            {
                uint dest = log[i].destNd500;
                uint words = log[i].nrbyt / 2;
                if (words < 3) continue;
                uint w0 = (uint)((cpu.ReadMpmByte(dest) << 8) | cpu.ReadMpmByte(dest + 1));
                if (w0 == 0) continue;
                uint pages = 1;
                while (pages < words)
                {
                    uint off = pages * 2;
                    uint w = (uint)((cpu.ReadMpmByte(dest + off) << 8) | cpu.ReadMpmByte(dest + off + 1));
                    if (w != w0 + pages) break;
                    pages++;
                }
                if (pages < 3) continue;    // 3+ consecutive PFNs = a table, not coincidence
                tblBase[tblCount] = w0 << PgShift;
                tblLen[tblCount] = pages << PgShift;
                tblCount++;
            }
            if (tblCount != 2) return false;

            // Classify the two tables. The DATA (DSEG) table points INTO the RESIWR-written area
            // (SINTRAN DMAs the zero-initialised data pages itself); the PROGRAM (PSEG) table points
            // at memory NO RESIWR ever wrote - the swapper's executable code arrives by the separate
            // "> Loading Swapper" path, which is precisely why deriving the code base from RESIWR
            // extents produced the zero-filled DSEG instead (D4 mis-map, corrected 2026-07-19).
            int progIdx = -1, dataIdx = -1;
            for (int t = 0; t < 2; t++)
            {
                bool covered = false;
                for (int i = 0; i < n && !covered; i++)
                {
                    uint s = log[i].destNd500;
                    if (tblBase[t] >= s && tblBase[t] < s + log[i].nrbyt) covered = true;
                }
                if (covered) dataIdx = t; else progIdx = t;
            }
            if (progIdx < 0 || dataIdx < 0) return false;

            progBase = tblBase[progIdx]; progLen = tblLen[progIdx];
            dataBase = tblBase[dataIdx]; dataLen = tblLen[dataIdx];
            return true;
        }

        /// <summary>ND-500 page shift (2 KB pages) - mirrors CpuND500.PGSHIFT.</summary>
        private const int PgShift = 11;

        /// <summary>
        /// Install the just-started swapper's PSEG/DSEG MMU mapping (I/D split: fetch-only program
        /// capability + writable data capability; segment = P's top 5 bits, domain = CAD). The
        /// extents come from SINTRAN's own page tables, so the code the CPU fetches is the code
        /// SINTRAN actually placed - nothing is injected or overwritten.
        /// </summary>
        /// <summary>
        /// Point the CPU's MMU at the GUEST's own Physical Segment Table, so
        /// translation walks SINTRAN's real tables instead of falling back to
        /// the emulator's shadow capabilities.
        /// <para>WHY THIS WAS MISSING AND WHAT IT BROKE (measured 2026-08-23):
        /// nothing outside the MMU unit tests had ever set <c>PSTP</c>, so
        /// <c>TryReadGuestCapability</c>'s <c>if (PSTP == 0 || regs.PS == 0)</c>
        /// guard always failed and every access used the shadow map. That map
        /// covers segment 1 only, so a SEGMENT 0 access fell through to identity:
        /// the swapper read logical 0x18 as PHYSICAL 0x18, got the uninitialised
        /// MPM fill 0x55555555, and SINTRAN printed
        /// <c>Fatal error from Swapper, ERROR CODE 200B</c>. The microword lane
        /// translates the same address to 0x000D3018.</para>
        /// <para>Both inputs come from the machine, not from constants:</para>
        /// <list type="bullet">
        /// <item>PSTP - the SINTRAN-patched control store, see
        /// <see cref="IServicerHost.TryGetPhysicalSegmentTableBase"/>.</item>
        /// <item>PS - the per-process context block at <c>+0x48</c>, whose low
        /// halfword is the process-segment index. MEASURED: the two live
        /// processes carry AL#17 = 0x4C48000A and 0x48480003, giving PS 10 and 3,
        /// and PST entries 10 and 3 hold pages 0x16C and 0x0DE - exactly the
        /// capability-table bases (0xB6000 / 0x6F000) those processes use.</item>
        /// </list>
        /// <para>The ND500 PST is HALFWORD-indexed; see
        /// <c>CpuND500.Nd500HalfwordTables</c> for that measurement.</para>
        /// </summary>
        private void InstallGuestSegmentTable(uint contextBlockByteAddress)
        {
            if (!servicer.Host.TryGetPhysicalSegmentTableBase(out uint pstBase))
            {
                LastGuestPstReport = "no PST base available (control store not loaded, or word 007771B unpatched)";
                return;
            }

            // The servicer only knows the context address once SINTRAN has told
            // it where the register block is; until then it is 0 and reading
            // "0x48" would land on raw MPM. MEASURED before this guard existed:
            // ctx=0x000000 gave AL#17 = 0x55555555 (the MPM fill) and installed
            // PS = 21845 - nonsense that the old `ps == 0` check waved through.
            // PS is NOT read from the context block: SINTRAN delivers it in the
            // 21B START REGISTER IMAGE as reg 18, and StartProcessFromRegisterImage
            // has already loaded it (masked to 13 bits - see the case 18 comment).
            // MEASURED: reg18 = 0x48480003 -> PS 3, which is the same value the
            // microword lane carries in AL#17 while addressing PST entry 3.
            // The context block is NOT populated at first start on this lane -
            // reading 0x25100+0x48 gave 0x00000000 - so it cannot be the source.
            uint ps = cpu.Registers.PS;
            if (ps == 0 || ps >= 128)
            {
                LastGuestPstReport = $"PS={ps} from the start register image is out of range, guest walk NOT enabled";
                return;
            }

            // THE MMU READS ITS OWN FIELD, NOT Registers.PSTP. There are two
            // PSTP storage locations and they can disagree:
            //   CpuND500.MMU.cs:364  public uint PSTP;              <- ReadPstEntry uses THIS
            //   Registers.cs:848     public uint PSTP { get; set; } <- MMUConfiguration sets this
            // MEASURED: setting Registers.PSTP left the MMU reporting
            // "capability tables for CED=0 (PS=3, PSTP=0x00000000)" and the guest
            // walk stayed off. The register-write path (CpuND500.cs case PSTP)
            // also targets the MMU field, so Registers.PSTP has no reader at all -
            // which is why MMUConfiguration.ApplyToCpu never enabled the walk
            // either, and why its 4-byte stride was never exercised.
            cpu.PSTP = pstBase;

            // TABLE WIDTH IS A CPU-TYPE PROPERTY, NOT A CONSTANT. This was hardcoded to true,
            // which is right for the ND500 and wrong for an ND-5000 - and this bridge
            // is reachable on both, so the hardcode quietly told a 5000 it had halfword tables.
            //
            // ND500: halfword PST/page-table entries (bit 15 write-protect, page in
            // bits 13-0), which is what PageTableEntryStride and ReadPageTableEntry branch on.
            // ND-5000: word-wide entries - see ND-ND5000-08 Memory Management System, whose
            // translation walk reads and rewrites a PUWPT entry per access.
            //
            // The two generations differ in more than width here. On the ND500 machine PGU
            // and WIP are HARDWARE broadside buffers reached through IWIPGU/DWIPGU with DPROCC
            // bit 7 selecting which; on the ND-5000 they live in the PUWPT table in MEMORY and
            // are updated by the walk itself (ND-ND5000-08 @1 PUWPR / @3 PUWPW,
            // "PUWPT entry := LA + PGU/WIP"). Anything implementing those must branch here too,
            // not assume one mechanism for both.
            bool nd500Tables = cpu.Generation == Nd500Generation.ND500;
            cpu.Nd500HalfwordTables = nd500Tables;

            LastGuestPstReport = $"PSTP=0x{pstBase:X8} PS={ps} (from the 21B start register image), "
                + (nd500Tables ? "halfword PST (ND-500)" : "word PST (ND-5000)");
        }

        /// <summary>What the last <see cref="InstallGuestSegmentTable"/> did, or
        /// why it did nothing.</summary>
        public string LastGuestPstReport = "(InstallGuestSegmentTable never ran)";

        private void InstallSwapperMapping()
        {
            if (!DeriveSwapperRegions(out uint progBase, out uint progLen, out uint dataBase, out uint dataLen))
            {
                LastSwapperMapReport = "DeriveSwapperRegions FAILED (no two ascending-PFN page tables found) - NO mapping installed, MMU left disabled";
                return;
            }
            // The swapper is LINKED AT SEGMENT 1 (virtual base 0x08000000) - CARVED, not inferred:
            // swapper-k01-pseg.asm disassembles at base 0x08000000 and the code's own operands are
            // segment-1 addresses. Entry `init $1000441124,$44,$17504` = 0x08024254, which the deep
            // analysis pins as the run-time stack bottom (DSEG 0x24254..0x26197, 8004 bytes), and
            // `call $1000100645` = 0x080081A5 is a PSEG-internal call. Both matched our live traps
            // exactly (write 0x08024255; fetch 0x080081A5).
            // THE SEGMENT IS DERIVED FROM THE RUNNING PROCESS, never from a constant (2026-08-24).
            // P now comes from the context block SINTRAN filled, so it already carries its segment
            // bits (measured 0x08000004) and the segment number falls straight out of it. Nothing
            // here knows which program is running.
            uint progSeg = cpu.regs.PC >> 27;
            // Code and data share logical segment 1 and are told apart by the I/D split: the PROGRAM
            // capability resolves segment 1 to the PSEG, the DATA capability resolves the same
            // segment 1 to the DSEG. Both regions come from SINTRAN's own page tables, so nothing
            // here is invented - only the segment NUMBER comes from the carve.
            uint dataSegment = progSeg;
            uint dom = cpu.regs.CAD;
            cpu.MapExistingPhysicalRegion(dom, progSeg, isProgram: true, progBase, progLen, writable: false);
            if (dataLen > 0)
                cpu.MapExistingPhysicalRegion(dom, dataSegment, isProgram: false, dataBase, dataLen, writable: true);
            // CARVE-CORRECT mapping = segment 1 only (above). LIVE D4 capture (2026-07-21) pinned the
            // per-segment blockers the swapper hits at cold-start while processing an EMPTY work
            // message (RIOM read all zeros, no work pending):
            //   1) DATA SEGMENT 0, offset 10: `laddr r2.0x0A` with r2=0 -> protection violation at
            //      PC=0x0800913B ("The Swapper stopped" -> RUN "NO WELL DEFINED PROGRAM"). Only 194
            //      instructions run.
            //   2) DATA SEGMENT 13 (VA 0x6800004C), offset ~0x4C, at PC=0x0800878B: read as system
            //      data.
            // The previously-reverted "blanket map" probe (all 32 segments -> these two tables) was
            // re-run 2026-07-21 as an experiment: it PASSES blocker 1 (swapper runs 876,990
            // instructions past 0x913B) but then reads UNINITIALIZED garbage (0x55555555) from the
            // aliased segment 13 and fatal-errors -> "system error - ND-500(0) CPU locked / Fatal
            // error from Swapper". So blanket aliasing is a confirmed DEAD END: the swapper needs each
            // segment mapped to its own CORRECT physical region, not duplicates of the DSEG. Reverted.
            // NEXT: carve what data segment 0 (offset 10) and segment 13 (offset 0x4C) must resolve to
            // for the swapper (open question Q-MMU-06 / capability set). Physical page 0 is never
            // mappable (PTE bit 0 = protection, bits 31-2 = PFN, PFN==0 = not present).
            cpu.EnableProgramMMU();
            cpu.EnableDataMMU();
            LastSwapperMapReport =
                $"mapped dom={dom} progSeg={progSeg} dataSeg={dataSegment} P=0x{cpu.regs.PC:X8} " +
                $"PSEG=0x{progBase:X8}+0x{progLen:X} DSEG=0x{dataBase:X8}+0x{dataLen:X} (program+data MMU enabled)";
        }

        /// <summary>
        /// What the last <c>InstallSwapperMapping</c> actually did (or why it did nothing).
        /// Diagnostic only - a silent "no mapping" and a correct mapping are indistinguishable from
        /// the outside, and telling them apart is exactly what the D4 bring-up needs.
        /// </summary>
        public string LastSwapperMapReport = "(InstallSwapperMapping never ran)";

        /// <summary>
        /// Where the last process start took its register state from - the context block or the
        /// 21B image - and the P it produced. A start that silently fell back to the image looks
        /// exactly like one that read the block, and telling them apart is the whole point.
        /// </summary>
        public string LastStartSourceReport = "(no process started yet)";
    }
}
