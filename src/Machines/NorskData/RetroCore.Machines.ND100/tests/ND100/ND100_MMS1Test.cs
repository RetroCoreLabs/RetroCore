//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
//  ██████╗ ███████╗████████╗██████╗  ██████╗  ██████╗ ██████╗ ██████╗ ███████╗
//  ██╔══██╗██╔════╝╚══██╔══╝██╔══██╗██╔═══██╗██╔════╝██╔═══██╗██╔══██╗██╔════╝
//  ██████╔╝█████╗     ██║   ██████╔╝██║   ██║██║     ██║   ██║██████╔╝█████╗
//  ██╔══██╗██╔══╝     ██║   ██╔══██╗██║   ██║██║     ██║   ██║██╔══██╗██╔══╝
//  ██║  ██║███████╗   ██║   ██║  ██║╚██████╔╝╚██████╗╚██████╔╝██║  ██║███████╗
//  ╚═╝  ╚═╝╚══════╝   ╚═╝   ╚═╝  ╚═╝ ╚═════╝  ╚═════╝ ╚═════╝ ╚═╝  ╚═╝╚══════╝
//                      Copyright (C) 1985-2026 Ronny Hansen
//               "Emulating yesterday's technology with today's code"
//
//  ┌─ FREEWARE NOTICE ──────────────────────────────────────────────────────┐
//  │ This software is distributed under the BSD License.                    │
//  │ Read 'LICENSE' for complete license terms and conditions.              │
//  │ No warranty expressed or implied. Use at your own risk, dude!          │
//  └────────────────────────────────────────────────────────────────────────┘

using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Machines.ND100;
using NUnit.Framework.Internal;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.Machines.ND100.Tests
{
    public class ND100_MMS1Test
    {

        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        RetroCore.CPU.ND100.Registers ndregs;

        CpuND100.CpuType cputype = CpuND100.CpuType.ND100;
        CpuND100.MMSType mmstype = CpuND100.MMSType.MMS1; // MMS1 with 4 pages

        readonly ushort test_value = 0x7766;

        [SetUp]
        public void Setup()
        {
            //mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype, "", null); // 16 MWord = 32 MB (memory management was ready for 32MB)
            mem = new ND100Memory(8 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test); // 8 MWord = 16 MB (max memory to be known ND machines had)
            //mem = new ND100Memory(512 * 1024 * 2, cputype, "", null); // 0.5 MWord = 1 MB (max with NORMAL (not extended)


            var systemBus = mem.Bus;
            cpu = new CpuND100(systemBus, cputype, mmstype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;
            ndregs = (RetroCore.CPU.ND100.Registers)regs;
        }




        private void setPCR(ushort ring, ushort level, ushort apt, ushort ptn)
        {
            ushort pcr = 0;


            if (ring > 0b11)
            {
                throw new Exception("Invalid ring");
            }


            if (level > 15)
            {
                throw new Exception("Invalid level");
            }




            if (mmstype == MMSType.MMS2)
            {
                if ((apt > 0b1111) || (ptn > 0b1111))
                {
                    throw new Exception("To big page table number -  must be between 0 and 15");
                }


                pcr = (ushort)(ring |
                             1 << 2 | // bit 2 is true => MMS2 (16 page tables)
                         level << 3 | // level 
                           apt << 7 | // apt 
                        (ptn << 11)); // pt 


            }
            else
            {
                if ((apt > 0b11) || (ptn > 0b11))
                {
                    throw new Exception("To big page table number -  must be between 0 and 3");
                }
                pcr = (ushort)(ring |
                             0 << 2 | // bit 2 is false => MMS1 (4 page tables)
                         level << 3 | // level 
                           apt << 7 | // apt 
                        (ptn << 11)); // pt 


            }

            ndregs.PCR[regs.PIL] = pcr;
        }

        [Test]
        public void MMS1_MemoryMapping_EXTENDED()
        {
            AccessMode am = AccessMode.READ;
            PageTable pt = PageTable.StandardPageTable;

            uint virtualAddress = 1 << 10; //VPN=1, Displacement = 0
            ushort level = 0;
            ushort apt = 1;
            ushort ptn = 3;

            regs.PONI = true; // Enable Memory management 
            regs.SEXI = true; // Extended memory mode (24 bit vs 19) // 16 pt mode is always EXTENDED (?)
            //regs.SEXI = false; // Normal memory mode (19 bit)

            // Ring 3 has no limits
            setPCR(3, level, apt, ptn);


            // Set up shadow memory for mappings
            // 4 page tables start at 177400 (0xFF00) in NORMAL mode  (1*64*4 = 256 words)
            // 4 page tables start at 177000 (0xFE00) in EXTENDED mode (2*64*4 = 512 words)
            uint shadowMemStart = 0xFE00;

            // 7 bits adressing for VPN, ie the hightest 7 bits in an virtual address points to the mapping

            uint shadowMem = shadowMemStart;

            ushort highPT = 1 << 15 | 1 << 14 | 1 << 9; // WPM (Write, bit 15=1), RPM(read, bit 14=1), RING =1 (bit 10-9)

            for (int pageTable = 0; pageTable < 4; pageTable++)
            {
                for (ushort vpn = 0; vpn < 64; vpn++) // vpn is the highest 6 bits of the virtual address
                {
                    //ushort ppn = vpn;
                    //ushort ppn = 0b11111;
                    //ushort ppn = 0x3FFF; // 14 high bits (0-13) set at position 10-24 in physical address (for machines with 16MW/32MB)
                    ushort ppn = 0x1FFF; // 13 high bits (0-12) set at position 10-24 in physical address (for machines with 8MW/16MB)


                    ndregs.pagingTables.Write(shadowMem++, highPT, regs.SEXI);
                    ndregs.pagingTables.Write(shadowMem++, ppn, regs.SEXI); // physical page number (PPN) info
                }
            }

            // Set Ring 1, user mode - can access memory for ring 0 and 1
            setPCR(1, level, apt, ptn);

            virtualAddress = 0xFFFF; //Highest memory available

            // loop through all page tables and test read-write at max memory position
            try
            {


                // Standard page table
                pt = PageTable.StandardPageTable;
                for (ushort pti = 0; pti < 4; pti++)
                {
                    setPCR(1, level, 0, pti);

                    int physicalAddress = cpu.mapVirtualToPhysical(virtualAddress, am, pt);
                    if (physicalAddress < 0)
                    {
                        Assert.Fail("Memory out of range");
                    }
                    Assert.That(physicalAddress, Is.EqualTo(0x7FFFFF), "Physical memory address"); // 23 bits of 1 (16 MegaByte)

                    ushort write_memval = (ushort)((pti + 1) + 0x1230);
                    cpu.WriteVirtualMemory(virtualAddress, write_memval, pt);
                    int read_memval = cpu.ReadVirtualMemory(virtualAddress, pt);

                    Assert.That(read_memval, Is.EqualTo(write_memval), "Memory value");
                }


                // Alternative Page Table
                pt = PageTable.AlternativePageTable;
                for (ushort apti = 0; apti < 4; apti++)
                {
                    setPCR(1, level, apti, 0);

                    int physicalAddress = cpu.mapVirtualToPhysical(virtualAddress, am, pt);
                    if (physicalAddress < 0)
                    {
                        Assert.Fail("Memory out of range");
                    }
                    Assert.That(physicalAddress, Is.EqualTo(0x7FFFFF), "Physical memory address"); // 23 bits of 1 (16 MegaByte)

                    ushort write_memval = (ushort)((apti + 1) + 0x3210);
                    cpu.WriteVirtualMemory(virtualAddress, write_memval, pt);
                    int read_memval = cpu.ReadVirtualMemory(virtualAddress, pt);

                    Assert.That(read_memval, Is.EqualTo(write_memval), "Memory value");
                }

            }
            catch (Exception ex)
            {

                Assert.Fail("Exception thrown: " + ex.Message);
            }


            regs.PONI = false; // turn of MM
            Assert.Pass();

        }


        [Test]
        public void MMS1_MemoryMapping_NORMAL()
        {

            AccessMode am = AccessMode.READ;
            PageTable pt = PageTable.StandardPageTable;

            uint virtualAddress = 1 << 10; //VPN=1, Displacement = 0
            ushort level = 0;
            ushort apt = 1;
            ushort ptn = 3;

            regs.PONI = true; // Enable Memory management 
            //regs.SEXI = true; // Extended memory mode (24 bit vs 19) // 16 pt mode is always EXTENDED (?)
            regs.SEXI = false; // Normal memory mode (19 bit)

            // Ring 3 has no limits
            setPCR(3, level, apt, ptn);


            // Set up shadow memory for mappings
            // 4 page tables start at 177400 (0xFF00) in NORMAL mode  (1*64*4 = 256 words)
            // 4 page tables start at 177000 (0xFE00) in EXTENDED mode (2*64*4 = 512 words)
            uint shadowMemStart = 0xFF00;

            // 7 bits adressing for VPN, ie the hightest 7 bits in an virtual address points to the mapping

            uint shadowMem = shadowMemStart;

            ushort pte_normal = 1 << 15 | 1 << 14 | 1 << 9; // WPM (Write, bit 15=1), RPM(read, bit 14=1), RING =1 (bit 10-9)

            for (int pageTable = 0; pageTable < 4; pageTable++)
            {
                for (ushort vpn = 0; vpn < 64; vpn++) // vpn is the highest 6 bits of the virtual address
                {
                    //ushort ppn = vpn;
                    //ushort ppn = 0b11111;
                    //ushort ppn = 0x3FFF; // 14 high bits (0-13) set at position 10-24 in physical address (for machines with 16MW/32MB)
                    ushort ppn = 0x1FF; // 9 high bits (0-8) set at position 10-19 in physical address (for machines with 0.5MW/1MB)


                    ndregs.pagingTables.Write(shadowMem++, (ushort)(pte_normal | ppn), regs.SEXI); // pte + physical page number (PPN) info                    
                }
            }

            // Set Ring 1, user mode - can access memory for ring 0 and 1
            setPCR(1, level, apt, ptn);

            virtualAddress = 0xFFFF; //Highest memory available

            // loop through all page tables and test read-write at max memory position
            try
            {


                // Standard page table
                pt = PageTable.StandardPageTable;
                for (ushort pti = 0; pti <= 3; pti++)
                {
                    setPCR(1, level, 0, pti);

                    int physicalAddress = cpu.mapVirtualToPhysical(virtualAddress, am, pt);
                    if (physicalAddress < 0)
                    {
                        Assert.Fail("Memory out of range");
                    }
                    Assert.That(physicalAddress, Is.EqualTo(0x7FFFF), "Physical memory address"); // 19 bits of 1 (1 MegaByte)

                    ushort write_memval = (ushort)((pti + 1) + 0x1230);
                    cpu.WriteVirtualMemory(virtualAddress, write_memval, pt);
                    int read_memval = cpu.ReadVirtualMemory(virtualAddress, pt);

                    Assert.That(read_memval, Is.EqualTo(write_memval), "Memory value");
                }


                // Alternative Page Table
                pt = PageTable.AlternativePageTable;
                for (ushort apti = 0; apti <= 3; apti++)
                {
                    setPCR(1, level, apti, 0);

                    int physicalAddress = cpu.mapVirtualToPhysical(virtualAddress, am, pt);
                    if (physicalAddress < 0)
                    {
                        Assert.Fail("Memory out of range");
                    }
                    Assert.That(physicalAddress, Is.EqualTo(0x7FFFF), "Physical memory address"); // 19 bits of 1 (1 MegaByte)

                    ushort write_memval = (ushort)((apti + 1) + 0x3210);
                    cpu.WriteVirtualMemory(virtualAddress, write_memval, pt);
                    int read_memval = cpu.ReadVirtualMemory(virtualAddress, pt);

                    Assert.That(read_memval, Is.EqualTo(write_memval), "Memory value");
                }

            }
            catch (Exception ex)
            {

                Assert.Fail("Exception thrown: " + ex.Message);
            }


            regs.PONI = false; // turn of MM
            Assert.Pass();

        }

    }
}
