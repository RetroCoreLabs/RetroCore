# RetroCore.Media.DiskFiles

Files onto and off PC disk image files: a floppy image, or a FAT partition of a hard-disk
image with an MBR partition table. For tests that need a file on a disk before the machine
starts, and for the `disk.*` console commands of both hosts.

The FAT work itself (FAT12, FAT16 and FAT32, both FAT copies kept the same, 8.3 names) is
RetroIO's (`RetroIO.Storage.Formats`); this package finds the partition, opens the image safely and
turns RetroIO's errors into one exception with a reason.

## Ships

- `DiskImageFiles.Open(image, writable, partition)`: opens the image. `partition` is the place
  in the partition table, 0 to 3 (the first entry is 0), or `null` for a floppy image or
  for the first FAT partition of a hard disk. Then `List`, `Find`, `ReadFile`, `WriteFile`
  (makes or overwrites), `DeleteFile`, `MakeFolder`, `MakeFolders`. Changes reach the image file
  when it is disposed.
- `DiskImageFiles.ListPartitions(image)`: the used entries of the partition table.
- `DiskImageFiles.CopyWithFiles(source, copy, partition, files)`: the test helper. Copies an
  image and puts the files on the copy (folders on the way are made); the source is not
  changed.
- `DiskImageFilesException` with a `DiskImageProblem`: the reason, by name.

A Norsk Data (SINTRAN) disk opens the same way, for reading only: `List` of the root gives the
users of the disk, `List` of a user gives that user's files, and a file is
`\USER\NAME:TYPE` or `(USER)NAME:TYPE`. RetroIO's `RetroIO.Storage.Ndfs` reads it.

## What is refused, and how

| Case | Problem | What happens |
|---|---|---|
| The image is open in another program (a running machine's disk) | `InUse` | not opened |
| The partition type is not FAT (01h, 04h, 06h, 0Eh, 0Bh, 0Ch) | `UnknownPartitionType` | not opened; the message gives the type |
| An empty table entry, a number past 3, a number on a floppy | `NoSuchPartition` | not opened |
| No FAT file system found | `NoFileSystem` | not opened |
| The file does not fit | `Refused` ("Disk full") | nothing written; a file being overwritten stays whole |
| A name that is not 8.3 | `BadName` | nothing written |
| A change on an image opened for reading | `ReadOnly` | nothing written |
| A Norsk Data disk opened for changes | `ReadOnly` | not opened |

A floppy is read into memory when a machine mounts it, so no file lock shows it is in use;
the `disk.*` commands also check the attached machine's mounted disks by file name.

## Needs RetroIO's packages from GitHub Packages

RetroIO is not on nuget.org yet. Its packages come from GitHub Packages, at the version
pinned in `src/eng/build/Directory.Packages.props`. GitHub Packages asks for a login even to read a public package: set the environment variables `RETROCORE_NUGET_USER` (a GitHub user name) and `RETROCORE_NUGET_TOKEN` (a personal access token with the `read:packages` scope) before the first restore.

## Tests

`tests/DiskImageFilesTests.cs`: a 20 MB AT disk (MBR, one FAT16 partition) and a 1.44 MB floppy
made by RetroIO in a temporary folder. Write and read back after closing, overwrite, delete,
folders, a full disk (refused, image unchanged byte for byte), the two FAT copies equal, a
non-FAT partition type, missing partitions, an image in use, a read-only open, a long name,
and the copy helper. The PC/AT package has an `[Explicit]` test where MS-DOS 6.22 boots from a
copy of its disk and TYPEs and DIRs files written this way.
