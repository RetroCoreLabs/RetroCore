# Online media catalogue — specification (what it does, how, and why)

Written 2026-10-31, when the catalogue, the picker, ratings, CPU families, the shipped pack, the
Activity tab and the Metadata window were all built and tested. This is the document to read
first. The others hold the history and the evidence:

- `online-media-catalogue-DESIGN.md` — the decisions in the order Ronny made them, slice by slice.
- `online-media-sources-RESEARCH-2026-10-31.md` — every site checked, per machine.
- `online-media-briefs-and-ratings-ANALYSIS-2026-10-31.md` — the two outside briefs point by
  point, the ratings sources, the measured numbers, and the open questions.

Paths below are relative to `Nuget/`.

## 1. What it is for

A user picks a machine, opens the media picker, and finds a game, demo or program on a web
archive, downloads it and mounts it, without knowing where any archive is or what format it
uses. The same code serves every machine. Ronny's rules for it:

- **One generic way for every machine.** No machine has its own window or its own site code.
- **The logic lives in the shared packages, not in the UI.** The Avalonia app only shows what
  the catalogue package answers; the command line and any other host use the same code.
- **Sites come and go, so the links are data.** A machine ships default sites; a user file adds
  or switches them off without a rebuild.
- **Driven by one common JSON file where possible**, editable by hand and in a window.
- **Slow work runs in the background** and everything it does is visible in an Activity tab.
- **Volunteer sites are treated with care**: one request at a time, each site's robots.txt
  obeyed by the program before every request (section 5), results cached, no crawling beyond
  what a list needs.

## 2. The parts and where they live

| Layer | What | Where |
|---|---|---|
| Contract | Release, file, folder, query, capabilities, rating and details types; the provider interface | `RetroCore.Abstractions/src/Media` |
| Catalogue package | Registry, service, providers, metadata, ratings, filters, order, pack, activity log, sources file | `RetroCore.Media.Catalogue/src` |
| Command line | `media.*` commands | `RetroCore.Commands.BuiltIn/src/Modules/MediaCommandModule.cs` |
| Desktop app | Picker, Online tab, Activity tab, Sites window, Metadata window | `RetroCore.Desktop` (`MediaPickerWindow.cs`, `OnlineMediaPanel.cs`, `OnlineReleaseRow.cs`, `MediaActivityPanel.cs`, `MediaSourcesWindow.cs`, `MediaMetadataWindow.cs`) |
| Shipped sites | Which archives each machine's software comes from, by `[Machine]` id | `RetroCore.Media.Catalogue/src/Sources/online-sources.json` (embedded), read by `ShippedOnlineSources`; one test per machine package and a coverage test in the desktop app |

Why one package for every provider: the providers share the transport, the cache, the index
file, the download check and the activity log. Splitting them would copy that code.

## 3. Data model

- **`MediaCatalogueItem`** — one release: site id, root, path on the site, title, publisher,
  year, flags, category, cover picture, the single file when a release is one file, the known
  file extensions (`null` = not looked at yet), and **`Details`**.
- **`MediaReleaseDetails`** — what the metadata and ratings add: emulator name, machine model,
  CPU, rating, genres. Empty fields mean "not known", never a guess.
- **`MediaRating`** — score 0 to 100, number of votes, database, the database's own score
  (LaunchBox stars 0 to 5), the database's id. A title with no votes has no rating at all.
- **`MediaCatalogueFile`**, **`MediaCatalogueRelease`**, **`MediaCatalogueFolder`** — files of a
  release, with size and md5 when the site gives them; folders for browsable sites.
- **`MediaCatalogueCapabilities`** — what a site can do: browse, search, pictures, checksums,
  indexed. The picker offers only what the site has.

Items are immutable. Filling in details makes a copy (`WithDetails`, `WithExtensions`).

## 4. Sites

### 4.1 Provider shapes

| Site id | Shape | Kept index | Notes |
|---|---|---|---|
| `worldofdragon` | Tree of folders over a JSON POST | yes | Dragon and CoCo; title folders typed as they are listed |
| `internetarchive` | Search API, item metadata, downloads; archive members | no | `emulator_ext` types each item; one retry after 2 s on a 502 or an empty reply; a 7z or zip on the archive is unpacked by the archive itself |
| `bbcmicro` | Search pages scraped | no | at most 3 pages a search. **Its robots.txt forbids every robot** (`User-agent: *` then `Disallow: /`, read 2026-11-01; only named search engines are let in), so the program's robots check refuses it |
| `folderindex` | A plain web folder listing, or a text file listing every path, or a tree index (folder lines, then the names in each) | yes | Color Computer Archive, Asimov mirror, Tiki-100 disks, IRATA, VTDA, the zimmers Commodore tree, bitsavers; a pause between folders |
| `listpage` | One HTML page of links, or one or more CSV files; the layout is found from the page and only the gaps are settings (`layout`, `base`, `pages`, `separator`, `path`, `title`, `group`, `extensions`, `pause`) | yes | Stairway to Hell (BBC Micro), the SidecarTridge floppy database (Atari ST); a pause between list files |
| `demozoo` | JSON API with platform and type filters | yes | takes an `apikey` parameter; links point to other hosts |
| `archive` | A whole-site zip the user downloaded and imported, unpacked on this computer | in its own folder | no network at all; the root is the folder name under `Media/Archives`; see "Downloaded archives" below |

**Downloaded archives** (asked for 2026-11-01). A site whose robots.txt forbids programs may
still offer everything as one zip for people: bbcmicro.co.uk's Links page has
`BBCMicroDiscs.zip` (49 MB, every disk under its original disc name, plus `index.html`, a
table of 4 559 games). The program never fetches such a zip. The user downloads it in a
browser and picks it with **Add a downloaded archive** in the Sites window; then
`MediaArchiveImport.Import` (catalogue package, run on a worker thread):

- checks every member path first (none rooted, none climbing out with `..`, none landing
  outside the folder) and the total size (at most 16 GiB), so a bad zip unpacks nothing;
- unpacks the whole zip, folders kept, into `Media/Archives/<zip name>` under the RetroCore
  root, through `.part` files; a file already there with the right size is left alone;
- finds the zip's own table: of its HTML pages and CSV files, the one with the most cells in
  one column naming a member by file name. Its header names title (with a separate article
  column such as "title article" put in front), publisher, year and genre. One release per row
  that names a file the zip holds (a disk with two games is two releases); rows with no file
  and file names the zip lacks are counted and named; media files no row names, and every file
  of a zip with no table, are listed by their names;
- writes the releases to `retrocore-archive.json` in that folder, never to the cache, so
  clearing the cache cannot lose an import.

Then `MediaCatalogueService.AddImportedArchive` adds an `archive` source for every machine the
metadata puts on the same platform (one import serves all five BBC models), saves the user's
sources file and reloads, so it is listed at once and on every later start.
`ArchiveFolderProvider` reads the folder's list; a "download" copies the file out of the folder
into the machine's downloads like any site, so a writable disk never changes the imported copy.
Measured on the real zip (2026-11-01): 4 143 files, 4 144 releases on 4 141 disks, 414 rows
with no file, one name missing (`Disc106-ReptonTheLostRealmsD.ssd`), 7.9 s. Tests:
`MediaArchiveImportTests` (an excerpt of the real table; [Explicit] `Import_TheRealBbcArchive`
for the whole zip) and `MediaSourcesWindowTests.ImportArchive_AddsItForEveryBbcModel_AndShowsWhatItLists`.

Every call is **synchronous** (`async` is banned in this codebase). A host calls the slow ones
on its own worker thread and posts the result to its UI thread.

### 4.2 Which sites a machine has

1. The shipped defaults: `Sources/online-sources.json`, an embedded resource of the catalogue
   package, read once per process by `ShippedOnlineSources.LoadShipped()`. Groups of machines
   share a list of sources; a machine is named by its `[Machine]` id:

```json
{ "version": 1,
  "groups": [
    { "name": "Dragon 32 and 64", "machines": [ "dragon32", "dragon64" ],
      "sources": [ { "site": "worldofdragon", "root": "downloads/Software/Dragon",
                     "description": "World of Dragon software archive, Dragon section",
                     "params": { }, "about": "why it is there, what was measured" } ] } ] }
```

   Until 2026-11-01 these were `[OnlineMediaSource]` attributes on the machine classes; Ronny
   decided on 2026-10-31 to "move them into shipped JSON", so a machine package says nothing
   about websites. Each attribute's comment became the entry's `about`. A missing or broken
   resource throws `InvalidDataException`: it is a build mistake, and every machine would
   otherwise quietly have no sites. Three tests hold the file to the machines: one per machine
   package (every `[Machine]` class has its sources, by site and root), and two in the desktop
   app's tests (every id in the file is a real machine; in a package where any machine has
   sources, all of them do, except Sun4m, whose one source is disk images made for the LX).
   `MediaCatalogueRegistry.UseShippedSources` swaps the list for a test with fake machines.
2. The user's file `Media/online-sources.json` under the RetroCore root, laid over the defaults:

```json
{ "sources": [
  { "machine": "dragon32", "site": "internetarchive", "root": "collection:softwarelibrary_coco2",
    "description": "CoCo on the archive", "enabled": true,
    "params": { "pause": "2" } }
] }
```

- `machine` is the `[Machine]` id, or `*` for every machine. `enabled: false` on an entry that
  matches a shipped one switches that one off. `params` are handed to the provider
  (`UseParameters`); a provider rejects a parameter it does not take, with its name.
- A broken file is reported and treated as empty; it is rewritten only when the user saves.
- A site id that no provider has is shown in the Online tab, never dropped quietly.
- The **Sites** window edits this file: add, switch off, remove, open the file. Adding works
  out the site by itself (asked for 2026-11-01: "as automatic and user friendly as possible"):
  the user pastes an address and presses **Find**, and `MediaSiteFinder` (catalogue package)
  reads it once and picks the reading that finds the most media files:
  - an Internet Archive `details/<id>` address is the collection `collection:<id>`;
  - a web folder listing is a `folderindex` at that folder;
  - an HTML page that links media files is a `listpage` of links;
  - text rows split by a separator, one column naming media files, is a `listpage` in CSV, and
    the explanation says which separator and which columns it took;
  - text lines of paths with no separator are the site's index for a `folderindex`.
  The window then shows the shape, the root, one labelled box per setting of that shape (with
  its help, from `MediaSiteFinder.ParametersOf`), the reading in plain words and the first 20
  releases. Any box can be changed and **Preview** looks again. **Add** puts the settings to the
  shape first (`MediaSiteFinder.CheckSettings`) and refuses what it would refuse, then saves
  only the boxes that are filled in. Find and Preview run on providers and a cache folder of
  their own, so a look changes nothing the program uses, and on the program's transport, so
  robots.txt is obeyed. Tests: `MediaSiteFinderTests` on the real pages, and
  `MediaSourcesWindowTests` (headless, by clicks) for Find, Preview, Add and a refused setting.

3. Values for a whole site, set by the host program. The RetroCore app passes the user's own
   Demozoo key (Demozoo's API needs one from 1 November 2026; none is shipped), in this order:
   `--demozoo-key <key>` for one run, else the `demozoo-key=` line of
   `%AppData%\RetroCore\preferences.txt` (set in Settings, Machines page, "Demozoo key", stored on Save). It calls
   `MediaCatalogueRegistry.SetHostSiteParameter("demozoo", "apikey", key)` once at start-up;
   `CreateDefault()` copies the value into the app's registry (`UseHostSiteParameters`), and
   every Demozoo source then carries it under its own params. An `apikey` in an entry of the
   user's file for the same site and root wins over it. A registry a test builds never takes the
   host's values, and the host sets none under the headless tests, so a test never sends a real
   key. `DemozooProviderTests` checks the value reaches the request, that the entry's key wins,
   and that only the app's registry takes it.

## 5. Index, cache, downloads

- Cache folder: `Cache/MediaCatalogue` under the RetroCore root, shared by all machines. One
  index file per site and root (`<site>-<root with odd characters as _>.json`), so machines that
  use the same collection share it.
- An index is **built when the picker opens**, never in a constructor, so tests stay offline.
  `BuildIndex` hands over partial lists after every folder, which is why the list grows on
  screen while it loads.
- An index is never expired by age. It records when it was checked and what each folder looked
  like (for World of Dragon, each folder's `mtime`). **Check for updates** lists the sites again
  and changes only what changed. The picker runs that check weekly by itself.
- Downloads go to the machine's `Downloads/<site>/<path on the site>` folder; `..` in a site's
  path is replaced so nothing lands outside it. The md5 is checked before the file is renamed
  into place when the site gives one. A writable disk is copied to the machine's Disks folder
  before mounting, so the download stays as it came.
- Zips are opened with `MediaArchiveExtractor`: each member's file name only, so a `../` path
  cannot leave the folder. A single `.gz` holds one file, named by the gzip without `.gz`; it is
  listed as that file (`Game.d64.gz` is a d64) and unpacked beside the gzip after the download.
  A downloaded zip is not limited in size; an imported whole-site archive is (16 GiB, section
  4.1). There is no 7z, tar (`.tar.gz`, `.tgz`) or lzh reader.
- **robots.txt is obeyed in the program** (`RobotsTxt`, `RobotsTxtPolicy`), by RFC 9309. The
  transport follows redirects itself and puts every address on the way to the site's robots.txt
  before asking it, so a download sent on to another host is checked there too. Each site's file
  is fetched once and kept 24 hours; a missing file (HTTP 4xx) allows everything; a server error
  or no answer refuses everything for five minutes, as the RFC says. A refused request fails
  with `RobotsTxtRefusedException`, which names the rule, and shows in the Activity tab.
  Crawl-delay is not part of the RFC and is not read; the folder index's `pause` setting holds a
  site's asked-for pause.

## 6. Typing: what kind of media a release holds

No table per machine. `MediaTypeMap.FromMachine(machine)` builds "extension to kind" (tape,
disk, cartridge, hard disk, program) from what the machine itself declares: its storage slots,
cartridge port and program loader. A release's extensions come from the site's reply when it
has them (Internet Archive `emulator_ext`, bbcmicro's `.ssd`), or are learnt when its folder is
listed. The background **typer** lists untyped releases one request at a time, the rows on
screen first, and records what it finds in the index. Badges show the kind; kinds the machine
cannot use are grey.

## 7. The shared metadata (`media-metadata.json`)

Shipped inside the catalogue package (`src/Metadata/media-metadata.json`, an embedded
resource); the user's `Media/media-metadata.json` under the RetroCore root is laid over it
entry by entry: an entry with the same name replaces the shipped one, a new one is added.

```json
{
  "ratingsDatabases": [ { "id": "launchbox", "name": "LaunchBox Games Database",
    "download": "https://gamesdb.launchbox-app.com/Metadata.zip",
    "autoDownload": true, "refreshDays": 30, "retryHours": 24 } ],
  "cpuFamilies": [ { "family": "68k", "cpus": [ "68000", "68010", "68020", "68030", "68040" ] } ],
  "emulators": { "pce-macplus": { "model": "Macintosh Plus", "cpu": "68000" } },
  "platforms": [
    { "name": "Compact Macintosh", "machines": [ "macclassic", "mac128", "mac512", "macse" ],
      "cpu": "68000", "ratings": { "launchbox": "Apple Mac OS" } }
  ]
}
```

- **CPU families** list their CPUs oldest first. `MediaMetadata.Fit(releaseCpu, machineCpu)`
  answers *runs*, *needs a later CPU*, *other CPU family*, or *unknown* when either CPU is in
  no family. Nothing is guessed from a title.
- **Emulators** turn the name a site gives (the Internet Archive names the emulator its page
  runs an item in) into a model and a CPU.
- **Platforms** group machines, give their CPU and their name in each ratings database.
- **Ratings databases** say where each database is fetched from, whether the picker may fetch
  it by itself, how many days a copy is used, and how many hours a failed try waits (section 8).
  A user entry with the same id replaces the shipped one, so `"autoDownload": false` in the
  user's file switches the fetching off.
- A user file that is not valid JSON is an error line in the Activity tab, and the shipped
  metadata is used until it is fixed.
- The **Metadata** window edits only the user's entries (section 10).

Why a file and not code: Ronny asked for "one common json metadata, editable". Platform names
in a ratings database and CPU lists change more often than code should.

## 8. Ratings

- **Source: the LaunchBox Games Database download** (`Metadata.zip`, about 110 MB, one 517 MB XML
  file inside). Chosen because it is one public file with a community rating, a vote count,
  genres, years and alternate names for 190,154 games, and needs no account. IGDB needs a Twitch
  application per user; MobyGames was not checked. No licence page for the LaunchBox data was
  found.
- **Never shipped; each copy fetches it itself.** Ronny, 2026-10-31: "either autodownload or
  skip". `MediaCatalogueService.EnsureRatings(force, progress)` reads the `launchbox` entry of
  `ratingsDatabases` (section 7), downloads the file to
  `Cache/MediaCatalogue/ratings/launchbox/Metadata.zip.part`, renames it, imports it, and deletes
  the zip whether the import worked or not. 109 MB is never kept on the user's disk. The state
  file `fetch-state.json` beside the ratings files holds the last success, the last try and its
  error. A fetch is due when the database was never fetched, when the copy is older than
  `refreshDays` (30), or when the last try failed more than `retryHours` (24) ago. The try is
  written before the download starts, so a crash or a killed program also waits the retry
  hours. One fetch at a time per process (`Busy` otherwise). Results: `Imported`, `NotDue`,
  `Off` (no entry, no link, switched off, no cache or transport), `Busy`, `Failed`.
  The download is logged to the Activity tab every 10 MB. Measured on the real file
  2026-10-31: 104 MB in 1.7 s, import 3.8 s.
- **Who fetches:** the picker, on a thread of its own after its first index build, once per
  picker and never after the picker has closed; the rows on screen are filled in again when the
  ratings arrive. Also the Metadata window's *Download ratings now* and the command
  `media.ratings.download [--force true]`; both fetch even when the copy is new enough.
- **The HTTP timeout and a slow line, measured:** `HttpClient.Timeout` (2 minutes) stops at the
  headers when the body is read as a stream: a body read for 2.5 s against a 1 s timeout
  finishes (`HttpMediaCatalogueTransportTests`). So a slow line can finish the 109 MB file. A
  server that stops sending would then block the read for ever, so the transport has a
  watchdog: no byte for one timeout period closes the response and the read fails with an
  `IOException`. This holds for every download, not only the ratings. A body shorter than its
  `Content-Length` is also a failure.
- **Import:** `LaunchBoxRatingsImporter.ImportForMetadata(zip, metadata, cache)` reads the XML as a
  stream (never all in memory), keeps only the platforms the metadata names a LaunchBox name for
  (a name shared by several platforms is read once), and writes one file per platform:
  `Cache/MediaCatalogue/ratings/launchbox/<platform>.json`. It returns what it wrote and which
  names LaunchBox does not have. Measured on the real download: 3.8 s, 10 files, 3.7 MB.
  The command `media.ratings.import <zip>` and the Metadata window's Import button both call it
  (the window through `MediaCatalogueService.ImportLaunchBoxRatings`, which logs every step).
- **Matching a release to a game:** both titles are cleaned the same way (accents and bracketed
  parts dropped, `&` read as "and", punctuation dropped, a leading or trailing "The" dropped).
  When both have a year they must be at most one year apart; with no year the cleaned title
  must be the only one of that name. When several match, the one with the most votes wins. A
  doubtful match gives no rating rather than a wrong one.
- **Filling in:** the service fills each release as it hands it out (`Enrich`): CPU from the
  emulator name, rating and genres from the ratings file. Filling only adds what is missing, so
  after a metadata or ratings change the picker builds its lists again rather than refilling
  what is on screen. The one exception is the picker's own first ratings fetch: the rows on
  screen had no ratings at all, so filling them in again adds exactly what came.

## 9. Filters and order

- Filter groups (`MediaReleaseFilter`): kind, category, publisher, decade, **rating** (whole
  stars), **genre**, **CPU**. A group shows only when a release on the list fills it.
- Orders (`MediaReleaseOrder`, `MediaReleaseSort`): as listed, title, year, **rating** (best score
  first, then more votes, unrated last), **category then rating** (best first within each
  category), publisher. The sort is stable, so equal releases keep the site's order.
- `media.search --sort` takes the same orders; its table has Rating and CPU columns.

## 10. The desktop app

- **Media picker** (`MediaPickerWindow`): opened from Storage Mount/Change and from cartridge
  insert. Tabs: *This computer*, *Online* (when the machine has a site), *Activity*. OK and
  Cancel at the foot; OK is off until something that can be used is chosen.
- **Online tab** (`OnlineMediaPanel`): search box, site box, browse toggle, sort box; a grid with
  title, kind, year, publisher, category, and Rating, Genre and CPU columns when filled; the
  filter bar; a details pane. Buttons: Use, Save to media folder, Download only, Check for
  updates, Sites…, Metadata….
- **Activity tab** (`MediaActivityPanel`): the catalogue's log (4000 lines, the oldest dropped),
  written from any thread: every search, index build, page listed, update check, download,
  import, and every site that failed with its error. Errors in red; chips for everything / all
  but progress lines / errors only; copy and follow. A new line posts one redraw to the UI
  thread and lines that arrive before it runs are folded into it, so a busy refresh costs one
  grid update per UI pass and an idle log costs nothing. It does not use a timer: the headless
  test platform never fires one.
- **Sites window** (`MediaSourcesWindow`): section 4.2.
- **Metadata window** (`MediaMetadataWindow`): this machine's platform (name, machine ids, CPU,
  LaunchBox name), the emulator names and the CPU families, each list showing shipped and the
  user's entries marked; Save writes the user's file, "Use the shipped one" / "Remove yours"
  bring the shipped entry back. *Download ratings now* fetches and imports the ratings database
  on a worker; the ratings line says when it was last downloaded and why the last try failed.
  *Import LaunchBox Metadata.zip…* imports a download the user already has; *Rebuild this
  machine's indexes* drops the indexes so the picker walks the sites again. Every change makes
  the picker start its catalogue work again.

## 11. Command line

| Command | Does |
|---|---|
| `media.sites` | the attached machine's sites |
| `media.search [words] [--sort ...]` | search; numbered hits with Rating and CPU columns |
| `media.browse`, `media.files`, `media.get`, `media.mount` | browse a folder, list a release's files, download, download and mount |
| `media.refresh` | forget the cached indexes |
| `media.ratings` | which ratings file the machine is rated from, and how many titles it has |
| `media.ratings.import <zip>` | import the LaunchBox download for every platform the metadata names |
| `media.ratings.download [--force true]` | fetch the LaunchBox download from the link in the metadata, import it, delete it; says "Not due" when the copy is new enough |
| `media.pack [--out path] [--noindex true]` | build every machine's indexes and write the catalogue pack |

## 12. The shipped catalogue pack

- `media.pack` builds the index of every machine's every site and zips the cache's index
  files with a `pack.json` into `media-catalogue-pack.zip`. The `ratings` folder is never
  packed: ratings are fetched by each copy (section 8).
- At start the app's registry seeds an empty cache from a pack beside the program
  (`MediaCataloguePack.Seed`). It only fills gaps: it never replaces a file the user has, and
  refuses any path that would land outside the cache. Errors are logged, never thrown.
- The seeded indexes carry their check date, so the weekly update check brings an old pack up
  to date for each user. A new user's first search is answered from disk.
- **The release tool:** `src/tools/MediaPackBuilder` (`media-pack-builder.exe`) builds the
  pack outside the program, with `--out`, `--cache`, `--machines`, `--noindex` and
  `--demozoo-key`, each also a key in `MediaPackBuilder.ini` and a line in `--help`. It builds
  from the shipped sources only, never the user's own file. A failing site is listed and
  skipped; the exit code is 0 (all built), 1 (pack written, some sites failed) or 2 (bad
  options, unknown machine, no pack). Both it and `media.pack` call
  `MediaCataloguePack.BuildIndexes` and `MediaCataloguePack.Build`.
- **Only sites with an index are packed.** A search site (the Internet Archive,
  bbcmicro.co.uk) is asked on every search and keeps no index, so the pack holds nothing of it.
  The Mac models, the PC/AT models and the SPARCstation LX have only Internet Archive sources,
  so the pack does nothing for them; the tool's report names such sites "searched on the web
  (nothing to pack)".
- **Measured 2026-11-01**, every machine in the shipped list (34), empty cache, no Demozoo key:
  10.5 minutes, 12 index files (7.4 MB on disk), a 910 KiB pack, no site failed. Demozoo
  answered without a key on that date. Most of the time is Demozoo's C64 list (429 s) and the
  other Demozoo lists (0.2 to 57 s each); World of Dragon and the folder indexes took 0.1 to
  22 s each.
- **Shipping it:** `RetroCore.Desktop/build.bat` takes the pack as an optional second
  argument and copies it beside `retrocore.exe` in `publish`. The publish itself never builds
  a pack, because that walks every site. RetroCore's own repository is on Azure DevOps, so no
  GitHub Action builds it.

## 13. Threads

- The machine runs on one thread; the catalogue never touches it except through the storage
  slot calls when mounting.
- Index builds, update checks, the typer, downloads, imports and the ratings fetch run on
  background `Thread`s started by the host. Results go back with `Dispatcher.UIThread.Post`.
- The activity log is locked internally and raises its event on the writing thread; listeners
  must only mark themselves stale there.

## 14. Tests

- `RetroCore.Media.Catalogue/tests` (218): every provider parsed from real
  recorded replies in `tests/Fixtures` through a fake transport; metadata, ratings, filters,
  order, pack, sources file. A plain `dotnet test` never needs the network. Live tests and the
  real LaunchBox import (`LaunchBoxRealDownloadTests`, given the zip as the `launchboxZip`
  test-run parameter) are `[Explicit]`, as is the real fetch
  (`EnsureRatings_TheRealDownload_FetchesImportsAndDeletesTheZip`). `MediaRatingsFetchTests`
  covers due, retry, switched off and the zip being deleted on a fake transport;
  `HttpMediaCatalogueTransportTests` runs the real transport against a local server that sends
  slowly, and one that stops sending.
- `RetroCore.Commands.BuiltIn/tests/MediaCommandModuleTests.cs`: the commands' output.
- `tools/MediaPackBuilder/tests` (7): every option is a flag, an ini key, a help line and a
  line in the sample ini; the command line wins; a mistyped option is an error; `--noindex`;
  exit codes 1 and 2; a machine with only search sites is reported as searched. No test
  reaches the network.
- `RetroCore.Desktop.Tests/Avalonia/MediaPickerWindowTests.cs` and
  `MediaMetadataWindowTests.cs`: headless windows, asserting rows, columns, filter groups, sort
  order, the Activity tab's rows and colours, and what the Metadata window writes.
- One `<Package>OnlineMediaSourceTests.cs` per machine package: every `[Machine]` class has its
  sources in the shipped JSON. `ShippedOnlineSourcesCoverageTests` in the desktop app's tests:
  every id in the JSON is a real machine, and no variant in a package with sources is left out.
  `OnlineSourcesFileTests` parses the shipped format and pins the file's 13 groups and 91 pairs.
- Each new test was shown to fail with its fix taken out before it was kept.

## 15. Not built, and why

- **No cancel** (no `CancellationToken` anywhere), **no extraction size limit**, **no 7z or tar**
  (a single `.gz` is read).
- **No SID music path, no multi-disk swap model, no page link the user can open.**
- **No per-title requirements** (RAM, TOS, OS version, graphics): no site checked gives them in a
  form that can be read.
- **Assembly64** needs its own client id; **PCjs** stores disks only in its own JSON format and
  needs a converter; **Macintosh Garden** and **Macintosh Repository** forbid robots;
  **zimmers.net** forbids fetching its files (a mirror that allows it is used instead);
  **bbcmicro.co.uk** forbids every robot; **GNO** asks to be contacted first.
- **The Internet Archive has no PowerPC Mac titles and no site gives a PC CPU per title**, so the
  CPU filter does real work only for 68k Macs today.
- The WASM host needs a proxy, because World of Dragon sends no CORS header.

## 16. Open questions for Ronny

Answered 2026-10-31 (the options are in `online-media-briefs-and-ratings-ANALYSIS-2026-10-31.md`):

- **The pack** is made by a small MediaPackBuilder tool before a release (built: section 12).
- **LaunchBox ratings** are never shipped: each copy fetches them, or goes without (section 8, built).
- **The site links** move from the `[OnlineMediaSource]` attributes into a shipped JSON file
  (built: section 4.2).
- **Contacts:** Ronny sends the Assembly64 client-id mail, asks Macintosh Garden for a dump and
  GNO for permission, and gets a Demozoo key on his own account.
