## Keep the address after a restart

For SunOS 4.1.4 and way 1. For the NAT write the 10.0.2 addresses. `lxsun` is the name of the Sun, as `hostname` shows
it. Type each line by itself: SunOS takes at most 256 characters in one line.

```
mv /etc/hostname.xx0 /etc/hostname.le0
mv /etc/hosts /etc/hosts.old
echo 127.0.0.1 localhost loghost > /etc/hosts
echo 192.168.210.2 lxsun >> /etc/hosts
echo 192.168.210.0 255.255.255.0 >> /etc/netmasks
echo 192.168.210.1 > /etc/defaultrouter
```

- `/etc/hostname.xx0` is there only when SunOS was installed without a network. Otherwise leave out the first line.
- Leave out `/etc/defaultrouter` when the Sun need not go out.
- With an address given during the installation, only the last two lines are needed.

## Names from the internet (DNS)

SunOS 4.1.4 looks names up in `/etc/hosts` only, and `/etc/resolv.conf` alone changes nothing. To make it ask a name
server, build the C library again with the resolver in it. That takes less than a minute. As root, with `/bin/csh`:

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

Programs started from this shell now find names on the internet. They no longer find the names in `/etc/hosts`, not even
`localhost`, so use the new library in such a shell only. Putting it in `/usr/lib` for the whole system is not tested.

`/usr/etc/nslookup NAME` stops with "Can't find server name for address". Start it as `/usr/etc/nslookup - 127.0.0.1`,
then type `server 10.0.2.3` and the name with a dot at the end.
