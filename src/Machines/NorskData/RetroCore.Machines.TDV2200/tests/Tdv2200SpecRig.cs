//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// One booted TDV 2200/9 S for the terminal specification: the real firmware, driven only
    /// through its inputs (keyboard line, host line, set-up menu keys) and read only through its
    /// outputs (host line bytes, character and attribute RAM, the cursor, the picture).
    /// </summary>
    internal sealed class Tdv2200SpecRig
    {
        /// <summary>
        /// Instructions from reset until the host line is up: the same count the host-line tests use.
        /// </summary>
        public const int BootInstructions = 21_000_000;

        /// <summary>
        /// Instructions run after each host byte: about 20 character times at 9600 bit/s, as the
        /// graphics link tests pace the host.
        /// </summary>
        public const int InstructionsPerHostByte = 50_000;

        /// <summary>
        /// One quiet-wait round.
        /// </summary>
        public const int QuietRoundInstructions = 400_000;

        /// <summary>
        /// The most rounds a quiet wait runs.
        /// </summary>
        public const int QuietMaxRounds = 30;

        /// <summary>
        /// Rounds in a row with no host byte that end a quiet wait.
        /// </summary>
        public const int QuietRoundsNeeded = 3;

        /// <summary>
        /// Screen rows.
        /// </summary>
        public const int Rows = 25;

        /// <summary>
        /// Screen columns.
        /// </summary>
        public const int Columns = 80;

        private readonly List<byte> _hostOut = new List<byte>();
        private readonly object _hostOutLock = new object();

        private Tdv2200SpecRig(TDV2200Machine machine, IMachineConsole line)
        {
            Machine = machine;
            Line = line;
            line.OnByteOutput += OnHostByte;
        }

        /// <summary>
        /// The machine.
        /// </summary>
        public TDV2200Machine Machine { get; }

        /// <summary>
        /// The host line (serial0).
        /// </summary>
        public IMachineConsole Line { get; }

        /// <summary>
        /// Boots a terminal from the given set-up bytes.
        /// </summary>
        /// <param name="setupBytes">
        /// The eleven set-up parameter bytes, programmed into the set-up chip over the factory
        /// contents before reset.
        /// </param>
        /// <param name="nvramFolder">
        /// A scratch folder for the machine's set-up file.
        /// </param>
        /// <returns>
        /// The booted rig, host line up.
        /// </returns>
        public static Tdv2200SpecRig Boot(byte[] setupBytes, string nvramFolder)
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = nvramFolder;
            machine.Cpu.ClockSpeed = 0;
            machine.ProgramFactorySetupMemory();
            for (int i = 0; i < setupBytes.Length; i++)
            {
                machine.Earom.ProgramPackedByte(i, setupBytes[i]);
            }
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            if (!machine.CharacterDevices.Attach(line.Name, new SpecTransport(), "spec"))
            {
                throw new InvalidOperationException("the host line did not attach");
            }
            machine.Reset();
            machine.Run(BootInstructions);
            return new Tdv2200SpecRig(machine, line);
        }

        /// <summary>
        /// The bytes the terminal sent to the host since the last <see cref="TakeHostBytes"/>.
        /// </summary>
        /// <returns>
        /// The bytes, oldest first.
        /// </returns>
        public byte[] TakeHostBytes()
        {
            lock (_hostOutLock)
            {
                byte[] bytes = _hostOut.ToArray();
                _hostOut.Clear();
                return bytes;
            }
        }

        /// <summary>
        /// Sends bytes from the host, each followed by <see cref="InstructionsPerHostByte"/>.
        /// </summary>
        /// <param name="bytes">
        /// The bytes.
        /// </param>
        public void SendFromHost(ReadOnlySpan<byte> bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                int tries = 0;
                while (!Line.TryWriteByte(bytes[i]))
                {
                    Machine.Run(1_000);
                    if (++tries > 100_000)
                    {
                        throw new InvalidOperationException("the host line never took byte " + i);
                    }
                }
                Machine.Run(InstructionsPerHostByte);
            }
        }

        /// <summary>
        /// Puts bytes on the keyboard line as the 4580 sends them, one per character time.
        /// </summary>
        /// <param name="bytes">
        /// The keyboard bytes, for example a ROM code, or FF and a control code.
        /// </param>
        public void SendFromKeyboard(ReadOnlySpan<byte> bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                Machine.SendKeyCode(bytes[i]);
            }
        }

        /// <summary>
        /// Presses and releases a host key through the 4580 model, as a user does.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        /// <param name="withCtrl">
        /// True to hold Ctrl.
        /// </param>
        /// <param name="runAfter">
        /// Instructions to run after the release.
        /// </param>
        public void Press(HostKey key, bool withCtrl, int runAfter)
        {
            if (withCtrl)
            {
                Machine.KeyDown(HostKey.LeftCtrl);
            }
            Machine.KeyDown(key);
            Machine.Run(100_000);
            Machine.KeyUp(key);
            if (withCtrl)
            {
                Machine.KeyUp(HostKey.LeftCtrl);
            }
            Machine.Run(runAfter);
        }

        /// <summary>
        /// Runs until the host line has been quiet for <see cref="QuietRoundsNeeded"/> rounds in a
        /// row, at most <see cref="QuietMaxRounds"/> rounds. Late bytes exist (KOPI's 10).
        /// </summary>
        /// <returns>
        /// The rounds run.
        /// </returns>
        public int RunUntilQuiet()
        {
            int quiet = 0;
            int rounds = 0;
            int seen;
            lock (_hostOutLock)
            {
                seen = _hostOut.Count;
            }
            while (rounds < QuietMaxRounds && quiet < QuietRoundsNeeded)
            {
                Machine.Run(QuietRoundInstructions);
                rounds++;
                int now;
                lock (_hostOutLock)
                {
                    now = _hostOut.Count;
                }
                quiet = now == seen ? quiet + 1 : 0;
                seen = now;
            }
            return rounds;
        }

        /// <summary>
        /// Reads the screen as shown: every cell's character and attribute by screen row, and the
        /// cursor.
        /// </summary>
        /// <returns>
        /// The screen.
        /// </returns>
        public Tdv2200ScreenState Snapshot()
        {
            Tdv2200ScreenState state = new Tdv2200ScreenState();
            RetroCore.Chips.TexasInstruments.Tms9927 vtc = Machine.Vtc;
            int rowsPerFrame = vtc.DataRowsPerFrame;
            int first = vtc.FirstDisplayedRow;
            for (int row = 0; row < Rows; row++)
            {
                int ramRow = rowsPerFrame > 0 ? (row + first) % rowsPerFrame : row;
                for (int col = 0; col < Columns; col++)
                {
                    uint address = (uint)((ramRow << 8) + col);
                    state.Characters[(row * Columns) + col] = Machine.Display.ReadCharacter(address);
                    state.Attributes[(row * Columns) + col] = Machine.Display.ReadAttribute(address);
                }
            }
            state.CursorRow = rowsPerFrame > 0 ? (vtc.CursorRowAddress - first + rowsPerFrame) % rowsPerFrame : vtc.CursorRowAddress;
            state.CursorColumn = vtc.CursorCharacterAddress;
            state.CursorShown = Machine.Ports.Cen;
            return state;
        }

        /// <summary>
        /// The text of one screen row, for menu checks: printable characters as themselves.
        /// </summary>
        /// <param name="row">
        /// The screen row.
        /// </param>
        /// <returns>
        /// The row text.
        /// </returns>
        public string RowText(int row)
        {
            return Machine.Display.GetRowText(row);
        }

        /// <summary>
        /// Deletes a scratch folder made for machines.
        /// </summary>
        /// <param name="folder">
        /// The folder.
        /// </param>
        public static void RemoveFolder(string folder)
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }

        private void OnHostByte(byte value)
        {
            lock (_hostOutLock)
            {
                _hostOut.Add(value);
            }
        }

        /// <summary>
        /// A host line transport that is always open and takes nothing: the rig reads the line's
        /// bytes itself.
        /// </summary>
        private sealed class SpecTransport : IConsoleTransport
        {
            public ConsoleTransportState State { get; set; } = ConsoleTransportState.Open;

            public string Name => "spec";

            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }

            public void Attach(IMachineConsole console)
            {
            }

            public void Detach()
            {
                State = ConsoleTransportState.Closed;
            }
        }
    }

    /// <summary>
    /// The screen as the rig read it.
    /// </summary>
    internal sealed class Tdv2200ScreenState
    {
        /// <summary>
        /// Character codes, row by row, 80 a row.
        /// </summary>
        public byte[] Characters { get; } = new byte[Tdv2200SpecRig.Rows * Tdv2200SpecRig.Columns];

        /// <summary>
        /// Attribute bytes, row by row, 80 a row.
        /// </summary>
        public byte[] Attributes { get; } = new byte[Tdv2200SpecRig.Rows * Tdv2200SpecRig.Columns];

        /// <summary>
        /// The cursor's screen row.
        /// </summary>
        public int CursorRow { get; set; }

        /// <summary>
        /// The cursor's column.
        /// </summary>
        public int CursorColumn { get; set; }

        /// <summary>
        /// Whether the cursor is enabled (control port 2 CEN).
        /// </summary>
        public bool CursorShown { get; set; }
    }
}
