# Online media sources for every machine: what exists, and what the JSON link file can reach

Measured 2026-10-31. Three research passes (8-bit / ST / CP/M; Commodore and the demo scene;
Mac, PC, Sun, PDP-11, ND and RISC-V), about 270 HTTP requests in all, each with the User-Agent
`RetroCore/1.0 (+https://github.com/RetroCoreLabs)`, no crawling. Every fact below was seen in
a real reply unless it says otherwise. Companion to `online-media-catalogue-DESIGN.md`.

## The short answer

- **The JSON link file can already reach a lot more than it does**, through the existing
  `internetarchive` shape: about twenty ready entries are listed in "Entries that work today".
- **Most other good sources fall into three new shapes.** Each one is generic, so after it is
  written, new sites become data entries rather than code:
  - `folderindex`: Apache folder pages, optionally with one text index file. It covers the Color
    Computer Archive, the Asimov Apple II mirror, djupdal.org (Tiki-100), bitsavers (Sun), TUHS
    (PDP-11), the CP/M archive, and the Debian and Fedora RISC-V image folders.
  - IA archive members: one file taken out of a zip or 7z on the Internet Archive's own servers.
    It covers TGOD (3534 PC floppy titles) and the TOSEC sets (VIC-20, Tiki-100, Dragon).
  - `demozoo`: demos for C64, C128, VIC-20, ST, Spectrum, BBC and Apple II.
- **The link format holds one root string, which is not enough** for those shapes. Each needs a
  few more named values. See "What the link file needs".
- **Closed to us by the sites' own robots.txt:** Macintosh Garden (the whole site), Macintosh
  Repository (search and download), WinWorld (search and download), Atarimania (search and api),
  and the CSDb download paths. zimmers.net forbids fetching the image files themselves.
- **No machine to link to yet:** VIC-20, PDP-11, ND-100 and ND-500. Their NuGet packages hold
  only a TODO.md.

## Fixed on the way

- **An Internet Archive root with OR searched the wrong set.** The provider wrote
  `root AND mediatype:software`. With no brackets, a root such as `a OR b` reads as "b and
  software, a optional". A root of more than one term is now put in brackets. Test:
  `QueryText_ARootOfSeveralTermsIsBracketed_SoItsOrStaysInside`.
- **The Internet Archive search fails now and then.** It answered 502 or an empty body to about
  1 in 6 calls in one pass, and 2 in 30 in another; the same query asked again worked. The
  provider has no retry yet (open item).

## Entries that work today (existing `internetarchive` shape)

Each root below was run as a search and gave the count shown. Whether the files then mount is in
the last column.

| Machine | Root | Items | Files |
|---|---|---|---|
| c64 | `collection:softwarelibrary_c64_games` | 17 946 | d64, all items carry `emulator_ext` |
| c64 | `collection:softwarelibrary_c64_demos` | 30 498 | d64 |
| c64 | `collection:softwarelibrary_c64_musicdisks` | 604 | d64 |
| c64 | `collection:softwarelibrary_c64_cracktros` | 291 | d64 |
| c64 | `collection:softwarelibrary_c64_diskmags_scene` | 2 681 | d64 |
| c64 | `collection:softwarelibrary_c64_cracks` | 26 028 | d64 |
| c64 | `collection:softwarelibrary_c64_educational` | 1 072 | d64 |
| c64 | `collection:softwarelibrary_c64_applications` | 3 203 | d64 |
| c64 | `collection:ultimatetapearchive` | 2 514 | tap |
| c64 | `collection:softwarelibrary_c64 AND emulator_ext:crt` | 5 | crt (IA has almost no C64 cartridges) |
| zxspectrum | `collection:zx_spectrum_library_games` | 9 664 | z80 |
| appleiie (and the other Apple II ids) | `collection:wozaday` | 2 834 | woz |
| sun4m-lx | `subject:bluescsi AND (subject:sparc OR title:sparcstation)` | 4 (with `OR title:sun`) | raw `.hda` SCSI disks, about 1 GB each; whether the LX machine takes them is not checked |
| pcat286 / 386 / 486 | `collection:TGODFloppyCollection` | 3 534 | a `.7z` per title holding raw `diskN.img`; mounts only once the archive-member step exists |
| macclassic | `(title:"hard disk image" OR title:"hard drive image") AND (title:mac OR title:macintosh)` | 6 | `.tar` / `.tar.gz`, and some are PowerPC-era; mounts only with a tar step |

Since the C64 parent library (101 526 items) already shows a Category filter in the picker
(Games, Demos, Music disks, Cracks, ...), the C64 sub-collection entries mainly help a search
that would otherwise stop at the first 500 hits of the whole library.

## Sources that need a new shape

### `folderindex`: a folder of files on a plain web server

| Site | Machines | What is there | Index file |
|---|---|---|---|
| colorcomputerarchive.com `/repo/` | coco1/2/3 | `Disks/Games` 2 872 zips (zip, folder, `.dsk`), `Cassettes/*`, `Cartridges` 244 `.ccc` | none; a search page `search?q=` also gives a boot command per file |
| mirrors.apple2.org.za (Asimov) | Apple II | about 16 000 disk images under `images/` (dsk, po, nib, 2mg, woz) | `site_files.txt`, 2.5 MB, one path per line |
| djupdal.org `/tiki/program/disk/` | tiki100 | 92 disk zips, one `.dsk` each | none |
| bitsavers.org `/bits/` | sun2, sun3, sun4* | `Sun/sun2` SunOS 3.5 tapes, `Sun/sun3` SunOS 3.2 to 4.1, 134 distribution tapes, `Sun/CD` | `IndexByDate.txt`, 5 MB, date and path, no sizes |
| tuhs.org `/Archive/Distributions/` | (PDP-11) | boot images as `.gz` | none |
| cpmarchives.classiccmp.org | cpm80, cpmz80 | programs (`.com`, `.lbr`, `.ark`), not disk images | `allfiles.txt` |
| cloud.debian.org, dl.fedoraproject.org | riscv64-* | a few qcow2 / raw images, hundreds of MB | `SHA512SUMS` / `.sha256` |

None of these give a year, publisher or picture beyond what the file name says. Several give
`.gz`, `.xz`, `.tar` or `.7z`; RetroCore unpacks zip only.

### Internet Archive archive members

IA lists what is inside a zip or a 7z at `archive.org/download/<id>/<archive>/`, and serves one
inner file at `archive.org/download/<id>/<archive>/<inner path>`. It unpacks on its own servers.
Measured: a `disk1.img` taken this way from a TGOD 7z had exactly the SHA-1 the item's `.nfo`
prints. That makes these usable with no 7z code in RetroCore:
- TGOD, 3534 PC floppy titles (raw `.img`, with year, company and genre in the `.nfo`);
- the TOSEC sets: VIC-20 (3119 inner zips), Tiki-100 (74), Dragon, PDP-11.

### `demozoo`: the demo scene

JSON API at `demozoo.org/api/v1/`, no key. Filters by platform and production type (C64 3,
C128 55, VIC-20 21, Atari ST 9, ZX Spectrum 2, BBC Micro 66, Apple II 67). There are 15 949 C64
demos, 24 973 ST productions, 278 VIC-20 and 77 C128. Screenshots come with each production.
Downloads point to other hosts (scene.org, CSDb, personal sites), are nearly always zips, and
have no size or checksum. The `title=` filter matches the whole title only, so a word search
needs our own index. Its robots.txt asks for a 10-second delay outside the API path. An unknown
filter is silently ignored, so a typo in a link shows everything. Pouet covers the same ground
with word search but no platform filter.

### Others, one provider each

- **Assembly64** (hackerswithstyle.se/leet): the best C64 and C128 source. It has search,
  filters by type (crt, d64, prg, tap) and category (demos, games, c128), file lists with sizes,
  and raw files. It covers CSDb, Gamebase64, OneLoad64 and the Ultimate Tape Archive, and fills
  the two gaps IA leaves (C64 cartridges and C128). **It needs a `client-id` header.** Only
  `Ultimate`, the id of another product, was accepted; RetroCore would need its own from the
  maintainers.
- **PCjs**: 1543 PC floppies, an open JSON catalogue and no robots limits. Disks exist only as
  PCjs JSON sector files, so it needs a converter to raw `.img`.
- **Spectrum Computing**: HTML pages only. Tape zips have stable links, but some titles are
  "distribution denied". ZXInfo, the API behind it, answered 502.

## What the link file needs

Today an entry is `machine`, `site`, `root`, `description`, `enabled`. A new shape needs a few
more named values, for example:

```json
{ "machine": "coco3", "site": "folderindex", "description": "Color Computer Archive: disk games",
  "enabled": true,
  "params": { "base": "https://colorcomputerarchive.com/repo/", "root": "Disks/Games" } }

{ "machine": "appleiie", "site": "folderindex", "description": "Asimov mirror: Apple II games",
  "enabled": true,
  "params": { "base": "https://mirrors.apple2.org.za/ftp.apple.asimov.net/", "root": "images/games",
              "index": "site_files.txt" } }

{ "machine": "c64", "site": "demozoo", "description": "Demozoo: C64 demos", "enabled": true,
  "params": { "platform": "3", "type": "1" } }
```

`root` stays for the shapes that need only one value, so every entry written so far keeps
working. A shape reads its own values from `params` and reports an entry that lacks one, rather
than guessing.

## Per machine, best first

| Machine | Today | Next |
|---|---|---|
| C64 | IA library (with categories) | the C64 IA sub-collection entries; Assembly64 once it has a client id; Demozoo for demos |
| C128 | nothing | Assembly64 (`category:c128`); Demozoo (77) |
| VIC-20 | no machine yet | IA TOSEC archive members; Demozoo (278) |
| Commodore LCD | nothing | nothing found anywhere except ROM dumps |
| ZX Spectrum | IA library | IA games entry; Spectrum Computing pages; Demozoo |
| BBC Micro | bbcmicro.co.uk | Demozoo (158) |
| Dragon 32/64 | World of Dragon | IA TOSEC archive members |
| CoCo 1/2/3 | World of Dragon CoCo, IA coco2 cartridges | `folderindex` on the Color Computer Archive |
| Apple I | nothing | about 25 hex-dump text programs; a hand list at most |
| Apple II | IA library | IA `wozaday`; `folderindex` on the Asimov mirror; Demozoo |
| Atari ST | IA ST games | Demozoo (24 973) |
| Tiki-100 | nothing | `folderindex` on djupdal.org; IA TOSEC archive members |
| CP/M | nothing | no disk images with an index found; programs only |
| Mac | IA library | the Mac hard-disk entry once tar unpacks |
| PC/AT | IA MS-DOS library (zips of loose files) | TGOD through IA archive members; PCjs |
| Sun-2 / Sun-3 | nothing | `folderindex` on bitsavers |
| Sun-4c / 4m | nothing | the LX disk-image entry; bitsavers `Sun/CD` |
| PDP-11 | no machine yet | TUHS and bitsavers through `folderindex`; the simh kits are zips |
| ND-100 / ND-500 | no machine yet | one public item only (IA `studio-54_202606`, six game floppies) |
| RISC-V | nothing | a few large images with checksum files; better as fixed links than as a search |


## Checked 2026-11-01: a second outside brief, robots.txt read by hand

Ronny handed over a second research report (written by another model, 1 November 2026). It
could not fetch any robots.txt, so it verified nothing and its own list of ready entries was
empty. Every host below was asked directly from this machine on 1 November 2026 with
RetroCore's own User-Agent (`RetroCore/1.0 (+https://github.com/RetroCoreLabs)`), which no
named group in any of these files matches, so the `User-agent: *` group is the one that
applies. Where a site closes its files to robots, its own help pages were read for the way it
asks to be used (Ronny, 2026-11-01: "if no crawlers allowed, do open the web pages and look for
faq or other documentation on how to list and find the images").

### Open

| Host | robots.txt for `*` | What it gives | Fits |
|---|---|---|---|
| mirrors.apple2.org.za (Asimov) | `Allow: /` (named AI bots blocked) | 19 branches under `images/`: `masters`, `educational`, `productivity`, `programming`, `disk_utils`, `demos`, ...; `apple1/` holds 18 files, mostly zips | `folderindex`; Apple II takes `.dsk .do .po` |
| apps.irata.online `/IBM_PC/` | none (404) | 19 raw `.img` floppies at the top, folders of more | `folderindex`; PC/AT takes `.img .ima .dsk .hdd .vhd` |
| vtda.org `/bits/floppy_images/PC/Bootdisks/allbootdisks/` | `Crawl-delay: 60` | 27 `.ima`/`.img` DOS and NT boot disks, plus `.iso` | `folderindex` with `pause` 60 |
| www.stairwaytohell.com | an empty `*` group | `bbc/archive/diskimages/reclist.php?sort=name&filter=.zip` (linked from `bbc/diskimages.html`; the address without `bbc/archive/diskimages/` now answers 404) lists 1 608 zips on one page, links like `Database/10OfTheBestGames.zip`, one `.ssd` in each; the folder itself answers 403 | shipped as `listpage` |
| www.emaculation.com | only named bots blocked, **`ClaudeBot` and `anthropic-ai` among them** | `doku.php/system_6_hell` links raw `.dsk` disks on its own server (`/minivmac/games-1.dsk`) | the `listpage` shape reads such a page, but not shipped: the page could not be read to check it, because its robots.txt shuts out the AI model that did this work (the program itself is allowed) |
| ataristdb.sidecartridge.com | comments only, no `Disallow` | `db/a.csv` to `db/z.csv`, `db/0.csv` to `db/9.csv`, and `db/_.csv` (the newest 300 again), as its own repository `sidecartridge/atarist-public-floppy-db` says; semicolon CSV: name; status; description; tags; group; path (`AUTOMATION/A_093.ST`), paths relative to the site root, one row written as a full `http://` address | shipped as `listpage`; Atari ST takes `.st` |
| retro-bobbel.de `/zimmers/cbm/` | none (404) | a mirror of the zimmers.net `/pub/cbm` tree, named on zimmers' own `MIRRORS.html` | `folderindex`; most C64 images are `.d64.gz`, so `.gz` unpacking first |
| bitsavers mirrors: bitsavers.computerhistory.org (empty file), mirrorservice.org, bitsavers.informatik.uni-stuttgart.de, archive.decromancer.ca (none), www.bighole.nl (`Crawl-delay: 2`) | open | `bits/Sun/sun2/`: five SunOS 3.5 tapes `.tap`; `IndexByDate.txt` per section | `folderindex` with `index`; but see the tape format below |
| mirrorservice.org, ftp.nluug.nl (NetBSD mirrors) | none / named bots only | `pub/NetBSD/arch/sun2/tme/my-sun2-disk.img.gz`, a NetBSD 5.1 disk for a Sun-2/120 | needs `.gz` unpacking |
| colorcomputerarchive.com | `Allow: /` | the wider `/repo/` root (cassettes, cartridges, OS-9 hard drives) | already shipped for `Disks/Games` |
| ozgurkazancci.com `/ibm/` | only `/wp-admin/` | 403 files in HTML tables, mixed machines and manuals | not used: no clean list of images |

### Closed to robots, and what the site's own pages say instead

| Host | robots.txt for `*` | Its own pages |
|---|---|---|
| www.zimmers.net and funet.silverdr.com | `Crawl-delay: 10`; `Disallow: /*.zip$ /*.gz$ /*.d64$ /*.d81$ /*.prg$ ...` | `README.html` 3.3: "the most efficient way to maintain a mirror of our archive is to use sync-over-http tool"; `MIRRORS.html` names funet.silverdr.com (same robots.txt), retro-bobbel.de (open) and zimmers.offsitebackup.online (did not answer); `ALLFILES` lists the whole tree |
| bitsavers.trailing-edge.com / bitsavers.org | an empty file | the home page: "Wget is no longer permitted here ... USE ANONYMOUS RSYNC", and a list of web, FTP and rsync mirrors |
| cdn.netbsd.org, ftp.netbsd.org | `Disallow: *.gz *.iso *.zip *.tgz *.xz ...` | the Sun-2 README: "Please use appropriate mirrors" |
| www.gryphel.com | `Disallow: /d/` (every download is under `/d/`) | its software page points to E-Maculation's collection, which is open |
| oldsilicon.com | `Allow: /` | the disk images themselves are on f004.backblazeb2.com, whose robots.txt is `Disallow: /` |
| macintoshgarden.org | `Disallow: /` | the Infinite Mac project uses a dump the site gave it; the mail draft asks for one |
| www.macintoshrepository.org | `Disallow: /download.php /software_search.php`, `Crawl-Delay: 10` | not read further |
| winworldpc.com | `Disallow: /download/ /search/` | not read further |
| csdb.dk | `Disallow: /release/download.php /search/ /browse.php /storage/` | a web service (`/webservice/?type=release&id=N`) gives one release at a time by id, with no list, so it cannot be indexed |

### What the machines can take, read from their slot declarations

- **Apple I, CP/M 2.2 (8080) and the Cpuville Z80 CP/M declare no storage slot, cartridge or
  program loader at all.** No site can give them anything until they have one, so z80pack and
  the CP/M User Group disks are no use today.
- **The Sun machines share one SCSI slot** (`Devices.SCSI/src/ScsiStorageSlot.cs`): disks
  `.img .dsk .hdd .hda`, tapes `.tap .cptp .tpc`, CDs `.iso .cdr .toast`. The Sun-3 has a
  default tape drive model (EmulexMT02). The 2026-10-31 note that "no Sun machine here mounts
  tapes" was wrong.
- **The bitsavers Sun-2 tapes are SIMH `.tap` files.** The first 16 bytes of
  `SunOS35-Sun2-MC68010-1of5.tap` are `00 02 00 00 46 fc 27 00 ...`: a 512-byte record length
  in little-endian order, then the 68000 instruction `move #$2700,sr`. `SCSITapeFile` reads
  TME folders and CPTP files, and marks SIMH as "future", so these tapes cannot be read yet.
- **Bitsavers' Solaris CD images are named `.img`**, which the SCSI slot takes as a disk.
- **The Apple II declared `.do .dsk .po .cas .wav`, not `.woz`**, yet `collection:wozaday` was
  shipped for it. Ronny chose (2026-11-01) to teach the Apple II to read WOZ, through the card's
  real sequencer PROM: the `disk` slot now takes `.woz` (WOZ 1 and WOZ 2). WOZ 2.1 flux tracks are
  refused with a message, so a flux-only item still cannot be mounted.

### Shipped from this list (2026-11-01)

- IRATA and VTDA for the PC/AT models and the generic 8086; six more Asimov branches for the
  Apple II models.
- Single `.gz` files are unpacked after the download, beside the gzip, and a gzip is listed as
  the file inside it (`Game.d64.gz` is a d64). A `.tar.gz` is not unpacked.
- The retro-bobbel C64 and C128 trees, read from the mirror's `ALLFILES`. That index is a tree,
  not a list of paths: a line ending in `/` names a folder by its full path and the bare names
  after it are its files; `- ` lines describe a file, `* ` lines a folder, `name@ -> target` is a
  link. The text index reader tells the two layouts apart by itself (a path list has no folder
  lines). Recorded: 2377 files the C64 takes, 100 the C128 takes.
- The NetBSD Sun-2 disk (199 MB `my-sun2-disk.img.gz`) for the Sun-2/120 only: the Sun-2/50
  has no SCSI slot, measured by `Sun2OnlineMediaSourceTests`.
- SIMH `.tap` tapes are read by the SCSI tape image reader (`SCSITapeFile.cs`), from the SIMH
  format document: length before and after each record, a pad byte after an odd one, zero for a
  tape mark, erase gaps skipped, end of medium ends the tape. Error records, reserved words and
  records written without the pad byte are refused at mount time instead of guessed at. Two
  bitsavers Sun-2 tapes read through it to the end with the same record counts per file as a
  separate byte walk: `1of5` gives 60 2 1 193 81 9216 3600 8000 3400 1 and a closing double
  tape mark.
- The five SunOS 3.5 tapes and the 3.5.2 update for the Sun-2/120, from the UK Mirror Service
  copy of bitsavers (https; the computerhistory.org mirror answers only plain http). The update
  was compared byte for byte with the computerhistory.org copy.
- robots.txt is obeyed in the program, by RFC 9309, on every request and every redirect hop
  (SPEC section 5). Read with it, on 2026-11-01, the robots.txt of every host the shipped list
  and the built-in sites use: all allow us except **www.bbcmicro.co.uk**, whose file ends with
  `User-agent: *` and `Disallow: /` (only named search engines are let in). The shipped BBC
  Micro source is therefore refused at run time. Its Links page offers everything as one zip
  for people (`BBCMicroDiscs.zip`, 49 MB, 4 559 games in a table), so Ronny chose (2026-11-01):
  the user downloads it, RetroCore imports it once and keeps it ready. Built as the
  downloaded-archive import (SPEC section 4.1, the `archive` shape).
- The list page shape (`listpage`, SPEC section 4.1): one HTML page of links, or CSV files, with
  the layout found from the page and only the gaps given as settings. Shipped for the BBC Micro
  (Stairway to Hell: 1 608 zips) and the Atari ST (SidecarTridge: 3 375 programs on 1 361
  disks, from the 36 letter and digit files). Both read live through the pack builder on
  2026-11-01. A SidecarTridge disk can carry several programs, each on its own row, so a release
  is a row and the same disk is listed under each program's name.
- The Sites window works out a pasted address by itself: Find reads it once and picks the
  shape, the root and the settings, explains the reading in words and previews the first 20
  releases; every setting is a labelled box and Preview looks again (SPEC section 4.2).

### Next, in this order

Nothing is left from this list.

A list layout read from JSON fields is not built: no site found so far needs one.
