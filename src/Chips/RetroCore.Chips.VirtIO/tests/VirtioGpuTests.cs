//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using NUnit.Framework;

namespace RetroCore.Chips.VirtIO.Tests;

/// <summary>
/// The virtio-gpu device in 2D mode behind the virtio-mmio transport, driven with the command
/// sequence the spec gives for "create a framebuffer and configure scanout" and "update a
/// framebuffer and scanout", plus fencing, errors and the cursor.
/// </summary>
/// <remarks>
/// Rules from Virtual I/O Device (VIRTIO): split virtqueues, the virtio-mmio registers, and the
/// GPU Device chapter.
/// </remarks>
[TestFixture]
public class VirtioGpuTests
{
    private const uint Base = 0x1000_5000;
    private const ulong RamBase = 0x8000_0000;
    private const int RamSize = 0x80000;

    private const uint QueueSize = 8;
    private static readonly ulong[] Desc = { RamBase + 0x1000, RamBase + 0x4000 };
    private static readonly ulong[] Avail = { RamBase + 0x2000, RamBase + 0x5000 };
    private static readonly ulong[] Used = { RamBase + 0x3000, RamBase + 0x6000 };
    private const ulong Request = RamBase + 0x8000;
    private const ulong Response = RamBase + 0x9000;
    private const ulong Entries = RamBase + 0xA000;
    private const ulong FrameA = RamBase + 0x10000;
    private const ulong FrameB = RamBase + 0x30000;

    private const uint DriverFeatures = 0x020, DriverFeaturesSel = 0x024;
    private const uint QueueSel = 0x030, QueueNum = 0x038, QueueReady = 0x044, QueueNotify = 0x050;
    private const uint Status = 0x070;
    private const uint QueueDescLow = 0x080, QueueDriverLow = 0x090, QueueDeviceLow = 0x0A0;

    private const ushort Next = 1, Write = 2;

    private byte[] _ram = null!;
    private VirtioGpu _gpu = null!;
    private VirtioMmio _mmio = null!;

    [SetUp]
    public void SetUp()
    {
        _ram = new byte[RamSize];
        _gpu = new VirtioGpu(640, 480, DmaRead);
        _mmio = new VirtioMmio(Base, _gpu, DmaRead, DmaWrite);
        Start();
    }

    [Test]
    public void Identity_IsAGpu_WithOneScanoutAndNoCapsets()
    {
        Assert.That(Reg(0x008), Is.EqualTo(16u), "device ID 16");
        Assert.That(Reg(0x100 + 8), Is.EqualTo(1u), "num_scanouts");
        Assert.That(Reg(0x100 + 12), Is.EqualTo(0u), "num_capsets");
        Assert.That(Reg(0x100), Is.EqualTo(0u), "events_read");
    }

    [Test]
    public void GetDisplayInfo_ReportsScanout0_AtItsPreferredSize()
    {
        uint type = Command(VirtioGpu.CmdGetDisplayInfo, Array.Empty<uint>(), 408);
        Assert.That(type, Is.EqualTo(VirtioGpu.RespOkDisplayInfo));
        Assert.That(Ram32(Response + 24), Is.EqualTo(0u), "x");
        Assert.That(Ram32(Response + 28), Is.EqualTo(0u), "y");
        Assert.That(Ram32(Response + 32), Is.EqualTo(640u), "width");
        Assert.That(Ram32(Response + 36), Is.EqualTo(480u), "height");
        Assert.That(Ram32(Response + 40), Is.EqualTo(1u), "enabled");
        Assert.That(Ram32(Response + 48 + 16), Is.EqualTo(0u), "scanout 1 not enabled");
    }

    [Test]
    public void Framebuffer_CreateAttachScanoutTransferFlush_ShowsThePixels()
    {
        // A 4x2 B8G8R8X8 framebuffer split over two backing entries.
        Create(1, VirtioGpu.FormatB8G8R8X8, 4, 2);
        Attach(1, (FrameA, 16), (FrameB, 16));
        Pixel(FrameA, 0, 0x10, 0x20, 0x30, 0x00);   // row 0, x 0: blue 10, green 20, red 30
        Pixel(FrameA + 12, 0, 0xFF, 0x00, 0x00, 0x00);
        Pixel(FrameB + 4, 0, 0x00, 0xFF, 0x00, 0x00);   // row 1, x 1
        Assert.That(Command(VirtioGpu.CmdSetScanout, new uint[] { 0, 0, 4, 2, 0, 1 }), Is.EqualTo(VirtioGpu.RespOkNoData));
        Assert.That(_gpu.Capabilities.Width, Is.EqualTo(4));
        Assert.That(_gpu.Capabilities.Height, Is.EqualTo(2));

        Assert.That(Transfer(1, 0, 0, 4, 2, 0), Is.EqualTo(VirtioGpu.RespOkNoData));
        Assert.That(_gpu.HasNewFrame, Is.False, "a transfer alone shows nothing");
        Assert.That(Flush(1, 0, 0, 4, 2), Is.EqualTo(VirtioGpu.RespOkNoData));

        uint[] display = _gpu.GetDisplayBuffer()!;
        Assert.That(_gpu.HasNewFrame, Is.True);
        Assert.That(display[0], Is.EqualTo(0xFF30_2010u), "0xAARRGGBB, X read as opaque");
        Assert.That(display[3], Is.EqualTo(0xFF00_00FFu));
        Assert.That(display[4 + 1], Is.EqualTo(0xFF00_FF00u));
        Assert.That(display[4 + 2], Is.EqualTo(0xFF00_0000u));
    }

    [Test]
    public void Transfer_OfASubRectangle_ReadsFromItsOffset_AndARowStrideOn()
    {
        Create(1, VirtioGpu.FormatX8R8G8B8, 4, 4);
        Attach(1, (FrameA, 64));
        Command(VirtioGpu.CmdSetScanout, new uint[] { 0, 0, 4, 4, 0, 1 });
        // The 2x2 square at (1,1): first pixel at byte 1*16 + 1*4 = 20 of the backing.
        Pixel(FrameA + 20, 0, 0xFF, 0x11, 0x22, 0x33);
        Pixel(FrameA + 24, 0, 0xFF, 0x44, 0x55, 0x66);
        Pixel(FrameA + 36, 0, 0xFF, 0x77, 0x88, 0x99);
        Pixel(FrameA + 40, 0, 0xFF, 0xAA, 0xBB, 0xCC);
        Pixel(FrameA, 0, 0xFF, 0xEE, 0xEE, 0xEE);   // outside the square: not copied

        Assert.That(Transfer(1, 1, 1, 2, 2, 20), Is.EqualTo(VirtioGpu.RespOkNoData));
        Flush(1, 0, 0, 4, 4);

        uint[] display = _gpu.GetDisplayBuffer()!;
        Assert.That(display[0], Is.EqualTo(0xFF00_0000u), "not transferred");
        Assert.That(display[5], Is.EqualTo(0xFF11_2233u));
        Assert.That(display[6], Is.EqualTo(0xFF44_5566u));
        Assert.That(display[9], Is.EqualTo(0xFF77_8899u));
        Assert.That(display[10], Is.EqualTo(0xFFAA_BBCCu));
    }

    [Test]
    public void Flush_OfAnotherResource_LeavesTheDisplay()
    {
        Create(1, VirtioGpu.FormatB8G8R8X8, 2, 2);
        Create(2, VirtioGpu.FormatB8G8R8X8, 2, 2);
        Command(VirtioGpu.CmdSetScanout, new uint[] { 0, 0, 2, 2, 0, 1 });
        Assert.That(Flush(2, 0, 0, 2, 2), Is.EqualTo(VirtioGpu.RespOkNoData));
        Assert.That(_gpu.HasNewFrame, Is.False);
    }

    [Test]
    public void Errors_AreTheSpecsResponses()
    {
        Assert.That(Command(VirtioGpu.CmdResourceCreate2D, new uint[] { 0, VirtioGpu.FormatB8G8R8X8, 4, 4 }),
                    Is.EqualTo(VirtioGpu.RespErrInvalidResourceId), "resource id 0");
        Assert.That(Command(VirtioGpu.CmdResourceCreate2D, new uint[] { 5, 99, 4, 4 }),
                    Is.EqualTo(VirtioGpu.RespErrInvalidParameter), "unknown format");
        Assert.That(Command(VirtioGpu.CmdResourceCreate2D, new uint[] { 5, VirtioGpu.FormatB8G8R8X8, 16384, 16384 }),
                    Is.EqualTo(VirtioGpu.RespErrOutOfMemory));
        Create(5, VirtioGpu.FormatB8G8R8X8, 4, 4);
        Assert.That(Command(VirtioGpu.CmdResourceCreate2D, new uint[] { 5, VirtioGpu.FormatB8G8R8X8, 4, 4 }),
                    Is.EqualTo(VirtioGpu.RespErrInvalidResourceId), "id in use");
        Assert.That(Command(VirtioGpu.CmdSetScanout, new uint[] { 0, 0, 4, 4, 1, 5 }),
                    Is.EqualTo(VirtioGpu.RespErrInvalidScanoutId), "scanout 1");
        Assert.That(Command(VirtioGpu.CmdSetScanout, new uint[] { 0, 0, 8, 4, 0, 5 }),
                    Is.EqualTo(VirtioGpu.RespErrInvalidParameter), "rectangle past the resource");
        Assert.That(Command(VirtioGpu.CmdSetScanout, new uint[] { 0, 0, 4, 4, 0, 6 }),
                    Is.EqualTo(VirtioGpu.RespErrInvalidResourceId));
        Assert.That(Transfer(5, 0, 0, 4, 4, 0), Is.EqualTo(VirtioGpu.RespErrUnspec), "no backing");
        Assert.That(Command(0x0150, Array.Empty<uint>()), Is.EqualTo(VirtioGpu.RespErrUnspec), "unknown command");
    }

    [Test]
    public void FencedRequest_GetsTheFenceFlagAndId_Back()
    {
        WriteHeader(Request, VirtioGpu.CmdResourceCreate2D, VirtioGpu.FlagFence, 0x1122_3344_5566_7788);
        Put32(Request + 24, 7);
        Put32(Request + 28, VirtioGpu.FormatB8G8R8X8);
        Put32(Request + 32, 2);
        Put32(Request + 36, 2);
        Submit(0, 40, 24);
        Assert.That(Ram32(Response), Is.EqualTo(VirtioGpu.RespOkNoData));
        Assert.That(Ram32(Response + 4), Is.EqualTo(VirtioGpu.FlagFence));
        Assert.That(BinaryPrimitives.ReadUInt64LittleEndian(_ram.AsSpan((int)(Response + 8 - RamBase))), Is.EqualTo(0x1122_3344_5566_7788ul));
    }

    [Test]
    public void Unref_OfTheScanoutResource_TurnsTheScanoutOff()
    {
        Create(1, VirtioGpu.FormatB8G8R8X8, 2, 2);
        Command(VirtioGpu.CmdSetScanout, new uint[] { 0, 0, 2, 2, 0, 1 });
        Assert.That(_gpu.ScanoutResource, Is.EqualTo(1u));
        Assert.That(Command(VirtioGpu.CmdResourceUnref, new uint[] { 1, 0 }), Is.EqualTo(VirtioGpu.RespOkNoData));
        Assert.That(_gpu.ScanoutResource, Is.EqualTo(0u));
        Assert.That(_gpu.ResourceCount, Is.EqualTo(0));
    }

    [Test]
    public void Cursor_IsDrawnOverTheDisplay_AtPositionMinusHotSpot()
    {
        Create(1, VirtioGpu.FormatB8G8R8X8, 8, 8);
        Command(VirtioGpu.CmdSetScanout, new uint[] { 0, 0, 8, 8, 0, 1 });
        Flush(1, 0, 0, 8, 8);   // an all-black screen under the cursor
        Create(2, VirtioGpu.FormatB8G8R8A8, 64, 64);
        Attach(2, (FrameA, 64 * 64 * 4));
        Pixel(FrameA, 0, 0x00, 0x00, 0xFF, 0xFF);   // cursor pixel (0,0): opaque red
        Transfer(2, 0, 0, 64, 64, 0);

        // UPDATE_CURSOR on cursorq: scanout 0, at (3,4), resource 2, hot spot (0,0).
        WriteHeader(Request, VirtioGpu.CmdUpdateCursor, 0, 0);
        Put32(Request + 24, 0);
        Put32(Request + 28, 3);
        Put32(Request + 32, 4);
        Put32(Request + 36, 0);
        Put32(Request + 40, 2);
        Put32(Request + 44, 0);
        Put32(Request + 48, 0);
        Put32(Request + 52, 0);
        Submit(1, 56, 24);
        Assert.That(Ram32(Response), Is.EqualTo(VirtioGpu.RespOkNoData));

        uint[] display = _gpu.GetDisplayBuffer()!;
        Assert.That(display[4 * 8 + 3], Is.EqualTo(0xFFFF_0000u), "cursor pixel");
        Assert.That(display[4 * 8 + 4], Is.EqualTo(0xFF00_0000u), "transparent cursor pixels leave the screen");
        Assert.That(_gpu.CursorPosition, Is.EqualTo((3, 4)));
    }

    // The spec: "In 2D mode the virtio-gpu device provides support for ARGB Hardware cursors".
    // Linux makes every dumb buffer, the cursor's too, as B8G8R8X8 (virtgpu_gem.c,
    // virtio_gpu_mode_dumb_create) while its cursor plane takes ARGB8888 (virtgpu_plane.c,
    // virtio_gpu_cursor_formats), so the cursor's fourth byte is its alpha whatever the
    // resource's format says. Read as opaque, the clear part of the cursor would hide the
    // screen as a black 64x64 square, as the Xfce desktop showed.
    [Test]
    public void Cursor_FromAnXFormatResource_UsesTheFourthByteAsAlpha()
    {
        Create(1, VirtioGpu.FormatB8G8R8X8, 8, 8);
        Attach(1, (FrameB, 8 * 8 * 4));
        for (int i = 0; i < 64; i++) Pixel(FrameB + (ulong)(i * 4), 0, 0xFF, 0x00, 0x00, 0x00);   // all blue
        Transfer(1, 0, 0, 8, 8, 0);
        Command(VirtioGpu.CmdSetScanout, new uint[] { 0, 0, 8, 8, 0, 1 });
        Flush(1, 0, 0, 8, 8);
        Create(2, VirtioGpu.FormatB8G8R8X8, 64, 64);
        Attach(2, (FrameA, 64 * 64 * 4));
        Pixel(FrameA, 0, 0x00, 0x00, 0xFF, 0xFF);   // cursor pixel (0,0): opaque red; the rest alpha 0
        Transfer(2, 0, 0, 64, 64, 0);

        // UPDATE_CURSOR on cursorq: scanout 0, at (3,4), resource 2, hot spot (0,0).
        WriteHeader(Request, VirtioGpu.CmdUpdateCursor, 0, 0);
        Put32(Request + 24, 0);
        Put32(Request + 28, 3);
        Put32(Request + 32, 4);
        Put32(Request + 36, 0);
        Put32(Request + 40, 2);
        Put32(Request + 44, 0);
        Put32(Request + 48, 0);
        Put32(Request + 52, 0);
        Submit(1, 56, 24);
        Assert.That(Ram32(Response), Is.EqualTo(VirtioGpu.RespOkNoData));

        uint[] display = _gpu.GetDisplayBuffer()!;
        Assert.That(display[4 * 8 + 3], Is.EqualTo(0xFFFF_0000u), "cursor pixel");
        Assert.That(display[4 * 8 + 4], Is.EqualTo(0xFF00_00FFu), "a cursor pixel with alpha 0 leaves the screen");
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private void Create(uint id, uint format, uint width, uint height)
    {
        Assert.That(Command(VirtioGpu.CmdResourceCreate2D, new uint[] { id, format, width, height }), Is.EqualTo(VirtioGpu.RespOkNoData));
    }

    private void Attach(uint id, params (ulong Address, uint Length)[] entries)
    {
        WriteHeader(Request, VirtioGpu.CmdResourceAttachBacking, 0, 0);
        Put32(Request + 24, id);
        Put32(Request + 28, (uint)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(_ram.AsSpan((int)(Entries - RamBase) + 16 * i), entries[i].Address);
            Put32(Entries + 16ul * (ulong)i + 8, entries[i].Length);
            Put32(Entries + 16ul * (ulong)i + 12, 0);
        }
        // The request header and body, then the entries in a second readable descriptor.
        Descriptor(0, 0, Request, 32, Next, 1);
        Descriptor(0, 1, Entries, (uint)(16 * entries.Length), Next, 2);
        Descriptor(0, 2, Response, 24, Write, 0);
        Post(0, 0);
        Assert.That(Ram32(Response), Is.EqualTo(VirtioGpu.RespOkNoData), "attach");
    }

    private uint Transfer(uint id, uint x, uint y, uint width, uint height, ulong offset)
    {
        WriteHeader(Request, VirtioGpu.CmdTransferToHost2D, 0, 0);
        Put32(Request + 24, x);
        Put32(Request + 28, y);
        Put32(Request + 32, width);
        Put32(Request + 36, height);
        BinaryPrimitives.WriteUInt64LittleEndian(_ram.AsSpan((int)(Request + 40 - RamBase)), offset);
        Put32(Request + 48, id);
        Put32(Request + 52, 0);
        Submit(0, 56, 24);
        return Ram32(Response);
    }

    private uint Flush(uint id, uint x, uint y, uint width, uint height)
    {
        return Command(VirtioGpu.CmdResourceFlush, new uint[] { x, y, width, height, id, 0 });
    }

    // A command whose body is the given 32-bit words; returns the response type.
    private uint Command(uint type, uint[] body, uint responseLength = 24)
    {
        WriteHeader(Request, type, 0, 0);
        for (int i = 0; i < body.Length; i++) Put32(Request + 24 + 4ul * (ulong)i, body[i]);
        Submit(0, (uint)(24 + 4 * body.Length), responseLength);
        return Ram32(Response);
    }

    private void Submit(int queue, uint requestLength, uint responseLength)
    {
        Array.Clear(_ram, (int)(Response - RamBase), 512);
        Descriptor(queue, 0, Request, requestLength, Next, 1);
        Descriptor(queue, 1, Response, responseLength, Write, 0);
        Post(queue, 0);
    }

    private void WriteHeader(ulong at, uint type, uint flags, ulong fence)
    {
        Array.Clear(_ram, (int)(at - RamBase), 24);
        Put32(at, type);
        Put32(at + 4, flags);
        BinaryPrimitives.WriteUInt64LittleEndian(_ram.AsSpan((int)(at + 8 - RamBase)), fence);
    }

    private void Pixel(ulong at, int unused, byte b0, byte b1, byte b2, byte b3)
    {
        int i = (int)(at - RamBase);
        _ram[i] = b0;
        _ram[i + 1] = b1;
        _ram[i + 2] = b2;
        _ram[i + 3] = b3;
    }

    private void Start()
    {
        SetReg(Status, 1);
        SetReg(Status, 1 | 2);
        SetReg(DriverFeaturesSel, 0);
        SetReg(DriverFeatures, 0);
        SetReg(DriverFeaturesSel, 1);
        SetReg(DriverFeatures, 1);
        SetReg(Status, 1 | 2 | 8);
        for (uint q = 0; q < 2; q++)
        {
            SetReg(QueueSel, q);
            SetReg(QueueNum, QueueSize);
            SetReg(QueueDescLow, (uint)Desc[q]);
            SetReg(QueueDescLow + 4, 0);
            SetReg(QueueDriverLow, (uint)Avail[q]);
            SetReg(QueueDriverLow + 4, 0);
            SetReg(QueueDeviceLow, (uint)Used[q]);
            SetReg(QueueDeviceLow + 4, 0);
            SetReg(QueueReady, 1);
        }
        SetReg(Status, 1 | 2 | 8 | 4);
    }

    private void Post(int queue, uint head)
    {
        ushort idx = Ram16(Avail[queue] + 2);
        Ram16Set(Avail[queue] + 4 + 2ul * (idx % QueueSize), (ushort)head);
        Ram16Set(Avail[queue] + 2, (ushort)(idx + 1));
        SetReg(QueueNotify, (uint)queue);
    }

    private void Descriptor(int queue, uint index, ulong address, uint length, ushort flags, ushort next)
    {
        Span<byte> d = _ram.AsSpan((int)(Desc[queue] - RamBase + 16 * index), 16);
        BinaryPrimitives.WriteUInt64LittleEndian(d, address);
        BinaryPrimitives.WriteUInt32LittleEndian(d.Slice(8), length);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(12), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(14), next);
    }

    private void Put32(ulong at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(_ram.AsSpan((int)(at - RamBase)), value);

    private ushort Ram16(ulong at) => BinaryPrimitives.ReadUInt16LittleEndian(_ram.AsSpan((int)(at - RamBase)));

    private void Ram16Set(ulong at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(_ram.AsSpan((int)(at - RamBase)), value);

    private uint Ram32(ulong at) => BinaryPrimitives.ReadUInt32LittleEndian(_ram.AsSpan((int)(at - RamBase)));

    private uint Reg(uint offset)
    {
        uint value = 0;
        for (uint i = 0; i < 4; i++) value |= (uint)_mmio.ReadByte(Base + offset + i) << (int)(8 * i);
        return value;
    }

    private void SetReg(uint offset, uint value)
    {
        for (uint i = 0; i < 4; i++) _mmio.WriteByte(Base + offset + i, (byte)(value >> (int)(8 * i)));
    }

    private bool DmaRead(ulong address, Span<byte> destination)
    {
        if (address < RamBase || address - RamBase + (ulong)destination.Length > RamSize) return false;
        _ram.AsSpan((int)(address - RamBase), destination.Length).CopyTo(destination);
        return true;
    }

    private bool DmaWrite(ulong address, ReadOnlySpan<byte> source)
    {
        if (address < RamBase || address - RamBase + (ulong)source.Length > RamSize) return false;
        source.CopyTo(_ram.AsSpan((int)(address - RamBase)));
        return true;
    }
}
