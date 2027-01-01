//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Buses.IEC;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.MMU.MOS6510;
using RetroCore.Chips.MOS.Sound.SID;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.C64.Keyboard;
using RetroCore.SystemBus;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// The circuit board of the Commodore 64: the chips on it and how they are connected. Read the
    /// constructor from top to bottom to see the whole machine.
    /// </summary>
    /// <remarks>
    /// The chain in the constructor gives the memory map, the clocks and the interrupt lines. The
    /// <c>Connect...</c> methods below it are the wires between the pins of the chips. What is behind the
    /// board, such as disk drives, files and the host's screen and keyboard, is in <see cref="C64Machine"/>.
    /// </remarks>
    internal sealed class C64Board
    {
        /// <summary>The clock of a PAL C64 in Hz. The processor and all chips below run on it.</summary>
        internal const double PalClock = 985_248;

        // Mains frequency where a PAL C64 is used; it drives the time-of-day clocks of the two CIAs.
        private const uint MainsHz = 50;

        // CIA2 port A. A 1 written to an output pulls the serial line low (inverted by a 7406 chip).
        private const int VicBankBits = 0x03;
        private const int SerialAtnOut = 0x08;
        private const int SerialClockOut = 0x10;
        private const int SerialDataOut = 0x20;
        private const int SerialClockIn = 0x40;
        private const int SerialDataIn = 0x80;

        // CIA1 port B: the fire button of control port 1, also wired to the VIC's light pen input.
        private const int LightPenPin = 0x10;

        private byte _keyboardColumns;          // what CIA1 port A drives onto the columns (0 = selected)

        /// <summary>Puts the chips on the board and connects them.</summary>
        /// <param name="roms">The ROM chips.</param>
        internal C64Board(C64Roms roms)
        {
            // ── The chips ──
            CpuPort = new Mos6510CpuPort();
            CpuPort.SetAddressRange(0x0000, 0x0001);
            Vic = new MOS6569(0xD000);
            Sid = new MOS6581(0xD400);
            Cia1 = NewCia("CIA1", 0xDC00);
            Cia2 = NewCia("CIA2", 0xDD00);
            Keyboard = new C64KeyboardMatrix(roms.CharGen);
            Paddles = new CommodorePaddleSwitch(Sid);
            Mouse = new Commodore1351Mouse(Paddles);
            SerialBus = new IECBus();
            SerialPort = new IecController();
            IoBlock = new C64IoBlock(Vic, Sid, Cia1, Cia2, roms.CharGen);
            Cartridge = new C64Cartridge(IoBlock);

            // ── The board ──
            Bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)

                // The ROMs lie over the RAM. The PLA switches them in and out (C64MemoryMap); a write
                // always goes to the RAM below.
                .Memory()
                    .Ram(0x0002, 0xCFFF, "RAM_low")
                    .Ram(0xE000, 0xFFFF, "RAM_high")
                    .ROM(0xA000, 0xBFFF, C64MemoryMap.Basic).LoadArrayAsOverlay(roms.Basic)
                    .ROM(0xE000, 0xFFFF, C64MemoryMap.Kernal).LoadArrayAsOverlay(roms.Kernal)
                    .ROM(0x8000, 0x9FFF, C64MemoryMap.CartridgeLow).LoadArrayAsOverlay(Cartridge.RomLow, enabledAtBoot: false)
                    .ROM(0xA000, 0xBFFF, C64MemoryMap.CartridgeHighAtA000).LoadArrayAsOverlay(Cartridge.RomHigh, enabledAtBoot: false)
                    .ROM(0xE000, 0xFFFF, C64MemoryMap.CartridgeHighAtE000).LoadArrayAsOverlay(Cartridge.RomHigh, enabledAtBoot: false)
                    .Device(CpuPort, CpuPort.Name)      // $0000-$0001
                    .Device(IoBlock, IoBlock.Name)      // $D000-$DFFF: VIC, SID, colour RAM, CIAs, I/O 1 and 2

                // Every chip gets each clock of the processor, in this order.
                .Clocks(PalClock)
                    .Chip(Vic, "VIC-II")
                    .Chip(Sid, "SID")
                    .Chip(Cia1, "CIA1")
                    .Chip(Cia2, "CIA2")
                    .Chip(CpuPort, "CPU port")          // for the charge its open bits lose
                    // The 1351 sends its position every 512 microseconds, in step with the SID's
                    // 512-clock paddle conversion (1351 manual 2.3; 6581 specification).
                    .Chip(Mouse, "1351 mouse", PalClock / Commodore1351Mouse.CyclesPerSample)
                    .Unclocked(Keyboard)
                    // After the chips: it looks at the R/W pin of the access the processor is about to make.
                    .Chip(Cartridge.FreezeClock, "Freeze button")
                    // Last, so a drive sees the lines as the CIAs left them in the same clock.
                    .Last(SerialBus, "IEC bus")

                .Interrupts()
                    .Irq(Cia1, Vic, ExpansionIrq, Cartridge.FreezeButton.Irq)
                    .Nmi(Cia2, RestoreKey, Cartridge.FreezeButton.Nmi)
                .Build();

            // The chips move at every clock of the CPU: it reports each bus access to the scheduler
            // (C64Machine connects the two), and the VIC's BA output holds it through its RDY pin.
            Cpu = new CpuMOS6502(Bus, CpuLevel6502.NMOS, new CpuOptions { Timing = CpuTiming.Accurate });
            Cpu.ClockSpeed = (float)PalClock;
            // The constant most programs that use ANE count on, as the notes of the ane program in the
            // C64 test collection work out from the programs themselves; not every C64 has it.
            Cpu.AneConstant = 0xEF;
            Cartridge.FreezeClock.Processor = Cpu;

            Expansion = new C64ExpansionPort(Bus, IoBlock, ExpansionIrq);
            Memory = new C64MemoryMap(Bus, CpuPort, IoBlock, Vic, Cartridge, Expansion, roms.CharGen);
            Memory.FillAsAtPowerOn();

            // ── The wires between the chips ──
            ConnectKeyboardAndPaddles();
            ConnectVideo();
            ConnectSerialPort();
            ConnectBanking();
        }

        /// <summary>Gets the memory bus.</summary>
        internal SystemBus.SystemBus Bus { get; }

        /// <summary>Gets the 6510 processor.</summary>
        internal CpuMOS6502 Cpu { get; }

        /// <summary>Gets the I/O port of the 6510 at $0000-$0001.</summary>
        internal Mos6510CpuPort CpuPort { get; }

        /// <summary>Gets the VIC-II video chip.</summary>
        internal MOS6569 Vic { get; }

        /// <summary>Gets the SID sound chip.</summary>
        internal MOS6581 Sid { get; }

        /// <summary>Gets CIA 1: keyboard, control ports, paddle switch, IRQ.</summary>
        internal MOS6526 Cia1 { get; }

        /// <summary>Gets CIA 2: VIC memory bank, serial port, NMI.</summary>
        internal MOS6526 Cia2 { get; }

        /// <summary>Gets the keyboard.</summary>
        internal C64KeyboardMatrix Keyboard { get; }

        /// <summary>Gets the switch that puts the paddle lines of one control port on the SID.</summary>
        internal CommodorePaddleSwitch Paddles { get; }

        /// <summary>Gets the 1351 mouse; its Port says which control port it is in (0 = not plugged in).</summary>
        internal Commodore1351Mouse Mouse { get; }

        /// <summary>Gets the serial (IEC) bus with the disk drives and printers on it.</summary>
        internal IECBus SerialBus { get; }

        /// <summary>Gets the C64's own connection to the serial bus.</summary>
        internal IecController SerialPort { get; }

        /// <summary>Gets what answers at $D000-$DFFF.</summary>
        internal C64IoBlock IoBlock { get; }

        /// <summary>Gets the RESTORE key.</summary>
        internal CommodoreRestoreKey RestoreKey { get; } = new CommodoreRestoreKey();

        /// <summary>Gets the cartridge slot.</summary>
        internal C64Cartridge Cartridge { get; }

        /// <summary>Gets the expansion port, for a device that is not a ROM cartridge.</summary>
        internal C64ExpansionPort Expansion { get; }

        /// <summary>Gets the PLA with what it switches.</summary>
        internal C64MemoryMap Memory { get; }

        /// <summary>Gets control port 1.</summary>
        internal ControllerPort? ControlPort1 { get; private set; }

        /// <summary>Gets control port 2.</summary>
        internal ControllerPort? ControlPort2 { get; private set; }

        // The IRQ pin of the expansion port.
        private InterruptPin ExpansionIrq { get; } = new InterruptPin();

        /// <summary>
        /// Connects the two control ports, and the mouse that can be plugged into one of them, to CIA 1.
        /// </summary>
        /// <param name="port1">Control port 1, on port B.</param>
        /// <param name="port2">Control port 2, on port A.</param>
        internal void ConnectControlPorts(ControllerPort port1, ControllerPort port2)
        {
            ControlPort1 = port1;
            ControlPort2 = port2;
            Mouse.LinesChanged += _ => DriveControlPorts();
        }

        /// <summary>
        /// Puts the switches of both control ports on the pins of CIA 1. The mouse pulls the lines of its
        /// own port as well: left button = FIRE, right button = UP.
        /// </summary>
        internal void DriveControlPorts()
        {
            Mouse.DriveControlPorts(Cia1, ControlPort1!.State, ControlPort2!.State);
            UpdateLightPen();
        }

        /// <summary>
        /// Pulls the RESET line. The memory keeps its contents, as on a real C64.
        /// </summary>
        internal void Reset()
        {
            CpuPort.Reset();
            Vic.Reset();
            Sid.Reset();
            Cia1.Reset();
            Cia2.Reset();
            Keyboard.Reset();
            SerialBus.Reset();               // releases all lines and resets the drives
            Expansion.ResetDevice();         // the expansion port carries the RESET line
            Cartridge.Reset();
            DriveControlPorts();             // the CIAs forgot their input pins; a held stick is still held
            UpdateSerialInputs();
            Memory.Apply();

            // The CPU first (it clears its interrupts), then RESET, so the first instruction step sees it
            // and fetches the reset vector.
            Cpu.Reset();
            Cpu.RaiseInterrupt(IrqType.RESET);
        }

        private static MOS6526 NewCia(string name, uint firstAddress)
        {
            MOS6526 cia = new MOS6526(name);
            cia.SetAddressRange(firstAddress, firstAddress + 0xFF);
            cia.SetTodPinRate((uint)PalClock, MainsHz);
            return cia;
        }

        // CIA 1. The KERNAL selects keyboard columns on port A ($DC00) and reads the rows on port B
        // ($DC01); a pressed key pulls its row to 0. Pins 6 and 7 of port A also choose which control
        // port's paddles reach the SID (CommodorePaddleSwitch has the schematic reference).
        private void ConnectKeyboardAndPaddles()
        {
            Cia1.OnPortWrite += (port, value) =>
            {
                if (port == PortType.PORT_A)
                {
                    Keyboard.SetKeyboardColumn(value);
                    Paddles.SetSelectLines(value);
                    _keyboardColumns = value;
                }
                UpdateLightPen();
            };
            Cia1.OnPortRead += (PortType port, ref byte value) =>
            {
                if (port == PortType.PORT_B)
                {
                    // A read counts as a scan and moves the queue of typed keys on; a peek must not.
                    if (Cia1.IsPeeking)
                    {
                        value = Keyboard.PeekRows(_keyboardColumns);
                        return;
                    }

                    value = Keyboard.ReadKeyboardRow();
                    // The KERNAL scans the keys with its ROM in the map, which HIRAM says.
                    Keyboard.ReadByKernalRom = CpuPort.Hiram;
                }
            };
        }

        // The VIC reads memory by itself, in the 16 KB bank that CIA 2 selects (C64MemoryMap.ReadForVic).
        // Where nothing drives the data bus, the CPU sees the byte the VIC read in the same clock.
        private void ConnectVideo()
        {
            Vic.SetMemoryFetcher(Memory.ReadForVic, Memory.ReadForVicInSecondHalf,
                Memory.PeekForVic, Memory.PeekForVicInSecondHalf);
            Vic.SetBusCallbacks(Memory.IsCharacterRomForVic, () => Cpu.PeekDataBus());
            // BA goes to the RDY pin of the 6510: low stops the processor at its next read.
            Vic.SetBaOutput(low => Cpu.SetReady(!low));
            IoBlock.OpenBus = Vic.FirstHalfByte;
        }

        // CIA 2 port A: the VIC's memory bank, and the serial port.
        private void ConnectSerialPort()
        {
            SerialBus.AddDevice(SerialPort);
            Cia2.OnPortWrite += (port, value) =>
            {
                if (port != PortType.PORT_A)
                {
                    return;
                }
                Memory.VicBank = ~value & VicBankBits;      // the two pins are inverted

                // One write changes the three lines together. Set one by one, the drives would see
                // states that never were on the wires.
                SerialPort.SetLines(
                    atn: (value & SerialAtnOut) != 0,
                    clk: (value & SerialClockOut) != 0,
                    data: (value & SerialDataOut) != 0);
            };
            SerialBus.OnBusChanged += _ => UpdateSerialInputs();
            UpdateSerialInputs();
        }

        // Everything that changes what the PLA selects.
        private void ConnectBanking()
        {
            CpuPort.OnPortOutputChanged += _ => Memory.Apply();
            CpuPort.OnPortWritten += Memory.WriteRamUnderCpuPort;
            Cartridge.LinesChanged += Memory.Apply;
            Expansion.DeviceChanged += Memory.ApplyIntercept;
        }

        // The light pen input can be pulled low by the CIA's own output, the fire button or a key.
        private void UpdateLightPen()
        {
            Vic.SetLightPen((Cia1.PeekPortB() & LightPenPin) == 0);
        }

        // The serial clock and data lines come back on port A of CIA 2. A line pulled low reads 0.
        private void UpdateSerialInputs()
        {
            int pins = 0xFF;
            if (SerialPort.ClockIn)
            {
                pins &= ~SerialClockIn;
            }
            if (SerialPort.DataIn)
            {
                pins &= ~SerialDataIn;
            }
            Cia2.SetPortAInputMask((byte)pins);
        }
    }
}
