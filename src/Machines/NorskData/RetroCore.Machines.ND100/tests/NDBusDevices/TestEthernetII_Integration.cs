//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    [TestFixture]
    public class TestEthernetII_Integration
    {
        [Test]
        [Category("RequiresFirmware")]
        public void Test6_DiagnoseInterruptChain()
        {
            string srecPath = Path.Combine(
                TestContext.CurrentContext.TestDirectory, "NDBusDevices", "pioc-ether-68k-code.srec");
            if (!File.Exists(srecPath))
            {
                srecPath = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdEthernetFirmware"), "pioc-ether-68k-code.srec");
                if (!File.Exists(srecPath))
                {
                    Assert.Ignore("Firmware not found");
                    return;
                }
            }

            using var eth = new NDBusEthernetII(0);

            // Inline S-record load
            var lines = File.ReadAllLines(srecPath);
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
            eth.DeviceRAM.Load(0, fw);

            // Boot
            eth.Write(3, 0x30);
            for (int i = 0; i < 10; i++) eth.Clock();
            eth.Write(3, 0x20);
            for (int i = 0; i < 10; i++) eth.Clock();
            eth.Write(3, 0x01);

            // Check vector BEFORE any clocking
            byte preVec0A = eth.DeviceRAM.ReadZ(0x0A);
            byte preVec0B = eth.DeviceRAM.ReadZ(0x0B);
            Console.WriteLine($"Before clocking: vec[0A]=0x{preVec0A:X2} vec[0B]=0x{preVec0B:X2} (original firmware bytes)");

            // Monitor MFP writes during boot by checking VR periodically
            int mfpWriteDetected = 0;

            // Drain init results via INT12
            for (int attempt = 0; attempt < 5; attempt++)
            {
                for (int i = 0; i < 500_000; i++)
                {
                    eth.Clock();
                    // Check if VR changed from 0 (detect MFP init)
                    if (mfpWriteDetected == 0 && i % 1000 == 0)
                    {
                        byte vr = eth.MemoryMap.ReadMemory(0xEF00D7);
                        if (vr != 0)
                        {
                            mfpWriteDetected = attempt * 500_000 + i;
                            Console.WriteLine($"  MFP VR changed to 0x{vr:X2} at clock ~{mfpWriteDetected}");
                        }
                    }
                }
                if ((eth.InterruptBits & (1 << 12)) != 0)
                {
                    eth.IDENT(12);
                    eth.DeviceRAM.WriteZ(0x0440, 0);
                    eth.DeviceRAM.WriteZ(0x0441, 0);
                    eth.Write(3, 0x01);
                }
                else break;
            }

            Console.WriteLine($"After boot: PC=0x{eth.CPU.regs.PC:X8} IPL={eth.CPU.regs.IPL}");

            // Track MFP register writes via OnRegisterWrite
            int mfpWriteCount = 0;
            eth.MemoryMap.MFP.OnRegisterWrite += (reg, val) =>
            {
                mfpWriteCount++;
                if (mfpWriteCount <= 20)
                    Console.WriteLine($"  MFP WRITE #{mfpWriteCount}: {reg} = 0x{val:X2}");
            };

            // Check if firmware's init writes persisted
            // 0x4550: clr.w (0x0884).l — should set FUNC_CODE to 0
            // 0x4556: move.l #0x4510, (0x08A2).l — should write 0x4510
            uint val08A2 = (uint)((eth.DeviceRAM.ReadZ(0x08A2) << 24) | (eth.DeviceRAM.ReadZ(0x08A3) << 16) |
                (eth.DeviceRAM.ReadZ(0x08A4) << 8) | eth.DeviceRAM.ReadZ(0x08A5));
            ushort val0884 = (ushort)((eth.DeviceRAM.ReadZ(0x0884) << 8) | eth.DeviceRAM.ReadZ(0x0885));
            Console.WriteLine($"FUNC_CODE (0x0884): 0x{val0884:X4} (should be 0x0001 after init result posted)");
            Console.WriteLine($"0x08A2: 0x{val08A2:X8} (should be 0x00004510 if 0x4556 executed, or 0 if cleared at 0x4572)");

            // Check what firmware wrote to key vector/memory locations
            uint trap0Vec = (uint)((eth.DeviceRAM.ReadZ(0x80) << 24) | (eth.DeviceRAM.ReadZ(0x81) << 16) |
                (eth.DeviceRAM.ReadZ(0x82) << 8) | eth.DeviceRAM.ReadZ(0x83));
            uint busErrVec = (uint)((eth.DeviceRAM.ReadZ(0x08) << 24) | (eth.DeviceRAM.ReadZ(0x09) << 16) |
                (eth.DeviceRAM.ReadZ(0x0A) << 8) | eth.DeviceRAM.ReadZ(0x0B));
            Console.WriteLine($"TRAP#0 vector (0x80): 0x{trap0Vec:X8}");
            Console.WriteLine($"Bus error vector (0x08) via ReadZ: 0x{busErrVec:X8}");
            // Also read via memory map to compare
            uint busErrVia68K = (uint)((eth.MemoryMap.ReadMemory(0x08) << 24) | (eth.MemoryMap.ReadMemory(0x09) << 16) |
                (eth.MemoryMap.ReadMemory(0x0A) << 8) | eth.MemoryMap.ReadMemory(0x0B));
            Console.WriteLine($"Bus error vector (0x08) via MemMap: 0x{busErrVia68K:X8}");

            // Check MFP state right after boot (before sending command)
            byte mfpVR_boot = eth.MemoryMap.ReadMemory(0xEF00D7);
            byte mfpIERA_boot = eth.MemoryMap.ReadMemory(0xEF00C7);
            byte mfpIERB_boot = eth.MemoryMap.ReadMemory(0xEF00C9);
            Console.WriteLine($"MFP after boot: VR=0x{mfpVR_boot:X2} IERA=0x{mfpIERA_boot:X2} IERB=0x{mfpIERB_boot:X2}");

            // Check saved bus error vector at 0x089A (firmware copies old vector here at 0x4578)
            uint savedVec = (uint)((eth.DeviceRAM.ReadZ(0x089A) << 24) | (eth.DeviceRAM.ReadZ(0x089B) << 16) |
                (eth.DeviceRAM.ReadZ(0x089C) << 8) | eth.DeviceRAM.ReadZ(0x089D));
            Console.WriteLine($"Saved bus error vec at 0x089A: 0x{savedVec:X8}");

            // Test write via 68K memory map (same path the CPU uses)
            eth.MemoryMap.WriteMemory(0x0008, 0xBE);
            eth.MemoryMap.WriteMemory(0x0009, 0xEF);
            byte testMM0 = eth.MemoryMap.ReadMemory(0x0008);
            byte testMM1 = eth.MemoryMap.ReadMemory(0x0009);
            byte testRZ0 = eth.DeviceRAM.ReadZ(0x0008);
            byte testRZ1 = eth.DeviceRAM.ReadZ(0x0009);
            Console.WriteLine($"Write 0xBEEF to 0x08 via MemMap: MemMap=0x{testMM0:X2}{testMM1:X2} ReadZ=0x{testRZ0:X2}{testRZ1:X2}");

            // Direct write test — verify WriteZ actually works
            eth.DeviceRAM.WriteZ(0x7FF0, 0xDE);
            eth.DeviceRAM.WriteZ(0x7FF1, 0xAD);
            byte testR0 = eth.DeviceRAM.ReadZ(0x7FF0);
            byte testR1 = eth.DeviceRAM.ReadZ(0x7FF1);
            Console.WriteLine($"Direct RAM test: wrote 0xDE,0xAD, read 0x{testR0:X2},0x{testR1:X2}");

            // Check via 68K memory map too
            byte mapR0 = eth.MemoryMap.ReadMemory(0x7FF0);
            byte mapR1 = eth.MemoryMap.ReadMemory(0x7FF1);
            Console.WriteLine($"Via MemMap: read 0x{mapR0:X2},0x{mapR1:X2}");

            // Run tests 1-5 in sequence (dispatch table indices) to find which one inits MFP
            // Dispatch table: [1]=0x3338, [2]=0x2646, [3]=0x2744, [4]=0x2852, [5]=0x28EE
            //                 [6]=0x29A0, [7]=0x2AC4, [8]=0x2AE0, [13]=0x28EE(test5), [14]=0x2B28(test6)
            // ND-100 test menu: 1=IOX, 2=Memory, 3=Run, 4=Ident, 5=Int.reset, 6=Int.sw.int
            // The ND-100 test numbers map to dispatch indices — need to find the mapping

            int[] testSequence = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14 };

            for (int t = 0; t < testSequence.Length; t++)
            {
                int testNum = testSequence[t];

                // Read MFP VR before
                byte vrBefore = eth.MemoryMap.ReadMemory(0xEF00D7);

                // Send command
                eth.DeviceRAM.WriteZ(0x0402, 0x00); eth.DeviceRAM.WriteZ(0x0403, 0x03); // CMD_STATUS=3
                eth.DeviceRAM.WriteZ(0x0406, (byte)(testNum >> 8)); eth.DeviceRAM.WriteZ(0x0407, (byte)(testNum & 0xFF));
                eth.DeviceRAM.WriteZ(0x0884, (byte)(testNum >> 8)); eth.DeviceRAM.WriteZ(0x0885, (byte)(testNum & 0xFF));
                eth.DeviceRAM.WriteZ(0x0400, 0x00); eth.DeviceRAM.WriteZ(0x0401, 0x01); // CMD_SEMAPHORE=1
                eth.Write(3, 0x05);

                // Clock
                for (int i = 0; i < 500_000; i++) eth.Clock();

                // Drain INT12
                int drains = 0;
                while ((eth.InterruptBits & (1 << 12)) != 0)
                {
                    eth.IDENT(12);
                    eth.DeviceRAM.WriteZ(0x0440, 0); eth.DeviceRAM.WriteZ(0x0441, 0);
                    eth.Write(3, 0x01);
                    drains++;
                    for (int i = 0; i < 100_000; i++) eth.Clock();
                    if (drains > 10) break;
                }

                // Read MFP VR after
                byte vrAfter = eth.MemoryMap.ReadMemory(0xEF00D7);
                byte ierA = eth.MemoryMap.ReadMemory(0xEF00C7);
                byte ierB = eth.MemoryMap.ReadMemory(0xEF00C9);

                Console.WriteLine($"  Test[{testNum,2}]: PC=0x{eth.CPU.regs.PC:X8} IPL={eth.CPU.regs.IPL} VR=0x{vrAfter:X2} IERA=0x{ierA:X2} IERB=0x{ierB:X2} drains={drains}{(vrAfter != vrBefore ? " *** MFP CHANGED ***" : "")}");

                // Stop if we find MFP initialized
                if (vrAfter != 0)
                {
                    Console.WriteLine($"  *** MFP VR set to 0x{vrAfter:X2} by test {testNum} ***");
                    break;
                }

                // If stuck (PC didn't change), skip remaining
                if (eth.CPU.regs.PC >= 0x2B5E && eth.CPU.regs.PC <= 0x2B62)
                {
                    Console.WriteLine($"  *** STUCK at 0x{eth.CPU.regs.PC:X8} — stopping ***");
                    break;
                }
            }

            Console.WriteLine($"\nFinal: PC=0x{eth.CPU.regs.PC:X8} IPL={eth.CPU.regs.IPL}");
            byte finalVR = eth.MemoryMap.ReadMemory(0xEF00D7);
            byte finalIERA = eth.MemoryMap.ReadMemory(0xEF00C7);
            byte finalIMRA = eth.MemoryMap.ReadMemory(0xEF00D3);
            Console.WriteLine($"MFP: VR=0x{finalVR:X2} IERA=0x{finalIERA:X2} IMRA=0x{finalIMRA:X2} writes={mfpWriteCount}");
        }
    }
}
