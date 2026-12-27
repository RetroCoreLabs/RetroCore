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

        // The status lines. Measured 2026-12-27 on the 1541 and 1571 ROMs run by
        // LleGcrDriveBoard (IecDiskDriveStatusTests says how).
        private const string StatusOk = "00, OK,00,00";
        private const string StatusSyntaxError = "31,SYNTAX ERROR,00,00";
        private const string StatusFileNotFound = "62, FILE NOT FOUND,00,00";
        private const string StatusFileExists = "63, FILE EXISTS,00,00";
        private const string StatusDiskFull = "72, DISK FULL,00,00";

        // Track 18 sector 1 is where the 1541 ROM wanted to write (the first directory
        // block) when it was measured on an empty disk; the numbers are kept as measured.
        private const string StatusWriteProtectOn = "26, WRITE PROTECT ON,18,01";

        // The channel SAVE sends its file to: a file opened on it is opened for writing
        // whatever its name says (measured on the 1541 and 1571 ROMs: OPEN on channel 1
        // with a plain name makes the file).
        private const int SaveChannel = 1;
        private const string StatusDriveNotReady = "74,DRIVE NOT READY,00,00";

        private readonly byte[]?[] _channel = new byte[Channels][];
        private readonly int[] _pos = new int[Channels];

        // A channel open for writing has the file's name here and the bytes received so far;
        // the file is written to the disk when the channel is closed. Null = not open for
        // writing.
        private readonly string?[] _writeName = new string?[Channels];
        private readonly List<byte>?[] _writeData = new List<byte>?[Channels];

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
                return (_image is CbmDiskImage disk && disk.IsReadOnly)
                    || (_image is D81DiskImage disk81 && disk81.IsReadOnly);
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

        /// <summary>Read a file's bytes by name from the mounted image.</summary>
        /// <param name="name">File name or pattern.</param>
        /// <returns>The file bytes, or null when not found / no disk.</returns>
        public byte[]? GetFile(string name) => _image?.ReadFile(name);

        /// <summary>
        /// Saves a file to the mounted image (the <c>SAVE</c> path).
        /// </summary>
        /// <param name="name">
        /// The CBM file name.
        /// </param>
        /// <param name="fileData">
        /// The complete file bytes (2-byte load-address header + program for a PRG).
        /// </param>
        /// <returns>
        /// <c>true</c> when written; <c>false</c> when the drive refuses to write the disk
        /// (<see cref="RefusesWrites"/>) or the file does not fit.
        /// </returns>
        public bool SaveFile(string name, byte[] fileData)
        {
            return !RefusesWrites && _image is IWritableDiskImage writable && writable.WriteFile(name, fileData);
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
            if (c == SaveChannel || HasWriteMode(name))
            {
                _channel[c] = null;
                _pos[c] = 0;
                return OpenForWriting(c, name);
            }

            byte[]? data;
            if (name.StartsWith("$"))
            {
                data = _image is null ? null : GetDirectoryProgram();
            }
            else
            {
                data = _image?.ReadFile(FileNameOf(name));
            }
            _channel[c] = data;
            _pos[c] = 0;

            if (_image is null)
            {
                _status = StatusDriveNotReady;
            }
            else if (data is null)
            {
                _status = StatusFileNotFound;
            }
            else
            {
                _status = StatusOk;
            }
            return data != null && data.Length > 0;
        }

        /// <summary>
        /// The file name inside the text sent with OPEN: without the <c>@</c> and the drive
        /// number and colon in front, and without what follows the first comma (file type and
        /// mode).
        /// </summary>
        /// <remarks>
        /// Measured 2026-12-27 on the 1541 and 1571 ROMs: <c>NAME,P,R</c>, <c>0:NAME,P,R</c>,
        /// <c>NAME,R</c> and <c>@0:NAME,P,R</c> all open the file NAME for reading. The real
        /// drive also checks the type (a PRG file opened with <c>,S</c> answers 64, FILE TYPE
        /// MISMATCH); this drive does not, the disk images do not give it the type by name.
        /// </remarks>
        /// <param name="text">The text sent with OPEN.</param>
        /// <returns>The file name or pattern to look for.</returns>
        public static string FileNameOf(string text)
        {
            int start = 0;
            if (text.Length > 0 && text[0] == '@')
            {
                start = 1;
            }
            if (start < text.Length && text[start] == ':')
            {
                start++;
            }
            else if (start + 1 < text.Length && text[start] >= '0' && text[start] <= '9' && text[start + 1] == ':')
            {
                start += 2;
            }
            else
            {
                // No drive part: the @ belongs to it, so without one the name starts at the front.
                start = 0;
            }

            int end = text.IndexOf(',', start);
            if (end < 0)
            {
                end = text.Length;
            }
            return text.Substring(start, end - start);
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
            // disk is as it was (the images take a file whole or not at all). A file the
            // image refuses for another cause (an I/O fault on the host) gets 72 too: not
            // told apart here.
            string? name = _writeName[c];
            List<byte>? bytes = _writeData[c];
            _writeName[c] = null;
            _writeData[c] = null;
            if (name != null && bytes != null)
            {
                bool written = _image is IWritableDiskImage writable && writable.WriteFile(name, bytes.ToArray());
                _status = written ? StatusOk : StatusDiskFull;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            base.Reset();
            for (int i = 0; i < Channels; i++)
            {
                _channel[i] = null;
                _pos[i] = 0;
                _writeName[i] = null;
                _writeData[i] = null;
            }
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
                            _status = StatusOk;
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

        // Whether the text sent with OPEN asks for writing: a part after a comma that starts
        // with W ("NAME,S,W"; measured: such an open on channel 2 makes the file). Append
        // (",A") is not done by this drive and is opened for reading.
        private static bool HasWriteMode(string text)
        {
            int comma = text.IndexOf(',');
            while (comma >= 0 && comma + 1 < text.Length)
            {
                if (text[comma + 1] == 'W')
                {
                    return true;
                }
                comma = text.IndexOf(',', comma + 1);
            }
            return false;
        }

        // Opens a channel for writing a new file and sets the status line: 74 with no disk,
        // 26 for a disk that cannot be written, 63 when the name is in use and the text
        // does not start with @ (which replaces the file), else OK. All measured on the 1541
        // and 1571 ROMs. The file type in the text (",S") is not kept: the disk images make
        // every file written through IWritableDiskImage a program file.
        private bool OpenForWriting(int channel, string text)
        {
            string name = FileNameOf(text);
            bool replace = text.Length > 0 && text[0] == '@';
            if (_image is null)
            {
                _status = StatusDriveNotReady;
                return false;
            }
            if (RefusesWrites)
            {
                _status = StatusWriteProtectOn;
                return false;
            }
            if (!replace && _image.ReadFile(name) != null)
            {
                _status = StatusFileExists;
                return false;
            }
            _writeName[channel] = name;
            _writeData[channel] = new List<byte>();
            _status = StatusOk;
            return true;
        }

        // Carries out a command sent to channel 15 and sets the status line.
        //
        // This drive knows two: I (read the disk again; nothing to do here, the image is
        // read at every open) and UI / UJ (start the drive program again; the version line
        // is back in the status). Measured on the 1541 and 1571 ROMs: I and I0 answer 00, OK
        // with a disk in; UI and UJ answer the 73 line; a command the drive does not know
        // answers 31, SYNTAX ERROR. Every other command of the real drive (scratch, rename,
        // new, copy, memory and block commands) is NOT carried out here and answers 31 too,
        // so a program is told that nothing was done. I with no disk in was not measured: it
        // answers 74 here, as an open with no disk does on the real drive.
        private void RunCommand(string text)
        {
            int length = text.Length;
            while (length > 0 && text[length - 1] == '\r')
            {
                length--;
            }

            if (length == 0)
            {
                // OPEN 15,8,15 with no text: nothing to do, the status stays.
                return;
            }
            if (text[0] == 'I')
            {
                _status = _image is null ? StatusDriveNotReady : StatusOk;
            }
            else if (length == 2 && text[0] == 'U' && (text[1] == 'I' || text[1] == 'J'))
            {
                _status = PowerOnStatus();
            }
            else
            {
                _status = StatusSyntaxError;
            }
        }
    }
}
