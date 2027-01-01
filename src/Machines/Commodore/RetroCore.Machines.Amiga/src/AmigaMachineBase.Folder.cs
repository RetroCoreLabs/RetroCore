//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Amiga.Expansion;
using RetroCore.Machines.Amiga.Folders;

namespace RetroCore.Machines.Amiga
{
    // A folder of this computer as a disk, on the Amiga 1200.
    public abstract partial class AmigaMachineBase
    {
        private const string FolderSlot = "folder";

        // The name of the device beside DF0: and DH0:. The disk itself has the name of the folder.
        private const string FolderDevice = "PC0";

        private const string AfterReset = "The Amiga sees this change after the next reset.";

        // What the user chose, and what the Amiga has since its last reset.
        private string? _chosenFolder;
        private bool _isChosenReadOnly;
        private string? _shownFolder;
        private bool _isShownReadOnly;

        // The time of the last reset, or -1 before the first.
        private long _resetAt = -1;

        // Where the changes go: nothing is ever written into the folder itself.
        internal string FolderChangesHome { get; set; } = string.Empty;

        private void ConnectFolderDrive()
        {
            // The Amiga 1200 has no battery clock; the dates of saved files need the time all the same.
            PowerOnClock();
            FolderChangesHome = Path.Combine(RetroCorePaths.GetMachineHome(GetType()), "Saves");
            Storage.RegisterSlot(
                new StorageSlotDescriptor(FolderSlot, MachineMediaType.HardDisks, 1, "Folder of this computer as a disk (" + FolderDevice + ":)", Array.Empty<string>(), supportsFolderMount: true),
                mountHandler: (unit, image, name, readOnly) => false,
                mountFileHandler: ChooseFolder,
                unmountHandler: unit =>
                {
                    _chosenFolder = null;
                    FitBeforeTheStart();
                    return true;
                },
                isMountedHandler: unit => _chosenFolder != null);
            Storage.SetMountNote(FolderSlot, unit => _chosenFolder == _shownFolder && _isChosenReadOnly == _isShownReadOnly ? null : AfterReset);
        }

        private bool ChooseFolder(int unit, string path, bool readOnly)
        {
            if (!Directory.Exists(path)) return false;
            _chosenFolder = Path.GetFullPath(path);
            _isChosenReadOnly = readOnly;
            FitBeforeTheStart();
            return true;
        }

        // The disks of a saved setup come after the machine was made and reset, but before it runs: no need to wait then.
        private void FitBeforeTheStart()
        {
            if (DeviceScheduler!.CurrentTick == _resetAt) ResetExpansion();
        }

        // The RESET line: every card loses its address. The folder is read again, so what was put into it is there. A card
        // cannot come or go while the Amiga runs, so that waits for the reset too.
        private void ResetExpansion()
        {
            _resetAt = DeviceScheduler!.CurrentTick;
            if (_model.BoardChip == AmigaBoardChip.Gary)
            {
                _board.Expansion.Reset();
                return;
            }
            _shownFolder = _chosenFolder;
            _isShownReadOnly = _isChosenReadOnly;
            IAutoconfigCard[] trapdoor = TrapdoorCards();
            IAutoconfigCard[] cards = new IAutoconfigCard[trapdoor.Length + (NetworkCard == null ? 0 : 1) + (_shownFolder == null ? 0 : 1)];
            Array.Copy(trapdoor, cards, trapdoor.Length);
            if (NetworkCard != null) cards[trapdoor.Length] = NetworkCard;
            if (_shownFolder != null)
            {
                FolderVolume volume = new FolderVolume(_shownFolder, FolderChangesHome, _isShownReadOnly, MachineTime);
                cards[^1] = new FolderDriveCard(_board.Bus, volume, FolderDevice);
            }
            _board.Expansion.SetCards(cards);
        }
    }
}
