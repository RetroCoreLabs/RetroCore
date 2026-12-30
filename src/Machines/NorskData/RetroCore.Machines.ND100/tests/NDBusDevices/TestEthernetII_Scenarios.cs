//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// Test different RESET/MFP scenarios to find which one makes the firmware work.
    /// We don't know exactly what the real hardware does on RESET, so try all possibilities.
    /// </summary>
    [TestFixture]
    public class TestEthernetII_Scenarios
    {
        private string FindFirmware()
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "NDBusDevices", "pioc-ether-68k-code.srec");
            if (File.Exists(path)) return path;
            path = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdEthernetFirmware"), "pioc-ether-68k-code.srec");
            if (File.Exists(path)) return path;
            return null;
        }

        private byte[] LoadSrec(string path)
        {
            var lines = File.ReadAllLines(path);
            int maxAddr = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length < 4 || line[0] != 'S' || line[1] != '1') continue;
                int bc = Convert.ToByte(line.Substring(2, 2), 16);
                int addr = Convert.ToInt32(line.Substring(4, 4), 16);
                if (addr + bc - 3 > maxAddr) maxAddr = addr + bc - 3;
            }
            byte[] fw = new byte[maxAddr];
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length < 4 || line[0] != 'S' || line[1] != '1') continue;
                int bc = Convert.ToByte(line.Substring(2, 2), 16);
                int addr = Convert.ToInt32(line.Substring(4, 4), 16);
                for (int b = 0; b < bc - 3; b++)
                    fw[addr + b] = Convert.ToByte(line.Substring(8 + b * 2, 2), 16);
            }
            return fw;
        }

        private void BootAndDrain(NDBusEthernetII eth)
        {
            eth.Write(3, 0x30); // Reset + Halt
            for (int i = 0; i < 10; i++) eth.Clock();
            eth.Write(3, 0x20); // Release reset
            for (int i = 0; i < 10; i++) eth.Clock();
            eth.Write(3, 0x01); // Release halt, enable SCIP

            for (int attempt = 0; attempt < 5; attempt++)
            {
                for (int i = 0; i < 500_000; i++) eth.Clock();
                if ((eth.InterruptBits & (1 << 12)) != 0)
                {
                    eth.IDENT(12);
                    eth.DeviceRAM.WriteZ(0x0440, 0);
                    eth.DeviceRAM.WriteZ(0x0441, 0);
                    eth.Write(3, 0x01);
                }
                else break;
            }
        }

        private void SendCommand(NDBusEthernetII eth, int testNum, byte cmdStatus = 0x03)
        {
            eth.DeviceRAM.WriteZ(0x0402, 0x00);
            eth.DeviceRAM.WriteZ(0x0403, cmdStatus);
            eth.DeviceRAM.WriteZ(0x0406, (byte)(testNum >> 8));
            eth.DeviceRAM.WriteZ(0x0407, (byte)(testNum & 0xFF));
            eth.DeviceRAM.WriteZ(0x0884, (byte)(testNum >> 8));
            eth.DeviceRAM.WriteZ(0x0885, (byte)(testNum & 0xFF));
            eth.DeviceRAM.WriteZ(0x0400, 0x00);
            eth.DeviceRAM.WriteZ(0x0401, 0x01);
            eth.Write(3, 0x05);
        }

        private void DrainResults(NDBusEthernetII eth, int maxClocks = 500_000)
        {
            for (int i = 0; i < maxClocks; i++) eth.Clock();
            int drains = 0;
            while ((eth.InterruptBits & (1 << 12)) != 0 && drains < 20)
            {
                eth.IDENT(12);
                eth.DeviceRAM.WriteZ(0x0440, 0);
                eth.DeviceRAM.WriteZ(0x0441, 0);
                eth.Write(3, 0x01);
                drains++;
                for (int i = 0; i < 100_000; i++) eth.Clock();
            }
        }

        private (byte vr, byte ierA, byte ierB, byte imrA, byte imrB) ReadMfpState(NDBusEthernetII eth)
        {
            return (
                eth.MemoryMap.ReadMemory(0xEF00D7), // VR
                eth.MemoryMap.ReadMemory(0xEF00C7), // IERA
                eth.MemoryMap.ReadMemory(0xEF00C9), // IERB
                eth.MemoryMap.ReadMemory(0xEF00D3), // IMRA
                eth.MemoryMap.ReadMemory(0xEF00D5)  // IMRB
            );
        }

        private void PrintMfp(string label, NDBusEthernetII eth)
        {
            var m = ReadMfpState(eth);
            Console.WriteLine($"  {label}: VR=0x{m.vr:X2} IERA=0x{m.ierA:X2} IERB=0x{m.ierB:X2} IMRA=0x{m.imrA:X2} IMRB=0x{m.imrB:X2} IPL={eth.CPU.regs.IPL} PC=0x{eth.CPU.regs.PC:X8}");
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Scenario_A_DisconnectReset_NoMfpReset()
        {
            // Scenario A: RESET instruction does nothing (current state — OnReset not connected)
            // Expected: MFP keeps whatever state it had from before RESET
            string fwPath = FindFirmware();
            if (fwPath == null) { Assert.Ignore("No firmware"); return; }

            Console.WriteLine("=== Scenario A: RESET instruction disconnected (no peripheral reset) ===");
            using var eth = new NDBusEthernetII(0);
            eth.DeviceRAM.Load(0, LoadSrec(fwPath));

            BootAndDrain(eth);
            PrintMfp("After boot", eth);

            SendCommand(eth, 13, 0x03); // test 5 via dispatch loop
            DrainResults(eth);
            PrintMfp("After test 5", eth);

            SendCommand(eth, 14, 0x03); // test 6
            for (int i = 0; i < 50_000; i++) eth.Clock();
            PrintMfp("After test 6", eth);
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Scenario_B_ConnectReset_FullPeripheralReset()
        {
            // Scenario B: RESET instruction calls ResetPeripherals (full MFP reset)
            string fwPath = FindFirmware();
            if (fwPath == null) { Assert.Ignore("No firmware"); return; }

            Console.WriteLine("=== Scenario B: RESET instruction → full ResetPeripherals ===");
            using var eth = new NDBusEthernetII(0);
            eth.DeviceRAM.Load(0, LoadSrec(fwPath));

            // Hook RESET to full peripheral reset
            eth.CPU.OnReset += () => eth.MemoryMap.ResetPeripherals();

            BootAndDrain(eth);
            PrintMfp("After boot", eth);

            SendCommand(eth, 13, 0x03);
            DrainResults(eth);
            PrintMfp("After test 5", eth);

            SendCommand(eth, 14, 0x03);
            for (int i = 0; i < 50_000; i++) eth.Clock();
            PrintMfp("After test 6", eth);
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Scenario_C_ConnectReset_OnlyTimerLanceReset()
        {
            // Scenario C: RESET resets timer and LANCE but NOT MFP
            // Theory: real MC68901 might not fully reset on /RESET, or firmware expects it to keep VR/IER
            string fwPath = FindFirmware();
            if (fwPath == null) { Assert.Ignore("No firmware"); return; }

            Console.WriteLine("=== Scenario C: RESET → timer+LANCE only (MFP preserved) ===");
            using var eth = new NDBusEthernetII(0);
            eth.DeviceRAM.Load(0, LoadSrec(fwPath));

            eth.CPU.OnReset += () =>
            {
                eth.MemoryMap.Lance?.Reset();
                eth.MemoryMap.OnCpuResetInstruction(); // timer only
            };

            BootAndDrain(eth);
            PrintMfp("After boot", eth);

            SendCommand(eth, 13, 0x03);
            DrainResults(eth);
            PrintMfp("After test 5", eth);

            SendCommand(eth, 14, 0x03);
            for (int i = 0; i < 50_000; i++) eth.Clock();
            PrintMfp("After test 6", eth);
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Scenario_D_PreInitMfp_ThenBoot()
        {
            // Scenario D: Pre-initialize MFP registers before boot
            // Simulates the MFP being programmed by boot code that we can't trace
            string fwPath = FindFirmware();
            if (fwPath == null) { Assert.Ignore("No firmware"); return; }

            Console.WriteLine("=== Scenario D: Pre-init MFP before boot ===");
            using var eth = new NDBusEthernetII(0);
            eth.DeviceRAM.Load(0, LoadSrec(fwPath));

            // Pre-program MFP registers as firmware init at 0x25F0 would
            eth.MemoryMap.WriteMemory(0xEF00D7, 0x40); // VR = 0x40
            eth.MemoryMap.WriteMemory(0xEF00C7, 0xFF); // IERA = 0xFF
            eth.MemoryMap.WriteMemory(0xEF00C9, 0xFF); // IERB = 0xFF
            eth.MemoryMap.WriteMemory(0xEF00D3, 0xFF); // IMRA = 0xFF
            eth.MemoryMap.WriteMemory(0xEF00D5, 0xFF); // IMRB = 0xFF

            PrintMfp("Pre-init", eth);

            BootAndDrain(eth);
            PrintMfp("After boot", eth);

            SendCommand(eth, 13, 0x03);
            DrainResults(eth);
            PrintMfp("After test 5", eth);

            SendCommand(eth, 14, 0x03);
            for (int i = 0; i < 50_000; i++) eth.Clock();
            PrintMfp("After test 6", eth);

            bool stuck = eth.CPU.regs.PC >= 0x2B5E && eth.CPU.regs.PC <= 0x2B62;
            Console.WriteLine($"\n  68K stuck at polling loop: {stuck}");
            Console.WriteLine($"  CPU pending_irq: 0x{eth.CPU.pending_irq:X4}");
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Scenario_E_PreInitMfp_NoResetWipe()
        {
            // Scenario E: Pre-init MFP AND prevent boot reset from wiping it
            // The memoryMap.Reset() in the boot sequence calls mfp.Reset()
            // Try: don't wipe MFP during ND-100 reset assertion
            string fwPath = FindFirmware();
            if (fwPath == null) { Assert.Ignore("No firmware"); return; }

            Console.WriteLine("=== Scenario E: Pre-init MFP, skip MFP reset during boot ===");
            using var eth = new NDBusEthernetII(0);
            eth.DeviceRAM.Load(0, LoadSrec(fwPath));

            // Boot without using control register (avoid memoryMap.Reset())
            // Instead, directly trigger CPU reset
            eth.CPU.SetIrqFlag(IrqType.RESET);

            // Pre-program MFP
            eth.MemoryMap.WriteMemory(0xEF00D7, 0x40); // VR
            eth.MemoryMap.WriteMemory(0xEF00C7, 0xFF); // IERA
            eth.MemoryMap.WriteMemory(0xEF00C9, 0xFF); // IERB
            eth.MemoryMap.WriteMemory(0xEF00D3, 0xFF); // IMRA
            eth.MemoryMap.WriteMemory(0xEF00D5, 0xFF); // IMRB

            PrintMfp("Pre-init", eth);

            // Clock firmware init + drain
            for (int attempt = 0; attempt < 5; attempt++)
            {
                for (int i = 0; i < 500_000; i++) eth.Clock();
                if ((eth.InterruptBits & (1 << 12)) != 0)
                {
                    eth.IDENT(12);
                    eth.DeviceRAM.WriteZ(0x0440, 0);
                    eth.DeviceRAM.WriteZ(0x0441, 0);
                    eth.Write(3, 0x01);
                }
                else break;
            }

            PrintMfp("After boot", eth);

            SendCommand(eth, 13, 0x03);
            DrainResults(eth);
            PrintMfp("After test 5", eth);

            SendCommand(eth, 14, 0x03);
            for (int i = 0; i < 50_000; i++) eth.Clock();
            PrintMfp("After test 6", eth);

            bool stuck = eth.CPU.regs.PC >= 0x2B5E && eth.CPU.regs.PC <= 0x2B62;
            Console.WriteLine($"\n  68K stuck: {stuck} PC=0x{eth.CPU.regs.PC:X8}");
        }

        [Test]
        [Category("RequiresFirmware")]
        public void Scenario_F_InitMfp_AfterBoot_BeforeTests()
        {
            // Scenario F: Boot normally, then manually init MFP before sending tests
            // This simulates what the firmware SHOULD have done
            string fwPath = FindFirmware();
            if (fwPath == null) { Assert.Ignore("No firmware"); return; }

            Console.WriteLine("=== Scenario F: Normal boot, manual MFP init before tests ===");
            using var eth = new NDBusEthernetII(0);
            eth.DeviceRAM.Load(0, LoadSrec(fwPath));

            BootAndDrain(eth);
            PrintMfp("After boot", eth);

            // Manually init MFP as the firmware's 0x25F0 function would
            eth.MemoryMap.WriteMemory(0xEF00D7, 0x40); // VR = 0x40 (vector base)
            eth.MemoryMap.WriteMemory(0xEF00C7, 0xFF); // IERA = 0xFF (all enabled)
            eth.MemoryMap.WriteMemory(0xEF00C9, 0xFF); // IERB = 0xFF
            eth.MemoryMap.WriteMemory(0xEF00D3, 0xFF); // IMRA = 0xFF (all unmasked)
            eth.MemoryMap.WriteMemory(0xEF00D5, 0xFF); // IMRB = 0xFF

            PrintMfp("After manual MFP init", eth);

            // Send test 6 directly (dispatch 14) with CMD_STATUS=3
            Console.WriteLine("\n  Sending test 14 (sw. int.)...");
            SendCommand(eth, 14, 0x03);
            for (int i = 0; i < 100_000; i++) eth.Clock();

            PrintMfp("After test 6 cmd", eth);

            bool stuck = eth.CPU.regs.PC >= 0x2B5E && eth.CPU.regs.PC <= 0x2B62;
            Console.WriteLine($"\n  68K stuck at 0x2B5E: {stuck} PC=0x{eth.CPU.regs.PC:X8}");
            Console.WriteLine($"  CPU pending_irq: 0x{eth.CPU.pending_irq:X4}");

            // Check if INT12 fired (test completed)
            bool int12 = (eth.InterruptBits & (1 << 12)) != 0;
            Console.WriteLine($"  INT12 pending: {int12}");

            if (int12)
            {
                eth.IDENT(12);
                ushort stat = (ushort)((eth.DeviceRAM.ReadZ(0x0442) << 8) | eth.DeviceRAM.ReadZ(0x0443));
                Console.WriteLine($"  RESULT_STAT: 0x{stat:X4} (1=pass, 2=fail)");
            }
        }
        [Test]
        [Category("RequiresFirmware")]
        public void Scenario_G_ManualMfpInit_AND_LowerIPL()
        {
            // Scenario G: Normal boot, manual MFP init, AND manually lower IPL to 0
            // This simulates what test_dispatch_loop does at 0x30D6: MOVE #$2000,SR
            string fwPath = FindFirmware();
            if (fwPath == null) { Assert.Ignore("No firmware"); return; }

            Console.WriteLine("=== Scenario G: Manual MFP init + force IPL=0 ===");
            using var eth = new NDBusEthernetII(0);
            eth.DeviceRAM.Load(0, LoadSrec(fwPath));

            BootAndDrain(eth);
            PrintMfp("After boot", eth);

            // Init MFP
            eth.MemoryMap.WriteMemory(0xEF00D7, 0x40); // VR = 0x40
            eth.MemoryMap.WriteMemory(0xEF00C7, 0xFF); // IERA
            eth.MemoryMap.WriteMemory(0xEF00C9, 0xFF); // IERB
            eth.MemoryMap.WriteMemory(0xEF00D3, 0xFF); // IMRA
            eth.MemoryMap.WriteMemory(0xEF00D5, 0xFF); // IMRB

            // Lower IPL to 0 (same as firmware's MOVE #$2000,SR)
            eth.CPU.regs.IPL = 0;

            PrintMfp("After MFP init + IPL=0", eth);

            // Send test 14 (sw. int.)
            Console.WriteLine("\n  Sending test 14...");
            SendCommand(eth, 14, 0x03);

            // Clock in small batches, check for progress
            for (int batch = 0; batch < 10; batch++)
            {
                for (int i = 0; i < 50_000; i++) eth.Clock();

                uint pc = eth.CPU.regs.PC;
                bool int12 = (eth.InterruptBits & (1 << 12)) != 0;

                if (int12)
                {
                    eth.IDENT(12);
                    ushort stat = (ushort)((eth.DeviceRAM.ReadZ(0x0442) << 8) | eth.DeviceRAM.ReadZ(0x0443));
                    ushort err = (ushort)((eth.DeviceRAM.ReadZ(0x0444) << 8) | eth.DeviceRAM.ReadZ(0x0445));
                    Console.WriteLine($"  Batch {batch}: INT12! STAT=0x{stat:X4} ERR=0x{err:X4} PC=0x{pc:X8}");
                    eth.DeviceRAM.WriteZ(0x0440, 0); eth.DeviceRAM.WriteZ(0x0441, 0);
                    eth.Write(3, 0x01);
                }
                else if (pc >= 0x2B5E && pc <= 0x2B62)
                {
                    Console.WriteLine($"  Batch {batch}: STUCK at 0x{pc:X8} IPL={eth.CPU.regs.IPL} pending=0x{eth.CPU.pending_irq:X4}");
                    break;
                }
                else
                {
                    Console.WriteLine($"  Batch {batch}: PC=0x{pc:X8} IPL={eth.CPU.regs.IPL}");
                }
            }

            PrintMfp("Final", eth);

            // Check per-channel results
            Console.WriteLine("\n  Per-channel flags (0x08F8-0x08FF):");
            for (uint addr = 0x08F8; addr <= 0x08FF; addr++)
            {
                byte val = eth.DeviceRAM.ReadZ(addr);
                if (val != 0) Console.WriteLine($"    0x{addr:X4} = 0x{val:X2}");
            }
        }
    }
}
