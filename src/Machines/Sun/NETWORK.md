# Network for the Sun machines

## Which way

| Wanted | Way | Needs |
|---|---|---|
| telnet, ftp, finger, ping between this computer and the Sun | [1. Direct](#1-direct-between-this-computer-and-the-sun-linux) | Linux, sudo once per start of the computer |
| the Sun out to the internet, a few ports in; no setup | [2. NAT](#2-nat) | nothing |
| the Sun on the real network, seen by the other computers | [3. Real network](#3-the-real-network) | a wired adapter, a pcap driver |

Ways 1 and 2 were used with SunOS 4.1.4; way 3 not yet. See [What was tried](#what-was-tried).

## 1. Direct, between this computer and the Sun (Linux)

This computer is 192.168.210.1, the Sun 192.168.210.2.

**On this computer**, once after each start of the computer:

```
src/docs/machines/sun/scripts/sun-network-linux.sh up          # add --out to let the Sun out to the internet
```

Or by hand:

```
sudo ip tuntap add dev rc0 mode tap user $USER
sudo ip addr add 192.168.210.1/24 dev rc0
sudo ip link set rc0 up
```

**Start RetroCore** with the card:

```
RetroCore --machine sun4m-lx --net=tap:rc0
```

In a running machine, type `net.link tap:rc0` in the Console of RetroCore instead.

**In the Sun**, as root:

```
ifconfig le0 192.168.210.2 netmask 255.255.255.0 up
```

**Then, on this computer:**

```
ping 192.168.210.2
telnet 192.168.210.2
ftp 192.168.210.2
finger root@192.168.210.2
curl http://192.168.210.2/
```

- `ftp` refuses root while root has no password ("530 Login incorrect"). Type `passwd` in the Sun first.
- SunOS 4.1.4 has no web server. Port 80 answers only when a program in the Sun listens there.
- From the Sun, `ftp 192.168.210.1` and `telnet 192.168.210.1` work when this computer runs such a server.

`sun-network-linux.sh status` shows the card, `down` takes it away again.

## 2. NAT

The Sun gets a small network of its own inside RetroCore and goes out through it.

| | |
|---|---|
| the Sun | 10.0.2.15 |
| gateway; also reaches 127.0.0.1 of this computer | 10.0.2.2 |
| name server | 10.0.2.3 |

**Start RetroCore**, here with this computer's port 2323 going to telnet in the Sun:

```
RetroCore --machine sun4m-lx --net=nat --net-forward=tcp:127.0.0.1:2323:23
```

Or choose `nat` for `net` and add the ports under Configure, Ports. Save the setup on the Setups page, and it is
used at every start. In a running machine: `net.nat`, then `net.forward add tcp:127.0.0.1:2323:23`.

**In the Sun**, as root:

```
ifconfig le0 10.0.2.15 netmask 255.255.255.0 up
route add default 10.0.2.2 1
```

**Then, on this computer:** `telnet 127.0.0.1 2323`

- Without an address, `tcp:2323:23`, the port is open to every computer that reaches this one. With 127.0.0.1
  only this computer can use it.
- `ftp` typed in the Sun gets no data through the NAT: it wants a connection back to itself. Use way 1 for ftp.
- `ping` from the Sun reaches 10.0.2.2 and 10.0.2.3, nothing outside.

ftp from this computer into the Sun needs a range of ports as well:

```
--net-forward=tcp:127.0.0.1:2121:21 --net-forward=tcp:127.0.0.1:1024-1279:1024
curl --ftp-skip-pasv-ip -u USER:PASSWORD -T FILE ftp://127.0.0.1:2121//tmp/FILE
```

## 3. The real network

The Sun is one more computer on the network cable. The adapter must be a wired one; Wi-Fi does not work.

On Linux the program needs the right to use the adapter, once after each new version of RetroCore:

```
sudo setcap cap_net_raw+ep RetroCore
```

In the Console of RetroCore:

```
net.devices                 lists the adapters with their addresses
net.pcap 1                  takes number 1
```

Or `net` = `pcap` and the adapter in `net-device`, under Configure, Ports.

In the Sun, with a free address of the real network and its router:

```
ifconfig le0 192.168.1.155 netmask 255.255.255.0 up
route add default 192.168.1.1 1
```

The other computers on the network reach the Sun now. **This computer itself does not**, not through the same
adapter: use way 1 for that.

## Keep the address after a restart

SunOS 4.1.4, for way 1. For the NAT write the 10.0.2 addresses instead. `lxsun` is the name of the Sun, as
`hostname` shows it. Type each line by itself: SunOS takes at most 256 characters in one line.

```
mv /etc/hostname.xx0 /etc/hostname.le0
mv /etc/hosts /etc/hosts.old
echo 127.0.0.1 localhost loghost > /etc/hosts
echo 192.168.210.2 lxsun >> /etc/hosts
echo 192.168.210.0 255.255.255.0 >> /etc/netmasks
echo 192.168.210.1 > /etc/defaultrouter
```

- `/etc/hostname.xx0` is there only when SunOS was installed without a network. Otherwise `hostname.le0` exists
  already; then leave out the first line.
- Leave out `/etc/defaultrouter` when the Sun need not go out.
- The address can also be given at the first start of a new installation, at the question NETWORK ADDRESS. The
  netmask is then 255.0.0.0 for a 10 address, and there is no default route: add the last two lines.

Other versions of SunOS: not tested.

## Names from the internet (DNS)

SunOS 4.1.4 as installed looks names up in `/etc/hosts` only. `/etc/resolv.conf` alone changes nothing. To make it
ask a name server, build the C library again with the resolver in it, as `/usr/lib/shlib.etc/README` describes. That
takes less than a minute. As root, with `/bin/csh`:

```
mkdir /home/shlib /home/shlib/tmp
cp /usr/lib/shlib.etc/* /home/shlib
cd /home/shlib/tmp
ar x ../libc_pic.a
rm __.SYMDEF gethostent.o
mv rpc_dtablesize. rpc_dtablesize.o
mv rpc_commondata. rpc_commondata.o
ar x /usr/lib/libresolv.a
rm __.SYMDEF strcasecmp.o
cd ..
make libc.so
echo nameserver 10.0.2.3 > /etc/resolv.conf
setenv LD_LIBRARY_PATH /home/shlib
```

10.0.2.3 is the name server of the NAT. For way 1 give one that the Sun can reach.

Programs started from this shell now find names on the internet. **They no longer find the names in `/etc/hosts`**,
not even `localhost`. So keep the new library for such a shell only. Putting it in `/usr/lib` for the whole system
is not tested.

`/usr/etc/nslookup NAME` stops with "Can't find server name for address". Start it as
`/usr/etc/nslookup - 127.0.0.1`, then type `server 10.0.2.3` and the name with a dot at the end.

## The machines

| Machine | `--machine` | In SunOS | Chip | Ethernet address | Tried with SunOS |
|---|---|---|---|---|---|
| Sun-2 (Multibus: Sun-2/120, Sun-2/170) | `sun2` | `ec0` | 3Com 3C400 | 08:00:20:de:ad:01 | not tested with SunOS; the boot PROM loads a program |
| Sun-2/50 | `sun2-50` | `ie0` | Intel 82586 | - | no card in RetroCore; does not start |
| Sun-3 | `sun3` | `le0` | AMD Am7990 | 08:00:20:01:02:03 | not tested with SunOS 4.1.4; the boot PROM loads a program |
| SPARCstation 1 | `sun4c-ss1` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation 1+ | `sun4c-ss1p` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation IPC | `sun4c-ipc` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation IPX | `sun4c-ipx` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation 2 | `sun4c` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | 4.1.4, way 1 |
| SPARCstation LX | `sun4m-lx` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | 4.1.4, ways 1 and 2 |
| SPARCclassic | `sun4m-classic` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation 4, 5 | `sun4m-ss4`, `sun4m-ss5` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation 10, 20 | `sun4m-ss10`, `sun4m-ss20` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |

The Ethernet address comes from the ID PROM of the machine; from the SPARCstation 1 on it lies in the battery
memory, which is kept with the setup. **New machines of one family all have the same address**, so two of them on
the same network disturb each other.

Which real Sun-2 and Sun-3 had which chip, from Sun's own manual pages (SunOS 3.0 and 4.0, section 4S):

| Page | Says |
|---|---|
| `ec(4S)` | 3Com on the Multibus of a Sun-2, at 0xE0000, interrupt level 3 |
| `ie(4S)` | Intel 82586 on the main board of the Sun-2/50 and 2/160, on a Multibus card in the Sun-2/120 and 2/170, and on the main board of a Sun-3 (the page of SunOS 3.0 names the Sun-3/75M) |
| `le(4S)` | AMD Am7990 on the Sun-3/50 and Sun-3/60 |

RetroCore puts the Am7990 in every Sun-3 model. Which card a Sun-2/120 or 2/170 was sold with: unknown; SunOS
knows both.

## Problems

| What is seen | Why, and what to do |
|---|---|
| `le0: RARP timed out.` at the start | no address is stored; see [Keep the address](#keep-the-address-after-a-restart) |
| `ping` from this computer: no answer | no address set in the Sun: `ifconfig le0` must show `UP` and an `inet` address in the same network |
| `another program already has it open` | one card serves one machine: make a second one with `--card rc1 --host 192.168.211.1/24` |
| `It must exist and belong to you` | the card is gone after a restart of the computer: run `sun-network-linux.sh up` |
| `ping` to an address outside: no answer | no default route: `netstat -rn` in the Sun must show `default`; on way 1 also `up --out` |
| `telnet` to a forwarded port closes at once | the NAT has not seen the Sun yet: `ping 10.0.2.2` in the Sun, or give its address in the forward: `tcp:127.0.0.1:2323:10.0.2.15:23` |
| `unknown host` | see [Names from the internet](#names-from-the-internet-dns) |
| `Babble error` | a fault in RetroCore before 28 December 2026; take a newer version |
| nothing at all | `net.status` in the Console shows the frames sent (`tx`) and received (`rx`) |

## The Sun-2

- The interface is `ec0`, not `le0`: write `ec0` in the commands above. Not tested with SunOS.
- With the board and no disk to start from, boot PROM 1.0F asks the network for ever. L1-A (F11+A) gives the `>`
  prompt. The PROM does not get to the tape by itself then; take the board out for that, with `ethernet` = `none`
  under Configure, Ports (`--ethernet=none`).
- PROM 1.0F starts with RARP and TFTP, revision R with Sun's older ND protocol. An ND server: not tested.

## Windows and macOS

Not tested with a Sun. The NAT needs nothing. The real network needs Npcap on Windows and ChmodBPF on macOS. Way 1 is
for Linux only; on Windows the Microsoft KM-TEST Loopback Adapter with `net.pcap` is meant to do the same.

## What was tried

SunOS 4.1.4, on Linux.

- **SPARCstation LX, direct:** ping both ways, telnet, finger, a small answer on port 80, ftp from this computer with
  2,000,000 bytes both ways in active and passive mode, ftp typed in the Sun with get and put, the address and the
  default route after a restart, the internet through `--out` by the same commands typed by hand.
- **SPARCstation LX, NAT:** telnet and ftp from this computer, names from the internet, the address after a restart.
- **SPARCstation 2, direct:** ping both ways, telnet, finger.
- **Sun-2/120 and Sun-3/60, boot PROM only:** with a test server on the link `udp`, PROM 1.0F of the Sun-2 (`ec0`) and
  3.0.1 of the Sun-3 (`le0`) get their address (RARP), load 60,000 bytes (TFTP) and start them. **Not tested with
  SunOS**: there was no installed disk.
- **The real network:** not with SunOS 4.1.4. A Sun-3/60 with SunOS 4.1.1 was used that way on Windows, see
  [the general guide](../../docs/Ethernet_Networking_Guide.md).
