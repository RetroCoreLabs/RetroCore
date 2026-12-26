//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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

        private readonly byte[]?[] _channel = new byte[Channels][];
        private readonly int[] _pos = new int[Channels];

        private IDiskImage? _image;

        // Serial-protocol addressing/working state.
        private bool _imListener;
        private bool _imTalker;
        private int _talkChannel;
        private int _openChannel;
        private bool _openPending;
        private readonly StringBuilder _filename = new StringBuilder();

        /// <summary>
        /// Construct a drive at the given IEC address with the given model.
        /// </summary>
        /// <param name="deviceNumber">IEC bus address (8-11 for drives).</param>
        /// <param name="model">The drive model presented to the guest.</param>
        public IECDiskDrive(int deviceNumber = 8, DriveModel model = DriveModel.Vic1541)
            : base(deviceNumber)
        {
            Model = model;
        }

        /// <summary>The drive model (1541/1571/1581).</summary>
        public DriveModel Model { get; }

        /// <summary>True when a disk image is mounted.</summary>
        public bool HasDisk => _image != null;

        /// <summary>The mounted image, or null.</summary>
        public IDiskImage? Image => _image;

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
        /// <c>true</c> when written; <c>false</c> when no disk is mounted or the mounted
        /// image is read-only (not an <see cref="IWritableDiskImage"/>).
        /// </returns>
        public bool SaveFile(string name, byte[] fileData)
        {
            return _image is IWritableDiskImage writable && writable.WriteFile(name, fileData);
        }

        // ── Logical channel API ──

        /// <summary>
        /// Open a channel for a filename. <c>"$"</c> opens the directory listing;
        /// any other name opens that file for reading.
        /// </summary>
        /// <param name="channel">Secondary address (0-15).</param>
        /// <param name="name">File name, or <c>$</c> for the directory.</param>
        /// <returns>True when the channel has data to read.</returns>
        public bool Open(int channel, string name)
        {
            byte[]? data;
            if (name == "$" || name.StartsWith("$"))
            {
                data = GetDirectoryProgram();
            }
            else
            {
                data = _image?.ReadFile(name);
            }

            _channel[channel & 0x0F] = data;
            _pos[channel & 0x0F] = 0;
            return data != null && data.Length > 0;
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
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            base.Reset();
            for (int i = 0; i < Channels; i++)
            {
                _channel[i] = null;
                _pos[i] = 0;
            }
            _imListener = false;
            _imTalker = false;
            _talkChannel = 0;
            _openChannel = 0;
            _openPending = false;
            _filename.Clear();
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
                        _imListener = true;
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
                    }
                    else if (_imListener)
                    {
                        _openChannel = command.Address;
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
                if (_filename.Length < 16)
                {
                    _filename.Append((char)data);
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
    }
}
