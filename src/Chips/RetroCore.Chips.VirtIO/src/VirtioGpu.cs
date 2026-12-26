//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO), "GPU Device" chapter (device ID 16, controlq and cursorq,
//   struct virtio_gpu_config, the request header and fencing, the 2D controlq commands, the
//   formats, and the cursorq commands), read in the specification's source at revision
//   virtio-v1.4-cs01.
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// The virtio-gpu device in 2D mode with one scanout: guest framebuffers are copied into host
    /// resources and the scanout resource is shown as an <see cref="IDisplayChip"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Features offered</b></para>
    /// VIRTIO_F_VERSION_1 only: no virgl 3D, no EDID, no blobs, no capability sets. One
    /// scanout, enabled, at the size given when the device is built.
    /// <para><b>The 2D path</b></para>
    /// RESOURCE_CREATE_2D makes a host resource; RESOURCE_ATTACH_BACKING gives it a scatter list
    /// of guest pages; TRANSFER_TO_HOST_2D copies a rectangle from those pages into the resource;
    /// SET_SCANOUT puts a rectangle of a resource on the display; RESOURCE_FLUSH shows the
    /// flushed rectangle. The display holds what was last flushed, not the live resource, as a
    /// host display does.
    /// <para><b>What the spec leaves open, and what this device does</b></para>
    /// These points come from how Linux's virtio-gpu driver uses the commands, not from the
    /// spec text, which does not state them:
    ///  - A TRANSFER_TO_HOST_2D offset is the byte offset in the backing of the rectangle's
    ///    first pixel; each further row is one resource stride (width times 4) on.
    ///  - Format names give the bytes in memory order: B8G8R8X8 is blue, green, red, unused.
    /// <para><b>Cursor</b></para>
    /// UPDATE_CURSOR takes a 64 by 64 resource, a position and a hot spot; MOVE_CURSOR changes
    /// the position. The cursor is drawn over the display with its alpha, as a display shows it.
    /// The spec calls the cursor ARGB, so its fourth byte is alpha even when the resource's
    /// format names that byte unused (X): Linux makes the cursor's buffer B8G8R8X8.
    /// <para><b>Fencing</b></para>
    /// Every command finishes before its response is written, so a fenced request gets its
    /// response with VIRTIO_GPU_FLAG_FENCE and the same fence_id, as the spec requires.
    /// </remarks>
    // The GPU device entered the standard with VIRTIO 1.1, Committee Specification 01 of
    // 11 April 2019. It has no register window of its own (it sits behind a virtio-mmio
    // transport), so it declares no register map; and no fixed list of video modes, since
    // the guest chooses any size up to its resources.
    [Chip(Name = "virtio-gpu",
        Description = "VirtIO GPU, 2D mode, one scanout",
        Manufacturer = "OASIS VIRTIO",
        PartNumber = "virtio-gpu",
        Year = 2019)]
    public sealed class VirtioGpu : ChipBase, IVirtioDevice, IDisplayChip
    {
        private readonly VirtioDmaRead _dmaRead;
        private readonly Dictionary<uint, Resource> _resources = new Dictionary<uint, Resource>();
        private readonly byte[] _header = new byte[HeaderSize];
        private readonly byte[] _response = new byte[DisplayInfoSize];
        private readonly byte[] _request = new byte[MaxRequest];
        private readonly int _preferredWidth;
        private readonly int _preferredHeight;
        // Measures the frames the guest really flushes, for video.stats.
        private readonly FrameRateTracker _frameTracker = new FrameRateTracker();
        private DisplayCapabilities _capabilities;
        private uint[] _scanout;
        private uint[] _display;
        private uint _scanoutResource;
        private uint _scanoutX;
        private uint _scanoutY;
        private uint _scanoutWidth;
        private uint _scanoutHeight;
        private uint _cursorResource;
        private uint[] _cursor = new uint[CursorSize * CursorSize];
        private int _cursorX;
        private int _cursorY;
        private int _cursorHotX;
        private int _cursorHotY;
        private uint _eventsRead;
        private uint _eventsClearLatch;
        private bool _hasNewFrame;
        private long _frameCount;

        /// <summary>
        /// Device ID of a GPU.
        /// </summary>
        public const uint GpuDeviceId = 16;

        /// <summary>
        /// controlq.
        /// </summary>
        public const int ControlQueue = 0;

        /// <summary>
        /// cursorq.
        /// </summary>
        public const int CursorQueue = 1;

        /// <summary>
        /// VIRTIO_GPU_CMD_GET_DISPLAY_INFO.
        /// </summary>
        public const uint CmdGetDisplayInfo = 0x0100;

        /// <summary>
        /// VIRTIO_GPU_CMD_RESOURCE_CREATE_2D.
        /// </summary>
        public const uint CmdResourceCreate2D = 0x0101;

        /// <summary>
        /// VIRTIO_GPU_CMD_RESOURCE_UNREF.
        /// </summary>
        public const uint CmdResourceUnref = 0x0102;

        /// <summary>
        /// VIRTIO_GPU_CMD_SET_SCANOUT.
        /// </summary>
        public const uint CmdSetScanout = 0x0103;

        /// <summary>
        /// VIRTIO_GPU_CMD_RESOURCE_FLUSH.
        /// </summary>
        public const uint CmdResourceFlush = 0x0104;

        /// <summary>
        /// VIRTIO_GPU_CMD_TRANSFER_TO_HOST_2D.
        /// </summary>
        public const uint CmdTransferToHost2D = 0x0105;

        /// <summary>
        /// VIRTIO_GPU_CMD_RESOURCE_ATTACH_BACKING.
        /// </summary>
        public const uint CmdResourceAttachBacking = 0x0106;

        /// <summary>
        /// VIRTIO_GPU_CMD_RESOURCE_DETACH_BACKING.
        /// </summary>
        public const uint CmdResourceDetachBacking = 0x0107;

        /// <summary>
        /// VIRTIO_GPU_CMD_UPDATE_CURSOR.
        /// </summary>
        public const uint CmdUpdateCursor = 0x0300;

        /// <summary>
        /// VIRTIO_GPU_CMD_MOVE_CURSOR.
        /// </summary>
        public const uint CmdMoveCursor = 0x0301;

        /// <summary>
        /// VIRTIO_GPU_RESP_OK_NODATA.
        /// </summary>
        public const uint RespOkNoData = 0x1100;

        /// <summary>
        /// VIRTIO_GPU_RESP_OK_DISPLAY_INFO.
        /// </summary>
        public const uint RespOkDisplayInfo = 0x1101;

        /// <summary>
        /// VIRTIO_GPU_RESP_ERR_UNSPEC.
        /// </summary>
        public const uint RespErrUnspec = 0x1200;

        /// <summary>
        /// VIRTIO_GPU_RESP_ERR_OUT_OF_MEMORY.
        /// </summary>
        public const uint RespErrOutOfMemory = 0x1201;

        /// <summary>
        /// VIRTIO_GPU_RESP_ERR_INVALID_SCANOUT_ID.
        /// </summary>
        public const uint RespErrInvalidScanoutId = 0x1202;

        /// <summary>
        /// VIRTIO_GPU_RESP_ERR_INVALID_RESOURCE_ID.
        /// </summary>
        public const uint RespErrInvalidResourceId = 0x1203;

        /// <summary>
        /// VIRTIO_GPU_RESP_ERR_INVALID_PARAMETER.
        /// </summary>
        public const uint RespErrInvalidParameter = 0x1205;

        /// <summary>
        /// VIRTIO_GPU_FLAG_FENCE.
        /// </summary>
        public const uint FlagFence = 1;

        /// <summary>
        /// VIRTIO_GPU_FORMAT_B8G8R8A8_UNORM.
        /// </summary>
        public const uint FormatB8G8R8A8 = 1;

        /// <summary>
        /// VIRTIO_GPU_FORMAT_B8G8R8X8_UNORM.
        /// </summary>
        public const uint FormatB8G8R8X8 = 2;

        /// <summary>
        /// VIRTIO_GPU_FORMAT_A8R8G8B8_UNORM.
        /// </summary>
        public const uint FormatA8R8G8B8 = 3;

        /// <summary>
        /// VIRTIO_GPU_FORMAT_X8R8G8B8_UNORM.
        /// </summary>
        public const uint FormatX8R8G8B8 = 4;

        /// <summary>
        /// VIRTIO_GPU_FORMAT_R8G8B8A8_UNORM.
        /// </summary>
        public const uint FormatR8G8B8A8 = 67;

        /// <summary>
        /// VIRTIO_GPU_FORMAT_X8B8G8R8_UNORM.
        /// </summary>
        public const uint FormatX8B8G8R8 = 68;

        /// <summary>
        /// VIRTIO_GPU_FORMAT_A8B8G8R8_UNORM.
        /// </summary>
        public const uint FormatA8B8G8R8 = 121;

        /// <summary>
        /// VIRTIO_GPU_FORMAT_R8G8B8X8_UNORM.
        /// </summary>
        public const uint FormatR8G8B8X8 = 134;

        /// <summary>
        /// The side of the square cursor image, 64 pixels.
        /// </summary>
        public const int CursorSize = 64;

        /// <summary>
        /// The largest resource the device keeps, in bytes; a larger RESOURCE_CREATE_2D gets
        /// VIRTIO_GPU_RESP_ERR_OUT_OF_MEMORY.
        /// </summary>
        public const long MaxResourceBytes = 64L * 1024 * 1024;

        /// <summary>
        /// The most scatter list entries one RESOURCE_ATTACH_BACKING may carry.
        /// </summary>
        public const int MaxBackingEntries = 16384;

        // struct virtio_gpu_ctrl_hdr, and a display info response with 16 pmodes.
        private const int HeaderSize = 24;
        private const int DisplayInfoSize = HeaderSize + 16 * 24;
        private const int MaxRequest = 64;
        private const int QueueSize = 256;

        /// <summary>
        /// Builds the device.
        /// </summary>
        /// <param name="width">
        /// The scanout's preferred width, reported by GET_DISPLAY_INFO.
        /// </param>
        /// <param name="height">
        /// The scanout's preferred height.
        /// </param>
        /// <param name="dmaRead">
        /// Reads guest memory: the backing pages of resources.
        /// </param>
        public VirtioGpu(int width, int height, VirtioDmaRead dmaRead)
        {
            Name = "virtio-gpu";
            _preferredWidth = width;
            _preferredHeight = height;
            _dmaRead = dmaRead;
            _scanout = new uint[width * height];
            _display = new uint[width * height];
            _capabilities = new DisplayCapabilities
            {
                Width = width,
                Height = height,
                ScaleFactor = 1,
                RefreshRate = 60,
                ColorDepth = 1 << 24,
                DisplayName = "virtio-gpu",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 10,
                VideoMode = "no scanout",
                RenderingMode = DisplayRenderingMode.Frame,
            };
        }

        /// <inheritdoc/>
        public uint DeviceId => GpuDeviceId;

        /// <inheritdoc/>
        public ulong DeviceFeatures => VirtioMmio.FeatureVersion1;

        /// <inheritdoc/>
        public int QueueCount => 2;

        /// <inheritdoc/>
        public ushort QueueSizeMax => QueueSize;

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <summary>
        /// True when a flush or cursor change has given a new frame since the last read. Reading
        /// clears it.
        /// </summary>
        public bool HasNewFrame
        {
            get
            {
                bool value = _hasNewFrame;
                _hasNewFrame = false;
                return value;
            }
        }

        /// <summary>
        /// Resources the guest has made and not freed.
        /// </summary>
        public int ResourceCount => _resources.Count;

        /// <summary>
        /// The resource on the scanout; 0 when the scanout is off.
        /// </summary>
        public uint ScanoutResource => _scanoutResource;

        /// <summary>
        /// Where the cursor's hot spot is on the display.
        /// </summary>
        public (int X, int Y) CursorPosition => (_cursorX, _cursorY);

        /// <inheritdoc/>
        public uint[]? GetDisplayBuffer() => _display;

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics()
        {
            return new DisplayStatistics
            {
                FrameCount = _frameCount,
                CurrentFPS = _frameTracker.CurrentFPS,
                LastFrameTime = _frameTracker.LastFrameTimeMs,
                DroppedFrames = _frameTracker.DroppedFrames,
                VideoMode = _capabilities.VideoMode,
            };
        }

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

        /// <inheritdoc/>
        /// <remarks>
        /// struct virtio_gpu_config: events_read, events_clear (write 1 to clear), num_scanouts 1,
        /// num_capsets 0, blob_alignment (not valid without the blob features, read 0).
        /// </remarks>
        public byte ReadConfig(uint offset)
        {
            uint value = (offset & ~3u) switch
            {
                0 => _eventsRead,
                8 => 1u,
                _ => 0u,
            };
            return (byte)(value >> (int)((offset & 3) * 8));
        }

        /// <inheritdoc/>
        public void WriteConfig(uint offset, byte value)
        {
            if ((offset & ~3u) != 4) return;
            int shift = (int)((offset & 3) * 8);
            _eventsClearLatch = (_eventsClearLatch & ~(0xFFu << shift)) | ((uint)value << shift);
            _eventsRead &= ~((uint)value << shift);
        }

        /// <inheritdoc/>
        public void AcceptFeatures(ulong features)
        {
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A device reset frees every resource and turns the scanout and the cursor off. The
        /// display keeps its last frame until the next flush, as a monitor does.
        /// </remarks>
        public override void Reset()
        {
            _resources.Clear();
            _scanoutResource = 0;
            _cursorResource = 0;
            Array.Clear(_cursor);
            _eventsRead = 0;
            _eventsClearLatch = 0;
            _capabilities.VideoMode = "no scanout";
        }

        /// <inheritdoc/>
        public uint Process(int queue, VirtqChain chain)
        {
            if (!chain.Read(0, _header))
            {
                return Respond(chain, RespErrInvalidParameter);
            }
            uint type = Get32(_header, 0);
            switch (type)
            {
                case CmdGetDisplayInfo: return GetDisplayInfo(chain);
                case CmdResourceCreate2D: return Respond(chain, ResourceCreate2D(chain));
                case CmdResourceUnref: return Respond(chain, ResourceUnref(chain));
                case CmdSetScanout: return Respond(chain, SetScanout(chain));
                case CmdResourceFlush: return Respond(chain, ResourceFlush(chain));
                case CmdTransferToHost2D: return Respond(chain, TransferToHost2D(chain));
                case CmdResourceAttachBacking: return Respond(chain, AttachBacking(chain));
                case CmdResourceDetachBacking: return Respond(chain, DetachBacking(chain));
                case CmdUpdateCursor: return Respond(chain, UpdateCursor(chain, true));
                case CmdMoveCursor: return Respond(chain, UpdateCursor(chain, false));
                default: return Respond(chain, RespErrUnspec);
            }
        }

        // The header of a response: its type, the fence flag and fence_id copied from a fenced
        // request, ctx_id and ring_idx 0.
        private void WriteHeader(uint type)
        {
            Array.Clear(_response, 0, HeaderSize);
            Put32(_response, 0, type);
            uint flags = Get32(_header, 4);
            if ((flags & FlagFence) != 0)
            {
                Put32(_response, 4, FlagFence);
                _header.AsSpan(8, 8).CopyTo(_response.AsSpan(8));
            }
        }

        private uint Respond(VirtqChain chain, uint type)
        {
            WriteHeader(type);
            return chain.Write(0, _response.AsSpan(0, HeaderSize)) ? (uint)HeaderSize : 0u;
        }

        // One pmode: the scanout's rectangle at its preferred size, enabled; the other 15 zero.
        private uint GetDisplayInfo(VirtqChain chain)
        {
            WriteHeader(RespOkDisplayInfo);
            Array.Clear(_response, HeaderSize, DisplayInfoSize - HeaderSize);
            Put32(_response, HeaderSize + 8, (uint)_preferredWidth);
            Put32(_response, HeaderSize + 12, (uint)_preferredHeight);
            Put32(_response, HeaderSize + 16, 1);
            return chain.Write(0, _response) ? (uint)DisplayInfoSize : 0u;
        }

        private uint ResourceCreate2D(VirtqChain chain)
        {
            if (!ReadRequest(chain, 16)) return RespErrInvalidParameter;
            uint id = Get32(_request, 0);
            uint format = Get32(_request, 4);
            uint width = Get32(_request, 8);
            uint height = Get32(_request, 12);
            if (id == 0 || _resources.ContainsKey(id)) return RespErrInvalidResourceId;
            if (!IsFormat(format) || width == 0 || height == 0) return RespErrInvalidParameter;
            if ((long)width * height * 4 > MaxResourceBytes) return RespErrOutOfMemory;
            _resources.Add(id, new Resource(format, width, height));
            return RespOkNoData;
        }

        private uint ResourceUnref(VirtqChain chain)
        {
            if (!ReadRequest(chain, 8)) return RespErrInvalidParameter;
            uint id = Get32(_request, 0);
            if (!_resources.Remove(id)) return RespErrInvalidResourceId;
            if (_scanoutResource == id)
            {
                _scanoutResource = 0;
                _capabilities.VideoMode = "no scanout";
            }
            if (_cursorResource == id) _cursorResource = 0;
            return RespOkNoData;
        }

        private uint SetScanout(VirtqChain chain)
        {
            if (!ReadRequest(chain, 24)) return RespErrInvalidParameter;
            uint x = Get32(_request, 0);
            uint y = Get32(_request, 4);
            uint width = Get32(_request, 8);
            uint height = Get32(_request, 12);
            uint scanout = Get32(_request, 16);
            uint id = Get32(_request, 20);
            if (scanout != 0) return RespErrInvalidScanoutId;
            if (id == 0)
            {
                _scanoutResource = 0;
                _capabilities.VideoMode = "no scanout";
                return RespOkNoData;
            }
            if (!_resources.TryGetValue(id, out Resource? resource)) return RespErrInvalidResourceId;
            // The rectangle must lie inside the resource.
            if (width == 0 || height == 0 || (ulong)x + width > resource.Width || (ulong)y + height > resource.Height)
            {
                return RespErrInvalidParameter;
            }
            _scanoutResource = id;
            _scanoutX = x;
            _scanoutY = y;
            if (width != _scanoutWidth || height != _scanoutHeight)
            {
                _scanoutWidth = width;
                _scanoutHeight = height;
                _scanout = new uint[width * height];
                _display = new uint[width * height];
                _capabilities.Width = (int)width;
                _capabilities.Height = (int)height;
            }
            _capabilities.VideoMode = width + "x" + height;
            return RespOkNoData;
        }

        // Copies the flushed rectangle, where it overlaps the scanout, from the resource to the
        // display, then draws the cursor over it.
        private uint ResourceFlush(VirtqChain chain)
        {
            if (!ReadRequest(chain, 24)) return RespErrInvalidParameter;
            uint x = Get32(_request, 0);
            uint y = Get32(_request, 4);
            uint width = Get32(_request, 8);
            uint height = Get32(_request, 12);
            uint id = Get32(_request, 16);
            if (!_resources.TryGetValue(id, out Resource? resource)) return RespErrInvalidResourceId;
            if ((ulong)x + width > resource.Width || (ulong)y + height > resource.Height) return RespErrInvalidParameter;
            if (id != _scanoutResource) return RespOkNoData;

            uint left = Math.Max(x, _scanoutX);
            uint top = Math.Max(y, _scanoutY);
            uint right = Math.Min(x + width, _scanoutX + _scanoutWidth);
            uint bottom = Math.Min(y + height, _scanoutY + _scanoutHeight);
            for (uint row = top; row < bottom; row++)
            {
                int source = (int)((row * resource.Width + left) * 4);
                int target = (int)((row - _scanoutY) * _scanoutWidth + (left - _scanoutX));
                for (uint col = left; col < right; col++)
                {
                    _scanout[target++] = ToArgb(resource.Format, resource.Pixels, source);
                    source += 4;
                }
            }
            Compose();
            return RespOkNoData;
        }

        // Copies a rectangle from the backing pages into the resource: row h of the rectangle
        // comes from backing offset (offset + h * stride).
        private uint TransferToHost2D(VirtqChain chain)
        {
            if (!ReadRequest(chain, 32)) return RespErrInvalidParameter;
            uint x = Get32(_request, 0);
            uint y = Get32(_request, 4);
            uint width = Get32(_request, 8);
            uint height = Get32(_request, 12);
            ulong offset = Get64(_request, 16);
            uint id = Get32(_request, 24);
            if (!_resources.TryGetValue(id, out Resource? resource)) return RespErrInvalidResourceId;
            if (resource.Backing == null) return RespErrUnspec;
            if ((ulong)x + width > resource.Width || (ulong)y + height > resource.Height) return RespErrInvalidParameter;
            uint stride = resource.Width * 4;
            int rowBytes = (int)(width * 4);
            for (uint h = 0; h < height; h++)
            {
                ulong from = offset + (ulong)h * stride;
                Span<byte> to = resource.Pixels.AsSpan((int)((y + h) * stride + x * 4), rowBytes);
                if (!ReadBacking(resource.Backing, from, to)) return RespErrInvalidParameter;
            }
            return RespOkNoData;
        }

        private uint AttachBacking(VirtqChain chain)
        {
            if (!ReadRequest(chain, 8)) return RespErrInvalidParameter;
            uint id = Get32(_request, 0);
            uint entries = Get32(_request, 4);
            if (!_resources.TryGetValue(id, out Resource? resource)) return RespErrInvalidResourceId;
            if (entries == 0 || entries > MaxBackingEntries) return RespErrInvalidParameter;
            BackingEntry[] backing = new BackingEntry[entries];
            Span<byte> entry = stackalloc byte[16];
            for (uint i = 0; i < entries; i++)
            {
                if (!chain.Read(HeaderSize + 8 + i * 16, entry)) return RespErrInvalidParameter;
                backing[i] = new BackingEntry(Get64(entry, 0), Get32(entry, 8));
            }
            resource.Backing = backing;
            return RespOkNoData;
        }

        private uint DetachBacking(VirtqChain chain)
        {
            if (!ReadRequest(chain, 8)) return RespErrInvalidParameter;
            uint id = Get32(_request, 0);
            if (!_resources.TryGetValue(id, out Resource? resource)) return RespErrInvalidResourceId;
            resource.Backing = null;
            return RespOkNoData;
        }

        // UPDATE_CURSOR loads the image from a 64x64 resource (0 hides the cursor); both move it.
        private uint UpdateCursor(VirtqChain chain, bool update)
        {
            if (!ReadRequest(chain, 32)) return RespErrInvalidParameter;
            uint scanout = Get32(_request, 0);
            if (scanout != 0) return RespErrInvalidScanoutId;
            if (update)
            {
                uint id = Get32(_request, 16);
                if (id != 0)
                {
                    if (!_resources.TryGetValue(id, out Resource? resource)) return RespErrInvalidResourceId;
                    if (resource.Width != CursorSize || resource.Height != CursorSize) return RespErrInvalidParameter;
                    // The cursor is ARGB ("support for ARGB Hardware cursors", the spec's
                    // opening), so its fourth byte is alpha even in a format whose name calls
                    // that byte unused: Linux makes the cursor's buffer B8G8R8X8, as every dumb
                    // buffer (virtgpu_gem.c), and fills it as ARGB8888 (virtgpu_plane.c).
                    uint format = WithAlpha(resource.Format);
                    for (int i = 0; i < _cursor.Length; i++) _cursor[i] = ToArgb(format, resource.Pixels, i * 4);
                }
                _cursorResource = id;
                _cursorHotX = (int)Get32(_request, 20);
                _cursorHotY = (int)Get32(_request, 24);
            }
            _cursorX = (int)Get32(_request, 4);
            _cursorY = (int)Get32(_request, 8);
            Compose();
            return RespOkNoData;
        }

        // The display: the scanout with the cursor blended over it by its alpha.
        private void Compose()
        {
            Array.Copy(_scanout, _display, _scanout.Length);
            if (_cursorResource != 0)
            {
                int width = (int)_scanoutWidth;
                int height = (int)_scanoutHeight;
                int left = _cursorX - _cursorHotX;
                int top = _cursorY - _cursorHotY;
                for (int cy = 0; cy < CursorSize; cy++)
                {
                    int dy = top + cy;
                    if (dy < 0 || dy >= height) continue;
                    for (int cx = 0; cx < CursorSize; cx++)
                    {
                        int dx = left + cx;
                        if (dx < 0 || dx >= width) continue;
                        uint c = _cursor[cy * CursorSize + cx];
                        uint alpha = c >> 24;
                        if (alpha == 0) continue;
                        int at = dy * width + dx;
                        _display[at] = alpha == 255 ? c : Blend(_display[at], c, alpha);
                    }
                }
            }
            _hasNewFrame = true;
            _frameCount++;
            _capabilities.FrameCount = (int)_frameCount;
            _frameTracker.RecordFrame();
        }

        // The request body after the header, length bytes of it.
        private bool ReadRequest(VirtqChain chain, int length)
        {
            return chain.Read(HeaderSize, _request.AsSpan(0, length));
        }

        // Reads from the backing as one run made of its entries in order.
        private bool ReadBacking(BackingEntry[] backing, ulong offset, Span<byte> destination)
        {
            int done = 0;
            for (int i = 0; i < backing.Length && done < destination.Length; i++)
            {
                ulong length = backing[i].Length;
                if (offset >= length)
                {
                    offset -= length;
                    continue;
                }
                int piece = (int)Math.Min((ulong)(destination.Length - done), length - offset);
                if (!_dmaRead(backing[i].Address + offset, destination.Slice(done, piece))) return false;
                done += piece;
                offset = 0;
            }
            return done == destination.Length;
        }

        private static bool IsFormat(uint format)
        {
            return format == FormatB8G8R8A8 || format == FormatB8G8R8X8 || format == FormatA8R8G8B8 || format == FormatX8R8G8B8 ||
                   format == FormatR8G8B8A8 || format == FormatX8B8G8R8 || format == FormatA8B8G8R8 || format == FormatR8G8B8X8;
        }

        // The same byte order with the unused byte read as alpha, for the cursor.
        private static uint WithAlpha(uint format)
        {
            switch (format)
            {
                case FormatB8G8R8X8: return FormatB8G8R8A8;
                case FormatX8R8G8B8: return FormatA8R8G8B8;
                case FormatX8B8G8R8: return FormatA8B8G8R8;
                case FormatR8G8B8X8: return FormatR8G8B8A8;
                default: return format;
            }
        }

        // One pixel of a resource, bytes in memory order as the format names them, as 0xAARRGGBB.
        // Formats with an unused byte are opaque.
        private static uint ToArgb(uint format, byte[] p, int at)
        {
            byte b0 = p[at], b1 = p[at + 1], b2 = p[at + 2], b3 = p[at + 3];
            uint a, r, g, b;
            switch (format)
            {
                case FormatB8G8R8A8: b = b0; g = b1; r = b2; a = b3; break;
                case FormatB8G8R8X8: b = b0; g = b1; r = b2; a = 255; break;
                case FormatA8R8G8B8: a = b0; r = b1; g = b2; b = b3; break;
                case FormatX8R8G8B8: a = 255; r = b1; g = b2; b = b3; break;
                case FormatR8G8B8A8: r = b0; g = b1; b = b2; a = b3; break;
                case FormatX8B8G8R8: a = 255; b = b1; g = b2; r = b3; break;
                case FormatA8B8G8R8: a = b0; b = b1; g = b2; r = b3; break;
                default: r = b0; g = b1; b = b2; a = 255; break;   // R8G8B8X8
            }
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        // c over d with alpha out of 255, per channel; the result is opaque.
        private static uint Blend(uint d, uint c, uint alpha)
        {
            uint inv = 255 - alpha;
            uint r = (((c >> 16) & 0xFF) * alpha + ((d >> 16) & 0xFF) * inv) / 255;
            uint g = (((c >> 8) & 0xFF) * alpha + ((d >> 8) & 0xFF) * inv) / 255;
            uint b = ((c & 0xFF) * alpha + (d & 0xFF) * inv) / 255;
            return 0xFF00_0000u | (r << 16) | (g << 8) | b;
        }

        private static uint Get32(ReadOnlySpan<byte> b, int at)
        {
            return (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24));
        }

        private static ulong Get64(ReadOnlySpan<byte> b, int at)
        {
            return Get32(b, at) | ((ulong)Get32(b, at + 4) << 32);
        }

        private static void Put32(byte[] b, int at, uint value)
        {
            b[at] = (byte)value;
            b[at + 1] = (byte)(value >> 8);
            b[at + 2] = (byte)(value >> 16);
            b[at + 3] = (byte)(value >> 24);
        }

        // One scatter list entry: guest address and length.
        private readonly struct BackingEntry
        {
            public readonly ulong Address;
            public readonly uint Length;

            public BackingEntry(ulong address, uint length)
            {
                Address = address;
                Length = length;
            }
        }

        // A host resource: its format, size, pixels (bytes in the format's order) and backing.
        private sealed class Resource
        {
            public readonly uint Format;
            public readonly uint Width;
            public readonly uint Height;
            public readonly byte[] Pixels;
            public BackingEntry[]? Backing;

            public Resource(uint format, uint width, uint height)
            {
                Format = format;
                Width = width;
                Height = height;
                Pixels = new byte[width * height * 4];
            }
        }
    }
}
