//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Sinclair;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.Z80;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.ZXSpectrum.Snapshot;
using RetroCore.Machines.ZXSpectrum.Tape;

namespace RetroCore.Machines.ZXSpectrum
{
    /// <content>
    /// The files of the ZX Spectrum: saved games (snapshots) that are loaded and saved, the tape deck with the tapes
    /// that are played into the EAR input, and the recorder that keeps what SAVE sends to the tape output.
    /// </content>
    public partial class ZXSpectrumMachine : ITapeDeckMachine
    {
        // The value port $7FFD gets when a saved game of a 48K is loaded into the 128: bit 4 switches in ROM 1, the
        // 48 BASIC, and bit 5 locks the paging, with bank 0 at $C000 and the normal screen. It is the value the 128
        // itself has in the port after "48 BASIC" was chosen in its menu (measured, see the test
        // Spectrum128_48Basic_LeavesPagingAt30).
        private const byte Port7FFDIn48KMode = 0x30;

        // The value port $1FFD of a +2A or a +3 gets when a saved game of a machine without that port is loaded: bit 2
        // set, so bit 4 of $7FFD picks between ROM 2 and ROM 3, and ROM 3 is the 48 BASIC that such a game expects
        // where a 48K has its one ROM and a 128 its ROM 1. It is the value the +3 itself has in the port after
        // "48 BASIC" was chosen in its menu (measured, see the test WithItsRoms_48BasicOfTheMenu_LeavesThePagingPortsAt).
        private const byte Port1FFDWithoutIt = 0x04;

        // Bits 3 and 4 of port $1FFD, the disk motor and the printer strobe: they are no paging.
        private const byte Port1FFDNoPagingBits = 0x18;

        private const ushort PagingPort = 0x7FFD;
        private const ushort SecondPagingPort = 0x1FFD;
        private const ushort SoundSelectPort = 0xFFFD;
        private const ushort SoundDataPort = 0xBFFD;
        private const uint TopBankAddress = 0xC000;

        // The tape recorder looks 50 times a second whether a block has ended. This is no part of the real machine: a
        // real recorder just runs. The rate only sets how soon after the last pulse the block is written to the file.
        private const double SaveWatchHz = 50.0;

        // What the deck says about SAVE until a block has been saved; then it names the file.
        private const string SaveGoesToANewFile =
            "SAVE is recorded by itself, into a new file saved-001.tap (or the next free number) in the tape folder. The tape in the deck is never written.";

        private readonly TapeDeck _deck = new TapeDeck();
        private readonly TapeRecorder _recorder = new TapeRecorder();

        // The cassette input as a stream of bytes: a host transport (a file, a network line) sends the bytes of a .tap
        // file into it, and the run loop hands them to the deck. 64 KB is room enough, the deck takes them out at once.
        private readonly MachineConsole _tapeDevice = new MachineConsole("tape", ConsoleKind.Unknown, bufferSize: 64 * 1024);

        private TapeEarFeed? _tapeFeed;
        private TapeSaveWatch? _saveWatch;
        private bool _tapeIn;
        private bool _tapeFromStream;
        private string _tapeName = string.Empty;
        private bool _micLevel;
        private string? _savedTapeFolder;
        private string? _savedTapeFile;

        /// <summary>
        /// Gets the tape deck. It is always there; <see cref="HasTape"/> says whether a tape is in it.
        /// </summary>
        public TapeDeck TapeDeck => _deck;

        /// <summary>
        /// Gets a value indicating whether a tape is in the deck.
        /// </summary>
        public bool HasTape => _tapeIn;

        /// <summary>
        /// Gets the file name of the tape in the deck, or an empty text when there is none or it has no name.
        /// </summary>
        public string TapeName => _tapeName;

        /// <summary>
        /// Gets the file that SAVE has written to since this machine was made, or null when nothing was saved.
        /// </summary>
        public string? SavedTapeFile => _savedTapeFile;

        /// <summary>
        /// Gets or sets the folder in which the file for saved tape blocks is made. Without a value it is the Tapes
        /// folder of the machine.
        /// </summary>
        public string SavedTapeFolder
        {
            get => _savedTapeFolder ?? RetroCorePaths.GetDeclaredMediaPath(GetType(), MachineMediaType.Tapes);
            set => _savedTapeFolder = value;
        }

        /// <summary>
        /// Opens a file that was dropped on the window or named in the command <c>machine.load</c>: a saved game is
        /// loaded, a tape is put in the deck and started.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <returns>
        /// True when the file was taken; false when it is not there or its name ends in none of the kinds read.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// The file is of a kind that is read and could not be used; the message says why.
        /// </exception>
        public override bool TryLoadFile(string path)
        {
            return TryLoadFile(path, out _);
        }

        /// <summary>
        /// Opens a file as <see cref="TryLoadFile(string)"/> does, and says what a saved game was loaded without.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="note">
        /// For a saved game that was loaded without an add-on it was saved with: the sentence that says so
        /// (<see cref="WhatIsDropped"/>). Otherwise empty.
        /// </param>
        /// <returns>
        /// True when the file was taken; false when it is not there or its name ends in none of the kinds read.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// The file is of a kind that is read and could not be used; the message says why.
        /// </exception>
        public override bool TryLoadFile(string path, out string note)
        {
            note = string.Empty;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            if (!TapeFiles.HasTapeExtension(path) && !SnapshotFiles.HasSnapshotExtension(path)) return false;
            if (!OpenFile(path, out string words)) throw new InvalidDataException(words);
            note = words;
            return true;
        }

        /// <summary>
        /// Puts a tape file in the deck and starts it. The Spectrum still has to be told to load: see
        /// <see cref="PutTapeIn(string, byte[], bool, out string)"/>.
        /// </summary>
        /// <param name="path">
        /// A <c>.tap</c>, <c>.tzx</c>, <c>.pzx</c> or <c>.csw</c> file.
        /// </param>
        /// <param name="problem">
        /// Why the file was not taken; empty when it was.
        /// </param>
        /// <returns>
        /// True when the tape is in the deck and playing.
        /// </returns>
        public bool PutTapeFileIn(string path, out string problem)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                problem = "The file '" + path + "' is not there.";
                return false;
            }

            byte[] data;
            try
            {
                data = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                problem = "The file '" + path + "' cannot be read: " + ex.Message;
                return false;
            }
            return PutTapeIn(Path.GetFileName(path), data, play: true, out problem);
        }

        /// <summary>
        /// Puts a tape in the deck from the bytes of a tape file.
        /// </summary>
        /// <remarks>
        /// The tape does not load by itself. On a 48K the user types <c>LOAD ""</c> and presses ENTER; on the 128 ENTER
        /// on "Tape Loader" does it. A playing tape starts with a pilot tone of some seconds, which is the time there
        /// is to give the command; <see cref="RewindTape"/> starts it again.
        /// </remarks>
        /// <param name="fileName">
        /// The name of the file, whose ending says which kind it is; null to go by the content.
        /// </param>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <param name="play">
        /// True to start the tape at once.
        /// </param>
        /// <param name="problem">
        /// Why the bytes were not taken; empty when they were.
        /// </param>
        /// <returns>
        /// True when the tape is in the deck.
        /// </returns>
        public bool PutTapeIn(string? fileName, byte[] data, bool play, out string problem)
        {
            if (data == null || data.Length == 0)
            {
                problem = "The tape file is empty.";
                return false;
            }

            TapeBlock[] blocks;
            try
            {
                blocks = TapeFiles.Read(fileName, data);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
            {
                problem = ex.Message;
                Logger.Log("[ZXSpectrum] Tape not taken: " + problem, Logger.LogLevel.Warning);
                return false;
            }

            _deck.Load(blocks);
            _tapeIn = true;
            _tapeFromStream = false;
            _tapeName = fileName ?? string.Empty;
            ConnectTapeFeed();
            if (play) _deck.Play();
            problem = string.Empty;
            Logger.Log(
                "[ZXSpectrum] Tape in: " + (fileName ?? "(no name)") + ", " + blocks.Length.ToString(CultureInfo.InvariantCulture) + " blocks"
                + (play ? ", playing" : string.Empty), Logger.LogLevel.Information);
            return true;
        }

        /// <summary>
        /// Puts a tape in the deck from the bytes of a tape file, with the kind found from the content.
        /// </summary>
        /// <param name="data">
        /// The bytes of the file.
        /// </param>
        /// <param name="play">
        /// True to start the tape at once.
        /// </param>
        /// <returns>
        /// True when the tape is in the deck.
        /// </returns>
        public bool PutTapeIn(byte[] data, bool play)
        {
            return PutTapeIn(null, data, play, out _);
        }

        /// <summary>
        /// Gives the cassette deck to the tape row of the storage window and to the <c>tape.*</c> commands: its keys,
        /// its counter and its bar move this machine's tape. The same object is the deck's
        /// <see cref="ITapeTransport"/>. <see cref="Tape.TapeDeck"/> says what the numbers mean for a Spectrum tape.
        /// </summary>
        /// <param name="slotId">
        /// The slot id.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <returns>
        /// The deck for the tape slot, unit 0; otherwise null.
        /// </returns>
        public ITapeDeck? GetTapeDeck(string slotId, int unit)
        {
            return unit == 0 && string.Equals(slotId, TapeSlotId, StringComparison.OrdinalIgnoreCase) ? _deck : null;
        }

        /// <summary>
        /// Takes the tape out of the deck. The EAR input goes low.
        /// </summary>
        /// <returns>
        /// True when a tape was in the deck.
        /// </returns>
        public bool TakeTapeOut()
        {
            if (!_tapeIn) return false;
            _deck.Clear();
            _tapeIn = false;
            _tapeFromStream = false;
            _tapeName = string.Empty;
            if (_tapeFeed != null)
            {
                DeviceScheduler?.UnregisterDevice(_tapeFeed);
                _tapeFeed = null;
            }
            _ula.SetEarInput(false);
            return true;
        }

        /// <summary>
        /// Starts the tape where it stands.
        /// </summary>
        public void PlayTape()
        {
            if (_tapeIn) _deck.Play();
        }

        /// <summary>
        /// Stops the tape where it stands. The EAR input goes low.
        /// </summary>
        public void StopTape()
        {
            _deck.Stop();
            _ula.SetEarInput(false);
        }

        /// <summary>
        /// Winds the tape back to its start and plays it, for loading once more.
        /// </summary>
        public void RewindTape()
        {
            if (!_tapeIn) return;
            _deck.Rewind();
            _deck.Play();
        }

        /// <summary>
        /// Takes the state of the machine as a saved game holds it.
        /// </summary>
        /// <returns>
        /// Processor, memory, paging, border and, from the 128 on, the sound chip. The state names the model:
        /// 16K, 48K (also for the Spectrum+), 128, +2, +2A or +3. The disk controller of the +3 and the disks in its
        /// drives are not in it.
        /// </returns>
        public SpectrumSnapshot CaptureState()
        {
            Z80Registers regs = Registers();
            SpectrumSnapshot state = new SpectrumSnapshot(SnapshotModel());
            state.AF = regs.AF;
            state.BC = regs.BC;
            state.DE = regs.DE;
            state.HL = regs.HL;
            state.AltAF = regs.AF1;
            state.AltBC = regs.BC1;
            state.AltDE = regs.DE1;
            state.AltHL = regs.HL1;
            state.IX = regs.IX;
            state.IY = regs.IY;
            state.SP = regs.SP;
            // A halted processor stands at its HALT instruction in this core, so a file with that address runs the HALT
            // once more when it is loaded and waits for the interrupt as before.
            state.PC = (ushort)regs.PC;
            state.I = regs.I;
            state.R = regs.R;
            state.IFF1 = regs.IFF1;
            state.IFF2 = regs.IFF2;
            state.InterruptMode = (int)regs.InterruptMode;
            state.InterruptHeldOff = regs.State.IntHeldForOneInstruction;
            state.Border = _ula.BorderColour;
            state.FrameTState = _ula.FrameTState;

            if (_paging != null)
            {
                // Each bank is switched in at $C000 and read there, so the bytes come over the bus as the processor
                // would get them. The ROM and screen bits of the port stay as they are meanwhile, and the port gets its
                // value back at the end - with the lock, when the program had set it.
                byte last = _paging.LastValue;
                state.Port7FFD = last;
                _paging.Reset();
                if (_paging3 != null)
                {
                    // A +2A or a +3: the usual memory map for the reading, so that $C000 is the bank $7FFD picks.
                    // The motor and strobe bits of $1FFD stay as they are.
                    state.Port1FFD = _paging3.LastValue;
                    state.DiskDrives = _secondDrive ? 2 : 1;
                    _bus.WriteIO(SecondPagingPort, (byte)(state.Port1FFD & Port1FFDNoPagingBits));
                }
                for (int bank = 0; bank < SpectrumSnapshot.BankCount; bank++)
                {
                    _bus.WriteIO(PagingPort, (byte)((last & 0x18) | bank));
                    ReadBank(TopBankAddress, state.Bank(bank));
                }
                _paging.Reset();
                if (_paging3 != null) _bus.WriteIO(SecondPagingPort, state.Port1FFD);
                _bus.WriteIO(PagingPort, last);
            }
            else if (state.Is16K)
            {
                ReadBank(0x4000, state.Bank(5));
            }
            else
            {
                ReadBank(0x4000, state.Bank(5));
                ReadBank(0x8000, state.Bank(2));
                ReadBank(0xC000, state.Bank(0));
            }

            if (_ay != null)
            {
                state.HasSoundRegisters = true;
                state.SoundRegisterSelected = _ay.Peek(0);
                for (int register = 0; register < SpectrumSnapshot.SoundRegisterCount; register++)
                {
                    state.SoundRegisters[register] = _ay.PeekIndirectRegister(0, register);
                }
            }
            return state;
        }

        /// <summary>
        /// Says why a saved game cannot be loaded into this machine.
        /// </summary>
        /// <param name="state">
        /// The state read from a file.
        /// </param>
        /// <returns>
        /// The reason in plain words, or null when the state can be loaded.
        /// </returns>
        public string? WhyNotRestorable(SpectrumSnapshot state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if ((state.HasPaging && _paging == null) || (state.HasPlus3Paging && _paging3 == null))
            {
                string made = ModelName(state.Model);
                return "The file is a saved game of a " + made + ", and this machine is a " + _config.DisplayName
                    + ". Start the " + made + " and open the file there.";
            }
            if (_config.Variant == ZXSpectrumVariant.Spectrum16K && !state.Is16K)
            {
                // A 48K game keeps its program, its stack or both above $7FFF, where the 16K has no memory.
                return "The file is a saved game of a ZX Spectrum 48K, and this machine is a " + _config.DisplayName
                    + ", which has no memory above address 32767. Start the ZX Spectrum 48K and open the file there.";
            }
            return null;
        }

        // The name of the machine a saved game was made on, for a message.
        private static string ModelName(SpectrumSnapshotModel model)
        {
            switch (model)
            {
                case SpectrumSnapshotModel.Spectrum16K: return "ZX Spectrum 16K";
                case SpectrumSnapshotModel.Spectrum48K: return "ZX Spectrum 48K";
                case SpectrumSnapshotModel.SpectrumPlus2: return "ZX Spectrum +2";
                case SpectrumSnapshotModel.SpectrumPlus2A: return "ZX Spectrum +2A";
                case SpectrumSnapshotModel.SpectrumPlus3: return "ZX Spectrum +3";
                default: return "ZX Spectrum 128";
            }
        }

        // The model a saved game of this machine names. The Spectrum+ is a 48K in every file format.
        private SpectrumSnapshotModel SnapshotModel()
        {
            switch (_config.Variant)
            {
                case ZXSpectrumVariant.Spectrum16K: return SpectrumSnapshotModel.Spectrum16K;
                case ZXSpectrumVariant.SpectrumPlus2: return SpectrumSnapshotModel.SpectrumPlus2;
                case ZXSpectrumVariant.SpectrumPlus2A: return SpectrumSnapshotModel.SpectrumPlus2A;
                case ZXSpectrumVariant.SpectrumPlus3: return SpectrumSnapshotModel.SpectrumPlus3;
                default: return _paging != null ? SpectrumSnapshotModel.Spectrum128K : SpectrumSnapshotModel.Spectrum48K;
            }
        }

        /// <summary>
        /// Says what of a saved game this machine leaves out when it loads it: the values of an AY sound chip on a
        /// machine without one, and an add-on the file was saved with that is not built.
        /// </summary>
        /// <param name="state">
        /// The state read from a file.
        /// </param>
        /// <returns>
        /// One sentence in plain words, or null when nothing is left out.
        /// </returns>
        public string? WhatIsDropped(SpectrumSnapshot state)
        {
            ArgumentNullException.ThrowIfNull(state);
            bool sound = state.HasSoundRegisters && _ay == null;
            string? addOn = state.DroppedAddOn;
            if (!sound && addOn == null) return null;

            string text = string.Empty;
            if (sound)
            {
                text = "Loaded without the values of the AY sound chip: this machine has no such chip, so the game has no AY sound. "
                    + "The ZX Spectrum 128 has the chip.";
            }
            if (addOn != null)
            {
                text += (sound ? " " : string.Empty) + "Loaded without " + addOn + ": it is not built, so what the game does with it will not work.";
            }
            return text;
        }

        /// <summary>
        /// Loads a saved game into the machine: memory, paging, sound chip, border and processor.
        /// </summary>
        /// <remarks>
        /// <para><b>A 48K game in the 128 or the +2</b></para>
        /// The three banks of the file go to the banks the 128 has at the same addresses (5, 2 and 0), and the paging
        /// port gets the value of 48K mode: the 48 BASIC ROM, locked.
        /// <para><b>A 16K game in a bigger machine</b></para>
        /// Its one bank goes to <c>$4000</c>; the memory above stays as it was. On a 128 or a +2 the paging port gets
        /// the value of 48K mode.
        /// <para><b>A 128 game in the +2, and a +2 game in the 128</b></para>
        /// Loaded as it is: memory, paging port and sound chip are the same in both. The ROMs are not in the file, so
        /// a game that stood in a ROM routine goes on in the ROM of the machine it is loaded into.
        /// <para><b>The +2A and the +3</b></para>
        /// A game of a +2A loads into a +3 and the other way round as it is: memory, both paging ports, sound chip and
        /// ROMs are the same. A game of a +2A or a +3 does not load into a machine without port <c>$1FFD</c>. A game
        /// of a 16K, a 48K, a 128 or a +2 loads into a +2A or a +3 with port <c>$1FFD</c> set so that bit 4 of
        /// <c>$7FFD</c> picks between +3DOS and 48 BASIC: a game of a 128 or a +2 then has the 48 BASIC ROM where it
        /// expects ROM 1, and +3DOS where it expects the editor ROM of its own machine, which is not in a +3.
        /// The disk controller is not in a saved game: it is left as it is, and so are the disks in the drives.
        /// <para><b>Not loaded</b></para>
        /// The values of an AY sound chip on a machine without one, and an add-on that the reader left out
        /// (<see cref="SpectrumSnapshot.DroppedAddOn"/>): <see cref="WhatIsDropped"/> says so in words.
        /// The T-state of the frame at which the file was made: the ULA has no way to be set to it, so the frame goes
        /// on from where it stands.
        /// </remarks>
        /// <param name="state">
        /// The state read from a file.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The state is for a machine this one is not; nothing was changed. <see cref="WhyNotRestorable"/> gives the
        /// reason beforehand.
        /// </exception>
        public void RestoreState(SpectrumSnapshot state)
        {
            string? problem = WhyNotRestorable(state);
            if (problem != null) throw new InvalidOperationException(problem);

            if (_paging != null)
            {
                // The lock of the paging port can only be taken off by a reset of the port.
                _paging.Reset();
                if (_paging3 != null)
                {
                    // The usual memory map while the banks are written at $C000; the motor bit stays as it is.
                    _bus.WriteIO(SecondPagingPort, (byte)(_paging3.LastValue & Port1FFDNoPagingBits));
                }
                for (int bank = 0; bank < SpectrumSnapshot.BankCount; bank++)
                {
                    if (!state.HasBank(bank)) continue;
                    _bus.WriteIO(PagingPort, (byte)bank);
                    WriteBank(TopBankAddress, state.Bank(bank));
                }
                // $1FFD before $7FFD: the second one may lock the paging, and then the first would not take.
                if (_paging3 != null) _bus.WriteIO(SecondPagingPort, state.HasPlus3Paging ? state.Port1FFD : Port1FFDWithoutIt);
                _bus.WriteIO(PagingPort, state.HasPaging ? state.Port7FFD : Port7FFDIn48KMode);
            }
            else if (state.Is16K)
            {
                WriteBank(0x4000, state.Bank(5));
            }
            else
            {
                WriteBank(0x4000, state.Bank(5));
                WriteBank(0x8000, state.Bank(2));
                WriteBank(0xC000, state.Bank(0));
            }

            if (_ay != null)
            {
                _ay.Reset();
                if (state.HasSoundRegisters)
                {
                    for (int register = 0; register < SpectrumSnapshot.SoundRegisterCount; register++)
                    {
                        _bus.WriteIO(SoundSelectPort, (byte)register);
                        _bus.WriteIO(SoundDataPort, state.SoundRegisters[register]);
                    }
                    _bus.WriteIO(SoundSelectPort, state.SoundRegisterSelected);
                }
            }

            _ula.SetBorderColour(state.Border);

            Z80Registers regs = Registers();
            regs.AF = state.AF;
            regs.BC = state.BC;
            regs.DE = state.DE;
            regs.HL = state.HL;
            regs.AF1 = state.AltAF;
            regs.BC1 = state.AltBC;
            regs.DE1 = state.AltDE;
            regs.HL1 = state.AltHL;
            regs.IX = state.IX;
            regs.IY = state.IY;
            regs.SP = state.SP;
            regs.PC = state.PC;
            regs.I = state.I;
            regs.R = state.R;
            regs.IFF1 = state.IFF1;
            regs.IFF2 = state.IFF2;
            regs.InterruptMode = (InterruptMode)state.InterruptMode;
            // The machine may have been halted when the file came; the loaded program is not.
            regs.State.IsHalted = false;
            regs.State.stopMode &= ~StopMode.WAIT;
            regs.State.IntHeldForOneInstruction = state.InterruptHeldOff;
        }

        /// <summary>
        /// Saves the state of the machine as a saved game file. The ending of the name picks the kind: <c>.sna</c>,
        /// <c>.z80</c> or <c>.szx</c>.
        /// </summary>
        /// <param name="path">
        /// The file to make. A name without a folder goes to the Programs folder of the machine, where the file picker
        /// looks for saved games.
        /// </param>
        /// <param name="savedPath">
        /// The full path of the file that was written; empty when none was.
        /// </param>
        /// <param name="problem">
        /// Why nothing was saved; empty when the file was written.
        /// </param>
        /// <returns>
        /// True when the file was written. A file that is there already is never written over.
        /// </returns>
        public bool SaveSnapshotFile(string path, out string savedPath, out string problem)
        {
            savedPath = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                problem = "Give the name of the file to save to, ending in .sna, .z80 or .szx.";
                return false;
            }
            if (!SnapshotFiles.HasSnapshotExtension(path))
            {
                problem = "A saved game is written as .sna, .z80 or .szx; the name '" + path + "' ends in none of them.";
                return false;
            }

            string full = path;
            if (string.IsNullOrEmpty(Path.GetDirectoryName(path)))
            {
                full = Path.Combine(RetroCorePaths.GetDeclaredMediaPath(GetType(), MachineMediaType.Programs), path);
            }
            full = Path.GetFullPath(full);

            try
            {
                byte[] file = SnapshotFiles.Write(full, CaptureState());
                string? folder = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                // CreateNew: a file that is there already is never written over.
                using FileStream stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(file, 0, file.Length);
            }
            catch (NotSupportedException ex)
            {
                problem = ex.Message;
                return false;
            }
            catch (IOException ex)
            {
                problem = File.Exists(full)
                    ? "The file '" + full + "' is there already, and it is not written over. Choose another name."
                    : "The file '" + full + "' cannot be written: " + ex.Message;
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                problem = "The file '" + full + "' cannot be written: " + ex.Message;
                return false;
            }

            savedPath = full;
            problem = string.Empty;
            Logger.Log("[ZXSpectrum] Saved game written: " + full, Logger.LogLevel.Information);
            return true;
        }

        /// <inheritdoc/>
        string[] IProgramLoadable.ProgramFileExtensions
        {
            get
            {
                // The tape kinds are listed too: a tape dropped on the window then comes to LoadProgramFile, which
                // puts it in the deck.
                string[] snapshots = SnapshotFiles.Extensions;
                string[] tapes = TapeFiles.Extensions;
                string[] all = new string[snapshots.Length + tapes.Length];
                snapshots.CopyTo(all, 0);
                tapes.CopyTo(all, snapshots.Length);
                return all;
            }
        }

        /// <summary>
        /// Loads a saved game from bytes, with the kind found from the content. A tape cannot come this way: a
        /// <c>.tap</c> has no mark to know it by.
        /// </summary>
        /// <param name="data">
        /// The bytes of a <c>.sna</c>, <c>.z80</c> or <c>.szx</c> file.
        /// </param>
        /// <param name="autoRun">
        /// Not used: a saved game always goes on where it was saved.
        /// </param>
        /// <returns>
        /// True when the saved game was loaded.
        /// </returns>
        bool IProgramLoadable.LoadProgram(byte[] data, bool autoRun)
        {
            if (data == null || data.Length == 0) return false;
            if (!SnapshotFiles.IsSnapshotContent(data)) return false;
            return LoadSnapshot(null, data, out _);
        }

        /// <summary>
        /// Opens a file by its name: a saved game is loaded, a tape is put in the deck and started.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="autoRun">
        /// Not used.
        /// </param>
        /// <returns>
        /// True when the file was taken. The reason for a false is in the log, and
        /// <see cref="IProgramLoadable.TryLoadProgramFile"/> gives it to the caller.
        /// </returns>
        bool IProgramLoadable.LoadProgramFile(string path, bool autoRun)
        {
            return OpenFile(path, out _);
        }

        /// <summary>
        /// Opens a file by its name and says in plain words why, when it could not be used.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="autoRun">
        /// Not used.
        /// </param>
        /// <param name="problem">
        /// The reason when the file was not taken. When it was taken: empty, or for a saved game one sentence that says
        /// what was left out (<see cref="WhatIsDropped"/>).
        /// </param>
        /// <returns>
        /// True when the file was taken.
        /// </returns>
        bool IProgramLoadable.TryLoadProgramFile(string path, bool autoRun, out string problem)
        {
            return OpenFile(path, out problem);
        }

        // Registers the cassette with the host: the byte stream, the storage slot and the recorder on the tape output.
        // Called once from the constructor.
        private void SetUpTapeAndFiles()
        {
            CharacterDevices.RegisterDevice(_tapeDevice);

            // The cassette is a slot in the shared storage list, so the Storage window, the file picker and the media
            // commands put a tape in and take it out as on every other machine.
            Storage.RegisterSlot(
                new StorageSlotDescriptor(TapeSlotId, MachineMediaType.Tapes, 1, "Cassette tape", TapeFiles.Extensions),
                mountHandler: (_, image, name, _) =>
                {
                    using MemoryStream copy = new MemoryStream();
                    image.CopyTo(copy);
                    return PutTapeIn(string.IsNullOrEmpty(name) ? null : name, copy.ToArray(), play: true, out _);
                },
                mountFileHandler: (_, path, _) => PutTapeFileIn(path, out _),
                unmountHandler: _ => TakeTapeOut(),
                isMountedHandler: _ => _tapeIn,
                mediaProblemHandler: (_, path) => TapeFileProblem(path));

            // A tape block "stop the tape if in 48K mode" asks this when the deck comes to it.
            _deck.Is48KModeAsked = IsIn48KMode;

            // The tape is played one T-state for each T-state of the processor, so the processor clock turns the
            // playing time of a tape into seconds for the tape counter.
            _deck.TStatesPerSecond = (int)_config.ClockHz;

            // The deck has no record key: the recorder below listens all the time. The deck says so in its note.
            _deck.SavedWhere = SaveGoesToANewFile;

            _micLevel = _ula.MicBit;
            _ula.OnBeeperBitsChanged += OnTapeOutputChanged;
            _recorder.OnBlockRecorded += WriteSavedBlock;
        }

        // Why a file cannot go in the deck, for the host to show before it tries; null when it can.
        private static string? TapeFileProblem(string path)
        {
            try
            {
                TapeFiles.Read(Path.GetFileName(path), File.ReadAllBytes(path));
                return null;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException || ex is UnauthorizedAccessException)
            {
                return ex.Message;
            }
        }

        // One way in for every file with a name: tape kinds go in the deck, the others are saved games.
        private bool OpenFile(string path, out string problem)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                problem = "The file '" + path + "' is not there.";
                return false;
            }
            if (TapeFiles.HasTapeExtension(path)) return PutTapeFileIn(path, out problem);

            byte[] data;
            try
            {
                data = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                problem = "The file '" + path + "' cannot be read: " + ex.Message;
                return false;
            }
            return LoadSnapshot(Path.GetFileName(path), data, out problem);
        }

        // Reads a saved game and loads it. The file is read whole and checked against this machine before anything in
        // the machine is changed, so a file that is refused leaves the machine as it was.
        private bool LoadSnapshot(string? fileName, byte[] data, out string problem)
        {
            SpectrumSnapshot state;
            try
            {
                state = SnapshotFiles.Read(fileName, data);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
            {
                problem = ex.Message;
                Logger.Log("[ZXSpectrum] Saved game not loaded: " + problem, Logger.LogLevel.Warning);
                return false;
            }

            string? mismatch = WhyNotRestorable(state);
            if (mismatch != null)
            {
                problem = mismatch;
                Logger.Log("[ZXSpectrum] Saved game not loaded: " + problem, Logger.LogLevel.Warning);
                return false;
            }

            RestoreState(state);
            string? dropped = WhatIsDropped(state);
            if (dropped != null)
            {
                // Loaded, and the caller gets the sentence too: it says what will not work.
                problem = dropped;
                Logger.Log("[ZXSpectrum] Saved game loaded: " + (fileName ?? "(no name)") + ". " + dropped, Logger.LogLevel.Warning);
                return true;
            }
            problem = string.Empty;
            Logger.Log("[ZXSpectrum] Saved game loaded: " + (fileName ?? "(no name)"), Logger.LogLevel.Information);
            return true;
        }

        // A 48K, or a 128 that has locked its paging port and so runs as a 48K until the next reset.
        private bool IsIn48KMode()
        {
            return _paging == null || _paging.IsLocked;
        }

        private Z80Registers Registers()
        {
            return _cpu.Registers as Z80Registers ?? throw new InvalidOperationException("The processor of the ZX Spectrum is a Z80.");
        }

        private void ReadBank(uint address, byte[] bank)
        {
            for (int i = 0; i < bank.Length; i++) bank[i] = _bus.PeekMemory(address + (uint)i);
        }

        private void WriteBank(uint address, byte[] bank)
        {
            for (int i = 0; i < bank.Length; i++) _bus.WriteMemory(address + (uint)i, bank[i]);
        }

        // Puts the part that carries the tape level to the EAR input on the scheduler, once, when the first tape goes
        // in. It is registered then and not in the constructor so that it comes after the ULA and the beeper in the
        // scheduler's order, and so that a machine without a tape has no part to clock for it.
        private void ConnectTapeFeed()
        {
            if (_tapeFeed != null) return;
            _tapeFeed = new TapeEarFeed(this);
            // One T-state of the tape for each T-state of the processor: see TapeTiming.
            RegisterDeviceByFrequency(_tapeFeed, _config.ClockHz, "Tape to EAR");
        }

        // Takes the bytes a host transport has sent to the cassette stream and gives them to the deck. Called after
        // every instruction, on the machine's own thread; with nothing waiting it is one read of a counter.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DrainTapeStream()
        {
            if (_tapeDevice.PendingInputCount == 0) return;
            FeedTapeStream();
        }

        private void FeedTapeStream()
        {
            if (!_tapeFromStream)
            {
                // The first bytes of a tape that is sent: it takes the place of any tape in the deck and plays.
                _deck.BeginStream();
                _deck.Play();
                _tapeIn = true;
                _tapeFromStream = true;
                _tapeName = string.Empty;
                ConnectTapeFeed();
            }

            Span<byte> buffer = stackalloc byte[256];
            int count;
            do
            {
                count = 0;
                while (count < buffer.Length && _tapeDevice.TryDequeueInput(out byte value)) buffer[count++] = value;
                if (count > 0) _deck.FeedStream(buffer.Slice(0, count));
            }
            while (count == buffer.Length);
        }

        // The ULA tells each change of the loudspeaker and tape output bits; only the tape output (MIC) is recorded.
        private void OnTapeOutputChanged(bool earBit, bool micBit)
        {
            if (micBit == _micLevel) return;
            _micLevel = micBit;
            DeviceScheduler? scheduler = DeviceScheduler;
            if (scheduler == null) return;
            _recorder.Edge(scheduler.CurrentTick);
            if (_saveWatch == null && _recorder.IsInBlock)
            {
                _saveWatch = new TapeSaveWatch(this);
                RegisterDeviceByFrequency(_saveWatch, SaveWatchHz, "Tape save watch");
            }
        }

        // A block that SAVE sent is put at the end of this machine's file of saved blocks. The file is new: its name
        // is the first of saved-001.tap, saved-002.tap ... that is not there, so no file is ever written over.
        private void WriteSavedBlock(byte[] block)
        {
            try
            {
                if (_savedTapeFile == null)
                {
                    string folder = SavedTapeFolder;
                    Directory.CreateDirectory(folder);
                    for (int number = 1; number < 100000 && _savedTapeFile == null; number++)
                    {
                        string candidate = Path.Combine(folder, "saved-" + number.ToString("000", CultureInfo.InvariantCulture) + ".tap");
                        if (File.Exists(candidate)) continue;
                        try
                        {
                            using FileStream made = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                            _savedTapeFile = candidate;
                        }
                        catch (IOException) when (File.Exists(candidate))
                        {
                            // Another program made this very name in between: the next number is tried.
                        }
                    }
                    if (_savedTapeFile == null) return;
                    _deck.SavedWhere = "SAVE is recorded by itself, into " + _savedTapeFile + ". The tape in the deck is never written.";
                }

                using FileStream file = new FileStream(_savedTapeFile, FileMode.Append, FileAccess.Write, FileShare.Read);
                TapFile.AppendBlock(file, block);
                Logger.Log(
                    "[ZXSpectrum] SAVE: block of " + block.Length.ToString(CultureInfo.InvariantCulture) + " bytes written to " + _savedTapeFile,
                    Logger.LogLevel.Information);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Logger.Log("[ZXSpectrum] SAVE: the block could not be written: " + ex.Message, Logger.LogLevel.Warning);
            }
        }

        /// <summary>
        /// Carries the level of the playing tape to the EAR input of the ULA, T-state by T-state.
        /// </summary>
        /// <remarks>
        /// The ROM loader measures the time between edges in a tight loop, so the tape must move with every T-state and
        /// not once for each instruction. It is a device on the scheduler like the chips, because the scheduler is what
        /// gives every part of the machine its time.
        /// </remarks>
        private sealed class TapeEarFeed : ISchedulableDevice
        {
            private readonly ZXSpectrumMachine _machine;
            private bool _wasPlaying;

            /// <summary>
            /// Makes the feed for a machine.
            /// </summary>
            /// <param name="machine">
            /// The machine whose deck is played into its ULA.
            /// </param>
            public TapeEarFeed(ZXSpectrumMachine machine)
            {
                _machine = machine;
            }

            /// <summary>
            /// Moves the tape on and sets the EAR input to its level.
            /// </summary>
            /// <param name="tick">
            /// The scheduler's time; its <see cref="SchedulerTick.Clocks"/> is the number of T-states this call is for.
            /// </param>
            public void Clock(in SchedulerTick tick)
            {
                TapeDeck deck = _machine._deck;
                if (!deck.IsPlaying)
                {
                    if (_wasPlaying) Stopped(deck);
                    return;
                }
                _wasPlaying = true;
                deck.Advance((int)tick.Clocks);
                _machine._ula.SetEarInput(deck.Level);
            }

            // The tape has just stopped: said once in the log, with what to do when a block of the tape stopped it.
            private void Stopped(TapeDeck deck)
            {
                _wasPlaying = false;
                if (deck.StopCause == TapeStopCause.Stopped)
                {
                    // The stop key, from the tape row or a command: the EAR input goes low, as StopTape makes it.
                    _machine._ula.SetEarInput(false);
                }
                else if (deck.StopCause == TapeStopCause.StopBlock)
                {
                    Logger.Log(
                        "[ZXSpectrum] The tape stopped itself at block " + deck.Position.ToString(CultureInfo.InvariantCulture)
                        + ", as the tape file asks. Start it again with the play key of the tape row or the command tape.play when the game asks for the next part.",
                        Logger.LogLevel.Information);
                }
                else if (deck.StopCause == TapeStopCause.EndOfTape)
                {
                    Logger.Log("[ZXSpectrum] The tape is at its end.", Logger.LogLevel.Information);
                }
            }
        }

        /// <summary>
        /// Lets the tape recorder see, 50 times a second, that a saved block has ended.
        /// </summary>
        private sealed class TapeSaveWatch : ISchedulableDevice
        {
            private readonly ZXSpectrumMachine _machine;

            /// <summary>
            /// Makes the watch for a machine.
            /// </summary>
            /// <param name="machine">
            /// The machine whose recorder is watched.
            /// </param>
            public TapeSaveWatch(ZXSpectrumMachine machine)
            {
                _machine = machine;
            }

            /// <summary>
            /// Tells the recorder the time.
            /// </summary>
            /// <param name="tick">
            /// The scheduler's time; not used, the recorder gets the same counter its edges are stamped with.
            /// </param>
            public void Clock(in SchedulerTick tick)
            {
                DeviceScheduler? scheduler = _machine.DeviceScheduler;
                if (scheduler != null) _machine._recorder.Poll(scheduler.CurrentTick);
            }
        }
    }
}
