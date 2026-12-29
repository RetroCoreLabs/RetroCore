# Disks and the CD

The hard disk is on SCSI **target 3** and the CD on **target 6**. The boot ROM looks for `disk` and `cdrom` there.

## A new, empty disk

1. Press "Disks".
2. In the row **target 3**, press "New disk..." and choose "SUN2.1G (2735 cylinders, 19 heads, 80 sectors, 2029.9 MB)".
3. Type a name, such as `sunos`, and press Save.

SunOS knows the SUN2.1G by that name. The file can grow to 2.1 GB; with everything from the SunOS CD on it, it takes
about 300 MB.

## The SunOS CD

SunOS 4.1.4 is on the CD "Solaris 1.1.2". Download it yourself: it is the item
[solaris112sparc](https://archive.org/details/solaris112sparc) on the Internet Archive, 329,297,920 bytes, MD5
`ede0690b3cb3d2abb6bddd8136912106`. Put the `.iso` file in
<!--=folder:Media/CD-->`Machines/Sun4m/Media/CD`<!--/-->.

1. In the row **target 6**, open the list "Auto (from file)" and choose "CD-ROM".
2. Press "Mount..." and choose the `.iso` file.
3. Close the Disks window.

Next: [Install SunOS](install.md).
