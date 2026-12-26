//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Common;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Instruction-level diagnostics for the Xenix boots on the PC/AT: they boot a floppy,
    /// answer its prompts with Enter, then step one instruction at a time and keep the last
    /// 3000 instructions until the machine triple-faults, stops at one address, or enters a
    /// given exception handler.
    /// </summary>
    [TestFixture]
    public class PcAtXenixDiagnosticTests
    {
        /// <summary>SCO Xenix 386 2.3.4 N1 on the 386, to where it stops after Enter at "Boot :".</summary>
        [Test]
        [Explicit("diagnostic; needs the SCO Xenix 386 N1 image in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix386_Stop()
        {
            Trace(PcAtTestBios.New386(PcAtTestBios.Dtk386), "sco-xenix-386-2.3.4-n1.img", "xenix386", -1, "XENIX System V");
        }

        /// <summary>IBM PC Xenix 2.00 INSTALL on the 286, to the double fault ("TRAP 0008 in SYSTEM").</summary>
        [Test]
        [Explicit("diagnostic; needs the IBM Xenix 2.00 INSTALL image in the PC/AT Disks folder")]
        public void Diagnose_IbmXenix200_Trap8()
        {
            Trace(PcAtTestBios.New286(PcAtTestBios.Award286), "ibm-xenix-2.00-install.img", "ibmxenix", 8, "Press Enter for default", "Loaded, press Enter to start");
        }

        /// <summary>
        /// IBM PC Xenix 2.00 INSTALL on the 486 board (CS4031 chipset, AMI BIOS, drive A set to
        /// 1.2 MB in setup), to where the kernel loops after "Loaded, press Enter to start"
        /// with no banner (seen 2026-11-09 at 0028:BCD3; the 286 shows the banner there).
        /// </summary>
        [Test]
        [Explicit("diagnostic; needs the IBM Xenix 2.00 INSTALL image in the PC/AT Disks folder")]
        public void Diagnose_IbmXenix200_Stop_OnAmi486Board()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.2", null);
            try
            {
                Trace(machine, "ibm-xenix-2.00-install.img", "ibmxenixami486", -1, "Press Enter for default", "Loaded, press Enter to start");
            }
            finally
            {
                // Trace ends with Assert.Pass; the list head is printed on the way out. The
                // list the loop walks: its head is at DS:2938h, the link at DS:293Eh.
                RetroCore.CPU.Intelx86.CpuState8086 st = machine.Cpu80x86.Registers.State;
                StringBuilder head = new StringBuilder("DS=" + st.DS.ToString("X4") + " base " + st.DsBase.ToString("X8") + " limit " + st.DsLimit.ToString("X8") + "; DS:2930..294F:");
                for (uint b = 0; b < 0x20; b++)
                {
                    head.Append(' ').Append(ReadLinear(machine, st.DsBase + 0x2930 + b).ToString("X2"));
                }
                TestContext.Progress.WriteLine(head.ToString());
            }
        }

        /// <summary>
        /// IBM PC Xenix 2.00 INSTALL, on the 286 and on the 386: every change of the list head at
        /// DS:2938h-293Fh (linear address <paramref name="head"/>) after "Loaded, press Enter to
        /// start", with the instruction that made it. On the 286 the link gets set; on the 386 and
        /// 486 the walk later finds it 0.
        /// </summary>
        /// <param name="cpu">
        /// 286 or 386.
        /// </param>
        /// <param name="head">
        /// The linear address of DS:2938h, from <see cref="Diagnose_IbmXenix200_Stop_OnAmi486Board"/>.
        /// </param>
        [TestCase(286, 0u)]
        [TestCase(386, 0u)]
        [Explicit("diagnostic; needs the IBM Xenix 2.00 INSTALL image in the PC/AT Disks folder")]
        public void Diagnose_IbmXenix200_ListHead(int cpu, uint head)
        {
            PcAtMachineBase machine = cpu == 286 ? PcAtTestBios.New286(PcAtTestBios.Award286) : PcAtTestBios.New386(PcAtTestBios.Dtk386);
            Trace(machine, "ibm-xenix-2.00-install.img", "ibmxenixhead" + cpu, -1, 0, 0, 0, head, 20_000_000, null, "Press Enter for default", "Loaded, press Enter to start");
        }

        /// <summary>The QNX 4.0 demo floppy on the 386, to the triple fault after its loader reaches 100%.</summary>
        [Test]
        [Explicit("diagnostic; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Diagnose_Qnx4Demo_TripleFault()
        {
            Trace(PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232), "qnx-4.0-demo.img", "qnx4", -1, "!100%");
        }

        /// <summary>SCO Xenix 386 2.3.4 N1: every instruction from step 24769000 to 24771800, the
        /// stretch where /etc/init's main loop is entered again through a RET with a frame 0x44
        /// bytes lower than the first one, after the kernel resumed init from its page fault with
        /// CR2 = 0 (the REPE CMPSB with ESI = 0 at 003F:00001DE9, step 24546133).</summary>
        [Test]
        [Explicit("diagnostic; needs the SCO Xenix 386 N1 image in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix386_NullCompare()
        {
            Trace(PcAtTestBios.New386(PcAtTestBios.Dtk386), "sco-xenix-386-2.3.4-n1.img", "xenix386null", -1, 0, 24769000, 24771800, 0, 60_000_000, null, "XENIX System V");
        }

        /// <summary>The QNX 4.0 demo floppy on the 386, to the #GP its kernel reports as
        /// "kernel fault ldt 0 fault d+0" at 00F0:00000B3A.</summary>
        [Test]
        [Explicit("diagnostic; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Diagnose_Qnx4Demo_Gp()
        {
            Trace(PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232), "qnx-4.0-demo.img", "qnx4gp", 13, "!100%");
        }

        /// <summary>The QNX 4.0 demo floppy on the 386 with 15 MB above 1 MB: past its welcome
        /// screen (space) and keyboard menu (F1), to the page fault in its process manager that
        /// it reports as "Proc fault 1, ldt 100 ... Proc32; fault e+2" at e1:1a83b.</summary>
        [Test]
        [Explicit("diagnostic; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Diagnose_Qnx4Demo_ProcFault()
        {
            // The fault came about 316 million instructions after F1 in the boot diagnostic.
            Trace(PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232), "qnx-4.0-demo.img", "qnx4proc", 14, 0, 0, 0, 0, 500_000_000,
                new uint[] { 0x00FDB100u, 0x00022F00u }, (0x00E1UL << 32) | 0x0001A82AUL,
                "Press the spacebar to continue=> ", "Please select a keyboard=>{F1}");
        }

        /// <summary>SCO Xenix 386 2.3.4 N1 on the 386: every system call made at CPL 3 after
        /// Enter at "Boot", with its arguments and result (see <see cref="TraceSyscalls"/>).</summary>
        [Test]
        [Explicit("diagnostic; needs the SCO Xenix 386 N1 image in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix386_Syscalls()
        {
            TraceSyscalls(PcAtTestBios.New386(PcAtTestBios.Dtk386), "sco-xenix-386-2.3.4-n1.img", "xenix386", 40,
                new[] { "Boot" }, new string?[] { null }, "no stack space");
        }

        /// <summary>SCO Xenix 386 2.3.4 N1 on the 386, as <see cref="Diagnose_ScoXenix386_Syscalls"/>,
        /// plus every instruction (all levels) from the exit of mkfs (step 27684181 on
        /// 2026-11-04) to the shell's first SIGSEGV handler call (27755372): the stretch in
        /// which the shell's ESI becomes 0x40A1, a stale return address, before the fault at
        /// 003F:00004345. Written to retrocore-xenix386win-window.txt.</summary>
        [Test]
        [Explicit("diagnostic; needs the SCO Xenix 386 N1 image in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix386_ShellWindow()
        {
            TraceSyscalls(PcAtTestBios.New386(PcAtTestBios.Dtk386), "sco-xenix-386-2.3.4-n1.img", "xenix386win", 40,
                new[] { "Boot" }, new string?[] { null }, "no stack space", 27684000, 27755400);
        }

        /// <summary>SCO Xenix 386 2.3.4 N1 on the 386: every instruction from the shell's fork
        /// call (step 27445228 on 2026-11-04, with the 8042 keyboard line) to its wait call
        /// (27453203). In that stretch execute's ESP ends 4 bytes low (0187EA34 instead of
        /// 0187EA38), which later pops the fork return address 0x40A1 into ESI. Written to
        /// retrocore-xenix386fork-window.txt.</summary>
        [Test]
        [Explicit("diagnostic; needs the SCO Xenix 386 N1 image in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix386_ForkWindow()
        {
            TraceSyscalls(PcAtTestBios.New386(PcAtTestBios.Dtk386), "sco-xenix-386-2.3.4-n1.img", "xenix386fork", 40,
                new[] { "Boot" }, new string?[] { null }, "no stack space", 27445100, 27453300);
        }

        /// <summary>SCO Xenix 286 2.1.3 N1 then N2 on the 286: every system call made at CPL 3
        /// after the file-system floppy is in, with its arguments and result (see
        /// <see cref="TraceSyscalls"/>).</summary>
        [Test]
        [Explicit("diagnostic; needs the SCO Xenix 286 N1 and N2 images in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix286_Syscalls()
        {
            TraceSyscalls(PcAtTestBios.New286(PcAtTestBios.Award286), "sco-xenix-286-2.1.3-n1.img", "xenix286", 20,
                new[] { "XENIX System V", "Insert filesystem floppy" }, new string?[] { null, "sco-xenix-286-2.1.3-n2.img" }, null);
        }

        /// <summary>
        /// SCO Xenix 286 2.1.3 N1 on the 386 (DTK BIOS), where it stops after its boot line:
        /// Return at "Boot", then the place it stops - registers, the code segment's descriptor,
        /// the bytes around the stop and 300 single steps - in retrocore-xenix286on386-stop.txt.
        /// </summary>
        [Test]
        [Explicit("diagnostic; needs the SCO Xenix 286 N1 image in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix286_On386_Stop()
        {
            PcAtMachineBase machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            string n1 = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt286Machine)), "Disks", "sco-xenix-286-2.1.3-n1.img");
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(n1), "sco-xenix-286-2.1.3-n1.img"), Is.True);
            machine.Reset();
            StringBuilder r = new StringBuilder();
            bool typed = false;
            long total = 0;
            for (int c = 0; c < 600; c++)
            {
                total += machine.Run(1_000_000);
                if (!typed && ScreenHas(machine, "Boot"))
                {
                    machine.Run(2_000_000);
                    ((IInputMachine)machine).TextInput('\r');
                    typed = true;
                    r.Append("Return typed at ").Append(total).Append('\n');
                }
                if (c % 10 == 9)
                {
                    r.Append("at ").Append(total).Append(' ').Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                     .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X4")).Append(" CR0=")
                     .Append(machine.Cpu80x86.Registers.State.CR0.ToString("X4")).Append('\n');
                }
            }
            r.Append(ScreenText(machine));
            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            r.Append("after ").Append(total).Append(" CS:EIP=").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
             .Append(" linear ").Append(machine.Cpu80x86.LinearPC.ToString("X8"))
             .Append(" CR0=").Append(st.CR0.ToString("X8")).Append(" EFLAGS=").Append(machine.Cpu80x86.Registers.FLAGS.ToString("X8"))
             .Append(" GDTR=").Append(st.GdtrBase.ToString("X8")).Append('/').Append(st.GdtrLimit.ToString("X4"))
             .Append(" LDTR base=").Append(st.LdtrBase.ToString("X8")).Append('\n');
            uint d = ((st.CS & 4) != 0 ? st.LdtrBase : st.GdtrBase) + (uint)(st.CS & 0xFFF8);
            r.Append("CS descriptor:");
            for (uint i = 0; i < 8; i++)
            {
                r.Append(' ').Append(ReadLinear(machine, d + i).ToString("X2"));
            }
            r.Append('\n').Append("bytes from linear PC - 32:");
            uint pc = machine.Cpu80x86.LinearPC;
            for (uint i = 0; i < 64; i++)
            {
                if ((i & 15) == 0)
                {
                    r.Append('\n').Append((pc - 32 + i).ToString("X8")).Append(':');
                }
                r.Append(' ').Append(ReadLinear(machine, pc - 32 + i).ToString("X2"));
            }
            r.Append('\n').Append("==== 300 single steps\n");
            for (int s = 0; s < 300; s++)
            {
                r.Append(machine.Cpu80x86.LinearPC.ToString("X8")).Append(' ').Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X4"))
                 .Append(" AX=").Append(st.AX.ToString("X4")).Append(" BX=").Append(st.BX.ToString("X4"))
                 .Append(" CX=").Append(st.CX.ToString("X4")).Append(" DX=").Append(st.DX.ToString("X4"))
                 .Append(" SI=").Append(st.SI.ToString("X4")).Append(" DI=").Append(st.DI.ToString("X4"))
                 .Append(" DS=").Append(st.DS.ToString("X4")).Append(" ES=").Append(st.ES.ToString("X4"))
                 .Append(" SS:SP=").Append(st.SS.ToString("X4")).Append(':').Append(st.ESP.ToString("X4"))
                 .Append(" F=").Append(machine.Cpu80x86.Registers.FLAGS.ToString("X4")).Append('\n');
                machine.Run(1);
            }
            string path = Path.Combine(Path.GetTempPath(), "retrocore-xenix286on386-stop.txt");
            File.WriteAllText(path, r.ToString());
            TestContext.Out.WriteLine("log: " + path);
        }

        // Boot the floppy with a blank hard disk of hardDiskMb, and at each prompt in turn put
        // that prompt's floppy in A: (when it names one) and type Enter. Then single-step and
        // log every system call made at CPL 3, with its arguments and its result, until no CPL 3
        // instruction has run for 60 million steps. A Xenix program calls the kernel with a far
        // call (opcode 9A) to a selector whose descriptor is a call gate (type 4, 80286, or
        // type 0xC, 80386); 32-bit code: 9A off32 sel16, the call number in EAX, the arguments
        // as dwords above the library stub's return address; 16-bit code: 9A off16 sel16, the
        // number in AX, the arguments as words. The kernel returns with CF set on an error.
        // stopOnWrite: when not null, the trace stops when a 32-bit program's write() buffer
        // holds that text, so the fault ring ends at the failure.
        // logFrom / logTo: when logTo > 0, every instruction whose step is in that range is also
        // written, with its level, CS:EIP, code bytes and the general registers, to
        // retrocore-<tag>-window.txt, and so is every vector raised in the range.
        private static void TraceSyscalls(PcAtMachineBase machine, string floppy, string tag, int hardDiskMb, string[] prompts, string?[] swaps, string? stopOnWrite, long logFrom = 0, long logTo = 0)
        {
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            string image = Path.Combine(disks, floppy);
            Assert.That(File.Exists(image), Is.True, "The floppy image must be at " + image);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), floppy), Is.True);
            string hardDisk = Path.Combine(Path.GetTempPath(), "retrocore-sys-" + tag + "-" + System.Guid.NewGuid().ToString("N") + ".img");
            using (FileStream fs = new FileStream(hardDisk, FileMode.CreateNew))
            {
                fs.SetLength((long)hardDiskMb * 1024 * 1024);
            }
            Assert.That(machine.MountHardDiskFile(0, hardDisk), Is.True, "mount a blank " + hardDiskMb + " MB hard disk as C:");
            machine.Reset();
            for (int p = 0; p < prompts.Length; p++)
            {
                bool seen = false;
                for (int c = 0; c < 400 && !seen; c++)
                {
                    machine.Run(1_000_000);
                    seen = ScreenHas(machine, prompts[p]);
                }
                Assert.That(seen, Is.True, "prompt \"" + prompts[p] + "\"");
                machine.Run(2_000_000);
                if (swaps[p] != null)
                {
                    Assert.That(machine.MountFloppy(0, File.ReadAllBytes(Path.Combine(disks, swaps[p]!)), swaps[p]!), Is.True, "mount " + swaps[p]);
                }
                ((IInputMachine)machine).TextInput('\r');
            }

            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            StringBuilder r = new StringBuilder();
            // Faults and interrupts below 0x20 raised while the CPU was at CPL 3: the last
            // FaultRing of them, each with the step, the code bytes at CS:EIP and the data
            // segment limits, printed at the end.
            PcAtMachineBase hookMachine = machine;
            const int FaultRing = 300;
            string[] faults = new string[FaultRing];
            int faultNext = 0;
            long hookStep = 0;
            // The last CPL 3 fault, waiting for its instruction to run again: CS:EIP, ESP, step.
            bool resumeWait = false;
            ushort resumeCs = 0;
            uint resumeEip = 0;
            uint resumeEsp = 0;
            long resumeStep = 0;
            int resumeOk = 0;
            int resumeBad = 0;
            StringBuilder window = new StringBuilder();
            RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = v =>
            {
                ref RetroCore.CPU.Intelx86.CpuState8086 hs = ref hookMachine.Cpu80x86.Registers.State;
                if (logTo > 0 && hookStep >= logFrom && hookStep <= logTo)
                {
                    window.Append("    vector ").Append(v.ToString("X2")).Append(" raised at ").Append(hs.CS.ToString("X4")).Append(':').Append(hs.EIP.ToString("X8"))
                     .Append(" CR2=").Append(hs.CR2.ToString("X8")).Append('\n');
                }
                if (v < 0x20 && (hs.CS & 3) == 3)
                {
                    resumeWait = true;
                    resumeCs = hs.CS;
                    resumeEip = hs.EIP;
                    resumeEsp = hs.ESP;
                    resumeStep = hookStep;
                    StringBuilder f = new StringBuilder(200);
                    f.Append("step ").Append(hookStep).Append(" vector ").Append(v.ToString("X2")).Append(" at ").Append(hs.CS.ToString("X4")).Append(':').Append(hs.EIP.ToString("X8"))
                     .Append(" CR2=").Append(hs.CR2.ToString("X8")).Append(" ESP=").Append(hs.ESP.ToString("X8"))
                     .Append(" EAX=").Append(hs.EAX.ToString("X8")).Append(" EBX=").Append(hs.EBX.ToString("X8")).Append(" ESI=").Append(hs.ESI.ToString("X8")).Append(" EDI=").Append(hs.EDI.ToString("X8"))
                     .Append(" DS=").Append(hs.DS.ToString("X4")).Append(" lim ").Append(hs.DsLimit.ToString("X8"))
                     .Append(" ES=").Append(hs.ES.ToString("X4")).Append(" lim ").Append(hs.EsLimit.ToString("X8"))
                     .Append(" SS=").Append(hs.SS.ToString("X4")).Append(" lim ").Append(hs.SsLimit.ToString("X8")).Append(" code");
                    for (uint cb = 0; cb < 8; cb++)
                    {
                        f.Append(' ').Append(ReadLinear(hookMachine, hs.CsBase + hs.EIP + cb).ToString("X2"));
                    }
                    faults[faultNext % FaultRing] = f.ToString();
                    faultNext++;
                }
            };
            // Calls waiting for their return: the linear address after the far call, and ESP.
            const int Pending = 32;
            uint[] pRet = new uint[Pending];
            uint[] pEsp = new uint[Pending];
            uint[] pNum = new uint[Pending];
            long[] pStep = new long[Pending];
            long steps = 0;
            long lastUser = 0;
            int calls = 0;
            bool stop = false;
            try
            {
                while (!stop && steps < 600_000_000 && steps - lastUser < 60_000_000 && calls < 40000)
                {
                    if ((st.CS & 3) == 3)
                    {
                        lastUser = steps;
                        if (resumeWait && st.CS == resumeCs && st.EIP == resumeEip)
                        {
                            resumeWait = false;
                            if (st.ESP == resumeEsp)
                            {
                                resumeOk++;
                            }
                            else
                            {
                                resumeBad++;
                                if (resumeBad <= 200)
                                {
                                    r.Append("RESUME ESP CHANGED: fault at step ").Append(resumeStep).Append(' ').Append(resumeCs.ToString("X4")).Append(':').Append(resumeEip.ToString("X8"))
                                     .Append(" ESP ").Append(resumeEsp.ToString("X8")).Append(" -> ").Append(st.ESP.ToString("X8"))
                                     .Append(" (delta ").Append(((int)(st.ESP - resumeEsp)).ToString()).Append(") resumed at step ").Append(steps).Append('\n');
                                }
                            }
                        }
                        uint lin = st.CsBase + st.EIP;
                        for (int i = 0; i < Pending; i++)
                        {
                            if (pRet[i] != 0 && pRet[i] == lin && pEsp[i] == st.ESP)
                            {
                                r.Append("        = ").Append(st.CF ? "ERROR errno " + st.EAX : "0x" + st.EAX.ToString("X")).Append(" DX=").Append(st.DX.ToString("X4"))
                                 .Append("  (call ").Append(pNum[i]).Append(" from step ").Append(pStep[i]).Append(")\n");
                                pRet[i] = 0;
                            }
                        }
                        bool big = ((st.CsAccess >> 8) & 0x04) != 0;
                        uint selAt = big ? 5u : 3u;
                        ushort sel = (ushort)(ReadLinear(machine, lin + selAt) | (ReadLinear(machine, lin + selAt + 1) << 8));
                        if (ReadLinear(machine, lin) == 0x9A && IsCallGate(machine, sel))
                        {
                            calls++;
                            uint num = big ? st.EAX : st.AX;
                            r.Append("step ").Append(steps).Append(" LDTR=").Append(st.LdtrSelector.ToString("X4")).Append(" CR3=").Append(st.CR3.ToString("X8"))
                             .Append(" at ").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8")).Append(" gate ").Append(sel.ToString("X4"))
                             .Append(" call ").Append(num).Append(" (0x").Append(num.ToString("X")).Append(')');
                            if (big)
                            {
                                uint a1 = ReadDword(machine, st.SsBase + st.ESP + 4);
                                uint a2 = ReadDword(machine, st.SsBase + st.ESP + 8);
                                uint a3 = ReadDword(machine, st.SsBase + st.ESP + 12);
                                r.Append(" args ").Append(a1.ToString("X8")).Append(' ').Append(a2.ToString("X8")).Append(' ').Append(a3.ToString("X8"));
                                AppendUserText(machine, r, " s1=", st.DsBase + a1, 48);
                                if (num == 4)
                                {
                                    int before = r.Length;
                                    AppendUserText(machine, r, " buf=", st.DsBase + a2, (int)System.Math.Min(a3, 80u));
                                    stop = stopOnWrite != null && r.ToString(before, r.Length - before).Contains(stopOnWrite);
                                }
                                if (num == 59 || num == 11)
                                {
                                    // execve(path, argv, envp): argv[0..3].
                                    for (uint w = 0; w < 4; w++)
                                    {
                                        uint ap = ReadDword(machine, st.DsBase + a2 + w * 4);
                                        r.Append(" argv[").Append(w).Append("]=").Append(ap.ToString("X8"));
                                        if (ap == 0)
                                        {
                                            break;
                                        }
                                        AppendUserText(machine, r, "", st.DsBase + ap, 32);
                                    }
                                }
                            }
                            else
                            {
                                // The word arguments, and both readings of the first pointer:
                                // near (DS:w1) and far (w2:w1, large model).
                                uint sp = st.SsBase + (st.ESP & 0xFFFFu);
                                uint[] w = new uint[6];
                                r.Append(" BX=").Append(st.BX.ToString("X4")).Append(" CX=").Append(st.CX.ToString("X4")).Append(" DX=").Append(st.DX.ToString("X4")).Append(" words");
                                for (uint k = 0; k < 6; k++)
                                {
                                    w[k] = (uint)(ReadLinear(machine, sp + 2 + k * 2) | (ReadLinear(machine, sp + 3 + k * 2) << 8));
                                    r.Append(' ').Append(w[k].ToString("X4"));
                                }
                                AppendUserText(machine, r, " near=", st.DsBase + w[0], 40);
                                AppendUserText(machine, r, " far=", SegmentBase(machine, (ushort)w[1]) + w[0], 40);
                                if (num == 4)
                                {
                                    AppendUserText(machine, r, " buf-near=", st.DsBase + w[1], 60);
                                    AppendUserText(machine, r, " buf-far=", SegmentBase(machine, (ushort)w[2]) + w[1], 60);
                                }
                            }
                            r.Append('\n');
                            for (int i = 0; i < Pending; i++)
                            {
                                if (pRet[i] == 0)
                                {
                                    pRet[i] = lin + (big ? 7u : 5u);
                                    pEsp[i] = st.ESP;
                                    pNum[i] = num;
                                    pStep[i] = steps;
                                    break;
                                }
                            }
                        }
                    }
                    if (logTo > 0 && steps >= logFrom && steps <= logTo)
                    {
                        window.Append(steps).Append(" L").Append(st.CS & 3).Append(' ').Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8")).Append(' ');
                        for (uint cb = 0; cb < 7; cb++)
                        {
                            window.Append(ReadLinear(machine, st.CsBase + st.EIP + cb).ToString("X2"));
                        }
                        window.Append(" A=").Append(st.EAX.ToString("X8")).Append(" B=").Append(st.EBX.ToString("X8")).Append(" C=").Append(st.ECX.ToString("X8")).Append(" D=").Append(st.EDX.ToString("X8"))
                         .Append(" SI=").Append(st.ESI.ToString("X8")).Append(" DI=").Append(st.EDI.ToString("X8")).Append(" BP=").Append(st.EBP.ToString("X8"))
                         .Append(" SP=").Append(st.SS.ToString("X4")).Append(':').Append(st.ESP.ToString("X8")).Append('\n');
                    }
                    machine.Run(1);
                    steps++;
                    hookStep = steps;
                }
            }
            finally
            {
                RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = null;
                try { File.Delete(hardDisk); } catch (IOException) { }
            }
            r.Append("faulting instructions run again with the same ESP: ").Append(resumeOk).Append(", with a different ESP: ").Append(resumeBad).Append('\n');
            r.Append("last ").Append(FaultRing).Append(" of ").Append(faultNext).Append(" faults raised at CPL 3:\n");
            for (int i = faultNext > FaultRing ? faultNext - FaultRing : 0; i < faultNext; i++)
            {
                r.Append("  ").Append(faults[i % FaultRing]).Append('\n');
            }
            r.Append("stopped after ").Append(steps).Append(" steps, ").Append(calls).Append(" calls, last CPL 3 step ").Append(lastUser)
             .Append(", at ").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8")).Append('\n');
            string file = Path.Combine(Path.GetTempPath(), "retrocore-" + tag + "-syscalls.txt");
            try { File.WriteAllText(file, r.ToString()); } catch (IOException) { }
            if (logTo > 0)
            {
                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-" + tag + "-window.txt"), window.ToString()); } catch (IOException) { }
            }
            Assert.Pass("report: " + file);
        }

        // Whether the selector names a call gate (80286 type 4 or 80386 type 0xC, S = 0) in
        // the GDT or the current LDT, read through the descriptor tables as linear memory.
        private static bool IsCallGate(PcAtMachineBase machine, ushort sel)
        {
            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            uint tableBase = (sel & 4) != 0 ? st.LdtrBase : st.GdtrBase;
            uint tableLimit = (sel & 4) != 0 ? st.LdtrLimit : st.GdtrLimit;
            uint index = (uint)(sel & 0xFFF8);
            if (index + 7u > tableLimit)
            {
                return false;
            }
            byte access = ReadLinear(machine, tableBase + index + 5);
            int type = access & 0x1F;
            return type == 0x04 || type == 0x0C;
        }

        // The base of a segment descriptor (GDT or current LDT), for reading a far pointer.
        private static uint SegmentBase(PcAtMachineBase machine, ushort sel)
        {
            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            uint tableBase = (sel & 4) != 0 ? st.LdtrBase : st.GdtrBase;
            uint d = tableBase + (uint)(sel & 0xFFF8);
            return (uint)(ReadLinear(machine, d + 2) | (ReadLinear(machine, d + 3) << 8) | (ReadLinear(machine, d + 4) << 16) | (ReadLinear(machine, d + 7) << 24));
        }

        // Up to max printable bytes from a linear address, in quotes; stops at a zero byte.
        private static void AppendUserText(PcAtMachineBase machine, StringBuilder r, string label, uint linear, int max)
        {
            r.Append(label).Append('"');
            for (int i = 0; i < max; i++)
            {
                byte b = ReadLinear(machine, linear + (uint)i);
                if (b == 0)
                {
                    break;
                }
                r.Append(b >= 0x20 && b < 0x7F ? (char)b : (b == 10 ? '|' : '.'));
            }
            r.Append('"');
        }

        // Boot, press Enter at each prompt in turn, then step. Stops at a triple fault, when
        // CS:EIP stays the same for 2000 steps, or (vector >= 0) when CS:IP reaches the
        // protected-mode handler of that exception vector in the IDT.
        private static void Trace(PcAtMachineBase machine, string floppy, string tag, int vector, params string[] prompts)
        {
            Trace(machine, floppy, tag, vector, 0, 0, 0, 0, 60_000_000, null, prompts);
        }

        // watchEntryEip: when not 0, each time EIP reaches it the dword at SS:ESP (the
        // return address of the call that got there) is watched, and every instruction that
        // changes it is logged.
        // logFrom / logTo: when logTo is not 0, every instruction in that step range is
        // written to the report with ESP, EBP and the dword at SS:ESP.
        // watchLinear: when not 0, every change of the 8 bytes at that linear address is
        // logged with the instruction that was running and the step.
        // maxSteps: how many instructions to single-step after the last prompt before giving up.
        // watchPhysical: when not null, every change of the dword at each of these PHYSICAL
        // addresses (read straight from the bus, so a page-table entry can be watched) is
        // logged with the instruction that ran just before and the step.
        // findAt: when not 0, the first time CS:EIP (CS in the high 32 bits) equals it, physical
        // memory is searched for the 16 bytes EDI, ESI, EBP, ESP + 32 that a PUSHAD just stored
        // at SS:ESP, and every physical address holding them is logged, next to the linear
        // address SS:ESP and what the page tables map it to.
        private static void Trace(PcAtMachineBase machine, string floppy, string tag, int vector, uint watchEntryEip, long logFrom, long logTo, uint watchLinear, long maxSteps, uint[]? watchPhysical, params string[] prompts)
        {
            Trace(machine, floppy, tag, vector, watchEntryEip, logFrom, logTo, watchLinear, maxSteps, watchPhysical, 0UL, prompts);
        }

        private static void Trace(PcAtMachineBase machine, string floppy, string tag, int vector, uint watchEntryEip, long logFrom, long logTo, uint watchLinear, long maxSteps, uint[]? watchPhysical, ulong findAt, params string[] prompts)
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", floppy);
            Assert.That(File.Exists(image), Is.True, "The floppy image must be at " + image);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), floppy), Is.True);

            bool fault = false;
            string faultText = string.Empty;
            // The last 40 log lines from the CPU and the machine, printed at the end: the CPU
            // logs every fault it escalates, so the line before a triple fault names the chain.
            string[] logRing = new string[40];
            int logNext = 0;
            void Capture(Logger.CoreLogMessage m)
            {
                if (m.LogMessage.StartsWith("[8086]", System.StringComparison.Ordinal) || m.LogMessage.Contains("triple"))
                {
                    logRing[logNext % logRing.Length] = m.LogMessage.TrimEnd();
                    logNext++;
                }
                if (m.LogMessage.Contains("triple"))
                {
                    fault = true;
                    faultText = m.LogMessage.TrimEnd();
                }
            }
            Logger.LogDestination savedDst = Logger.GetDestination();
            Logger.LogLevel savedLvl = Logger.GetLogLevel();
            Logger.OnLogDebugMessage += Capture;
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.CPU);
            StringBuilder r = new StringBuilder();
            try
            {
                machine.Reset();
                // While waiting for the prompts (whole runs of 1 million instructions, not
                // single steps) the watched physical dwords are sampled after each run, so a
                // change there is placed to within a million instructions.
                uint[] promptPhys = new uint[watchPhysical == null ? 0 : watchPhysical.Length];
                long promptRuns = 0;
                for (int p = 0; p < prompts.Length; p++)
                {
                    // A prompt that starts with '!' is only waited for: no Enter is typed.
                    // "text=>keys" types the keys instead of Enter; "{F1}" .. "{F12}" there
                    // presses that function key (pressed, a short run, released).
                    bool waitOnly = prompts[p].StartsWith('!');
                    string text = waitOnly ? prompts[p].Substring(1) : prompts[p];
                    string keys = "\r";
                    int arrow = text.IndexOf("=>", System.StringComparison.Ordinal);
                    if (arrow >= 0)
                    {
                        keys = text.Substring(arrow + 2);
                        text = text.Substring(0, arrow);
                    }
                    bool seen = false;
                    for (int c = 0; c < 400 && !seen; c++)
                    {
                        machine.Run(1_000_000);
                        promptRuns++;
                        for (int w = 0; w < promptPhys.Length; w++)
                        {
                            uint pv = ReadPhysicalDword(machine, watchPhysical![w]);
                            if (pv != promptPhys[w])
                            {
                                r.Append("physical ").Append(watchPhysical[w].ToString("X8")).Append(' ').Append(promptPhys[w].ToString("X8"))
                                 .Append(" -> ").Append(pv.ToString("X8")).Append(" in prompt run ").Append(promptRuns)
                                 .Append(" (at ").Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                                 .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X8"))
                                 .Append(" CR3=").Append(machine.Cpu80x86.Registers.State.CR3.ToString("X8")).Append(")\n");
                                promptPhys[w] = pv;
                            }
                        }
                        seen = ScreenHas(machine, text);
                    }
                    Assert.That(seen, Is.True, "prompt \"" + text + "\"");
                    if (waitOnly)
                    {
                        r.Append("saw \"").Append(text).Append("\"\n");
                        continue;
                    }
                    machine.Run(2_000_000);
                    if (keys.Length > 2 && keys[0] == '{' && keys[1] == 'F' && keys[keys.Length - 1] == '}')
                    {
                        HostKey fkey = (HostKey)System.Enum.Parse(typeof(HostKey), keys.Substring(1, keys.Length - 2));
                        ((IInputMachine)machine).KeyDown(fkey);
                        machine.Run(200_000);
                        ((IInputMachine)machine).KeyUp(fkey);
                    }
                    else
                    {
                        for (int k = 0; k < keys.Length; k++)
                        {
                            ((IInputMachine)machine).TextInput(keys[k]);
                        }
                    }
                    r.Append("typed ").Append(keys.Replace("\r", "<CR>")).Append(" at \"").Append(text).Append("\"\n");
                }

                ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                // Every vector the CPU raises (faults, INT n, IRQs), with CS:EIP, CR2 and the
                // stack, into the same ring as the CPU log lines.
                PcAtMachineBase hookMachine = machine;
                StringBuilder int13 = new StringBuilder();
                // Every #PF raised in ring 0: CR2, CS:EIP, and the PDE / PTE for CR2 as the
                // page tables hold them at that moment (read through physical memory).
                StringBuilder kernelPf = new StringBuilder();
                int kernelPfCount = 0;
                int int13Reads = 0;
                // Return point of the INT 13h being single-stepped (0 = none), for the exit registers.
                uint int13RetLin = 0;
                RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = v =>
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 hs = ref hookMachine.Cpu80x86.Registers.State;
                    if (v == 0x13 && (hs.CR0 & 1) == 0)
                    {
                        if ((hs.AX >> 8) == 0x02)
                        {
                            int13Reads++;
                        }
                        else
                        {
                            int13.Append("INT 13h in  AX=").Append(hs.AX.ToString("X4")).Append(" BX=").Append(hs.BX.ToString("X4"))
                                .Append(" CX=").Append(hs.CX.ToString("X4")).Append(" DX=").Append(hs.DX.ToString("X4"))
                                .Append(" from ").Append(hs.CS.ToString("X4")).Append(':').Append(hs.EIP.ToString("X4")).Append('\n');
                        }
                    }
                    if (v == 0x0E && (hs.CR0 & 0x80000000u) != 0 && kernelPfCount < 200)
                    {
                        kernelPfCount++;
                        uint pdeAddr = (hs.CR3 & 0xFFFFF000u) + ((hs.CR2 >> 22) << 2);
                        uint pde = ReadPhysicalDword(hookMachine, pdeAddr);
                        uint pte = 0;
                        uint pteAddr = 0;
                        if ((pde & 1u) != 0)
                        {
                            pteAddr = (pde & 0xFFFFF000u) + (((hs.CR2 >> 12) & 0x3FFu) << 2);
                            pte = ReadPhysicalDword(hookMachine, pteAddr);
                        }
                        kernelPf.Append("#PF ring ").Append(hs.CS & 3).Append(" at ").Append(hs.CS.ToString("X4")).Append(':').Append(hs.EIP.ToString("X8"))
                            .Append(" CR2=").Append(hs.CR2.ToString("X8")).Append(" CR3=").Append(hs.CR3.ToString("X8"))
                            .Append(" PDE@").Append(pdeAddr.ToString("X8")).Append('=').Append(pde.ToString("X8"))
                            .Append(" PTE@").Append(pteAddr.ToString("X8")).Append('=').Append(pte.ToString("X8"))
                            .Append(" EAX=").Append(hs.EAX.ToString("X8")).Append(" ECX=").Append(hs.ECX.ToString("X8"))
                            .Append(" EDI=").Append(hs.EDI.ToString("X8")).Append(" ESI=").Append(hs.ESI.ToString("X8"))
                            .Append(" DS=").Append(hs.DS.ToString("X4")).Append(" base ").Append(hs.DsBase.ToString("X8"))
                            .Append(" ES=").Append(hs.ES.ToString("X4")).Append(" base ").Append(hs.EsBase.ToString("X8"))
                            .Append(" code");
                        for (uint cb = 0; cb < 12; cb++)
                        {
                            kernelPf.Append(' ').Append(ReadLinear(hookMachine, hs.CsBase + hs.EIP + cb).ToString("X2"));
                        }
                        kernelPf.Append(" CSbase=").Append(hs.CsBase.ToString("X8")).Append(" SS base ").Append(hs.SsBase.ToString("X8"))
                            .Append(" ESP=").Append(hs.ESP.ToString("X8")).Append(" EBX=").Append(hs.EBX.ToString("X8")).Append(" EDX=").Append(hs.EDX.ToString("X8"))
                            .Append('\n');
                    }
                    if (v < 0x20)
                    {
                        logRing[logNext % logRing.Length] = "vector " + v.ToString("X2") + " at " + hs.CS.ToString("X4") + ":" + hs.EIP.ToString("X8")
                            + " CR2=" + hs.CR2.ToString("X8") + " SS:ESP=" + hs.SS.ToString("X4") + ":" + hs.ESP.ToString("X8")
                            + " SSbase=" + hs.SsBase.ToString("X8") + " SSlim=" + hs.SsLimit.ToString("X8")
                            + " TR=" + hs.TrSelector.ToString("X4") + " base " + hs.TrBase.ToString("X8") + " lim " + hs.TrLimit.ToString("X")
                            + " depth=" + hs.FaultDepth;
                        logNext++;
                    }
                };
                const int RingSize = 3000;
                ushort[] rCs = new ushort[RingSize];
                uint[] rEip = new uint[RingSize];
                uint[] rBase = new uint[RingSize];
                uint[] rCr0 = new uint[RingSize];
                ulong[] rBytes = new ulong[RingSize];
                ushort[,] rRegs = new ushort[RingSize, 10];
                int next = 0;
                long steps = 0;
                uint lastCr0 = st.CR0;
                byte lastDepth = st.FaultDepth;
                uint stallAt = 0xFFFFFFFF;
                int stallCount = 0;
                bool handler = false;
                string[] irets = new string[6];
                // Jump history: every transfer that is not to the next few bytes (jumps, calls,
                // returns, interrupts), as from-CS:EIP and to-CS:EIP, for the last JumpRing.
                const int JumpRing = 300;
                ulong[] jFrom = new ulong[JumpRing];
                ulong[] jTo = new ulong[JumpRing];
                long[] jStep = new long[JumpRing];
                int jNext = 0;
                ulong prevAt = ulong.MaxValue;
                uint watchAddr = 0;
                ulong linValue = 0;
                // The values at the watched physical addresses, logged once at the start.
                uint[] physValue = new uint[watchPhysical == null ? 0 : watchPhysical.Length];
                for (int w = 0; w < physValue.Length; w++)
                {
                    physValue[w] = ReadPhysicalDword(machine, watchPhysical![w]);
                    r.Append("physical ").Append(watchPhysical[w].ToString("X8")).Append(" starts at ").Append(physValue[w].ToString("X8")).Append('\n');
                }
                uint watchValue = 0;
                int iretNext = 0;
                while (!fault && !handler && stallCount < 300000 && steps < maxSteps)
                {
                    int k = next % RingSize;
                    rCs[k] = st.CS;
                    rEip[k] = st.EIP;
                    rBase[k] = st.CsBase;
                    rCr0[k] = st.CR0;
                    uint lin = st.CsBase + st.EIP;
                    ulong bytes = 0;
                    for (uint b = 0; b < 6; b++)
                    {
                        bytes = (bytes << 8) | ReadLinear(machine, lin + b);
                    }
                    rBytes[k] = bytes;
                    rRegs[k, 0] = st.AX; rRegs[k, 1] = st.BX; rRegs[k, 2] = st.CX; rRegs[k, 3] = st.DX;
                    rRegs[k, 4] = st.SP; rRegs[k, 5] = st.SS; rRegs[k, 6] = st.DS; rRegs[k, 7] = st.ES;
                    rRegs[k, 8] = st.SI; rRegs[k, 9] = st.DI;
                    next++;
                    if ((st.CR0 & 1) == 0)
                    {
                        if (int13RetLin != 0 && lin == int13RetLin)
                        {
                            int13.Append("        out AX=").Append(st.AX.ToString("X4")).Append(" BX=").Append(st.BX.ToString("X4"))
                                .Append(" CX=").Append(st.CX.ToString("X4")).Append(" DX=").Append(st.DX.ToString("X4"))
                                .Append(" ES:DI=").Append(st.ES.ToString("X4")).Append(':').Append(st.DI.ToString("X4"))
                                .Append(" CF=").Append(st.CF ? 1 : 0).Append('\n');
                            int13RetLin = 0;
                        }
                        if ((bytes >> 32) == 0xCD13u && (st.AX >> 8) != 0x02)
                        {
                            int13RetLin = lin + 2;
                        }
                    }
                    if (st.CR0 != lastCr0)
                    {
                        r.Append("CR0 ").Append(lastCr0.ToString("X")).Append(" -> ").Append(st.CR0.ToString("X"))
                         .Append(" at step ").Append(steps).Append(' ').Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8")).Append('\n');
                        lastCr0 = st.CR0;
                    }
                    if (st.FaultDepth != lastDepth)
                    {
                        // The CPU's fault-handler nesting count: up on a CPU fault, down on IRET.
                        r.Append("FaultDepth ").Append(lastDepth).Append(" -> ").Append(st.FaultDepth)
                         .Append(" at step ").Append(steps).Append(' ').Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                         .Append(" prev ").Append(rCs[(next + RingSize - 2) % RingSize].ToString("X4")).Append(':').Append(rEip[(next + RingSize - 2) % RingSize].ToString("X8"))
                         .Append(" cr0=").Append(st.CR0.ToString("X")).Append('\n');
                        lastDepth = st.FaultDepth;
                    }
                    if (vector >= 0 && (st.CR0 & 1) != 0 && (uint)(vector * 8 + 7) <= st.IdtrLimit)
                    {
                        uint gate = st.IdtrBase + (uint)(vector * 8);
                        uint off = (uint)(ReadLinear(machine, gate) | (ReadLinear(machine, gate + 1) << 8));
                        uint sel = (uint)(ReadLinear(machine, gate + 2) | (ReadLinear(machine, gate + 3) << 8));
                        handler = st.CS == sel && st.EIP == off && steps > 0;
                    }
                    // An IRET in protected mode: keep the stack it returns through (9 dwords).
                    if ((st.CR0 & 1) != 0 && (byte)(bytes >> 40) == 0xCF)
                    {
                        StringBuilder f = new StringBuilder(160);
                        f.Append("IRET at ").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                         .Append(" step ").Append(steps).Append(" SS base ").Append(st.SsBase.ToString("X8"))
                         .Append(" ESP ").Append(st.ESP.ToString("X8")).Append(" dwords:");
                        for (uint w = 0; w < 9; w++)
                        {
                            uint a = st.SsBase + st.ESP + w * 4;
                            uint d = (uint)(ReadLinear(machine, a) | (ReadLinear(machine, a + 1) << 8)
                                | (ReadLinear(machine, a + 2) << 16) | (ReadLinear(machine, a + 3) << 24));
                            f.Append(' ').Append(d.ToString("X8"));
                        }
                        irets[iretNext % irets.Length] = f.ToString();
                        iretNext++;
                        // vector -2: stop BEFORE the first IRET whose saved EFLAGS (the third
                        // dword) has VM set, so the ring holds the code that built the frame.
                        uint fa = st.SsBase + st.ESP + 8;
                        uint savedFlags = (uint)(ReadLinear(machine, fa + 2) << 16);
                        if (vector == -2 && (savedFlags & 0x20000u) != 0)
                        {
                            handler = true;
                        }
                    }
                    ulong atNow = ((ulong)st.CS << 32) | st.EIP;
                    if (prevAt != ulong.MaxValue && ((atNow >> 32) != (prevAt >> 32) || st.EIP + 0x40u < (uint)prevAt || st.EIP > (uint)prevAt + 0x40u))
                    {
                        int jk = jNext % JumpRing;
                        jFrom[jk] = prevAt; jTo[jk] = atNow; jStep[jk] = steps;
                        jNext++;
                    }
                    prevAt = atNow;
                    if (findAt != 0 && atNow == findAt)
                    {
                        findAt = 0;
                        uint[] want = new uint[] { st.EDI, st.ESI, st.EBP, st.ESP + 32u };
                        uint stackLinear = st.SsBase + st.ESP;
                        r.Append("find at ").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                         .Append(" step ").Append(steps).Append(": SS:ESP = ").Append(st.SS.ToString("X4")).Append(':').Append(st.ESP.ToString("X8"))
                         .Append(" SSacc=").Append(st.SsAccess.ToString("X4")).Append(" SSlim=").Append(st.SsLimit.ToString("X8"))
                         .Append(" LDTbase=").Append(st.LdtrBase.ToString("X8"))
                         .Append(" linear ").Append(stackLinear.ToString("X8")).Append(" reads through the page tables as");
                        for (uint b = 0; b < 16; b++)
                        {
                            r.Append(' ').Append(ReadLinear(machine, stackLinear + b).ToString("X2"));
                        }
                        r.Append("; SS descriptor in the table:");
                        uint ssDesc = ((st.SS & 4) != 0 ? st.LdtrBase : st.GdtrBase) + (uint)(st.SS & 0xFFF8);
                        for (uint b = 0; b < 8; b++)
                        {
                            r.Append(' ').Append(ReadLinear(machine, ssDesc + b).ToString("X2"));
                        }
                        r.Append("; looking for EDI ESI EBP ESP+32 =");
                        for (int wk = 0; wk < want.Length; wk++)
                        {
                            r.Append(' ').Append(want[wk].ToString("X8"));
                        }
                        r.Append('\n');
                        int hits = 0;
                        for (uint a = 0; a < 0x01000000u && hits < 20; a += 4)
                        {
                            if (ReadPhysicalDword(machine, a) == want[0] && ReadPhysicalDword(machine, a + 4) == want[1]
                                && ReadPhysicalDword(machine, a + 8) == want[2] && ReadPhysicalDword(machine, a + 12) == want[3])
                            {
                                r.Append("  found at physical ").Append(a.ToString("X8")).Append('\n');
                                hits++;
                            }
                        }
                        r.Append("  ").Append(hits).Append(" place(s)\n");
                    }
                    if (watchPhysical != null)
                    {
                        for (int w = 0; w < watchPhysical.Length; w++)
                        {
                            uint pv = ReadPhysicalDword(machine, watchPhysical[w]);
                            if (pv != physValue[w])
                            {
                                int pk = (next + RingSize - 2) % RingSize;
                                r.Append("physical ").Append(watchPhysical[w].ToString("X8")).Append(' ').Append(physValue[w].ToString("X8"))
                                 .Append(" -> ").Append(pv.ToString("X8")).Append(" step ").Append(steps)
                                 .Append(" by ").Append(rCs[pk].ToString("X4")).Append(':').Append(rEip[pk].ToString("X8"))
                                 .Append(" bytes ").Append(rBytes[pk].ToString("X12"))
                                 .Append(" CR3=").Append(st.CR3.ToString("X8")).Append('\n');
                                physValue[w] = pv;
                            }
                        }
                    }
                    if (watchLinear != 0 && logTo == 0)
                    {
                        ulong lv = ((ulong)ReadDword(machine, watchLinear + 4) << 32) | ReadDword(machine, watchLinear);
                        if (lv != linValue)
                        {
                            int pk = (next + RingSize - 2) % RingSize;
                            r.Append("linear ").Append(watchLinear.ToString("X8")).Append(' ').Append(linValue.ToString("X16"))
                             .Append(" -> ").Append(lv.ToString("X16")).Append(" step ").Append(steps)
                             .Append(" by ").Append(rCs[pk].ToString("X4")).Append(':').Append(rEip[pk].ToString("X8"))
                             .Append(" base ").Append(rBase[pk].ToString("X8")).Append(" bytes ").Append(rBytes[pk].ToString("X12")).Append('|');
                            linValue = lv;
                        }
                    }
                    if (logTo != 0 && steps == logFrom && watchLinear != 0)
                    {
                        // With a log range, watchLinear names a block to dump once at logFrom.
                        r.Append("dump ").Append(watchLinear.ToString("X8")).Append(" at step ").Append(steps).Append(':');
                        for (uint b = 0; b < 0x140; b++)
                        {
                            if ((b & 0xF) == 0) r.Append('|').Append(' ').Append(b.ToString("X3")).Append(':');
                            r.Append(' ').Append(ReadLinear(machine, watchLinear + b).ToString("X2"));
                        }
                        r.Append('|');
                    }
                    if (logTo != 0 && steps >= logFrom && steps <= logTo)
                    {
                        r.Append("log ").Append(steps).Append(' ').Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                         .Append(' ').Append(bytes.ToString("X12")).Append(" EAX=").Append(st.EAX.ToString("X8"))
                         .Append(" ESP=").Append(st.ESP.ToString("X8")).Append(" EBP=").Append(st.EBP.ToString("X8")).Append(" ESI=").Append(st.ESI.ToString("X8")).Append(" EDI=").Append(st.EDI.ToString("X8")).Append(" ES=").Append(st.ES.ToString("X4")).Append(" ESbase=").Append(st.EsBase.ToString("X8")).Append(" ESlim=").Append(st.EsLimit.ToString("X8")).Append(" asz=").Append(st.AddressSize).Append(" DS=").Append(st.DS.ToString("X4")).Append(" DSbase=").Append(st.DsBase.ToString("X8")).Append(" DSlim=").Append(st.DsLimit.ToString("X8"))
                         .Append(" [ESP]=").Append(ReadDword(machine, st.SsBase + st.ESP).ToString("X8")).Append('|');
                    }
                    if (watchEntryEip != 0 && st.EIP == watchEntryEip)
                    {
                        watchAddr = st.SsBase + st.ESP;
                        watchValue = ReadDword(machine, watchAddr);
                        r.Append("watch: entry ").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                         .Append(" step ").Append(steps).Append(" slot ").Append(watchAddr.ToString("X8"))
                         .Append(" = ").Append(watchValue.ToString("X8")).Append(" ESP ").Append(st.ESP.ToString("X8")).Append('\n');
                    }
                    else if (watchAddr != 0)
                    {
                        uint nowValue = ReadDword(machine, watchAddr);
                        if (nowValue != watchValue)
                        {
                            int pk = (next + RingSize - 2) % RingSize;
                            r.Append("watch: slot ").Append(watchAddr.ToString("X8")).Append(' ').Append(watchValue.ToString("X8"))
                             .Append(" -> ").Append(nowValue.ToString("X8")).Append(" step ").Append(steps)
                             .Append(" by ").Append(rCs[pk].ToString("X4")).Append(':').Append(rEip[pk].ToString("X8"))
                             .Append(" bytes ").Append(rBytes[pk].ToString("X12")).Append(" now ESP ").Append(st.ESP.ToString("X8")).Append('\n');
                            watchValue = nowValue;
                        }
                    }
                    uint here = ((uint)st.CS << 20) ^ st.EIP;
                    if (here == stallAt) { stallCount++; } else { stallAt = here; stallCount = 0; }
                    if (!handler)
                    {
                        machine.Run(1);
                        steps++;
                    }
                }
                r.Append("steps=").Append(steps).Append(" triple fault=").Append(fault).Append(' ').Append(faultText)
                 .Append(" stalled=").Append(stallCount >= 300000).Append(" in handler of vector ").Append(vector).Append('=').Append(handler).Append('\n');
                // The text screen at the stop, read from physical memory at B8000 (not through
                // the page tables, which an OS may not map 1:1), 80 columns by 25 rows.
                r.Append("screen at the stop:\n");
                for (int row = 0; row < 25; row++)
                {
                    StringBuilder line = new StringBuilder(80);
                    for (int col = 0; col < 80; col++)
                    {
                        byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)(((row * 80) + col) * 2));
                        line.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                    }
                    r.Append("  |").Append(line.ToString().TrimEnd()).Append('\n');
                }
                r.Append("GDTR=").Append(st.GdtrBase.ToString("X8")).Append('/').Append(st.GdtrLimit.ToString("X4"))
                 .Append(" IDTR=").Append(st.IdtrBase.ToString("X8")).Append('/').Append(st.IdtrLimit.ToString("X4"))
                 .Append(" LDTR=").Append(st.LdtrSelector.ToString("X4")).Append(" base ").Append(st.LdtrBase.ToString("X8"))
                 .Append(" TR=").Append(st.TrSelector.ToString("X4")).Append(" base ").Append(st.TrBase.ToString("X8"))
                 .Append(" CR0=").Append(st.CR0.ToString("X8")).Append('\n');
                uint ssb = st.SsBase;
                r.Append("stack at SS:SP (base ").Append(ssb.ToString("X8")).Append("), 16 words:");
                for (uint w = 0; w < 32; w += 2)
                {
                    uint a = ssb + (uint)((st.SP + w) & 0xFFFF);
                    r.Append(' ').Append((ReadLinear(machine, a) | (ReadLinear(machine, a + 1) << 8)).ToString("X4"));
                }
                r.Append('\n');
                uint at = st.CsBase + st.EIP;
                r.Append("code at CS:EIP-16 .. +32 (linear ").Append(at.ToString("X8")).Append("):");
                for (uint b = 0; b < 48; b++)
                {
                    if ((b & 15) == 0) { r.Append("\n  ").Append((at - 16 + b).ToString("X8")).Append(':'); }
                    r.Append(' ').Append(ReadLinear(machine, at - 16 + b).ToString("X2"));
                }
                r.Append('\n');
                // The full 32-bit registers at the stop (a fault entry changes only ESP, EIP, CS
                // and EFLAGS), the access words of CS and SS (bit 0x400 = the D/B bit: 32-bit
                // code or stack), and the 6 bytes at SS:EDX+4 and SS:BP+SI+4 with the GDT or LDT
                // descriptor of the selector they hold: the operand of a far CALL/JMP through
                // memory such as 36 FF 5A 04, decoded both ways.
                r.Append("EAX=").Append(st.EAX.ToString("X8")).Append(" EBX=").Append(st.EBX.ToString("X8"))
                 .Append(" ECX=").Append(st.ECX.ToString("X8")).Append(" EDX=").Append(st.EDX.ToString("X8"))
                 .Append(" ESI=").Append(st.ESI.ToString("X8")).Append(" EDI=").Append(st.EDI.ToString("X8"))
                 .Append(" EBP=").Append(st.EBP.ToString("X8")).Append(" ESP=").Append(st.ESP.ToString("X8"))
                 .Append(" CSacc=").Append(st.CsAccess.ToString("X4")).Append(" CSlim=").Append(st.CsLimit.ToString("X8"))
                 .Append(" SSacc=").Append(st.SsAccess.ToString("X4")).Append('\n');
                uint[] operandAt = new uint[] { ssb + st.EDX + 4u, ssb + (uint)((st.BP + st.SI + 4) & 0xFFFF) };
                string[] operandName = new string[] { "SS:EDX+4", "SS:BP+SI+4" };
                for (int o = 0; o < operandAt.Length; o++)
                {
                    uint oa = operandAt[o];
                    r.Append(operandName[o]).Append(" (linear ").Append(oa.ToString("X8")).Append("):");
                    for (uint b = 0; b < 6; b++)
                    {
                        r.Append(' ').Append(ReadLinear(machine, oa + b).ToString("X2"));
                    }
                    uint sel16 = (uint)(ReadLinear(machine, oa + 2) | (ReadLinear(machine, oa + 3) << 8));
                    uint sel32 = (uint)(ReadLinear(machine, oa + 4) | (ReadLinear(machine, oa + 5) << 8));
                    uint[] sels = new uint[] { sel16, sel32 };
                    for (int k = 0; k < 2; k++)
                    {
                        uint sel = sels[k];
                        uint table = (sel & 4u) != 0 ? st.LdtrBase : st.GdtrBase;
                        uint da = table + (sel & 0xFFF8u);
                        r.Append(k == 0 ? " | selector as m16:16 " : " | as m16:32 ").Append(sel.ToString("X4")).Append(" descriptor:");
                        for (uint b = 0; b < 8; b++)
                        {
                            r.Append(' ').Append(ReadLinear(machine, da + b).ToString("X2"));
                        }
                    }
                    r.Append('\n');
                }
                int i0 = iretNext > irets.Length ? iretNext - irets.Length : 0;
                for (int i = i0; i < iretNext; i++)
                {
                    r.Append(irets[i % irets.Length]).Append('\n');
                }
                r.Append("page faults raised in ring 0 (").Append(kernelPfCount).Append("):\n").Append(kernelPf);
                r.Append("INT 13h calls other than reads (").Append(int13Reads).Append(" reads not listed):\n").Append(int13);
                r.Append("last CPU log lines (oldest first):\n");
                for (int i = 0; i < logRing.Length; i++)
                {
                    string line = logRing[(logNext + i) % logRing.Length];
                    if (line != null)
                    {
                        r.Append("  ").Append(line).Append('\n');
                    }
                }
                r.Append("jump history (oldest first):\n");
                for (int i = jNext > JumpRing ? jNext - JumpRing : 0; i < jNext; i++)
                {
                    int jk = i % JumpRing;
                    r.Append("  step ").Append(jStep[jk]).Append(' ')
                     .Append(((ushort)(jFrom[jk] >> 32)).ToString("X4")).Append(':').Append(((uint)jFrom[jk]).ToString("X8")).Append(" -> ")
                     .Append(((ushort)(jTo[jk] >> 32)).ToString("X4")).Append(':').Append(((uint)jTo[jk]).ToString("X8")).Append('\n');
                }
                // The code at the last 16 jump sources and targets that are in the current code
                // segment, read through its present base (0x40 bytes from 0x20 before each).
                r.Append("code at the last jumps (current CS base ").Append(st.CsBase.ToString("X8")).Append("):\n");
                for (int i = jNext > 16 ? jNext - 16 : 0; i < jNext; i++)
                {
                    int jk = i % JumpRing;
                    for (int side = 0; side < 2; side++)
                    {
                        ulong p = side == 0 ? jFrom[jk] : jTo[jk];
                        if ((ushort)(p >> 32) != st.CS)
                        {
                            continue;
                        }
                        uint start = st.CsBase + (uint)p - 0x20u;
                        r.Append("  ").Append(side == 0 ? "from " : "to   ").Append(((uint)p).ToString("X8")).Append(':');
                        for (uint b = 0; b < 0x40; b++)
                        {
                            if (b == 0x20) r.Append(" |");
                            r.Append(' ').Append(ReadLinear(machine, start + b).ToString("X2"));
                        }
                        r.Append('\n');
                    }
                }
                // The code around the last recorded instruction, read now (a triple fault resets
                // the CPU but leaves RAM as it was).
                if (next > 0)
                {
                    int lastK = (next - 1) % RingSize;
                    uint lastLin = rBase[lastK] + rEip[lastK];
                    r.Append("code around the last instruction (linear ").Append(lastLin.ToString("X8")).Append("):");
                    for (uint b = 0; b < 64; b++)
                    {
                        if ((b & 15) == 0) { r.Append("\n  ").Append((lastLin - 32 + b).ToString("X8")).Append(':'); }
                        r.Append(' ').Append(ReadLinear(machine, lastLin - 32 + b).ToString("X2"));
                    }
                    r.Append('\n');
                }
                r.Append("last ").Append(RingSize).Append(" instructions:\n");
                int first = next > RingSize ? next - RingSize : 0;
                for (int i = first; i < next; i++)
                {
                    int k = i % RingSize;
                    r.Append("  ").Append(rCs[k].ToString("X4")).Append(':').Append(rEip[k].ToString("X8"))
                     .Append(" base=").Append(rBase[k].ToString("X8")).Append(" cr0=").Append(rCr0[k].ToString("X"))
                     .Append(' ').Append(rBytes[k].ToString("X12"))
                     .Append(" AX=").Append(rRegs[k, 0].ToString("X4")).Append(" BX=").Append(rRegs[k, 1].ToString("X4"))
                     .Append(" CX=").Append(rRegs[k, 2].ToString("X4")).Append(" DX=").Append(rRegs[k, 3].ToString("X4"))
                     .Append(" SI=").Append(rRegs[k, 8].ToString("X4")).Append(" DI=").Append(rRegs[k, 9].ToString("X4"))
                     .Append(" SP=").Append(rRegs[k, 4].ToString("X4")).Append(" SS=").Append(rRegs[k, 5].ToString("X4"))
                     .Append(" DS=").Append(rRegs[k, 6].ToString("X4")).Append(" ES=").Append(rRegs[k, 7].ToString("X4")).Append('\n');
                }
            }
            finally
            {
                Logger.OnLogDebugMessage -= Capture;
                RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = null;
                Logger.SetDestination(savedDst);
                Logger.SetLogLevel(savedLvl);
            }
            string file = Path.Combine(Path.GetTempPath(), "retrocore-" + tag + "-diagnose.txt");
            try { File.WriteAllText(file, r.ToString()); } catch (IOException) { }
            Assert.Pass("report: " + file);
        }

        // Whether the 80x25 text page holds the text.
        // Read one byte at a LINEAR address the way the CPU sees it: through the page tables
        // when CR0.PG is set (4 KB pages, and 4 MB pages when CR4.PSE and the PDE's PS bit are
        // set). A linear address on a page that is not present reads as 0xEE, so it stands
        // out in a dump. Diagnostic only; the CPU has its own walk.
        internal static byte ReadLinear(PcAtMachineBase machine, uint linear)
        {
            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            if ((st.CR0 & 0x80000000u) == 0)
            {
                return machine.Bus.ReadMemory(linear);
            }
            uint pdeAddr = (st.CR3 & 0xFFFFF000u) + ((linear >> 22) << 2);
            uint pde = ReadPhysicalDword(machine, pdeAddr);
            if ((pde & 1u) == 0)
            {
                return 0xEE;
            }
            if ((st.CR4 & 0x10u) != 0 && (pde & 0x80u) != 0)
            {
                return machine.Bus.ReadMemory((pde & 0xFFC00000u) | (linear & 0x3FFFFFu));
            }
            uint pteAddr = (pde & 0xFFFFF000u) + (((linear >> 12) & 0x3FFu) << 2);
            uint pte = ReadPhysicalDword(machine, pteAddr);
            if ((pte & 1u) == 0)
            {
                return 0xEE;
            }
            return machine.Bus.ReadMemory((pte & 0xFFFFF000u) | (linear & 0xFFFu));
        }

        private static uint ReadPhysicalDword(PcAtMachineBase machine, uint physical)
        {
            return (uint)(machine.Bus.ReadMemory(physical) | (machine.Bus.ReadMemory(physical + 1) << 8)
                | (machine.Bus.ReadMemory(physical + 2) << 16) | (machine.Bus.ReadMemory(physical + 3) << 24));
        }

        private static string ScreenText(PcAtMachineBase machine)
        {
            StringBuilder sb = new StringBuilder(2100);
            for (int i = 0; i < 2000; i++)
            {
                byte ch = machine.Video.PeekTextCharacter(i / 80, i % 80);
                sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                if (i % 80 == 79)
                {
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }

        private static bool ScreenHas(PcAtMachineBase machine, string text)
        {
            // The 80x25 text the card displays, from the CRTC start address.
            StringBuilder sb = new StringBuilder(2000);
            for (int i = 0; i < 2000; i++)
            {
                byte ch = machine.Video.PeekTextCharacter(i / 80, i % 80);
                sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
            }
            return sb.ToString().Contains(text);
        }

        private static uint ReadDword(PcAtMachineBase machine, uint a)
        {
            return (uint)(ReadLinear(machine, a) | (ReadLinear(machine, a + 1) << 8)
                | (ReadLinear(machine, a + 2) << 16) | (ReadLinear(machine, a + 3) << 24));
        }
    }
}
