# Network

| Wanted | Way | Needs |
|---|---|---|
| telnet, ftp, finger, ping between this computer and the Sun | [1. Direct](#1-direct-between-this-computer-and-the-sun-linux) | Linux, sudo once per start of the computer |
| the Sun out to the internet, a few ports in, no setup | [2. NAT](#2-nat) | nothing |
| the Sun on the real network, seen by the other computers | [3. Real network](#3-the-real-network) | a wired adapter, a pcap driver |

<!--only: sun4m-lx-->
Ways 1 and 2 were tried on this machine with SunOS 4.1.4. Way 3 is not tested.
<!--end-->
<!--only: sun4c-->
Way 1 was tried on this machine with SunOS 4.1.4. Ways 2 and 3 are not tested.
<!--end-->
<!--only: sun3-->
Way 2 was tried on this machine with SunOS 4.1.1, and way 3 on Windows. Way 1 is not tested.
<!--end-->
<!--only: sun4m-ss5, sun4m-ss4, sun4m-ss10, sun4m-ss20, sun4m-classic, sun4c-ipx, sun4c-ss1, sun4c-ss1p, sun4c-ipc-->
The network is not tested on this machine. Ways 1 and 2 were tried on the SPARCstation LX with SunOS 4.1.4.
<!--end-->
<!--only: sun2-->
Not tested with SunOS on this machine. Only its boot ROM was tried: it gets its address and loads a program.

**The interface of the Sun-2 is `ec0`. Write `ec0` where the commands say `le0`.** The option `ethernet` = `none` takes
the board out. With the board and no disk to start from, the boot ROM asks the network for ever.
<!--end-->

## Choose the network once

"Configure", page "Ports", `net` chooses the way. Then page "Setups", button "Save over", keeps it for every start.

In the Console, `net.link`, `net.nat` and `net.pcap` change the running machine at once, and "Configure" shows the choice.
This keeps it, with the forwarded ports:

```
machine.setup.save
```

## 1. Direct, between this computer and the Sun (Linux)

This computer is 192.168.210.1, the Sun 192.168.210.2.

The network card `rc0` is gone after a restart of the computer. Make it again each time, with
[sun-network-linux.sh](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/docs/machines/sun/scripts/sun-network-linux.sh)
(`--out` lets the Sun out to the internet):

```
sun-network-linux.sh up --out
```

Or by hand:

```
sudo ip tuntap add dev rc0 mode tap user $USER
sudo ip addr add 192.168.210.1/24 dev rc0
sudo ip link set rc0 up
```

In the Console of RetroCore, while the machine runs:

```
net.link tap:rc0
```

Or in "Configure", page "Ports": `net` = "Network card made on Linux (tap)" with the card `rc0`.

In the Sun, as root:

```
ifconfig le0 192.168.210.2 netmask 255.255.255.0 up
```

Then, on this computer:

```
ping 192.168.210.2
telnet 192.168.210.2
ftp 192.168.210.2
```

`ftp` refuses root while root has no password ("530 Login incorrect"). Type `passwd` in the Sun first.

`ftp 192.168.210.1` typed in the Sun works too, when this computer runs an ftp server.

## 2. NAT

The Sun gets a small network of its own inside RetroCore and goes out through it. The Sun is 10.0.2.15, the gateway
10.0.2.2, the name server 10.0.2.3.

In the Console of RetroCore, while the machine runs. The second line is port forwarding: port 2323 of this computer goes
to telnet in the Sun.

```
net.nat
net.forward add tcp:127.0.0.1:2323:23
```

Or in "Configure", page "Ports": `net` = "Built-in router (nat)" and the ports in `net-forward`.

In the Sun, as root:

```
ifconfig le0 10.0.2.15 netmask 255.255.255.0 up
route add default 10.0.2.2 1
```

Then, on this computer:

```
telnet 127.0.0.1 2323
```

- 10.0.2.2 also reaches the ports of this computer's own 127.0.0.1.
- Without an address, `tcp:2323:23`, the port is open to every computer that reaches this one.
- `ping` from the Sun reaches 10.0.2.2 and 10.0.2.3, nothing outside.
- `ftp` typed in the Sun reaches servers outside, and with `ftp 10.0.2.2` the one on this computer.

ftp from this computer into the Sun needs a range of ports as well:

```
net.forward add tcp:127.0.0.1:2121:21
net.forward add tcp:127.0.0.1:1024-1279:1024
```

```
curl --ftp-skip-pasv-ip -u USER:PASSWORD -T FILE ftp://127.0.0.1:2121//tmp/FILE
```

## 3. The real network

The Sun is one more computer on the network cable. The adapter must be a wired one; Wi-Fi does not work.

On Linux the program needs the right to use the adapter, once after each new version of RetroCore:

```
sudo setcap cap_net_raw+ep RetroCore
```

In the Console of RetroCore. The first line lists the adapters, the second takes number 1:

```
net.devices
net.pcap 1
```

Or in "Configure", page "Ports": `net` = "Real network card (pcap)" and the adapter in `net-device`.

In the Sun, with a free address of the real network and its router:

```
ifconfig le0 192.168.1.155 netmask 255.255.255.0 up
route add default 192.168.1.1 1
```

The other computers on the network reach the Sun now. This computer does not, not through the same adapter: use way 1
for that.

New machines of one family all have the same Ethernet address. Two of them on the same network disturb each other.

## Two machines in RetroCore together

"Configure", page "Ports": `net` = "Wait for another emulator (listen)" on the first, "Connect to another emulator
(tcp)" with `127.0.0.1` on the second. Not tested with SunOS.

## Windows and macOS

Way 1 is for Linux only. The NAT needs nothing. The real network needs Npcap on Windows and ChmodBPF on macOS.

## If it does not work

| What is seen | What to do |
|---|---|
| no answer to `ping`, or `telnet` does not connect | type `net.status` in the Console. `backend=none` means that no network is chosen: "Configure", page "Ports", `net`, then page "Setups", "Save over" |
| the same, and `net.status` names a network | `ifconfig le0` in the Sun must show `UP` and an address in the same network |
| no answer from an address outside | `netstat -rn` in the Sun must show `default`; on way 1 the script must run with `--out` |
| `telnet` to a forwarded port closes at once | the NAT has not seen the Sun yet: `ping 10.0.2.2` in the Sun, or name it in the forward: `tcp:127.0.0.1:2323:10.0.2.15:23` |
| `telnet` connects and the window stays empty | the terminal program sends its window size before SunOS asks for it; RetroTerm up to 1.10.26.11 does. Take a newer version. Plain `telnet` works |
| after a login by `telnet`, `vi` and other programs draw outside the window | SunOS believes that the window has 65 lines when the terminal program says it is an `xterm`. Set it to VT100 with 80 x 24, or type the real size in the Sun: `stty rows 30`, then `stty columns 84` |
| Backspace prints `^H` | type `stty erase '^H'` in the Sun |
| `another program already has it open` | one card serves one machine: make a second one with `--card rc1 --host 192.168.211.1/24` |
| `The network card rc0 does not exist on this computer` | it is gone after a restart of the computer: `sun-network-linux.sh up --out`, then start the machine again. Until then it runs without a network |
| nothing at all | `net.status` in the Console shows the frames sent (`tx`) and received (`rx`) |
