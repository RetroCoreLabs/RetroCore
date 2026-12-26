# PC/AT networking: the NE2000 on the real network

The NE2000 (and the NE1000) reach the host the same way every network card in RetroCore does:
through the shared host network path (`EthernetManager` and the pcap backend). This page shows
how to put a PC/AT guest on a private network with the Windows PC that runs RetroCore, the
same setup the ND-100 Ethernet card uses.

## Why a loopback adapter

The pcap driver (Npcap on Windows) sends the guest's frames out of a host adapter and hands the
guest every frame it captures there. On a real network card, Npcap never passes the frames it
sends back up into Windows itself, so the guest can reach other machines on the LAN but never
the PC it runs on. On the **Microsoft KM-TEST Loopback Adapter** it does, so the guest and the
host can talk to each other.

## Set up the adapter (once)

1. Install Npcap.
2. Add the adapter: run `hdwwiz.exe`, choose to install hardware from a list, Network adapters,
   Microsoft, "Microsoft KM-TEST Loopback Adapter".
3. Rename it (for example `ND-Loopback`) and give it the static address 192.168.199.1, mask
   255.255.255.0, no gateway.

## Start the machine on it

Command line: `--net=pcap --net-device=KM-TEST`. The adapter is found by any part of its name
or description, so `KM-TEST` matches it.

In the machine's .ini file (a startup script of commands):

```
net.pcap KM-TEST
```

`net.status` shows the adapter and the frame counters, `net.devices` lists the adapters, and
`net.off` cuts the wire.

In the guest use an address on the same network, for example 192.168.199.41, mask
255.255.255.0, gateway 192.168.199.1.

## Short frames from the host

Windows sends its ARP replies on the loopback adapter as 42-byte frames, without the padding
a real network card adds to reach the 60-byte minimum. The DP8390 chip drops any frame under
64 bytes (60 plus the 4-byte check sum) unless the guest has set the AR bit ("accept runt
packets", Receive Configuration Register, DP8390 datasheet page 25), and the chip model does
the same. So the padding is added where a real wire would have added it: the shared
`EthernetManager` pads every received frame shorter than 60 bytes before any card sees it
(`net.status` counts them). Measured 2026-11-19: the host's 42-byte ARP reply was padded once,
and the guest then sent its pings to the host's address.

## What was measured (2026-11-19)

Test `PcAtNe2000LiveNetworkTests.PcDos330_Ne2000_PingsTheHost_AndAnswersTheHostsPing_OverTheLoopbackAdapter`
(Explicit; it fails with a plain message when the adapter is missing): PC-DOS 3.30 on the 386,
the Crynwr NE2000 packet driver, mTCP.

- **Host to guest: works.** Windows' ping of 192.168.199.41 got 3 replies of 3 (130 to 142 ms;
  the guest runs in the test thread between polls). The capture on the adapter shows each echo
  request followed by the guest's reply.
- **Guest to host: no reply.** The guest's ARP request was answered, and its three echo
  requests reached the adapter with the host's address, but Windows sent no reply. The
  loopback adapter's network is in the Public profile and no firewall rule lets Echo Request
  in, so Windows drops them. To get replies, allow "File and Printer Sharing (Echo Request -
  ICMPv4-In)" for that profile (or make the network Private and allow it there). The test
  stays red on this until then.
- **Guest to the internet** (ping 8.8.8.8) needs Windows to share its internet connection
  onto the loopback adapter (Internet Connection Sharing, or a NAT). On this PC it is off:
  no adapter forwards, no NAT is set up, and no connection is shared.

![PC-DOS: its own ping of the host times out (Windows' firewall), then nc waits while the host's pings get replies](../images/pc-dos-3.30/05-ne2000-live-ping.png)
