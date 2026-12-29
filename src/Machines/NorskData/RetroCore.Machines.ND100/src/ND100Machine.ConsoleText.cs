//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using DapMemoryReference = RetroCore.Debugger.Abstractions.DebugMemoryReference;
using DapAddressSpace = RetroCore.Debugger.Abstractions.DebugAddressSpace;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Chips.Terminal.Terminals;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND100;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100.Utilities.FileLoader;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.Machines.ND100
{
    // Characters to and from the console terminal.
    public partial class ND100Machine
    {
        #region Handle Keyboard input and screen output

        /// <summary>
        /// Received data to be sent to host (When in GUI)
        /// </summary>
        /// <param name="out_char"></param>
        public void SerialDataOutput(char out_char)
        {
            // The operator console is a 7-bit terminal with even parity. SINTRAN puts that
            // parity bit in bit 7 and programs the line as 8 data bits, so a typed key has
            // to carry the bit or SINTRAN rejects it. TCP input does not come through here.
            mem.PushTerminalKey(WithEvenParity(out_char), true);
        }

        /// <summary>
        /// The low 7 bits of a typed character with even parity in bit 7.
        /// </summary>
        /// <param name="c">
        /// The character from the local keyboard.
        /// </param>
        /// <returns>
        /// The 7-bit character, with bit 7 set when those bits have an odd number of 1-bits.
        /// </returns>
        private static char WithEvenParity(char c)
        {
            int value = c & 0x7F;
            if (NDBusTerminal.oddParity[value] == 1)
                value |= 0x80;
            return (char)value;
        }

        /// <summary>
        /// Received data to be sent to host (When in ConsoleMode)
        /// </summary>
        /// <param name="k"></param>
        public void ConsoleKeyPressed(ConsoleKeyInfo k)
        {
            // Ctrl+Space = NUL (0x00), the XMSG connect-to exit character.
            // Console.ReadKey reports Ctrl+Space as KeyChar 0x20 (Windows) or
            // 0x00 (some Unix terminals) with the Control modifier set; check
            // the key+modifier explicitly so a plain space is never sent.
            if (k.Key == ConsoleKey.Spacebar && (k.Modifiers & ConsoleModifiers.Control) != 0)
            {
                SerialDataOutput('\0');
                return;
            }

            // LOCAL console keyboard only: map a national Unicode letter (e.g. a
            // Norwegian 'æ' = U+00E6) back to its 7-bit ISO 646 position ('{' =
            // 0x7B) before it enters the ND. Host-keyboard-layout independent.
            // Telnet/TCP input never reaches here — it stays raw 7-bit.
            char c = Nd100NationalCharset.DisplayToSevenBit(k.KeyChar, ConsoleCharset);
            SerialDataOutput(c);

        }
        private void ConsoleOutput(int deviceId, char out_char)
        {
            // Device-level trace: log every console character together with the CPU
            // P register and PIL that produced it. The IOX write to the terminal's
            // data register is synchronous with instruction execution, so P here is
            // the word AFTER the IOX that emitted the character. Enable with
            // DEBUGTRACE 2 <dest>. Used to trace garbled console text back to the
            // emitting routine (see DOCS\BUG_SINTRAN_M_ErrorText_Garbled.md).
            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
            {
                var ndregs = (RetroCore.CPU.ND100.Registers)NDcpu.CpuRegisters;
                string printable = (out_char >= 0x20 && out_char < 0x7F) ? out_char.ToString() : ".";
                Logger.Log($"CONOUT '{printable}' (0x{(int)out_char:X2}) P={Numeric.Num2Str(ndregs.currentRegisters.P)} PIL={ndregs.PIL} " +
                    $"A={Numeric.Num2Str(ndregs.currentRegisters.A)} T={Numeric.Num2Str(ndregs.currentRegisters.T)} X={Numeric.Num2Str(ndregs.currentRegisters.X)} " +
                    $"B={Numeric.Num2Str(ndregs.currentRegisters.B)} L={Numeric.Num2Str(ndregs.currentRegisters.L)} D={Numeric.Num2Str(ndregs.currentRegisters.D)}", Logger.LogLevel.Device);
            }

            // SINTRAN puts even parity in bit 7 and programs the console line as 8 data bits,
            // so the card delivers that bit (2026-12-11). This screen is a 7-bit terminal and
            // drops it before the national-character translation. A key typed here is given
            // the same even parity on the way in. The card's own output to any other terminal
            // still carries the bit.
            char c = Nd100NationalCharset.SevenBitToDisplay((char)(out_char & 0x7F), ConsoleCharset);
            if (!AddConsoleChar(c))
                Logger.DbgC(c.ToString());
        }

        /// <summary>
        /// Expose the machine's CONSOLE terminal (IOX 0300, ident 1) on an already
        /// started TCP server port, so it can be driven with telnet exactly like the
        /// terminals added with "device add TERM n --port=P".
        /// </summary>
        /// <remarks>
        /// The console terminal is created by ND100Memory itself, not by "device add",
        /// so it was the ONE terminal with no way to reach it other than the local
        /// keyboard. That makes a headless run (script-driven CLI, output redirected to
        /// a file) impossible to log in to, because SINTRAN answers "SYSTEM UNAVAILABLE"
        /// on every other terminal until an operator runs @SET-AVAILABLE from the
        /// console. Start the server first with "tcp start &lt;port&gt;".
        /// </remarks>
        /// <param name="tcpPort">Port of a TCP server already started on this machine.</param>
        /// <returns>True if the console terminal was registered on that port.</returns>
        public bool AttachConsoleToTcp(int tcpPort)
        {
            var console = mem.DefaultConsoleTerminal;
            if (console == null) return false;
            if (!ConnectionManager.RegisterTcpDevice(console, tcpPort)) return false;

            // Ctrl-E (byte 05) on this connection stops the CPU and opens the RetroCore command console
            // on the same connection, as Ctrl-E does in the RetroCore window. Always on.
            ConsoleBreakLine? breakLine = ConnectionManager.EnableConsoleBreak(console);
            if (breakLine != null && !_consoleBreakHooked)
            {
                breakLine.OnBreakRequested += ConsoleBreakRequested;
                _consoleBreakHooked = true;
            }
            return true;
        }

        /// <summary>
        /// Ctrl-E arrived on the operator console's TCP connection: stop like Ctrl-E in the window.
        /// </summary>
        private void ConsoleBreakRequested()
        {
            RequestUserBreak("Ctrl-E on the TCP console");
            OpenCommandLine();
        }

        #endregion Handle Keyboard input and screen output
    }
}
