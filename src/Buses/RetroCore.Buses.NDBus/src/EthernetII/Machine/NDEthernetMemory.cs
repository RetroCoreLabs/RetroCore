//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.Chips.Motorola.MFP.MC68901;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.EthernetII.Machine
{
    public class NDEthernetMemory : MachineMemory
    {
        RAM ram;
        RAM protect_table;

        MC68901MFP mfp;

        public NDEthernetMemory(uint memsize)
        {
            ram = new RAM(0, memsize, "RAM");

            // EF_00CO - EF_00FF   (including EF_01C0 - EF_01FF)
            mfp = new MC68901MFP(0xEF_00C0, 0x3F);


            protect_table = new RAM(0xF0_0000, 0x7_FFFF, "Protect table");

        }

        public override void Clock(InterruptInfo ii)
        {
            // add call to Clock() function if you add IO devices to the memorymapping
        }

        public override MemoryBase LoadRom(MemoryType type, byte[] bytes)
        {
            if (ram.Load(0, bytes)) return ram;
            return null;
            //
        }

        /// <summary>
        /// Load byte array into RAM
        /// </summary>
        /// <param name="offset"></param>
        /// <param name="bytes"></param>
        /// <returns>TRUE if no errors, False if byte array didnt fit memory</returns>
        public bool LoadRAM(uint offset, byte[] bytes)
        {
            return ram.Load(offset, bytes);
        }


        public override void Reset()
        {
            // add call to reset mem/io
            ram.Reset();
        }

        private MemoryBase? FindMemoryBank(uint address)
        {

            if ((address >= 0xEF_0100) && (address <= 0xEF_01FF))
            {
                // Clear bit 8 so EF_O1XX is the same as EF_00XX
                address &= 0xFF_FEFF;

            }

            if (mfp.IsMappedAddress(address))
                return mfp;



            if (protect_table.IsMappedAddress(address))
                return protect_table;

            if (ram.IsMappedAddress(address))
                return ram;




            return null;
        }


        public override byte ReadMemory(uint address)
        {

            MemoryUnavailable = false;

            var mem = FindMemoryBank(address);
            if (mem is not null)
            {
                return mem.Read(address);
            }

            // ND ETHERNET CONTRL
            if ((address >= 0xF8_000) && (address <= 0xFF_FFFF))
            {
                uint addr2 = address - 0xF8_FFFF;
                if (ram.IsMappedAddress(addr2))
                    return ram.Read(addr2);
            }

            if (address == 0) return 0x00;


            MemoryUnavailable = true;
            Logger.Log($"Error: Trying to READ unmapped Address 0x{address:X8}", Logger.LogLevel.Machine);
            return 0xFF;
        }


        public override void WriteMemory(uint address, byte value)
        {

            MemoryUnavailable = false;


            var mem = FindMemoryBank(address);
            if (mem is not null)
            {
                mem.Write(address, value);
                return;
            }

            // ND ETHERNET CONTRL
            if ((address >= 0xF8_000) && (address <= 0xFF_FFFF))
            {
                uint addr2 = address - 0xF8_0000;
                if (ram.IsMappedAddress(addr2))
                {
                    ram.Write(addr2, value);
                    return;
                }
            }

            Logger.Log($"Error: Trying to Write unmapped Address 0x{address:X8} Value 0x{value:X2)}", Logger.LogLevel.Machine);
            MemoryUnavailable = true;
        }
        public override string GetMemoryName(uint address)
        {
            if (ram.IsMappedAddress(address))
                return ram.MemoryName;

            return "(NULL)";
        }

        public override bool IsROM(uint address)
        {
            // This is RAM
            return false;
        }

        public void xPushKeyboardKey(char keyChar, bool v)
        {
            // Implement somehow
        }
    }
}
