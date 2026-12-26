# Online media: the two outside briefs, ratings, CPUs and the shipped catalogue — analysis

Written 2026-10-31. It goes with `online-media-catalogue-DESIGN.md` (what is built and why)
and `online-media-sources-RESEARCH-2026-10-31.md` (which sites were checked, per machine).

Ronny handed over three texts written by ChatGPT: one short list of Apple II / Mac / PC sites,
one brief for Commodore sources (Assembly64, CSDb, zimmers, commodore.software), and one brief
for the Apple II, Atari ST, classic Mac, Sun and PC families. He then asked for a catalogue
shipped with the program, game ratings with sorting by rating per category, a CPU filter for
platforms with more than one CPU family, an activity tab, and all of it driven by one shared
JSON file that can be edited.

This file says, for each point in those texts, whether it was checked against the real site,
what was built, and what is still open. "Checked" means a request was made and the answer
read on 2026-10-31. "Brief says" means only the brief says it.

## Next

- Nothing left from these briefs. Measured 2026-11-01: a full pack build takes 10.5 minutes and
  gives a 910 KiB pack (the spec's section 12).

## What the briefs ask for, and where it stands

| Brief point | State | Where |
|---|---|---|
| One provider per source, each switched on and off on its own | Built | `IMediaCatalogueProvider`; an `online-sources.json` entry with `"enabled": false` is off |
| Normalised fields: site, id, title, machine, category, publisher/group, year, description, page, files | Built | `MediaCatalogueItem`, `MediaReleaseDetails` |
| Missing information shown as missing, never guessed | Built | empty fields stay empty; CPU fit is `Unknown` when a release names no CPU |
| Search, paging and filters only where the site has them; local index search kept apart from remote search | Built | each site's index is built once and searched on disk; `MediaCatalogueCapabilities` says what a site can do |
| Download on demand, cache, reopen offline | Built | the cache under the RetroCore root; indexes carry their check date |
| Redirects, timeouts, sites down, bad replies | Built, except cancel | `HttpMediaCatalogueTransport` (timeouts, one retry); a failing site is logged and the others go on. **There is no cancel**: no `CancellationToken` anywhere in the package |
| Respect terms and robots, low concurrency, no bulk crawl | Built | robots read by hand per site and written in each provider's comments; at most a few pages per search |
| Safe unpacking, no path traversal, an extraction size limit | Half | `MediaArchiveExtractor` keeps only the file name of each member, so a `../` path cannot leave the folder. **No size limit**, and two members with the same name in different folders overwrite each other. Only zip is read; 7z, gz, tar and lzh are not |
| Let the user pick among several media files | Built | the release's file list in the picker |
| Reuse the emulator's own format detection and loading; only offer formats the machine takes | Built | `MediaSlotMatcher`, `MediaTypeMap` from the machine's own storage slots |
| SID files are music, not programs | **Not built** | no SID path in any machine; a SID release is not offered for mounting because no slot takes `.sid` |
| Multi-disk sets kept in order, disks swapped through the machine's controls | Half | the files of a release are listed in site order; there is no "disk 1 of 3" model and no swap action |
| "Mount only" versus "load and run" | Mount only | nothing is run; the user starts the program in the machine |
| Keep attribution and a link to the release page | Half | each release keeps its site, root and path, and the picker shows the site's name; **there is no page link the user can open** |
| Do not change the machine's CPU, drive or timing | Kept | the catalogue never touches a machine except through its storage slots |
| Platform requirements (RAM, TOS, OS version, graphics) | **Not built** | no site checked gives these per title in a form that can be read |
| CPU family (Mac 68k/PowerPC, PC CPU generation) | Built as data | `media-metadata.json` `cpuFamilies` and per-machine CPU; filter and column in the picker. No site gives a per-title CPU for Mac or PC yet, see below |
| Never write into an existing guest disk | Kept | downloads go to the cache; mounting a cached file never changes it |

## The sources, checked

### Commodore

- **Assembly64** — checked. A JSON search over CSDb, Gamebase64, OneLoad64, the Ultimate Tape
  Archive and HVSC: `aql/{offset}/{count}?query=`, then `entries/{id}/{category}`, then
  `bin/{id}/{category}/{n}` (a raw `.d64` came back, not zipped). It would fill both gaps the
  Internet Archive leaves: C64 cartridges and the C128. **Every call needs a `client-id`
  header**; only the id of another product was accepted, and no header or `RetroCore` got
  error 464. Nothing is built. A request for our own id is drafted (not sent) — see the open
  questions.
- **CSDb webservice** — checked. Lookup by known id only, XML. robots.txt blocks
  `/release/download.php` and `/storage/`. Not worth a provider.
- **zimmers.net** — checked. A plain folder index and one `ALLFILES` text file of the whole
  archive. **robots.txt forbids fetching `.prg`, `.zip`, `.d64` and similar files**, and much
  of the C128 part is in old archive formats (`.sfx`, `.lzh`, `.lnx`) that cannot be read.
  Not used; the folder-index shape built since could read it, but robots.txt forbids the files.
- **commodore.software** — not checked; the brief itself says no API was found.
- **What works today:** ten C64 entries on the existing Internet Archive shape (games, demos,
  music disks, cracktros, diskmags, cracks, educational, applications, the Ultimate Tape
  Archive's 2514 `.tap` items, and the few `.crt` items), plus Demozoo for demos.

### Apple II

- **Asimov mirror** (`mirrors.apple2.org.za`) — checked. A plain folder index with a 2.5 MB
  `site_files.txt` path list (about 16,000 images). Fits the built `folderindex` shape. The
  main Asimov host fails its TLS certificate check.
- **Internet Archive** `softwarelibrary_apple_woz` (1879 `.woz`) and `wozaday` (2834) —
  checked, data entries on the existing shape.
- **GNO archive** — robots read. The site asks to be contacted before anyone mirrors it, so
  nothing is built until that is done.
- **whatisthe2gs.com** — read; IIgs only, and no IIgs machine exists.
- The brief's point that a file extension does not prove sector order (`.dsk` can be DOS or
  ProDOS order) is right, and is left to the Apple II disk code, which already reads the image.

### Atari ST

- **Internet Archive** (884 games) — the existing entry.
- **Demozoo** — built (`DemozooProvider`). The API answers without a key today. Its source
  (read 2026-10-31) guards every API view with "logged in or has an API key", reads the key
  from `Authorization: Api-Key <key>` or `?api_key=`, and has a setting that turns the key
  check on. **The 1 November 2026 date comes from the brief only**; the key page needs a
  login and was not read. The provider takes the key as the `apikey` parameter: from the
  app's `--demozoo-key` flag or `demozoo-key` preferences line (built 2026-11-01), or from a
  Demozoo entry in the user's `online-sources.json`. No key is shipped.
- **pigwa.net** and **D-Bug** — robots read; not built. D-Bug's releases are patched and
  hard-disk adapted, so they would need their own category, as the brief says.
- **Atarimania** — robots.txt forbids `/search` and `/api/`. Not used.

### Classic Macintosh

- **Internet Archive** `softwarelibrary_mac` (481 items) — the existing entry. Every item
  checked is 68k; the Internet Archive has nothing marked PowerPC.
- **Macintosh Garden** — robots.txt is `Disallow: /`. **Macintosh Repository** — robots.txt
  forbids search and download. Neither is used.
- **The Infinite Mac dump** — the blog post says the Garden's maintainer handed over a JSON
  dump. It is not a public API; using it means asking the Garden first (open question).
- **Resource forks, MacBinary, BinHex, StuffIt** — not handled. A file that needs them is
  downloaded as it is and must be opened inside the guest.

### Sun

- **bitsavers** — checked. SunOS 3.5 tapes for Sun-2, SunOS 3.2 to 4.1 for Sun-3, 134
  distribution tapes, and `IndexByDate.txt` (date and path). Fits `folderindex`, but most
  files are tape images and tar files, which no Sun machine here mounts as a disk yet.
- **Internet Archive** — four bootable SPARCstation LX disk images (about 1 GB raw each); the
  `sun4m-lx` entry is shipped.
- **vtda.org**, **sun3arc mirror** — robots read; not built.
- The brief's rule that Sun-3 and Sun-3x, and the SPARC families, are not the same is kept:
  each machine names its own sites.

### IBM PC / AT

- **PCjs** — checked. 1543 floppies, open CORS, no robots limits, an md5 per disk. **Disks are
  stored only in PCjs's own JSON sector format** (the `.img` link answers 404), so it needs a
  provider and a converter. Not built.
- **Internet Archive** `TGODFloppyCollection` — checked. 3534 titles; raw `.img` inside a 7z,
  which the Internet Archive unpacks itself (`download/<id>/<archive>/<member>`; one disk's
  SHA-1 matched its `.nfo`). Built as "archive members" on the existing provider.
- **ibiblio FreeDOS**, **cd.textfiles.com** — robots read; not built.
- **Per-title CPU (8088 / 286 / 386):** no site checked gives it. The CPU list is in
  `media-metadata.json` so the filter works the day one does.

## Ratings

What Ronny asked for: ratings for games, and sorting by rating within each category.

| Source | Checked | What it is | Fit |
|---|---|---|---|
| LaunchBox Games Database | Yes | One public `Metadata.zip` (109 MB; `Metadata.xml` inside is 517 MB). 190,154 games, each with `CommunityRating` 0 to 5, `CommunityRatingCount`, genres, year and platform; 71,546 alternate names | **Built** as an importer. No licence or terms page for the data was found; its robots.txt carries "content signals" that neither grant nor forbid this use |
| IGDB | Docs read | Free for non-commercial use under the Twitch developer agreement; needs a Twitch account with two-factor login, a registered application, a client id and a secret | Not built: every user would need their own Twitch application |
| MobyGames | No | The saved API page was empty (60 characters) | Not checked |
| Demozoo / Pouet | Partly | Scene data; Pouet has thumbs up and down | Not built |

How it works:

- `media.ratings.import <Metadata.zip>` reads the zip with a streaming XML reader (the 517 MB
  file is never held in memory) and writes one small JSON file per platform under the cache:
  `ratings/launchbox/<platform>.json`. Which platforms, and their LaunchBox names, come from
  `media-metadata.json`.
- A score is stored 0 to 100 (LaunchBox stars times 20) with the vote count. A game with no
  votes has no rating, not a rating of zero.
- A release is matched to a game by its title, cleaned the same way on both sides: accents
  and bracketed parts dropped, `&` read as "and", a leading or trailing "The" dropped. When
  both have a year they must be at most one year apart. With no year, the title must be the
  only one of that name. When several match, the one with the most votes wins.
- Sorting: best score first, then more votes first, unrated last. "Category, then rating"
  sorts within each category. The order is stable, so equal releases keep the site's order.
- Measured on the real download (2026-10-31, `LaunchBoxRealDownloadTests`, run by name): the
  import takes **3.8 s** and writes 10 files, **3.7 MB** in all. Every LaunchBox name the shipped
  metadata gives exists. Rated (at least one vote) of all titles, and file size:

  | LaunchBox platform | Rated | Titles | File |
  |---|---|---|---|
  | Commodore 64 | 8095 | 13968 | 1520 KiB |
  | MS-DOS | 6080 | 7202 | 913 KiB |
  | Sinclair ZX Spectrum | 3727 | 5037 | 576 KiB |
  | Atari ST | 1447 | 2000 | 230 KiB |
  | Apple II | 1229 | 1770 | 203 KiB |
  | BBC Microcomputer System | 943 | 1518 | 160 KiB |
  | Apple Mac OS | 364 | 735 | 80 KiB |
  | TRS-80 Color Computer | 206 | 614 | 54 KiB |
  | Dragon 32/64 | 268 | 355 | 37 KiB |
  | Commodore 128 | 155 | 285 | 31 KiB |

## CPU families

- `media-metadata.json` lists each CPU family oldest first (`68000` to `68040`, PowerPC 601 to
  G4, `8088` to Pentium), the CPU of each machine, and what CPU an emulator name on a site
  stands for (the Internet Archive's `emulator` field names `pce-macplus`, `maciici` and so on).
- `MediaMetadata.Fit` answers: runs, needs a later CPU, or another CPU family. The picker shows
  a CPU column and a CPU filter only when a release on the list names a CPU.
- Today this does real work only for the Mac items on the Internet Archive, through their
  emulator names. Nothing reachable names a PowerPC title or a PC CPU per title.

## The shipped catalogue (pack)

- `media.pack` builds every machine's site indexes and writes them, with the ratings files,
  into `media-catalogue-pack.zip`.
- The app seeds an empty cache from that zip on start. Seeding only fills gaps: it never
  replaces a file the user already has, and refuses any path that would land outside the cache.
- The indexes keep their check date, so the picker's own weekly check brings an old pack up
  to date for each user.
- **Not done:** the step that runs `media.pack` before a release. `build.bat` makes one
  single-file `retrocore.exe`, so the machine DLLs are not loose files a separate tool could
  load. That is an open question below.

## The activity tab

- `MediaCatalogueActivityLog` (4000 lines, oldest dropped first) is written from worker
  threads: searches, index builds, update checks, downloads, and every site that failed with
  its error.
- The picker's Activity tab shows it, errors in red, with a chip for everything / all but
  progress lines / errors only.
- A new line posts one redraw to the UI thread; lines that arrive before it runs are folded
  into it. It used a 250 ms timer at first, but the headless test platform never fires a
  `DispatcherTimer`, and an idle log should cost nothing anyway.

## The metadata window

- **Metadata…** in the picker's Online tab, beside **Sites…**, opens `MediaMetadataWindow`.
- It edits only the user's own `Media/media-metadata.json`: this machine's platform (name,
  machine ids, CPU, LaunchBox name), the emulator names, and the CPU families. Lists show the
  shipped and the user's entries together, each marked. Removing a user entry brings the
  shipped one back; a shipped entry can be replaced, not removed.
- **Import LaunchBox Metadata.zip…** runs the import on a worker; the Activity tab shows each
  platform written and each name LaunchBox lacks. **Rebuild this machine's indexes** drops the
  indexes so the picker walks the sites again.
- Every change makes the picker start its catalogue work again, because filling in a release
  only adds what is missing, so a release already on screen would keep old values.
- Testing a single site stays in the Sites window, which already has a Test button.
- All reading, writing and importing is in the catalogue package; the window only shows it, and
  `media.ratings.import` calls the same import method.

## Decided by Ronny (2026-10-31)

1. **The pack** is built by a small MediaPackBuilder tool before a release. Built 2026-11-01:
   `src/tools/MediaPackBuilder`, and `build.bat` ships a pack given as its second argument.
2. **LaunchBox data:** "either autodownload or skip". Never shipped; each copy downloads
   `Metadata.zip` itself and imports it, or goes without ratings. Built: the spec's section 8.
3. **The `[OnlineMediaSource]` attributes** move into a shipped JSON file. Built 2026-11-01:
   `Sources/online-sources.json` in the catalogue package.
4. **Contacts:** Ronny sends the Assembly64 `client-id` mail, asks Macintosh Garden for its dump
   and GNO for permission, and gets the Demozoo key on his own account.
