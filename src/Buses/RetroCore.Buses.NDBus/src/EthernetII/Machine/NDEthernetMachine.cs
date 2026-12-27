//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

//using Emulated.HW.Motorola.CPU.MC68KM;
using System;
using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.MC68K;

namespace RetroCore.Buses.NDBus.EthernetII.Machine
{
    /// <summary>
    /// This machine is a test-machine to be able to test the Ethernet II interface for the ND-100 series of machines
    /// Its actually a 68000 process, memory and some IO.
    /// </summary>
    [MachineDescription(
        FolderName = "NDEthernet",
        WindowTitle = "ND ETH II Emulator",
        ScreenWidth = 400,
        ScreenHeight = 400,
        XFactor = 2,
        YFactor = 2)]
    [MachineMediaDirectory(MachineMediaType.Programs, "Programs", "Binary programs and firmware")]
    public class NDEthernetMachine : MachineBase
    {
        public NDEthernetMemory mem = null;


        public NDEthernetMachine(MachineEnvironment env, string configID = "") : base(env, configID, HW.Common.Display.Terminals.TerminalType.VT100)
        {
            mem = new NDEthernetMemory(512 * 1024); // 512KB memory

            ISystemBus bus = new SystemBusAdapter(mem);

            // OLD: Hardcoded file path
            //byte[] nd_100_ethII = File.ReadAllBytes(@"D:\ETHII.BIN");
            //byte[] nd_100_ethII = File.ReadAllBytes(@"D:\ETH_2.BIN");

            // NEW: Use metadata-driven service API
            byte[] nd_100_ethII = Media.ReadFile(MachineMediaType.Programs, "ETH_2.BIN");
            if (nd_100_ethII == null)
            {
                throw new FileNotFoundException("ETH_2.BIN not found in Programs directory. Please place the binary in: " +
                    Directories.GetMediaDirectoryPath(MachineMediaType.Programs));
            }

            mem.LoadRAM(0, nd_100_ethII);


            //cpu = new Cpu68KM(mem, Cpu68KM.CpuType.MC68010); // Needs to be a 010 because Musashi 68k emulator's bus-error logic
            cpu = new Cpu68K(bus); // Needs to be a 010 because Musashi 68k emulator's bus-error logic

            cpu.ResetVector = 0x3BAA; // TODO

            cpu.SetIrqFlag(IrqType.RESET);

            // Initialize UI interface
            base.WindowTitle = "ND ETH II Emulator";
            base.ScreenWidth = 400;
            base.ScreenHeight = 400;
            base.xFactor = 2;
            base.yFactor = 2;
        }


        public override void ConsoleKeyPressed(ConsoleKeyInfo k)
        {
            //mem.PushKeyboardKey(k.KeyChar, true);
        }



        public override void Reset()
        {
            mem.Reset();
            cpu.SetIrqFlag(IrqType.RESET);
        }
    }
}
