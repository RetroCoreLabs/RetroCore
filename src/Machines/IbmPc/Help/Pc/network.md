# Network

<!--only: pcxt-->
The XT has an NE1000 network card in slot 6: address 320h, interrupt 3.
<!--end-->
<!--only: pcat286, pcat386, pcat486, pcat486-cs4031-->
The computer has an NE2000 network card in slot 2: address 300h, interrupt 2. Unix systems and Windows call that interrupt
9.
<!--end-->

## 1. Choose the network

"Configure", page "Ports", `net` = "Built-in router (nat)". Then page "Setups", "Save over". Or in the console, while the
machine runs:

```
net.nat
```

The PC gets a small network of its own inside RetroCore and goes out through it. The PC is 10.0.2.15, the router 10.0.2.2,
the name server 10.0.2.3. DHCP gives these addresses out.

The other ways, a network card made on Linux (`net.link tap:rc0`) and the real network (`net.pcap 1`), are the same as on
the Suns:
[Network of the Suns](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/Help/Sun/network.md). They are not
tested on this machine on Linux.

## 2. DOS

You need two free downloads: the drivers of the card,
`pktd11.zip` (type the address `http://crynwr.com/drivers/pktd11.zip` in a browser), and the programs [mTCP](https://www.brutman.com/mTCP/mTCP.html). Put on
one floppy:

<!--only: pcxt-->
- `NE1000.COM` from pktd11.zip,
<!--end-->
<!--only: pcat286, pcat386, pcat486, pcat486-cs4031-->
- `NE2000.COM` from pktd11.zip,
<!--end-->
- `DHCP.EXE`, `PING.EXE`, `FTP.EXE` and `TELNET.EXE` from mTCP,
- a text file `MTCP.CFG` with the line `PACKETINT 0x60`.

On Linux:

<!--only: pcxt-->
```
mkfs.fat -C net.img 720
mcopy -i net.img NE1000.COM dhcp.exe ping.exe ftp.exe telnet.exe MTCP.CFG ::
```

With the floppy in drive B, in DOS:

```
B:
SET MTCPCFG=B:\MTCP.CFG
NE1000 0x60 3 0x320
DHCP
PING 10.0.2.2
```
<!--end-->
<!--only: pcat286, pcat386, pcat486, pcat486-cs4031-->
```
mkfs.fat -C net.img 1440
mcopy -i net.img NE2000.COM dhcp.exe ping.exe ftp.exe telnet.exe MTCP.CFG ::
```

With the floppy in drive B, in DOS:

```
B:
SET MTCPCFG=B:\MTCP.CFG
NE2000 0x60 2 0x300
DHCP
PING 10.0.2.2
```
<!--end-->
<!--only: pcat486, pcat486-cs4031-->
Not tested by hand on this machine: the 80286 and the 80386 machine reach the network this way.
<!--end-->
<!--only: pcat286, pcat386, pcat486, pcat486-cs4031-->
## 3. Other systems

The pages of the systems say how: see [Operating systems](../../RetroCore.Machines.PCAT/src/Help/Pcat/install.md). The network
was seen working in MINIX, ELKS, Slackware, FreeBSD, NetWare and Windows 95.
<!--end-->
