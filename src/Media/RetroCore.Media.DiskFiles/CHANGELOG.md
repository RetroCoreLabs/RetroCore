# Changelog — RetroCore.Media.DiskFiles

## Unreleased

- First version: files onto and off floppy images and FAT partitions of MBR hard-disk images
  (list, read, write, overwrite, delete, make folders), the partition table listing, the
  `CopyWithFiles` test helper, and refusals by name (image in use, partition not FAT, no such
  partition, disk full, bad name, read-only). Built on RetroIO.Storage.Local from the local feed.
- On Linux, opening an image for writing also takes a whole-file record lock, the same lock a
  machine's writable mount takes, so an image another program (a Docker container included) has
  mounted for writing is refused as in use. Needed since retrocore-cli turns .NET's own file lock
  off (2026-12-22).
