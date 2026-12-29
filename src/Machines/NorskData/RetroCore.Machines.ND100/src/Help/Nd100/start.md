# First start

## What you need

A disk image with SINTRAN III. RetroCore holds no Norsk Data software. The machine needs no ROM files.

## Start SINTRAN III

These commands are for the console. `sintran.img` is your disk image, here a disk of the SMD type:

```
machine.create nd100
device.add FX 0
device.add SMD 0
device.attach BD0 sintran.img
device.boot BD0
```

`device.add` puts a card in the machine: `FX` is the floppy card and `SMD` the disk card. `device.boot` starts the machine
from the drive. SINTRAN writes its start messages on the console.

SINTRAN changes the disk image while it runs. Work on a copy.

## Do it with one line

Put the five lines in a text file, such as `sintran.cli`, and start the program with it:

```
retrocore-cli --script sintran.cli
```

## On the web page

1. Choose ND-100 under **Machines**.
2. Under **View**, **CLI**, type `device.add SMD 0`.
3. Under **Disks**, choose your disk image for the first drive.
4. In the CLI, type `machine.reset` and then `device.boot BD0`.

The page works on a copy of the image in memory. What SINTRAN writes is gone when the page is closed. A web page cannot open
network connections, so there are no terminals, synchronous lines or Ethernet to the outside there.

## Log in

Press Escape on the console. SINTRAN answers with `ENTER`. Type the user name, such as `SYSTEM`, and then the password. An
empty password is only Enter.

## See what is in the machine

`device.types` lists the cards there are, and `device.list` the cards that are in the machine.
