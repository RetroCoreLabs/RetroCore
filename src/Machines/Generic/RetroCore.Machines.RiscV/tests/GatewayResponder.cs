//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RFC 826 (ARP), RFC 791 (IPv4 header and checksum), RFC 792 (ICMP echo).
//

using System;
using System.Collections.Generic;
using RetroIO.Network.Ethernet;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The wire for a network test: a gateway at 10.0.2.2 that answers ARP requests for its
/// address and ICMP echo requests sent to it, as QEMU's user network does.
/// </summary>
/// <remarks>
/// Test equipment, not part of the emulator. Replies wait until <see cref="Poll"/>, as a real
/// backend's received frames do, and leave with TTL 255, the value QEMU's gateway uses.
/// </remarks>
internal sealed class GatewayResponder : IEthernetBackend
{
    private readonly Queue<byte[]> _replies = new Queue<byte[]>();
    private bool _running;

    /// <summary>
    /// The gateway's IPv4 address, 10.0.2.2.
    /// </summary>
    public static readonly byte[] GatewayIp = { 10, 0, 2, 2 };

    /// <summary>
    /// The gateway's MAC address, 52:55:0a:00:02:02, as QEMU's user network gives it.
    /// </summary>
    public static readonly byte[] GatewayMac = { 0x52, 0x55, 0x0A, 0x00, 0x02, 0x02 };

    /// <inheritdoc/>
    public event EthernetFrameHandler? OnFrameReceived;

    /// <inheritdoc/>
    public bool IsRunning => _running;

    /// <summary>
    /// ARP requests answered.
    /// </summary>
    public int ArpReplies { get; private set; }

    /// <summary>
    /// Echo requests answered.
    /// </summary>
    public int EchoReplies { get; private set; }

    /// <inheritdoc/>
    public void Start()
    {
        _running = true;
    }

    /// <inheritdoc/>
    public void Stop()
    {
        _running = false;
    }

    /// <inheritdoc/>
    public void Poll()
    {
        while (_replies.Count > 0)
        {
            byte[] frame = _replies.Dequeue();
            OnFrameReceived?.Invoke(frame, 0, frame.Length);
        }
    }

    /// <inheritdoc/>
    public void Send(byte[] frame, int offset, int length)
    {
        ReadOnlySpan<byte> f = frame.AsSpan(offset, length);
        if (f.Length < 14) return;
        int type = (f[12] << 8) | f[13];
        if (type == 0x0806) Arp(f);
        else if (type == 0x0800) Ip(f);
    }

    // ARP request for 10.0.2.2: answer with the gateway's MAC.
    private void Arp(ReadOnlySpan<byte> f)
    {
        if (f.Length < 42 || f[20] != 0 || f[21] != 1) return;   // operation 1, request
        if (!f.Slice(38, 4).SequenceEqual(GatewayIp)) return;     // target protocol address
        byte[] r = new byte[42];
        f.Slice(6, 6).CopyTo(r);                                  // to the asker
        GatewayMac.CopyTo(r, 6);
        r[12] = 0x08; r[13] = 0x06;
        f.Slice(14, 6).CopyTo(r.AsSpan(14));                      // hardware and protocol types, sizes
        r[20] = 0; r[21] = 2;                                     // reply
        GatewayMac.CopyTo(r, 22);                                 // sender: the gateway
        GatewayIp.CopyTo(r, 28);
        f.Slice(22, 10).CopyTo(r.AsSpan(32));                     // target: the asker's MAC and IP
        _replies.Enqueue(r);
        ArpReplies++;
    }

    // ICMP echo request to 10.0.2.2: the same packet back as an echo reply.
    private void Ip(ReadOnlySpan<byte> f)
    {
        int ihl = (f[14] & 0x0F) * 4;
        if (f.Length < 14 + ihl + 8 || f[23] != 1) return;       // protocol 1, ICMP
        if (!f.Slice(30, 4).SequenceEqual(GatewayIp)) return;     // destination
        int total = (f[16] << 8) | f[17];
        if (14 + total > f.Length) return;
        int icmp = 14 + ihl;
        if (f[icmp] != 8) return;                                 // type 8, echo request

        byte[] r = f.Slice(0, 14 + total).ToArray();
        f.Slice(6, 6).CopyTo(r);                                  // Ethernet: back to the sender
        GatewayMac.CopyTo(r, 6);
        f.Slice(26, 4).CopyTo(r.AsSpan(30));                      // IP: swap the addresses
        GatewayIp.CopyTo(r, 26);
        r[22] = 255;                                              // TTL
        r[24] = 0; r[25] = 0;
        ushort ipSum = Checksum(r.AsSpan(14, ihl));
        r[24] = (byte)(ipSum >> 8); r[25] = (byte)ipSum;
        r[icmp] = 0;                                              // type 0, echo reply
        r[icmp + 2] = 0; r[icmp + 3] = 0;
        ushort icmpSum = Checksum(r.AsSpan(icmp, total - ihl));
        r[icmp + 2] = (byte)(icmpSum >> 8); r[icmp + 3] = (byte)icmpSum;
        _replies.Enqueue(r);
        EchoReplies++;
    }

    // The Internet checksum: the ones' complement of the ones' complement sum of 16-bit words.
    private static ushort Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (int i = 0; i + 1 < data.Length; i += 2)
        {
            sum += (uint)((data[i] << 8) | data[i + 1]);
        }
        if ((data.Length & 1) != 0)
        {
            sum += (uint)(data[data.Length - 1] << 8);
        }
        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFF) + (sum >> 16);
        }
        return (ushort)~sum;
    }
}
