//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Buses.IEC;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// An HLE Commodore disk drive (1541 / 1571 / 1581) on the IEC bus. It serves a
    /// mounted <see cref="IDiskImage"/> — a <c>.d64</c>/<c>.d71</c> image or a host
    /// folder — answering <c>LOAD"$"</c> with the directory program and
    /// <c>LOAD"name"</c> with the file bytes.
    /// </summary>
    /// <remarks>
    /// The drive exposes a logical channel API (<see cref="Open"/> / <see cref="Read"/>
    /// / <see cref="Close"/>) keyed by the IEC secondary address. The byte-level
    /// CLK/DATA handshake that streams these bytes onto the wired-OR bus is the
    /// protocol-FSM layer (a follow-up); the listing/read logic here is what that
    /// FSM — or a KERNAL trap — drives.
    ///
    /// Because this is an <see cref="IECDevice"/>, a future LLE 1541/1571 (its own
    /// 6502 + ROM, ticked through <see cref="IECDevice.Tick"/>) can replace this
    /// HLE drive at the same bus address with no machine changes.
    /// </remarks>
    public sealed class IECDiskDrive : IecSerialDevice
    {
        private const int Channels = 16;

        // Channel 15 is the command and status channel: text sent to it is a command, and
        // reading it gives the status line.
        private const int CommandChannel = 15;

        // The longest text the drive takes with OPEN or as a command. The command buffer of
        // the real drives holds 42 bytes ($0200 to $0229 in the 1541), and a file name with
        // drive number, type and mode ("0:SIXTEEN CHARS...,S,R") must fit.
        private const int CommandBufferSize = 42;

        // The channel SAVE sends its file to: a file opened on it is opened for writing
        // whatever its name says (measured on the 1541 and 1571 ROMs: OPEN on channel 1
        // with a plain name makes the file).
        private const int SaveChannel = 1;

        // The channel LOAD reads: only a program file may be opened on it unless the text gives
        // another type (measured: LOAD of a sequential file gets 64).
        private const int LoadChannel = 0;

        // What the ROM puts in a file that is closed with nothing written to it.
        private const byte EmptyFileByte = 0x0D;

        private readonly byte[]?[] _channel = new byte[Channels][];
        private readonly int[] _pos = new int[Channels];

        // A channel open for writing has the file's name here and the bytes received so far;
        // the file is written to the disk when the channel is closed. Null = not open for
        // writing.
        private readonly string?[] _writeName = new string?[Channels];
        private readonly List<byte>?[] _writeData = new List<byte>?[Channels];
        private readonly CbmFileType[] _writeType = new CbmFileType[Channels];
        private readonly bool[] _append = new bool[Channels];

        // The commands of channel 15 that work on the files of the disk.
        private readonly CbmDosCommands _commands;

        private IDiskImage? _image;

        // Serial-protocol addressing/working state.
        private bool _imListener;
        private bool _imTalker;
        private int _talkChannel;
        private int _openChannel;
        private bool _openPending;
        private readonly StringBuilder _filename = new StringBuilder();

        // Text coming in on channel 15 after it was opened (PRINT#15), carried out at UNLISTEN.
        private readonly StringBuilder _command = new StringBuilder();

        // The line channel 15 gives at the next read.
        private string _status;

        /// <summary>
        /// Construct a drive at the given IEC address with the given model.
        /// </summary>
        /// <param name="deviceNumber">IEC bus address (8-11 for drives).</param>
        /// <param name="model">The drive model presented to the guest.</param>
        public IECDiskDrive(int deviceNumber = 8, DriveModel model = DriveModel.Vic1541)
            : base(deviceNumber)
        {
            Model = model;
            _commands = new CbmDosCommands(model);
            _status = PowerOnStatus();
        }

        /// <summary>The drive model (1541/1571/1581).</summary>
        public DriveModel Model { get; }

        /// <summary>True when a disk image is mounted.</summary>
        public bool HasDisk => _image != null;

        /// <summary>
        /// The line channel 15 gives at the next read, without its carriage return. Reading
        /// the channel puts the OK line here.
        /// </summary>
        public string Status => _status;

        /// <summary>The mounted image, or null.</summary>
        public IDiskImage? Image => _image;

        /// <summary>
        /// The host's write-protect switch for the disk in this drive (the notch on a real
        /// disk). Default off. Whoever puts the disk in sets it (<see cref="IecDriveBay"/>
        /// does, from the read-only flag of a mount).
        /// </summary>
        public bool WriteProtected { get; set; }

        /// <summary>
        /// Whether the drive refuses to write the disk now: no disk, the write-protect switch
        /// is on, the image is of a kind that cannot be written, or its file on the host is
        /// marked read-only (a write would then stay in memory and be lost). SAVE and an open
        /// for writing both go by this, and so does what a host shows as "read-only".
        /// </summary>
        public bool RefusesWrites
        {
            get
            {
                if (WriteProtected || !(_image is IWritableDiskImage))
                {
                    return true;
                }
                return _image is CbmSectorDiskImage disk && disk.IsReadOnly;
            }
        }

        /// <summary>Mount a disk image (or unmount with null).</summary>
        /// <param name="image">The image to mount.</param>
        public void Mount(IDiskImage? image) => _image = image;

        /// <summary>
        /// Mount from a host path — a folder is served as a <see cref="FolderDiskImage"/>,
        /// a <c>.d81</c> as a <see cref="D81DiskImage"/>, otherwise the file is parsed
        /// as a CBM image (<c>.d64</c>/<c>.d71</c>).
        /// </summary>
        /// <param name="path">Folder or image-file path.</param>
        public void Mount(string path)
        {
            if (Directory.Exists(path))
            {
                _image = new FolderDiskImage(path);
            }
            else if (path.EndsWith(".d81", System.StringComparison.OrdinalIgnoreCase))
            {
                // Pass the path so a SAVE flushes the mutated image back to the file.
                _image = new D81DiskImage(File.ReadAllBytes(path), path);
            }
            else
            {
                _image = new CbmDiskImage(File.ReadAllBytes(path), path);
            }
        }

        /// <summary>Build the <c>LOAD"$"</c> directory program for the mounted image.</summary>
        /// <returns>The directory program bytes, or an empty array when no disk is mounted.</returns>
        public byte[] GetDirectoryProgram()
        {
            return _image is null ? System.Array.Empty<byte>() : CbmDirectory.Build(_image);
        }

        /// <summary>
        /// Read a file's bytes by name from the mounted image. This looks at the disk only; what
        /// a LOAD does, with its drive number, file type and status line, is <see cref="LoadFile"/>.
        /// </summary>
        /// <param name="name">File name or pattern.</param>
        /// <returns>The file bytes, or null when not found / no disk.</returns>
        public byte[]? GetFile(string name) => _image?.ReadFile(name);

        /// <summary>
        /// LOAD in one step, for a machine that takes a short cut past the serial bus: the same
        /// as opening channel 0, reading it to its end and closing it, status line included.
        /// </summary>
        /// <param name="text">The text after LOAD, such as <c>0:NAME</c> or <c>$</c>.</param>
        /// <returns>The bytes, or <c>null</c> when the drive refused.</returns>
        public byte[]? LoadFile(string text)
        {
            Open(LoadChannel, text);
            byte[]? data = _channel[LoadChannel];
            Close(LoadChannel);
            return data;
        }

        /// <summary>
        /// SAVE in one step, for a machine that takes a short cut past the serial bus: the same
        /// as opening channel 1, sending the bytes and closing it, status line included. A name
        /// that is in use is refused unless <c>@0:</c> or <c>@:</c> stands in front.
        /// </summary>
        /// <param name="text">The text after SAVE.</param>
        /// <param name="fileData">
        /// The complete file bytes (2-byte load-address header + program for a PRG).
        /// </param>
        /// <returns>
        /// <c>true</c> when written; <c>false</c> when the drive refused, and
        /// <see cref="Status"/> then says why.
        /// </returns>
        public bool SaveFile(string text, byte[] fileData)
        {
            if (!Open(SaveChannel, text) || _writeData[SaveChannel] is null)
            {
                return false;
            }
            _writeData[SaveChannel]!.AddRange(fileData);
            Close(SaveChannel);
            return _status == CbmDosStatus.Ok;
        }

        // ── Logical channel API ──

        /// <summary>
        /// Open a channel with the text a program sends with OPEN. On channels 0 to 14 it is a
        /// file name: <c>$</c> opens the directory listing, any other name opens that file for
        /// reading; the name may carry a drive number in front and a file type and mode behind
        /// (<c>0:NAME,S,R</c>). On channel 15 the text is a command. The status line is set.
        /// </summary>
        /// <param name="channel">Secondary address (0-15).</param>
        /// <param name="name">The text sent with OPEN.</param>
        /// <returns>True when the channel has data to read.</returns>
        public bool Open(int channel, string name)
        {
            int c = channel & 0x0F;
            if (c == CommandChannel)
            {
                RunCommand(name);
                return true;
            }

            _writeName[c] = null;
            _writeData[c] = null;
            _channel[c] = null;
            _pos[c] = 0;

            CbmOpenText request = new CbmOpenText(name);
            CbmOpenMode mode = request.Mode;
            if (c == SaveChannel)
            {
                mode = CbmOpenMode.Write;       // whatever the text says (measured: ",R" and ",A" too)
            }
            else if (c == LoadChannel)
            {
                mode = CbmOpenMode.Read;        // measured: ",W" on channel 0 reads
            }
            if (mode == CbmOpenMode.Write)
            {
                return OpenForWriting(c, request);
            }
            if (mode == CbmOpenMode.Append)
            {
                return OpenForAppending(c, request);
            }

            if (_image is null)
            {
                _status = CbmDosStatus.DriveNotReady;
                return false;
            }
            if (name.StartsWith('$'))
            {
                _channel[c] = GetDirectoryProgram();
                _status = CbmDosStatus.Ok;
                return true;
            }

            string file = request.Name;
            CbmFileType? type = request.Type;
            if (c == LoadChannel && type == null)
            {
                type = CbmFileType.PRG;
                if (name == "*")
                {
                    // LOAD"*" takes the first program and passes over other files; every other
                    // pattern, also "0:*", takes the first file that matches and then looks at
                    // its type (measured). The real drive gives the last program loaded again
                    // when there is one; that is not kept here.
                    file = FirstProgram() ?? file;
                }
            }
            if (IsBeingWritten(file))
            {
                _status = CbmDosStatus.WriteFileOpen;
                return false;
            }
            CbmFileEntry? entry = _image.FindFile(file);
            if (entry is null)
            {
                _status = CbmDosStatus.FileNotFound;
                return false;
            }
            if (type != null && entry.Type != type)
            {
                _status = CbmDosStatus.FileTypeMismatch;
                return false;
            }
            byte[]? data = _image.ReadFile(file);
            _channel[c] = data;
            _status = data is null ? CbmDosStatus.FileNotFound : CbmDosStatus.Ok;
            return data != null && data.Length > 0;
        }

        /// <summary>
        /// Takes one byte for a channel that is open for writing.
        /// </summary>
        /// <param name="channel">Secondary address (0-15).</param>
        /// <param name="data">The byte.</param>
        /// <returns><c>true</c> when the channel is open for writing and the byte was kept.</returns>
        public bool Write(int channel, byte data)
        {
            List<byte>? bytes = _writeData[channel & 0x0F];
            if (bytes is null)
            {
                return false;
            }
            bytes.Add(data);
            return true;
        }

        /// <summary>Read the next byte from an open channel.</summary>
        /// <param name="channel">Secondary address (0-15).</param>
        /// <returns>The next byte, or -1 at end of data.</returns>
        public int Read(int channel)
        {
            int c = channel & 0x0F;
            byte[]? data = _channel[c];
            if (data is null || _pos[c] >= data.Length)
            {
                return -1;
            }
            return data[_pos[c]++];
        }

        /// <summary>True when the channel has no more bytes (the next read returns -1).</summary>
        /// <param name="channel">Secondary address (0-15).</param>
        /// <returns>Whether the channel is at end of data.</returns>
        public bool AtEnd(int channel)
        {
            int c = channel & 0x0F;
            byte[]? data = _channel[c];
            return data is null || _pos[c] >= data.Length;
        }

        /// <summary>Close a channel and release its buffer.</summary>
        /// <param name="channel">Secondary address (0-15).</param>
        public void Close(int channel)
        {
            int c = channel & 0x0F;
            _channel[c] = null;
            _pos[c] = 0;

            // A channel open for writing: the file goes onto the disk now. The checks that
            // can be made before the bytes come (no disk, write protect, name in use) were
            // made at the open, so a refusal here means the file does not fit: 72, and the
            // disk is as it was (the images take a change whole or not at all). A file the
            // image refuses for another cause (an I/O fault on the host) gets 72 too: not
            // told apart here.
            string? name = _writeName[c];
            List<byte>? bytes = _writeData[c];
            _writeName[c] = null;
            _writeData[c] = null;
            if (name == null || bytes == null)
            {
                return;
            }
            if (bytes.Count == 0 && !_append[c])
            {
                bytes.Add(EmptyFileByte);
            }
            bool written = _image is IWritableDiskImage disk
                && (_append[c] ? disk.AppendFile(name, bytes.ToArray()) : disk.WriteFile(name, bytes.ToArray(), _writeType[c]));
            _status = written ? CbmDosStatus.Ok : CbmDosStatus.DiskFull;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            base.Reset();
            ForgetChannels();
            _imListener = false;
            _imTalker = false;
            _talkChannel = 0;
            _openChannel = 0;
            _openPending = false;
            _filename.Clear();
            _command.Clear();
            _status = PowerOnStatus();
        }

        // ── Serial-protocol hooks (driven by the real CLK/DATA handshake) ──

        /// <inheritdoc/>
        protected override void OnCommand(IECCommandInfo command)
        {
            switch (command.Command)
            {
                case IECCommand.Listen:
                    if (command.Address == DeviceNumber)
                    {
                        // A drive told to listen is not the sender any more
                        // (IecSerialDevice.BecomeListener says why).
                        _imListener = true;
                        _imTalker = false;
                        BecomeListener();
                    }
                    else
                    {
                        _imListener = false;
                        StopListening();
                    }
                    break;

                case IECCommand.Talk:
                    if (command.Address == DeviceNumber)
                    {
                        _imTalker = true;
                        _imListener = false;
                        BecomeTalker();
                    }
                    else
                    {
                        _imTalker = false;
                        StopTalking();
                    }
                    break;

                case IECCommand.Unlisten:
                    // The drive opens the file once the name has been received.
                    if (_imListener && _openPending)
                    {
                        Open(_openChannel, _filename.ToString());
                        _openPending = false;
                    }
                    else if (_imListener && _command.Length > 0)
                    {
                        RunCommand(_command.ToString());
                    }
                    _command.Clear();
                    _imListener = false;
                    StopListening();
                    break;

                case IECCommand.Untalk:
                    _imTalker = false;
                    StopTalking();
                    break;

                case IECCommand.Open:
                    if (_imListener)
                    {
                        _openChannel = command.Address;
                        _openPending = true;
                        _filename.Clear();
                    }
                    break;

                case IECCommand.Secondary:
                    if (_imTalker)
                    {
                        _talkChannel = command.Address;
                        if (_talkChannel == CommandChannel)
                        {
                            // The status line with its carriage return goes out, and the OK
                            // line takes its place (measured: the second read gives 00, OK).
                            _channel[CommandChannel] = Encoding.ASCII.GetBytes(_status + "\r");
                            _pos[CommandChannel] = 0;
                            _status = CbmDosStatus.Ok;
                        }
                    }
                    else if (_imListener)
                    {
                        _openChannel = command.Address;
                        if (_openChannel != CommandChannel && _writeData[_openChannel] is null)
                        {
                            // Bytes are coming for a channel that is not open for writing
                            // (the open was refused, or it is open for reading). The real
                            // drives do not take them: measured, the sender's first byte is
                            // not acknowledged. So the drive stops listening and is off the
                            // bus when ATN ends.
                            _imListener = false;
                            StopListening();
                        }
                    }
                    break;

                case IECCommand.Close:
                    Close(command.Address);
                    break;
            }
        }

        /// <inheritdoc/>
        protected override void OnDataReceived(byte data, bool eoi)
        {
            // Between OPEN and UNLISTEN the data bytes are the file name.
            if (_openPending)
            {
                if (_filename.Length < CommandBufferSize)
                {
                    _filename.Append((char)data);
                }
            }
            else if (_imListener && Write(_openChannel, data))
            {
                // A byte of a file being written; kept until the channel is closed.
            }
            else if (_imListener && _openChannel == CommandChannel)
            {
                // Channel 15 already open: the bytes are a command.
                if (_command.Length < CommandBufferSize)
                {
                    _command.Append((char)data);
                }
            }
        }

        /// <inheritdoc/>
        protected override bool OnTalkByte(out byte data, out bool eoi)
        {
            int b = Read(_talkChannel);
            if (b < 0)
            {
                data = 0;
                eoi = false;
                return false; // no data (file not found / end) — release the bus
            }
            data = (byte)b;
            eoi = AtEnd(_talkChannel); // this was the last byte
            return true;
        }

        /// <inheritdoc/>
        protected override void OnTalkByteNotTaken()
        {
            // At 0 the channel was closed or opened again since; there is nothing to take back.
            int c = _talkChannel & 0x0F;
            if (_pos[c] > 0)
            {
                _pos[c]--;
            }
        }

        // ── Private methods ──

        // The line the drive's ROM leaves in the status after power-on and after the command
        // UI. 1541 and 1571: measured 2026-12-27 on the ROMs; 1581: the line
        // Lle1581PowerOnTests reads from the 1581 ROM.
        private string PowerOnStatus()
        {
            switch (Model)
            {
                case DriveModel.Vic1571:
                    return "73,CBM DOS V3.0 1571,00,00";
                case DriveModel.Vic1581:
                    return "73,COPYRIGHT CBM DOS V10 1581,00,00";
                default:
                    return "73,CBM DOS V2.6 1541,00,00";
            }
        }

        // Closes every channel. A file that was being written does not get onto the disk.
        private void ForgetChannels()
        {
            for (int i = 0; i < Channels; i++)
            {
                _channel[i] = null;
                _pos[i] = 0;
                _writeName[i] = null;
                _writeData[i] = null;
            }
        }

        private string? FirstProgram()
        {
            IReadOnlyList<CbmFileEntry> files = _image!.Directory();
            for (int i = 0; i < files.Count; i++)
            {
                if (files[i].Type == CbmFileType.PRG)
                {
                    return files[i].Name;
                }
            }
            return null;
        }

        private bool IsBeingWritten(string pattern)
        {
            for (int i = 0; i < Channels; i++)
            {
                if (_writeName[i] != null && CbmFileName.Matches(_writeName[i]!, pattern))
                {
                    return true;
                }
            }
            return false;
        }

        // Opens a channel for writing a file and sets the status line. The order of the checks
        // is the ROM's (measured): a name in use is told before write protect.
        private bool OpenForWriting(int channel, CbmOpenText request)
        {
            if (_image is null)
            {
                _status = CbmDosStatus.DriveNotReady;
                return false;
            }
            if (request.Name.Length == 0)
            {
                // Measured for OPEN on channel 1 with no text: 00, OK, and no file. (With "0:"
                // the ROM makes a file with an empty name; that is not done here.)
                _status = CbmDosStatus.Ok;
                return false;
            }

            string name = CbmFileName.Shorten(request.Name);
            CbmFileType? type = request.Type;
            if (channel == SaveChannel && type == null)
            {
                type = CbmFileType.PRG;
            }
            CbmFileEntry? old = _image.FindFile(name);
            if (old != null)
            {
                if (!request.Replace)
                {
                    _status = CbmFileName.HasWildcard(name) ? CbmDosStatus.PatternForNewFile : CbmDosStatus.FileExists;
                    return false;
                }
                if (type != null && type != old.Type)
                {
                    _status = CbmDosStatus.FileTypeMismatch;
                    return false;
                }

                // The old file may have been found with a pattern; it keeps its name and type.
                name = old.Name;
                type = old.Type;
            }
            else if (CbmFileName.HasWildcard(name))
            {
                _status = CbmDosStatus.PatternForNewFile;
                return false;
            }
            if (RefusesWrites)
            {
                _status = _commands.WriteProtectOnDirectory;
                return false;
            }

            // A new file with no type is sequential on every channel but SAVE's (measured).
            StartWriting(channel, name, type ?? CbmFileType.SEQ, append: false);
            return true;
        }

        // Opens a channel for adding to the end of a file that exists.
        private bool OpenForAppending(int channel, CbmOpenText request)
        {
            CbmFileEntry? old = _image?.FindFile(request.Name);
            if (_image is null)
            {
                _status = CbmDosStatus.DriveNotReady;
            }
            else if (old is null)
            {
                _status = CbmDosStatus.FileNotFound;
            }
            else if (request.Type != null && request.Type != old.Type)
            {
                _status = CbmDosStatus.FileTypeMismatch;
            }
            else if (RefusesWrites)
            {
                _status = _commands.WriteProtectOnDirectory;
            }
            else
            {
                StartWriting(channel, old.Name, old.Type, append: true);
                return true;
            }
            return false;
        }

        private void StartWriting(int channel, string name, CbmFileType type, bool append)
        {
            _writeName[channel] = name;
            _writeData[channel] = new List<byte>();
            _writeType[channel] = type;
            _append[channel] = append;
            _status = CbmDosStatus.Ok;
        }

        // Carries out a command sent to channel 15 and sets the status line. The file commands
        // are in CbmDosCommands; here are UI and UJ, which start the drive program again (the
        // version line is back in the status, measured on the 1541 and 1571 ROMs). A command
        // that is not known (also the memory and block commands of the real drive) answers 31,
        // SYNTAX ERROR, so a program is told that nothing was done.
        private void RunCommand(string text)
        {
            string command = text.TrimEnd('\r');
            if (command.Length == 0)
            {
                // OPEN 15,8,15 with no text: nothing to do, the status stays.
                return;
            }
            if (command == "UI" || command == "UJ")
            {
                _status = PowerOnStatus();
                return;
            }
            _status = _commands.Run(command, _image, RefusesWrites, out bool closesChannels);
            if (closesChannels)
            {
                ForgetChannels();
            }
        }
    }
}
