//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.GeneralInstruments;
using RetroCore.Chips.Intel.PIT;
using RetroCore.Chips.Motorola.ACIA.MC6850;
using RetroCore.Chips.TexasInstruments;
using RetroCore.Chips.Zilog.SIO;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// The chips of one TDV 2200 family main board, built by <see cref="TdvTerminalMachine"/> from a
    /// terminal model's data and handed to its constructor.
    /// </summary>
    public sealed class TdvTerminalParts
    {
        /// <summary>
        /// The main board's bus.
        /// </summary>
        public readonly RetroCore.SystemBus.SystemBus Bus;

        /// <summary>
        /// The control latches, status buffer and attribute register at 0x50 / 0x60 / 0x70.
        /// </summary>
        public readonly TdvControlPorts Ports;

        /// <summary>
        /// The set-up memory.
        /// </summary>
        public readonly Er3400 Earom;

        /// <summary>
        /// The video timer.
        /// </summary>
        public readonly Tms9927 Vtc;

        /// <summary>
        /// The character display.
        /// </summary>
        public readonly TdvDisplay Display;

        /// <summary>
        /// The memory map.
        /// </summary>
        public readonly TdvMemoryMap MemoryMap;

        /// <summary>
        /// The host line SIO.
        /// </summary>
        public readonly Z80SIO2 Sio;

        /// <summary>
        /// The keyboard MC6850.
        /// </summary>
        public readonly MC6850ACIA KeyboardAcia;

        /// <summary>
        /// The printer MC6850.
        /// </summary>
        public readonly MC6850ACIA PrinterAcia;

        /// <summary>
        /// The baud-rate timer.
        /// </summary>
        public readonly I8253 Pit;

        /// <summary>
        /// The model's keyboard.
        /// </summary>
        public readonly TdvKeyboardBase Keyboard;

        /// <summary>
        /// The keyboard's sounder.
        /// </summary>
        public readonly TdvBeeper Beeper;

        /// <summary>
        /// Factory set-up memory bytes from 0.
        /// </summary>
        public readonly byte[] FactoryParameters;

        /// <summary>
        /// Factory set-up memory bytes 0x50 to 0x5F.
        /// </summary>
        public readonly byte[] FactoryTestTable;

        /// <summary>
        /// The ROM lookup's result for the model's ROM slots, one entry per slot. The model sets it
        /// when it has looked its ROMs up to build the parts (the base constructor needs the parts
        /// before the machine exists); <see cref="TdvTerminalMachine"/> records it as the machine's
        /// ROM report, so the host can tell the user about a missing or wrong ROM file. Empty until
        /// set.
        /// </summary>
        public IReadOnlyList<RomSlotResult> RomReport = Array.Empty<RomSlotResult>();

        /// <summary>
        /// Collects the parts.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="ports">
        /// The control latches.
        /// </param>
        /// <param name="earom">
        /// The set-up memory.
        /// </param>
        /// <param name="vtc">
        /// The video timer.
        /// </param>
        /// <param name="display">
        /// The character display.
        /// </param>
        /// <param name="memoryMap">
        /// The memory map.
        /// </param>
        /// <param name="sio">
        /// The host line SIO.
        /// </param>
        /// <param name="keyboardAcia">
        /// The keyboard MC6850.
        /// </param>
        /// <param name="printerAcia">
        /// The printer MC6850.
        /// </param>
        /// <param name="pit">
        /// The baud-rate timer.
        /// </param>
        /// <param name="keyboard">
        /// The keyboard.
        /// </param>
        /// <param name="beeper">
        /// The sounder.
        /// </param>
        /// <param name="factoryParameters">
        /// Factory set-up bytes from 0.
        /// </param>
        /// <param name="factoryTestTable">
        /// Factory set-up bytes 0x50 to 0x5F.
        /// </param>
        public TdvTerminalParts(RetroCore.SystemBus.SystemBus bus, TdvControlPorts ports, Er3400 earom, Tms9927 vtc, TdvDisplay display,
            TdvMemoryMap memoryMap, Z80SIO2 sio, MC6850ACIA keyboardAcia, MC6850ACIA printerAcia, I8253 pit, TdvKeyboardBase keyboard,
            TdvBeeper beeper, byte[] factoryParameters, byte[] factoryTestTable)
        {
            Bus = bus;
            Ports = ports;
            Earom = earom;
            Vtc = vtc;
            Display = display;
            MemoryMap = memoryMap;
            Sio = sio;
            KeyboardAcia = keyboardAcia;
            PrinterAcia = printerAcia;
            Pit = pit;
            Keyboard = keyboard;
            Beeper = beeper;
            FactoryParameters = factoryParameters;
            FactoryTestTable = factoryTestTable;
        }
    }
}
