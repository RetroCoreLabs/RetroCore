# Network

## Ethernet

`device.add ETH 0` puts in the Ethernet card. This shows the network cards of this computer and asks which one to use:

```
device.add ETH 0 --net=select
```

`--net=select:192.168.1` asks too, and starts on the card of that network.

In a file with commands nobody can answer, so name the network there:

```
device.add ETH 0 --net=nat
```

`nat` is a small network of its own inside RetroCore, with a way out through this computer. `--net=pcap:192.168.1.10` takes
the network card of this computer that has that address.

`net.status` shows what the card is connected to.

## HDLC

A synchronous line to another machine goes over TCP. One side listens and the other connects:

```
device.add HDLC 1 --listen=1360
device.add HDLC 1 --connect=127.0.0.1:1360
```

The first line is for the one machine, the second for the other.
