//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Common;

namespace RetroCore.Machines.Amiga.Folders
{
    // Answers the requests (packets) of AmigaDOS. Numbers and layouts: include file dos/dosextens.h; what each request means:
    // The AmigaDOS Manual, 3rd edition, chapter on packets.
    internal sealed class FolderDriveHandler
    {
        private const uint True = 0xFFFFFFFF;
        private const uint Failed = 0xFFFFFFFF;

        // struct DosPacket
        private const uint PacketType = 8;
        private const uint PacketResult = 12;
        private const uint PacketError = 16;
        private const uint PacketArguments = 20;

        // struct FileLock, in places of 32 bytes on the card
        private const uint LockKey = 4;
        private const uint LockAccess = 8;
        private const uint LockPort = 12;
        private const uint LockVolume = 16;
        private const int LockBytes = 32;
        private const int ExclusiveAccess = -1;

        // struct FileHandle: the number the handler knows an open file by
        private const uint HandleNumber = 36;

        // struct FileInfoBlock
        private const int InfoBytes = 260;
        private const int NameRoom = 108;
        private const int CommentRoom = 80;
        private const uint TypeOfRoot = 1;
        private const uint TypeOfDrawer = 2;
        private const uint TypeOfFile = 0xFFFFFFFD;

        private const int BlockBytes = 512;

        // Many programs count the bytes of a disk in 32 bits, so the drive never says more than 1 GB free, 2 GB in all.
        private const uint MostFreeBlocks = 0x1FFFFF;
        private const uint AllBlocks = 0x3FFFFF;

        // One part of a file is copied at a time.
        private const int CopyBytes = 0x10000;

        private readonly AmigaMemory _memory;
        private readonly FolderVolume _volume;
        private readonly uint _lockArea;
        private readonly OpenLock?[] _locks;
        private readonly Dictionary<uint, OpenFile> _files = new Dictionary<uint, OpenFile>();
        private readonly byte[] _copy = new byte[CopyBytes];
        private uint _nextFile = 1;
        private uint _packet;
        private DosError _error;

        // The lock area is on the card; the volume node and the port are what a lock must point to.
        public FolderDriveHandler(AmigaMemory memory, FolderVolume volume, uint lockArea, int lockAreaBytes)
        {
            _memory = memory;
            _volume = volume;
            _lockArea = lockArea;
            _locks = new OpenLock?[lockAreaBytes / LockBytes];
        }

        public uint Port { get; set; }

        public uint VolumeNode { get; set; }

        // The machine was reset: nothing is open any more.
        public void CloseAll()
        {
            for (int i = 0; i < _locks.Length; i++)
            {
                if (_locks[i] != null) Free(i);
            }
            uint[] numbers = new uint[_files.Count];
            _files.Keys.CopyTo(numbers, 0);
            for (int i = 0; i < numbers.Length; i++) Close(numbers[i]);
            _volume.Dispose();
        }

        // Fills in both results of the packet at this address.
        public void Answer(uint packet)
        {
            _packet = packet;
            _error = DosError.None;
            int type = (int)_memory.Long(packet + PacketType);
            uint result;
            try
            {
                result = Do(type);
            }
            catch (Exception problem) when (problem is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Logger.Log("[Amiga] The folder drive could not do request " + type + ": " + problem.Message, Logger.LogLevel.Warning);
                _error = problem is InvalidDataException or FileNotFoundException or DirectoryNotFoundException ? DosError.ObjectNotFound : DosError.DiskFull;
                result = type is 'R' or 'W' or 1008 or 1022 ? Failed : 0;
            }
            _memory.PutLong(packet + PacketResult, result);
            _memory.PutLong(packet + PacketError, (uint)_error);
        }

        private uint Do(int type)
        {
            switch (type)
            {
                case 0: return True;                                                        // ACTION_NIL
                case 8: return Locate();                                                    // ACTION_LOCATE_OBJECT
                case 15: return FreeLock();                                                 // ACTION_FREE_LOCK
                case 16: return Delete();                                                   // ACTION_DELETE_OBJECT
                case 17: return Rename();                                                   // ACTION_RENAME_OBJECT
                case 19: return CopyLock();                                                 // ACTION_COPY_DIR
                case 21: return Change(item => _volume.SetProtection(item, Argument(4)));    // ACTION_SET_PROTECT
                case 22: return CreateDrawer();                                             // ACTION_CREATE_DIR
                case 23: return Examine();                                                  // ACTION_EXAMINE_OBJECT
                case 24: return ExamineNext();                                              // ACTION_EXAMINE_NEXT
                case 25: return DiskInfo(Argument(1) << 2);                                 // ACTION_DISK_INFO
                case 26: return DiskInfo(Argument(2) << 2);                                 // ACTION_INFO
                case 27: return True;                                                       // ACTION_FLUSH: nothing is kept back
                case 28: return Change(item => _volume.SetComment(item, _memory.Name(Argument(4)))); // ACTION_SET_COMMENT
                case 29: return ParentOfLock();                                             // ACTION_PARENT
                case 31: return True;                                                       // ACTION_INHIBIT: there is no disk to change
                case 34: return Change(item => _volume.SetDate(item, _memory.Date(Argument(4)))); // ACTION_SET_DATE
                case 40: return SameLock();                                                 // ACTION_SAME_LOCK
                case 'R': return ReadFile();                                                // ACTION_READ
                case 'W': return WriteFile();                                               // ACTION_WRITE
                case 1004: return OpenOldOrNew();                                           // ACTION_FINDUPDATE
                case 1005: return OpenOld();                                                // ACTION_FINDINPUT
                case 1006: return OpenNew();                                                // ACTION_FINDOUTPUT
                case 1007: return Close(Argument(1)) ? True : Fail(DosError.InvalidLock);   // ACTION_END
                case 1008: return Seek();                                                   // ACTION_SEEK
                case 1022: return SetSize();                                                // ACTION_SET_FILE_SIZE
                case 1026: return OpenFromLock();                                           // ACTION_FH_FROM_LOCK
                case 1027: return True;                                                     // ACTION_IS_FILESYSTEM
                case 1028: return ChangeMode();                                             // ACTION_CHANGE_MODE
                case 1030: return LockOfFile(false);                                        // ACTION_COPY_DIR_FH
                case 1031: return LockOfFile(true);                                         // ACTION_PARENT_FH
                case 1034: return ExamineFile();                                            // ACTION_EXAMINE_FH
                // dos.library does ACTION_EXAMINE_ALL itself with the requests above when it gets this answer.
                default: return Fail(DosError.ActionNotKnown);
            }
        }

        private uint Argument(int number) => _memory.Long(_packet + PacketArguments + (uint)(number - 1) * 4);

        private uint Fail(DosError error, uint result = 0)
        {
            _error = error;
            return result;
        }

        private uint Tell(DosError error) => error == DosError.None ? True : Fail(error);

        // ---- Locks -------------------------------------------------------------------------------------------------

        // The item of a lock; no lock is the top of the disk. Null when it is not a lock of this drive.
        private FolderItem? ItemOf(uint bptr) => bptr == 0 ? _volume.Root : LockAt(bptr)?.Item;

        private OpenLock? LockAt(uint bptr)
        {
            uint offset = (bptr << 2) - _lockArea;
            return offset % LockBytes == 0 && offset / LockBytes < _locks.Length ? _locks[offset / LockBytes] : null;
        }

        private bool FindItem(uint lockPointer, uint name, out FolderItem? item)
        {
            item = null;
            FolderItem? from = ItemOf(lockPointer);
            _error = from == null ? DosError.InvalidLock : _volume.Find(from, _memory.Name(name), out item);
            return _error == DosError.None;
        }

        private uint Locate() => FindItem(Argument(1), Argument(2), out FolderItem? item) ? MakeLock(item!, (int)Argument(3) == ExclusiveAccess) : 0;

        private uint MakeLock(FolderItem item, bool isExclusive)
        {
            if (!Use(item, isExclusive)) return Fail(DosError.ObjectInUse);
            int place = Array.IndexOf(_locks, null);
            if (place < 0)
            {
                Leave(item);
                return Fail(DosError.NoFreeStore);
            }
            _locks[place] = new OpenLock(item);
            uint address = _lockArea + (uint)(place * LockBytes);
            _memory.Clear(address, LockBytes);
            _memory.PutLong(address + LockKey, (uint)place + 1);
            _memory.PutLong(address + LockAccess, isExclusive ? 0xFFFFFFFF : 0xFFFFFFFE);
            _memory.PutLong(address + LockPort, Port);
            _memory.PutLong(address + LockVolume, VolumeNode >> 2);
            return address >> 2;
        }

        private static bool Use(FolderItem item, bool isExclusive)
        {
            if (item.IsExclusive || (isExclusive && item.Users != 0)) return false;
            item.Users++;
            item.IsExclusive = isExclusive;
            return true;
        }

        private static void Leave(FolderItem item)
        {
            item.Users--;
            item.IsExclusive = false;
        }

        private void Free(int place)
        {
            Leave(_locks[place]!.Item);
            _locks[place] = null;
        }

        private uint FreeLock()
        {
            uint bptr = Argument(1);
            if (bptr == 0) return True;
            if (LockAt(bptr) == null) return Fail(DosError.InvalidLock);
            Free((int)(((bptr << 2) - _lockArea) / LockBytes));
            return True;
        }

        private uint CopyLock()
        {
            FolderItem? item = ItemOf(Argument(1));
            return item == null ? Fail(DosError.InvalidLock) : MakeLock(item, false);
        }

        // 0 without an error is the answer for the top of the disk.
        private uint ParentOfLock()
        {
            FolderItem? item = ItemOf(Argument(1));
            if (item == null) return Fail(DosError.InvalidLock);
            return item.Parent == null ? 0 : MakeLock(item.Parent, false);
        }

        private uint SameLock()
        {
            FolderItem? one = ItemOf(Argument(1));
            FolderItem? other = ItemOf(Argument(2));
            if (one == null || other == null) return Fail(DosError.InvalidLock);
            return one == other ? True : 0;
        }

        // ---- What a drawer holds -----------------------------------------------------------------------------------

        private uint Examine()
        {
            FolderItem? item = ItemOf(Argument(1));
            if (item == null) return Fail(DosError.InvalidLock);
            OpenLock? place = LockAt(Argument(1));
            if (place != null) place.List = null;
            PutInfo(Argument(2) << 2, item, 0);
            return True;
        }

        // The list is taken when the first one is asked for, so that a program can delete what it finds. The key in the
        // FileInfoBlock is the place of the next one.
        private uint ExamineNext()
        {
            uint info = Argument(2) << 2;
            FolderItem? drawer = ItemOf(Argument(1));
            if (drawer == null) return Fail(DosError.InvalidLock);
            if (!drawer.IsDirectory) return Fail(DosError.ObjectWrongType);
            uint next = _memory.Long(info);
            OpenLock? place = LockAt(Argument(1));
            FolderItem[]? list = place?.List;
            if (list == null)
            {
                _volume.Fill(drawer);
                list = new FolderItem[drawer.Children.Count];
                for (int i = 0; i < list.Length; i++) list[i] = drawer.Children[i];
                if (place != null) place.List = list;
            }
            while (next < list.Length && list[next].IsRemoved) next++;
            if (next >= list.Length) return Fail(DosError.NoMoreEntries);
            PutInfo(info, list[next], next + 1);
            return True;
        }

        private uint ExamineFile()
        {
            if (!_files.TryGetValue(Argument(1), out OpenFile? file)) return Fail(DosError.InvalidLock);
            PutInfo(Argument(2) << 2, file.Item, 0);
            return True;
        }

        private void PutInfo(uint address, FolderItem item, uint key)
        {
            uint type = item.Parent == null && !item.IsRemoved ? TypeOfRoot : item.IsDirectory ? TypeOfDrawer : TypeOfFile;
            uint size = (uint)Math.Min(_volume.SizeOf(item), int.MaxValue);
            _memory.Clear(address, InfoBytes);
            _memory.PutLong(address, key);
            _memory.PutLong(address + 4, type);
            _memory.PutName(address + 8, item.Name, NameRoom);
            _memory.PutLong(address + 116, item.Protection);
            _memory.PutLong(address + 120, type);
            _memory.PutLong(address + 124, size);
            _memory.PutLong(address + 128, (size + BlockBytes - 1) / BlockBytes);
            _memory.PutDate(address + 132, item.Modified);
            _memory.PutName(address + 144, item.Comment, CommentRoom);
        }

        private uint DiskInfo(uint address)
        {
            uint free = (uint)Math.Min(_volume.FreeBytes / BlockBytes, MostFreeBlocks);
            _memory.PutLong(address, 0);
            _memory.PutLong(address + 4, 0);
            _memory.PutLong(address + 8, _volume.IsReadOnly ? 80u : 82u);   // ID_WRITE_PROTECTED, ID_VALIDATED
            _memory.PutLong(address + 12, AllBlocks);
            _memory.PutLong(address + 16, AllBlocks - free);
            _memory.PutLong(address + 20, BlockBytes);
            _memory.PutLong(address + 24, 0x444F5300);                      // ID_DOS_DISK
            _memory.PutLong(address + 28, VolumeNode >> 2);
            _memory.PutLong(address + 32, True);
            return True;
        }

        // ---- Changes -----------------------------------------------------------------------------------------------

        private delegate DosError ItemChange(FolderItem item);

        // These have the lock in the second argument and the name in the third.
        private uint Change(ItemChange change) =>
            FindItem(Argument(2), Argument(3), out FolderItem? item) ? Tell(change(item!)) : 0;

        private uint Delete() => FindItem(Argument(1), Argument(2), out FolderItem? item) ? Tell(_volume.Delete(item!)) : 0;

        private bool FindPlace(uint lockPointer, uint name, out FolderItem? drawer, out string last)
        {
            drawer = null;
            last = string.Empty;
            FolderItem? from = ItemOf(lockPointer);
            _error = from == null ? DosError.InvalidLock : _volume.FindDrawer(from, _memory.Name(name), out drawer, out last);
            return _error == DosError.None;
        }

        private uint Rename()
        {
            if (!FindItem(Argument(1), Argument(2), out FolderItem? item)) return 0;
            if (!FindPlace(Argument(3), Argument(4), out FolderItem? drawer, out string name)) return 0;
            return Tell(_volume.Rename(item!, drawer!, name));
        }

        private uint CreateDrawer()
        {
            if (!FindPlace(Argument(1), Argument(2), out FolderItem? drawer, out string name)) return 0;
            DosError error = name.Length == 0 ? DosError.ObjectExists : _volume.CreateDrawer(drawer!, name, out drawer);
            return error == DosError.None ? MakeLock(drawer!, true) : Fail(error);
        }

        // ---- Open files --------------------------------------------------------------------------------------------

        private uint OpenOld() => FindItem(Argument(2), Argument(3), out FolderItem? item) ? Open(item!) : 0;

        private uint Open(FolderItem item)
        {
            if (item.IsDirectory) return Fail(DosError.ObjectWrongType);
            if (!Use(item, false)) return Fail(DosError.ObjectInUse);
            try
            {
                _volume.OpenContent(item);
            }
            catch
            {
                Leave(item);
                throw;
            }
            return Register(item);
        }

        private uint Register(FolderItem item)
        {
            uint number = _nextFile++;
            _files[number] = new OpenFile(item);
            _memory.PutLong((Argument(1) << 2) + HandleNumber, number);
            return True;
        }

        private uint OpenOldOrNew()
        {
            if (!FindPlace(Argument(2), Argument(3), out FolderItem? drawer, out string name)) return 0;
            _volume.Fill(drawer!);
            FolderItem? item = name.Length == 0 ? drawer : drawer!.Find(name);
            return item == null ? Create(drawer!, name, false) : Open(item);
        }

        private uint OpenNew()
        {
            if (!FindPlace(Argument(2), Argument(3), out FolderItem? drawer, out string name)) return 0;
            return name.Length == 0 ? Fail(DosError.ObjectWrongType) : Create(drawer!, name, true);
        }

        private uint Create(FolderItem drawer, string name, bool isExclusive)
        {
            DosError error = _volume.Create(drawer, name, out FolderItem? item);
            if (error != DosError.None) return Fail(error);
            Use(item!, isExclusive);
            return Register(item!);
        }

        // The lock becomes the open file.
        private uint OpenFromLock()
        {
            OpenLock? held = LockAt(Argument(2));
            if (held == null) return Fail(DosError.InvalidLock);
            if (held.Item.IsDirectory) return Fail(DosError.ObjectWrongType);
            _volume.OpenContent(held.Item);
            _locks[((Argument(2) << 2) - _lockArea) / LockBytes] = null;
            return Register(held.Item);
        }

        private bool Close(uint number)
        {
            if (!_files.Remove(number, out OpenFile? file)) return false;
            Leave(file.Item);
            _volume.CloseContent(file.Item);
            return true;
        }

        private uint ReadFile()
        {
            if (!_files.TryGetValue(Argument(1), out OpenFile? file)) return Fail(DosError.InvalidLock, Failed);
            if ((file.Item.Protection & 8) != 0) return Fail(DosError.ReadProtected, Failed);
            Stream content = file.Item.Content!;
            uint to = Argument(2);
            long left = Math.Min((int)Argument(3), content.Length - file.Position);
            uint done = 0;
            content.Position = file.Position;
            while (done < left)
            {
                int part = content.Read(_copy, 0, (int)Math.Min(left - done, CopyBytes));
                if (part == 0) break;
                _memory.Write(to + done, _copy.AsSpan(0, part));
                done += (uint)part;
            }
            file.Position += done;
            return done;
        }

        private uint WriteFile()
        {
            if (!_files.TryGetValue(Argument(1), out OpenFile? file)) return Fail(DosError.InvalidLock, Failed);
            DosError error = _volume.MakeWritable(file.Item);
            if (error != DosError.None) return Fail(error, Failed);
            uint from = Argument(2);
            uint bytes = Argument(3);
            Stream content = file.Item.Content!;
            content.Position = file.Position;
            for (uint done = 0; done < bytes;)
            {
                int part = (int)Math.Min(bytes - done, CopyBytes);
                _memory.Read(from + done, _copy.AsSpan(0, part));
                content.Write(_copy, 0, part);
                done += (uint)part;
            }
            file.Position += bytes;
            return bytes;
        }

        // Counted from the start (-1), from here (0) or from the end (1). Null outside the file.
        private static long? Place(OpenFile file, int offset, int from)
        {
            long at = from switch
            {
                -1 => offset,
                0 => file.Position + offset,
                1 => file.Item.Content!.Length + offset,
                _ => -1,
            };
            return at < 0 || at > int.MaxValue ? null : at;
        }

        private uint Seek()
        {
            if (!_files.TryGetValue(Argument(1), out OpenFile? file)) return Fail(DosError.InvalidLock, Failed);
            long? at = Place(file, (int)Argument(2), (int)Argument(3));
            if (at == null || at > file.Item.Content!.Length) return Fail(DosError.SeekError, Failed);
            uint before = (uint)file.Position;
            file.Position = at.Value;
            return before;
        }

        private uint SetSize()
        {
            if (!_files.TryGetValue(Argument(1), out OpenFile? file)) return Fail(DosError.InvalidLock, Failed);
            long? size = Place(file, (int)Argument(2), (int)Argument(3));
            if (size == null) return Fail(DosError.SeekError, Failed);
            DosError error = _volume.MakeWritable(file.Item);
            if (error != DosError.None) return Fail(error, Failed);
            file.Item.Content!.SetLength(size.Value);
            file.Position = Math.Min(file.Position, size.Value);
            return (uint)size.Value;
        }

        private uint ChangeMode()
        {
            FolderItem? item;
            if (Argument(1) == 0) item = LockAt(Argument(2))?.Item;
            else item = _files.TryGetValue(_memory.Long((Argument(2) << 2) + HandleNumber), out OpenFile? file) ? file.Item : null;
            if (item == null) return Fail(DosError.InvalidLock);
            // The modes of a file, MODE_OLDFILE and MODE_NEWFILE, or of a lock.
            bool isExclusive = (int)Argument(3) is ExclusiveAccess or 1006;
            if (isExclusive && item.Users != 1) return Fail(DosError.ObjectInUse);
            item.IsExclusive = isExclusive;
            if (Argument(1) == 0) _memory.PutLong((Argument(2) << 2) + LockAccess, isExclusive ? 0xFFFFFFFF : 0xFFFFFFFE);
            return True;
        }

        private uint LockOfFile(bool isParent)
        {
            if (!_files.TryGetValue(Argument(1), out OpenFile? file)) return Fail(DosError.InvalidLock);
            return MakeLock(isParent ? file.Item.Parent! : file.Item, false);
        }

        private sealed class OpenLock
        {
            public readonly FolderItem Item;

            // What ACTION_EXAMINE_NEXT goes through.
            public FolderItem[]? List;

            public OpenLock(FolderItem item) => Item = item;
        }

        private sealed class OpenFile
        {
            public readonly FolderItem Item;
            public long Position;

            public OpenFile(FolderItem item) => Item = item;
        }
    }
}
