# Online media catalogue — find, download and mount floppies, tapes and cartridges from web archives

Status: slices 1 and 2, the media picker, release typing and the index change check BUILT and
tested (2026-10-31). Decisions recorded below.

## Next

Ratings (fetched by each copy), CPU families, the shipped pack, the Activity tab, the
Metadata window, the site links as shipped JSON, the Demozoo key option and the
MediaPackBuilder release tool are built; the full what-and-why is
`online-media-catalogue-SPEC.md`. A full pack build was measured on 2026-11-01 (10.5 minutes,
910 KiB; the spec's section 12).

DOS software on the PC/AT: most `softwarelibrary_msdos` items are a zip of loose DOS files
(Prince of Persia is `prince.zip`), and the PC/AT takes only floppy and hard-disk images, so
those items offer nothing to mount. Then the Asimov and PCjs index shapes once their endpoints
are verified. The WASM host needs a CORS proxy before any of this works in the browser.

## Decisions (2026-10-31)

- One generic window for every machine. Its sites are listed by `[Machine]` id in the
  catalogue package's shipped `Sources/online-sources.json` (first an attribute on the machine
  class; moved on 2026-11-01, see "Machine → site mapping").
- Contract types live in `Emulation.Abstractions`; one package
  `RetroCore.Media.Catalogue` holds the registry, the service and every provider.
- The window is the hybrid shape: one search box, a site filter, a Browse toggle for tree sites.
- Slice 1 = Dragon 32/64 and CoCo 1/2/3 through World of Dragon, `media.*` Cli commands
  (`sites`, `search`, `browse`, `files`, `get`, `mount`, `refresh`), and `OnlineMediaWindow` in the
  Avalonia app (Machine menu, "Find Media Online…", shown only when the machine declares a source).

## What was built (slice 1)

| Piece | Where |
|---|---|
| Contract: `OnlineMediaSourceAttribute`, `IMediaCatalogueProvider`, `MediaCatalogueItem/File/Release/Folder/Query`, capabilities, progress delegate | `RetroCore.Abstractions/src/Media` |
| Package: registry, service, slot matcher, zip extractor, name parser, HTTP transport, World of Dragon provider | `RetroCore.Media.Catalogue/src` |
| Tests on recorded JSON (32) plus one `[Explicit]` live test | `RetroCore.Media.Catalogue/tests` |
| `media.*` commands and their tests (6) | `RetroCore.Commands.BuiltIn/src/Modules/MediaCommandModule.cs`, `tests/MediaCommandModuleTests.cs` |
| Window and a headless test | `RetroCore.Desktop/OnlineMediaWindow.cs`, `RetroCore.Desktop.Tests/Avalonia/OnlineMediaWindowTests.cs` |
| Machine declarations | `Dragon32Machine`, `Dragon64Machine`, `Coco3Machine`, `CocoVariants` (coco1, coco2) |

## The picker redone (2026-10-31, late evening)

Ronny, on the first picker: better tabs, grids with columns, filters by tags (category,
producer, floppy, program, cassette), more space, and OK and Cancel buttons.

- **Window.** A header ("Choose Cassette tape", machine and file types under it), two large tabs
  with symbols, and a footer with the status line, a progress bar, **Cancel** (Esc) and **OK**
  (Enter, the accent button). OK uses the file selected on the tab in front; on the Online tab it
  downloads first and closes when the file is on disk. 1320 by 820, minimum 960 by 560.
- **This computer.** A sortable grid (Kind badge, Name, Where, Size, Changed, Folder), chips
  All / Recently used / Media folder / Downloaded with counts, a name filter, Browse…, Save to
  media folder, Open media folder, and a message over the grid when it is empty.
- **Online.** Toolbar (search box, Search, site, Browse folders, Up; Check for updates and
  Sites… on the right), then three panes with splitters: a filter bar (tick boxes with counts for
  Kind, Category, Publisher with "Show all", Decade, and the site list), the release grid
  (Kind badge, Title, Year, Publisher, Category, Site; every column sorts; a count line and Clear
  filters above it), and a details pane (picture, facts, the release's files as a small grid,
  Save to media folder, Download only, Open downloads folder).
- **Filters are shared code**, `MediaReleaseFilter` in the Catalogue package: the kind word of a
  release (moved there from the panel), the counted values per group, and the test. Inside one
  group ticked values are alternatives, between groups all must hold; counts are over the whole
  list so a value never vanishes while ticking others.
- **Category is new data**, `MediaCatalogueItem.Category`, only what the site states: the
  Internet Archive sub-collection each item lists in its `collection` field (`_games`, `_demos`,
  `_applications`, `_apps`, `_educational`, `_covertapes`, `_musicdisks`, `_diskmags`, `_cracks`,
  `_compilations`, `_shareware`, `_utilities`, `demoscene`; measured on the C64, ZX Spectrum,
  Apple II and MS-DOS libraries), and World of Dragon's CoCo category folders
  (`CoCo_Disk_Demos` gives Disk Demos). Those folders were taken for publishers before; a cached
  index loses that wrong publisher when it is read.
- **Measured on the way:** the C64 library holds 101 506 software items (not the 8 877 `d64_`
  items noted earlier, which was one name pattern).

## Decisions (2026-10-31, evening): links as data, more machines, the list shows at once

Ronny: "internet sites come and go, maybe people need to be able to add and remove links
dynamically", and "don't wait with showing the list until all is downloaded and cached".

- **Links are data, shapes are code.** A site link is a shape (a provider: Internet Archive search,
  World of Dragon JSON tree, bbcmicro.co.uk search page) plus parameters (site id, root, machine).
  The shipped list (`ShippedOnlineSources`, the catalogue package's `Sources/online-sources.json`)
  holds the defaults; the user's `Media/online-sources.json` under the RetroCore root
  (`OnlineSourcesFile`) adds links per machine id (or `*` for all) and switches shipped ones off
  (`enabled: false` on a matching site and root). `MediaCatalogueRegistry.UseUserSources` lays it
  over the shipped list; a source knows its `Origin`. A damaged file is reported and treated as empty, never rewritten on its own.
- **A Sites window** in the picker (`MediaSourcesWindow`, button "Sites…" on the Online tab):
  the machine's sites with their origin, a form (shape, root, description), Test (one small
  search on a worker thread), Add, Switch off, Switch back on, Remove, Open sites file. Saving
  reloads the service's sources and the Online tab starts its work again.
- **New sources as data entries** (shipped in the JSON, measured 2026-10-31):
  ZX Spectrum `collection:softwarelibrary_zx_spectrum` (12305 items, almost all `.z80` for the
  program loader); Atari ST `collection:softwarelibrary_atari_st_games` (884 `.st`); CoCo
  `collection:softwarelibrary_coco2` (120 `.ccc`, 26 `.dsk`) and `collection:basic-games-coco`
  (163 `.dsk`) beside World of Dragon. One per-package test guards each.
- **bbcmicro.co.uk** is the one new shape (`BbcMicroProvider`, site id `bbcmicro`, root `games`):
  no API, so it reads the search page `index.php?search=words&page=N`; each card gives the game
  id, title, publishers, year, screenshot and the `.ssd` download, so a release is typed on
  listing and resolving costs nothing. At most three pages per search, no crawl. A page recorded
  on 2026-10-31 is the contract. Found nothing usable for Apple I, Tiki-100 or CP/M; the
  Internet Archive has no BBC or C128 library; zimmers.net (C128) is a plain folder index, a
  shape not built (Ronny chose not to, 2026-10-31).
- **The list shows at once.** `IMediaCatalogueProvider.BuildIndex` hands over the releases
  known so far after every folder listed; the Online tab shows them as the index downloads,
  keeps the selection, and when the build is done runs a search with no words so every site
  lists something before the user types. The Internet Archive answers that most downloaded
  first (`sort[]=downloads desc`). The badges fill in as the typer runs.

## Decisions (2026-10-31, later the same day): cache, types, updates

Ronny's words: "the online catalog should automatic be downloaded and cached", "i need to have the
type: floppy, cassette and cartridge", "we need to make this generic across all machines", and a
background check for site changes "as effective as possible" plus a button to trigger it.

- **Cache stays shared** under the RetroCore root (`Cache/MediaCatalogue`). The index file is keyed
  by site plus root, so Dragon 32 and 64, every CoCo, every Apple II and every Mac share one file
  for the section they declare. A per-machine folder would have built the same index twice.
- **Built on open.** `MediaPickerWindow.ForMachine` calls `BeginBackgroundWork`: every indexed
  site the machine declares is built if not on disk, checked against the site if older than seven
  days (`MediaCatalogueService.IndexCheckIntervalDays`), then typed. The constructor does none of
  this, so a picker built in a test touches no network.
- **Type is generic.** A release's type is not a site thing: `MediaCatalogueItem.KnownExtensions`
  holds the extensions of its media files, and `MediaTypeMap.FromMachine` maps an extension to
  Disks, Tapes, Cartridges, HardDisks or Programs from what the machine itself declares (storage
  slots, cartridge port, program loader). No per-machine table anywhere.
- **Where the extensions come from.** A search site gives them in the search reply: the Internet
  Archive's `emulator_ext` field (measured 2026-10-31 on 500 items per library: C64 all `d64`;
  Apple II `woz`, `po`, `dsk`, `do`, 77 without the field; Mac `img`, `dc42`, `dsk`; MS-DOS
  `zip`). A tree site knows them only when a release folder is listed, so World of Dragon records
  them per release as they are seen, and a background typer in the Online tab lists the untyped
  releases one request at a time, what is on screen first, then the rest of the index
  (`IMediaCatalogueProvider.UntypedItems` / `RecordExtensions`). Dragon section measured:
  1547 title folders under 252 publishers, plus 228 loose files; so 1547 requests once.
- **Online tab shows everything** with a type badge (`[Tape]`, `[Disk]`, `[Cartridge]`, `[zip]`,
  `[other]`, `[?]` for not yet looked at); releases of the wanted kind, and zips of unknown
  content, are in full colour, the rest grey. A grey row still opens, which types it.
- **Change check.** Every World of Dragon listing entry carries `mtime`; the index keeps it for
  every publisher and title folder. A shallow check lists the root (one request) and re-lists
  only the publishers whose time moved, dropping recorded types only for title folders whose own
  time moved. A deep check re-lists every publisher (253 requests for Dragon, the cost of a
  rebuild, but every recorded type survives). The picker runs a shallow check on open when the
  index is older than seven days; the "Check for updates" button runs a deep one. The Internet
  Archive has no index, so there is nothing to check.

## What was built (media picker, replaces the Machine-menu window)

Ronny's decisions, 2026-10-31: Mount and Change in the Storage window, and "Insert from file…" in
the Cartridge window, open one picker with a "This computer" tab and an "Online" tab. The local
tab is a folder list plus a Browse button. The Machine-menu "Find Media Online…" entry is removed,
and so is the `OnlineMediaWindow` it opened.

| Piece | Where |
|---|---|
| Picker window: This computer (machine media folder, recent files, Browse…, Save to media folder, Open media folder) and Online (only when the machine declares a site) | `RetroCore.Desktop/MediaPickerWindow.cs` |
| Online tab: search, browse, Use, Save to media folder, Download only, a member list for zips with several matching files | `RetroCore.Desktop/OnlineMediaPanel.cs` |
| What the row takes: category, extensions, title | `RetroCore.Media.Catalogue/src/MediaPickRequest.cs` |
| Service additions: local file list, prepare for mount, recent files, save to the machine's `[MediaDirectory]` folder (same bytes reuse the file, a different file of the same name gets " (2)", nothing is overwritten) | `RetroCore.Media.Catalogue/src/MediaCatalogueService.cs` |
| Tests | `RetroCore.Media.Catalogue/tests/MediaPickerServiceTests.cs`, `RetroCore.Desktop.Tests/Avalonia/MediaPickerWindowTests.cs` (one clicks Mount on a real Dragon 32 Storage window and checks the tape is mounted) |
| C64 declares the Internet Archive C64 library (its items are `.d64` disks, measured 2026-10-31) | `RetroCore.Machines.C64/src/C64Machine.cs` |
| Type map, typed items, background typer, change check | `MediaTypeMap.cs`, `MediaCatalogueItem.KnownExtensions`, `WorldOfDragonProvider` (index with `ext` and `folderTimes`), `InternetArchiveProvider.ReadExtensions`, `OnlineMediaPanel.BeginBackgroundWork` |

Cartridges from the web: the Cartridge window opens the same picker, so a site that a cartridge
machine declares is searched for its cartridge types. Measured 2026-10-31: the Internet Archive
has no C64 `.crt` or BBC `.rom` collection; World of Dragon serves Dragon cartridges as `.rom`
files beside each game. Other cartridge sites are not chosen yet.

## What was built (slice 2)

| Piece | Where |
|---|---|
| Internet Archive provider: live search, metadata file list, archive-file filter, cover first, names in `Title (1984)(Publisher)[cr]` style filled in | `RetroCore.Media.Catalogue/src/Providers/InternetArchiveProvider.cs` |
| Shared download step with the md5 check before the rename (both providers) | `RetroCore.Media.Catalogue/src/Providers/ProviderDownload.cs` |
| Tests on recorded replies (19) plus one `[Explicit]` live test | `RetroCore.Media.Catalogue/tests/InternetArchiveProviderTests.cs`, `InternetArchiveLiveTests.cs` |
| Machine declarations, and one test per package that fails when a `[Machine]` class lacks one | Apple II (7 classes), Mac Classic (4), Mac IIci (1), PC/AT (3) |

Facts measured on archive.org for this slice: two title words give 70 hits for Lode Runner with
and without an explicit AND; `size` in the metadata is a string; `year` is sometimes a number,
sometimes missing with only `date` present; md5 is always 32 lowercase hex digits; an item's
archive files are the `source: derivative` thumbnails, the "Item Tile", the torrent and four
"Metadata" files.

Downloads land in `<machine home>/Downloads/<site id>/<site-relative path>`; a writable disk is
copied to the machine's declared Disks folder before mounting. Index files live in
`<RetroCore root>/Cache/MediaCatalogue` and are rebuilt after seven days or `media.refresh`.

## What this is

A machine-independent way to search web archives for software images (tapes, floppies,
cartridges, hard-disk images), download the chosen file into the machine's media folder,
and mount it in a storage slot. The UI is a thin view over a NuGet package; nothing about
sites, protocols or file formats lives in the Avalonia or SDL2 hosts.

## What exists already and is reused (verified in the tree 2026-10-31)

| Thing | Where | Role here |
|---|---|---|
| `IStorageMountable`, `StorageSlotDescriptor` | `RetroCore.Abstractions/src/Storage` | The mount target. A slot says its media category and the file extensions it takes. |
| `ITapeDeck` / `ITapeDeckMachine` | same | Tape counter after a cassette mount. |
| `DropClassifier` | `RetroCore.Hosting/src/Drop` | Picks slot + first free unit from a file name, size and the machine's slots. Also handles cartridges (`ICartridgeMachine`) and programs (`IProgramLoadable`). This is exactly the "which slot does the downloaded file go to" decision. |
| `RetroCorePaths` + `[MediaDirectory]` | `RetroCore.Abstractions/src/Paths` | Per-machine `Media/<Tapes|Disks|Cartridges>` folders. Downloads land here. |
| `[Machine]` attribute (`Id`, `Family`, `Tags`) | `RetroCore.Abstractions/src/Machines` | Keys for "which sites and which site root serve this machine". |
| `StorageWindow` (Avalonia), `machine.*` mount command (Cli) | `RetroCore.Desktop/StorageWindow.cs`, `RetroCore.Commands.BuiltIn/src/Modules/MachineCommandModule.cs` | The two existing mount surfaces. The online browser mounts through the same `MountFile` call. |
| `WasmRomStager` | `RetroCore.Desktop.Wasm/Host` | Only place that fetches over HTTP today (and it is async, browser-side). |

No non-test package talks HTTP today. `HttpClient.Send` (synchronous) exists in .NET and fits
the no-async rule.

## The sites, as verified by hand (curl, 2026-10-31)

| Site | Machines | Shape | Verified |
|---|---|---|---|
| World of Dragon archive, `archive.worldofdragon.org/browse/index.php` | Dragon 32/64, CoCo 1/2/3 | Directory tree. `POST action=files&dir=<path>` returns JSON: `files{ basename, is_dir, ext, filesize, url_path }`. Download = `browse/` + url-encoded `url_path`. No search; browse publisher → title. Title folders carry `.cas`/`.dsk`, `.wav`, cover scans, screenshots. Roots `downloads/Software/Dragon` and `downloads/Software/CoCo`. No CORS header. Internal endpoint, may change. | YES, both roots |
| Internet Archive, `archive.org/advancedsearch.php`, `/metadata/<id>`, `/download/<id>/<file>` | Apple II (`softwarelibrary_apple`, 32 131 items), Mac (`softwarelibrary_mac`, 480), DOS (`softwarelibrary_msdos`, 23 217); many more collections exist | Search-first JSON. Metadata gives per-file `name, size, md5, format`. Many items are zips or non-mountable formats, so the file list must be filtered against the slot extensions. | YES, all three collections and the metadata call; BUILT in slice 2 |
| Asimov mirror (Apple II) | Apple II | Plain directory listing plus `site_index.txt` catalogue files | NOT verified: the index URL answered 302, not followed yet |
| PCjs diskette archive (GitHub) | IBM PC | GitHub repo with a JSON catalogue; images may need conversion from PCjs JSON | NOT verified |

The important point: these are **three different shapes** (tree-browse, search-first, flat
text index). The design has to let each site answer "search" and "browse" in its own way
behind one contract, and the UI must work when a site can only do one of the two.

## Layering (where the code goes)

```
Hosts (Avalonia MediaPickerWindow, SDL2 overlay later)      thin: list, filters, buttons
Cli.BuiltInCommands  media.search / media.browse / media.get / media.mount
                    │
Emulation.Media.Catalogue (NEW)       registry, merged search, download cache, zip unpack,
                                      slot pick (DropClassifier), mount through IStorageMountable
   ├─ providers: WorldOfDragon, InternetArchive, DirectoryIndex (Asimov-style), PCjs
   └─ machine→site map: embedded defaults + user-editable file
                    │
Emulation.Abstractions (contract only)  IMediaCatalogueProvider, MediaCatalogueItem,
                                        MediaCatalogueQuery, progress delegate
```

### Contract (Abstractions)

```csharp
public interface IMediaCatalogueProvider
{
    string SiteId { get; }            // "worldofdragon", "internetarchive", ...
    string DisplayName { get; }
    MediaCatalogueCapabilities Capabilities { get; }   // Search, Browse, Artwork, Checksums
    bool ServesMachine(MachineAttribute machine, out MediaCatalogueRoot root); // from the map
    MediaCatalogueFolder Browse(MediaCatalogueRoot root, string path);
    MediaCatalogueItem[] Search(MediaCatalogueRoot root, MediaCatalogueQuery query, MediaCatalogueProgress progress);
    void Download(MediaCatalogueItem item, string destinationPath, MediaCatalogueProgress progress);
}
public delegate void MediaCatalogueProgress(string stage, long done, long total);
```

`MediaCatalogueItem` carries: site id, title, publisher, year (parsed from
`Title (1983)(Publisher)[!].cas` names where the site has no fields), relative path, size,
extension, md5 when the site gives one, artwork URLs, and the machine Id the root belongs to.
Everything is synchronous. A host that must not block runs the call on its own worker thread.

### Core package (Emulation.Media.Catalogue)

- **Registry**: finds providers (static list first; `[MediaCatalogueProvider]` attribute scan
  later, same way `[Machine]` is scanned).
- **Merged search**: for the running machine, asks every provider that serves it, in order,
  and merges results with a site badge. A tree-only site answers a search by walking its
  tree once and caching the walk (World of Dragon: publisher → title, two levels).
- **Index cache**: `<machine home>/Cache/media-index-<site>.json` with a fetched-at stamp.
  Refresh on demand or when older than N days (ini key + CLI flag + help, per the runtime
  options rule).
- **Download cache**: `Media/<Category>/Online/<SiteId>/<relative path>`. Never re-download
  a file that is present with the right size (and md5 when known).
- **Zip**: when the chosen file is a zip, unpack to a sibling folder and offer the members
  whose extension matches a slot. `System.IO.Compression` is already in use in the tree.
- **Slot pick**: `DropClassifier.Classify(machine, path, size)` gives slot, unit and kind.
  Disks mounted writable are first copied to `Media/Disks/` so the cache stays pristine.
- **Mount**: `IStorageMountable.MountFile`, or cartridge/program routes, exactly as `DropRouter`.
- **Manners**: one `User-Agent` naming RetroCore, no parallel crawling, lazy per-folder
  fetches, cache everything. These sites are volunteer-run.

### Machine → site mapping

First decided as an attribute on the machine class (2026-10-31), so everything about a machine
stayed in one place. Later the same day Ronny chose to "move them into shipped JSON", and it was
built on 2026-11-01: the links are data like the rest of the catalogue, a machine package says
nothing about websites, and a link can change without touching a machine. The file groups the
machines that share a list:

```json
{ "name": "Dragon 32 and 64",
  "machines": [ "dragon32", "dragon64" ],
  "sources": [ { "site": "worldofdragon", "root": "downloads/Software/Dragon",
                 "description": "World of Dragon software archive, Dragon section" } ] }
```

What the attribute gave for free, a test now does: one per machine package (every `[Machine]`
class has its sources) and `ShippedOnlineSourcesCoverageTests` in the desktop app's tests (every
id in the file is a real machine).

A site id with no registered provider is reported to the user by `media.sites` and the window
header, never dropped silently. CoCo 1/2/3 compatibility is not in any listing; the user picks.

## UI model (the real question)

Two pure models and one mix:

1. **Site first, then browse.** Pick a site, get its tree or its search box. Simple, honest
   about each site's shape, but the user has to know which site has what, and Dragon users
   would click into World of Dragon every time.
2. **One merged index.** Everything pre-indexed into one searchable list. Great for the
   World of Dragon tree and the Asimov text index. Impossible for the Internet Archive
   (32 131 Apple items, search-only API), so it would either exclude IA or stage a long
   crawl.
3. **Hybrid (recommended).** One window per machine with one search box and filter chips
   (site, media type tape/disk/cart, extension). Each provider answers the search its own
   way: IA queries live, World of Dragon searches its cached tree walk, Asimov its cached
   index. A "Browse" side panel shows the tree for sites that have one. Rows: site badge,
   title, publisher, year, type, size, thumbnail when the site has artwork. Buttons:
   Mount (slot/unit pre-picked by `DropClassifier`, changeable), Download only, Open folder.

The hybrid is the only one that works for all three site shapes without pretending.

## Hosts

- **Avalonia**: `MediaPickerWindow`, opened from Mount and Change in the Storage window and from
  "Insert from file…" in the Cartridge window. There is no menu entry. Pure view; worker thread +
  progress delegate; theme via ThemeManager brushes (see skill retrocore-avalonia-ui).
- **Cli**: `media.search <text>`, `media.browse [path]`, `media.get <n>`, `media.mount <n>
  [slot:unit]`. Gives headless tests and MCP for free.
- **WASM**: World of Dragon sends no CORS header, so the browser host needs a proxy. Out of
  scope for slice 1; stated here so nobody is surprised.

## Tests (unit tests only)

- Provider parsers against recorded JSON fixtures (one World of Dragon folder listing, one IA
  search page, one IA metadata reply) — no network in the suite.
- Name parser: `Monsters & Magic (1983)(Dragon Data Ltd)[!].cas` → title, year, publisher,
  flags.
- Merge + filter + cache age logic with a fake provider.
- Slot pick: a `.cas` on Dragon 64 goes to `tape` unit 0; `.dsk` to `disk`; `.rom`/`.ccc` to
  the cartridge route.
- One `[Explicit]` live test per site that hits the real endpoint, never in plain `dotnet test`.

