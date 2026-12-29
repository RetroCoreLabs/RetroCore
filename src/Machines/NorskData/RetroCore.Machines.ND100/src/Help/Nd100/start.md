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

## Log in

Press Escape on the console. SINTRAN answers with `ENTER`. Type the user name, such as `SYSTEM`, and then the password. An
empty password is only Enter.

## See what is in the machine

`device.types` lists the cards there are, and `device.list` the cards that are in the machine.
