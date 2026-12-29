# Install SunOS 4.1.4

Needed first: `diag-switch?` off ([First start](start.md)), a new disk on target 3 and the CD on target 6
([Disks and the CD](media.md)).

Tried on the SPARCstation LX. The full installation took about two and a half hours on a busy
computer.
<!--only: sun4c-->
Tried on the SPARCstation 2 too.
<!--end-->
<!--only: sun4m-ss5, sun4m-ss4, sun4m-ss10, sun4m-ss20, sun4c-ipx-->
The SPARCstation 4, 5, 10, 20 and IPX were started to a login from a disk that was installed on another machine of
their family. The installation on them is not tested.
<!--end-->
<!--only: sun4c-ss1, sun4c-ss1p, sun4c-ipc-->
Not tested on the SPARCstation 1, 1+ and IPC.
<!--end-->

## 1. Label the disk

At `ok`, type:

```
boot cdrom
```

After about a minute SunOS asks. Type the answer and Return:

| The screen asks | Answer |
|---|---|
| `What would you like to do?` | `1`, install SunOS mini-root |
| `Do you want to format and/or label disk "sd0"?` | `1`, yes, run format |
| `format>` | `type` |
| `Specify disk type (enter its number):` | `13`, the line that says SUN2.1G |
| `format>` | `label` |
| `Ready to label disk, continue?` | `y` |
| `format>` | `quit` |

`corrupt label - wrong magic number` only says that the disk is new. It need not be formatted.

SunOS copies a small system to the disk, which takes about a minute. Then:

| The screen asks | Answer |
|---|---|
| `What would you like to do?` | `1`, reboot using the just-installed miniroot |
| `#`, after about a minute | `suninstall` |

## 2. Install

| The screen asks | Answer |
|---|---|
| `Your choice (or Q to quit) >>` | `1`, Quick installation |
| the type of the terminal, when the text is on Terminal 1 (ttya) <!--only: sun4m-ss10, sun4m-ss20--> | `1`, Sun Workstation |
| `Do you want to preserve the existing data partitions?` | `n` |
| `STANDARD INSTALLATIONS`, a list | see below |
| `Start the installation?` | `y` |
| `Reboot now?` | `y` |

In the list, the space bar goes one line down and `x` chooses the line:

- **Full_install**, everything on the CD, with the window system SunView: space, space, `x`.
- **Mini_install**, the smallest system that works, without windows: space, space, space, `x`.

The screen shows which part is being copied. It can stand still for 12 minutes at one part.

## 3. The first questions of the new system

Wait until a screen is complete before you type. Keys pressed too early are lost.

| The screen asks | Answer |
|---|---|
| `INSTALLATION MESSAGES`, choice 1, 2 or 3 | `2`: no server on the network, you give the answers |
| `MANUAL SETUP` | Return |
| `HOSTNAME` | a name in small letters, such as `lxsun` |
| `TIME ZONE` | space until the cursor stands at Greenwich Mean Time, then `x` |
| `GREENWICH MEAN TIME` | `x` at `GMT` |
| `SYSTEM TIME` | `1` when the time is right |
| `NETWORK` | `2` for no network, or `1` to give an address, such as 10.0.2.15 for `net` = `nat` |
| `NIS NAME SERVICE`, only with a network | `2`, no |
| `CONFIRMATION` | `y` |
| `SUPERUSER PASSWORD` | a password for `root`, or Return for none |
| `USER ACCOUNT` | `n` |

Take Greenwich Mean Time wherever you live. RetroCore sets the clock of the Sun to the time of this computer, and with
that zone SunOS shows the same time.

The CD can be taken out after this: "Disks", target 6, "Eject".

Next: [Log in](login.md).
