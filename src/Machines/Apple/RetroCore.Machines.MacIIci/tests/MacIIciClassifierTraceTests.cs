//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Debugger.Abstractions.Symbols;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Live trace of the Mac IIci ROM machine classifier (GetHardwareInfo_ClassifyMachine)
    /// and the DIAG_GATE box-ID routing decision. Runs the real boot to the DIAG_GATE
    /// invocation, then single-steps through the classifier logging the hardware signature,
    /// the VIA1-IER walking-bit probe's address + result, and the descriptor/class/box-ID it
    /// selects — to pin EXACTLY why the boot routes to the diagnostic monitor (class 0x05)
    /// instead of normal boot (class 0x04 / box-ID 3).
    /// </summary>
    [TestFixture]
    [Explicit("Classifier box-ID live trace against the real IIci ROM; run when chasing the diagnostic-routing bug.")]
    public class MacIIciClassifierTraceTests
    {
        private static readonly string RomRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));

        // ROM-offset landmarks inside the classifier / gate (names from the Ghidra DB).
        private const uint OffDiagGate = 0x42930u;        // moveq #0,D2 ; jmp classifier
        private const uint OffGateBtst = 0x4293Au;        // lsr/subi/btst of 0x3900 (box-ID decision)
        private const uint OffClassify = 0x02F18u;        // GetHardwareInfo_ClassifyMachine
        private const uint OffBuildSig = 0x0321Au;        // BuildHardwareSignature -> D1
        private const uint OffProbe = 0x03124u;           // VIA_IER walking-bit probe entry
        private const uint OffProbeRet = 0x0314Eu;        // probe return (jmp (A6)); D1.w = result
        private const uint OffProbeEor = 0x03150u;        // EOR-variant probe entry
        private const uint OffClassLoad = 0x02F74u;       // move.b (-4,A0),D2.b -> CLASS byte
        private const uint OffS2Read = 0x0325Cu;          // move.b (A1),D1b -> signature byte s2 (VIA1 PortB)
        private const uint OffNormalPath = 0x4295Au;      // NORMAL boot branch
        private const uint OffDiagPath = 0x43D94u;        // DiagMon (diagnostic) branch

        /// <summary>
        /// Trace the classifier decision and dump the decisive register/memory values.
        /// </summary>
        [Test]
        [Timeout(900_000)]
        public void Trace_ClassifierBoxIdDecision()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            // 1) Run until the FIRST DIAG_GATE invocation (the routing decision, ~step 20M).
            long step = 0;
            bool reachedGate = false;
            while (step < 60_000_000L)
            {
                if (((machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu) == OffDiagGate)
                {
                    reachedGate = true;
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== Mac IIci classifier box-ID decision trace ===");
            sb.AppendLine($"reached DIAG_GATE = {reachedGate} at step {step:N0}");
            Assert.That(reachedGate, Is.True, "must reach DIAG_GATE (the box-ID routing) — " + sb);

            // 2) Single-step forward through the classifier, logging at each landmark.
            int logged = 0;
            bool done = false;
            for (int i = 0; i < 400_000 && !done; i++)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                string? name = LandmarkName(off);
                if (name != null && logged < 80)
                {
                    sb.AppendLine($"  [{i,6}] {name,-18} {RegLine(machine)}");
                    // At the probe, show the ACTUAL address it reads: EA = A2 + D2 (the
                    // indexed `tst.b (0,A2,D2)`), i.e. a VIA1 alias. Also dump the three IER
                    // alias addresses so we can see our decode vs the real IIci aliasing.
                    if (off == OffProbe || off == OffProbeEor)
                    {
                        uint a2 = machine.Cpu68030.State.A2;
                        uint d2 = machine.Cpu68030.State.D2;
                        uint ea = a2 + d2;
                        sb.AppendLine($"             probe EA=A2+D2=0x{ea:X8} reads 0x{SafePeek(machine, ea):X2}  " +
                                      $"| IER@0x50F01C00=0x{SafePeek(machine, 0x50F01C00u):X2} " +
                                      $"+0x20000@0x50F21C00=0x{SafePeek(machine, 0x50F21C00u):X2} " +
                                      $"+0x40000@0x50F41C00=0x{SafePeek(machine, 0x50F41C00u):X2}");
                    }
                    // At the s2 read, dump VIA1 ACR (PB-latch = bit1), IFR (CB1 = bit4), DDRB,
                    // and the composed Port B value — to see if the PB input latch is armed.
                    if (off == OffS2Read)
                    {
                        byte acr = SafePeek(machine, 0x50F01600u);   // reg 11
                        byte ifr = SafePeek(machine, 0x50F01A00u);   // reg 13
                        byte ddrb = SafePeek(machine, 0x50F00400u);  // reg 2
                        byte pb = SafePeek(machine, 0x50F00000u);    // reg 0 (composed)
                        sb.AppendLine($"             ACR=0x{acr:X2} (PB-latch bit1={(acr & 0x02) != 0}) " +
                                      $"IFR=0x{ifr:X2} (CB1 bit4={(ifr & 0x10) != 0}) DDRB=0x{ddrb:X2} PortB=0x{pb:X2}");
                    }
                    // At the class load, show the descriptor the class byte comes from.
                    if (off == OffClassLoad)
                    {
                        uint a0 = machine.Cpu68030.State.A0;
                        sb.AppendLine($"             descriptor A0=0x{a0:X8} classByte[-4]=0x{SafePeek(machine, a0 - 4):X2}");
                    }
                    logged++;
                }
                if (off == OffNormalPath || off == OffDiagPath)
                {
                    sb.AppendLine($"  >>> RESULT: took {(off == OffNormalPath ? "NORMAL boot" : "DIAGNOSTIC (DiagMon)")} path at off 0x{off:X5}");
                    done = true;
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
            }

            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("Classifier trace captured.");
        }

        private static string? LandmarkName(uint off)
        {
            if (off == OffDiagGate) return "DIAG_GATE";
            if (off == OffGateBtst) return "GateBtst";
            if (off == OffClassify) return "GETHARDWAREINFO";
            if (off == OffBuildSig) return "BuildHwSignature";
            if (off == OffProbe) return "Probe(0x3124)";
            if (off == OffProbeRet) return "ProbeReturn";
            if (off == OffProbeEor) return "ProbeEOR(0x3150)";
            if (off == OffClassLoad) return "ClassLoad(0x2F74)";
            if (off == OffS2Read) return "s2Read(0x325C)";
            if (off == OffNormalPath) return "NormalPath";
            if (off == OffDiagPath) return "DiagPath";
            return null;
        }

        private static string RegLine(MacIIciMachine m)
        {
            return $"D0={m.Cpu68030.State.D0:X8} D1={m.Cpu68030.State.D1:X8} D2={m.Cpu68030.State.D2:X8} " +
                   $"D3={m.Cpu68030.State.D3:X8} A0={m.Cpu68030.State.A0:X8} A1={m.Cpu68030.State.A1:X8} A2={m.Cpu68030.State.A2:X8}";
        }

        private static byte SafePeek(MacIIciMachine m, uint addr)
        {
            try
            {
                return m.Bus.ReadMemory(addr);
            }
            catch
            {
                return 0;
            }
        }

        private static bool RomAvailable()
        {
            try
            {
                string romsDir = Path.Combine(RomRoot, "ROMs");
                return Directory.Exists(romsDir) && Directory.GetFiles(romsDir).Length > 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
