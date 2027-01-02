# Changelog — RetroCore.Media.DiskFiles

## Unreleased

- `BlankDiskImageMaker` makes a new, formatted disk image from one of RetroIO's blank layouts (`pc-720k`, `cbm-d64`,
  `amstrad-pcw-180k` and the others), with the layout's default options. It is the maker a window or a command hands
  to a machine for the kinds of new disk that name a layout; `TryGetLayout` gives a layout's size and file ending.

- On Linux too, an image a machine or another program has open is refused as in use, in plain
  words; only the Windows error numbers were known. Uses `HeldFile` from RetroCore.Abstractions.
- First version: files onto and off floppy images and FAT partitions of MBR hard-disk images
  (list, read, write, overwrite, delete, make folders), the partition table listing, the
  `CopyWithFiles` test helper, and refusals by name (image in use, partition not FAT, no such
  partition, disk full, bad name, read-only). Built on RetroIO.Storage.Local from the local feed.
- On Linux, opening an image for writing also takes a whole-file record lock, the same lock a
  machine's writable mount takes, so an image another program (a Docker container included) has
  mounted for writing is refused as in use. Needed since retrocore-cli turns .NET's own file lock
  off (2026-12-22).
