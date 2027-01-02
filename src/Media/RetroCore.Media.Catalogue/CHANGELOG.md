# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added

- **Free ROMs are fetched from their projects.** `FreeRomDownloader` fetches the files a machine names with
  `MachineFreeRomAttribute`, checks size and SHA-256 and puts them in the machine's ROM folder. It refuses any other
  bytes and never overwrites a file.
- **The pick request carries the target's own check of each file.** `MediaPickRequest.FitCheck`
  (a `MediaFitCheck` delegate) and `ProblemWith(path)`; `ForSlot(machine, slot, unit)` wires it
  to the machine's `IStorageMountable.MediaProblem`. A picker marks a file the drive cannot read
  before the user chooses it, with the machine's reason.

### Fixed

- **`HttpMediaCatalogueTransport` can be made in a web browser** (2026-12-29). It threw while it was made, and
  that took every command of the web page with it. A request there fails with the reason.
- **A SCSI target lists the media of its kind** (2026-12-28). A target takes a hard disk, a tape or a
  CD-ROM; the picker listed the hard disk folder whatever was chosen, called every CD-ROM release a hard
  disk, and copied a downloaded CD-ROM to the hard disk folder, where the machine refused it.
  `MediaPickRequest.ForSlot` takes the chosen kind; without one the request has the folders and extensions
  of all kinds (`Categories`, `Takes`, `CategoryOf`, `DescribeKinds`).
- `MediaCatalogueService.Ratings` no longer says "no ratings" to one thread while another is reading
  the ratings file, and a ratings import that ends meanwhile is not forgotten.

### Changed

- **The site links are shipped JSON, not machine attributes.** `Sources/online-sources.json`
  (an embedded resource) lists 13 groups of machines and their sources: 91 machine-source
  pairs, exactly what the `[OnlineMediaSource]` attributes held, each with the comment that
  stood above its attribute kept as `about`.
  `ShippedOnlineSources` reads it (`LoadShipped`, `Parse`, `ForMachine`), and
  `MediaSourceDeclaration` is one entry (site, root, description, params, about). A machine is
  named by the `Id` of its `[Machine]` attribute. The machine packages (Apple II, Atari ST, BBC
  Micro, C128, C64, CoCo, Dragon, compact Mac, Mac IIci, PC/AT, Sun4m LX, Tiki 100, ZX Spectrum)
  no longer carry any site link.
- **`MediaCatalogueRegistry.GetSourcesFor` takes a machine id too**, and lays the user's file
  over the shipped list the same way as before. `DeclaresSources` is now an instance method,
  since the answer depends on the registry's list. `UseShippedSources` replaces the list, for
  tests with fake machines.
- **`MediaCatalogueSource.Declaration` is a `MediaSourceDeclaration`**, and `Parameters` is
  its params map.

### Fixed

- **A download that stops mid-file no longer hangs for ever.** `HttpClient.Timeout` stops at the
  headers when the body is read as a stream (measured: a body read for 2.5 s against a 1 s
  timeout finishes), so a server that went quiet blocked `GetToStream` with no end. A watchdog
  now closes the response after one timeout period with no byte, and the read fails with an
  `IOException`. A body shorter than its `Content-Length` is a failure too.
- **The catalogue pack no longer carries the ratings files.** LaunchBox ratings are fetched by
  each copy, never shipped.

- **`UntypedBacklog` hands out filled-in releases.** It returned the raw site copies, so when a
  host typed one in the background and put the typed copy on screen, that release lost its
  rating, genres and CPU.
- **An Internet Archive root of several terms is put in brackets** before the software filter.
  A root such as `a OR b` searched "b and software, a optional" instead of "a or b, and
  software".

### Added

- **Index building by machine id.** `MediaCataloguePack.BuildIndexes(MediaCatalogueRegistry,
  IReadOnlyList<string>)` builds the indexes of the machines named by `[Machine]` id, as the
  shipped `online-sources.json` lists them; the overload taking machine types now maps them to
  ids and calls it. A site the registry does not know is an error in the activity log and a
  failure in the result, not a silent skip. The release tool `src/tools/MediaPackBuilder`
  (`media-pack-builder.exe`) uses it to build `media-catalogue-pack.zip` outside the program.
- **A value for every source of a site.** `MediaCatalogueRegistry.UseSiteParameter` gives one
  registry's sources of a site a value under their own; `SetHostSiteParameter` sets one for the
  whole process, which only `CreateDefault()` takes (`UseHostSiteParameters`). The RetroCore app
  passes the user's Demozoo key this way, from `--demozoo-key` or the `demozoo-key` line of its
  preferences. A key in an entry of the user's `online-sources.json` still wins. Demozoo's
  refusal message now names all three places.
- **The ratings fetch themselves.** `media-metadata.json` gains `ratingsDatabases` (id, name,
  download link, `autoDownload`, `refreshDays`, `retryHours`), read into `MediaRatingsDatabase`
  and laid over by the user's file. `MediaCatalogueService.EnsureRatings(force, progress)`
  downloads the LaunchBox `Metadata.zip` when it is due, imports it, deletes the download and
  keeps `MediaRatingsFetchState` (`fetch-state.json`) with the last success, try and error;
  a failure waits its retry hours. `MediaCatalogueRegistry.Transport`,
  `MediaCatalogueService.CacheDirectory` and `HttpMediaCatalogueTransport(TimeSpan)` are new.

- **Editing the media metadata.** `MediaMetadata.LoadUser` reads the user's own file alone;
  `SetPlatform`, `SetEmulator`, `SetCpuFamily` and their `Remove` partners change it, and
  `Save` writes it whole to a side file first. `MediaCatalogueService.ReloadMetadata` and
  `ReloadRatings` make the next list use the files as they are now.
- **`LaunchBoxRatingsImporter.ImportForMetadata`** imports every platform the metadata names a
  LaunchBox name for (a name shared by several platforms is read once) and returns a
  `MediaRatingsImport`: each file written with its title and rated counts, and each name
  LaunchBox lacks. `MediaCatalogueService.ImportLaunchBoxRatings` runs it and writes every
  step to the activity log.
- **Catalogue pack.** `MediaCataloguePack.Build` writes the site indexes and ratings files of
  the cache into `media-catalogue-pack.zip`; `Seed` copies the files a cache does not have yet
  and never replaces one it has. The app's registry seeds from a pack beside the program on
  start, so a new user's first search is answered from disk; the indexes it brings carry their
  check date, so the picker's own weekly update check brings an old pack up to date.
  `MediaCataloguePack.BuildIndexes` builds every machine's indexes in one call.
- **Shared media metadata, one JSON file.** `Metadata/media-metadata.json` ships in the package
  and says, per platform, which machines make it up, their CPU, and the platform's name in each
  ratings database; it also lists the CPU families (68k, PowerPC, x86, oldest first) and what each
  Internet Archive emulator name stands for (`vmac-colormac` is a Macintosh II, 68020). A file of
  the same shape at `Media/media-metadata.json` under the RetroCore root is laid over it entry by
  entry. `MediaMetadata` reads both (`LoadDefault`); `Fit` says whether a release's CPU runs on
  a machine's (`Runs`, `NeedsLaterCpu`, `OtherFamily`, `Unknown`).
- **Model, CPU, rating and genres on every release.** `MediaCatalogueService.Enrich` fills them
  in on each search and index build: model and CPU from the emulator name, rating and genres from
  the platform's ratings index. `MachineCpu` and `CpuFit` give the machine side.
- **Ratings.** `Ratings.MediaRatingIndex` keeps one database's ratings for one platform as a JSON
  file in the cache (`ratings/launchbox/commodore-64.json`) and finds a release's entry by title
  and year: spellings are reduced first ("The Last Ninja" is "Last Ninja, The"), alternate names
  are keys too, and a match is refused when it is not safe (two titles, no year to tell them
  apart). `Ratings.LaunchBoxRatingsImporter` reads the LaunchBox `Metadata.zip` in one streaming
  pass into those files. No ratings data is shipped.
- **Filters and sort orders for CPU, rating and genre.** `MediaReleaseFilter` counts and filters
  three new groups; each is left out when nothing on the list fills it, so a C64 list has no CPU
  filter. `MediaReleaseOrder.Sort` orders by title, year, rating (best first, more votes first on
  a tie, unrated last), category then rating, or publisher, and keeps equal releases in their
  listed order.
- **Internet Archive items carry their emulator name** (`fl[]=emulator`), the field the Mac CPU
  filter rests on.
- **Activity log.** `MediaCatalogueActivityLog` keeps what the catalogue does in a bounded ring
  (progress, info, warning, error; site, root, message, exception chain), safe to write from any
  thread. The app's registry writes to one log for the whole process (`Shared`), so a picker
  opened later still shows an earlier refresh. The picker shows it in its new Activity tab.
- **One failing site no longer stops the others.** `Search`, `BuildIndexes` and
  `CheckForUpdates` go on with the next site when one throws; the failure is written to the
  activity log and handed back in a `failures` list, so the status line can say which sites
  failed. `ResolveFiles` and `Download` still throw for the caller and log the failure too.

- **Two new site shapes.** `folderindex` reads a folder of files on a plain web server (Apache
  and nginx listings, the Asimov mirror's table, the Color Computer Archive): every file is a
  release typed by its extension, the index is built from the site's own text index when it has
  one (`index`: Asimov's `site_files.txt`, bitsavers' `IndexByDate.txt`, one request), else by a
  walk of at most 300 folders with a pause between pages (`pause`, default 1 s), or not at all
  (`walk=no`, for VTDA's 60-second crawl delay). `demozoo` reads the Demozoo API by platform and
  production type, pages through `next`, keeps the list as a local index, turns scene.org `/view/`
  links into `/get/`, leaves out CSDb links (closed to robots) and takes the user's own `apikey`
  (needed from 1 November 2026; none is shipped).
- **Site parameters.** `[OnlineMediaSource(Parameters = ...)]` and a `params` object in
  online-sources.json pass `name=value` settings to the provider (`IMediaCatalogueProvider.UseParameters`).
  A provider refuses what it does not take, and the registry reports the refusal and leaves the
  source out. A user entry for the same site and root as a shipped source adds its params to it,
  which is where a user puts a key.
- **Archive members.** For a 7z, or a zip of 8 MiB or more, the Internet Archive provider lists
  the members from the archive's own listing page and offers each as a file; the archive unpacks
  it on the server, so a 7z needs no reader here (The Good Old Days PC floppies).
- **One retry.** An Internet Archive search that fails or answers an empty body is asked once
  more after 2 seconds (`RetryPause`); a second failure is reported.
- **Shared index file shape.** `MediaIndexFile` writes and reads one release of a cached index for
  World of Dragon and the folder index.

- **Filters for the picker.** `MediaReleaseFilter` names the kind of a release (`KindOf`, moved
  from the Avalonia panel so every host agrees), counts every value of the Kind, Category,
  Publisher and Decade groups (`Count`, giving `MediaReleaseFacets`), and says which releases pass
  the ticked values (`Matches`, `Apply`).
- **Categories.** The Internet Archive provider asks for each item's `collection` list and reads
  the category from the sub-collection ending (`ReadCategory`, `CategoryOfCollection`); World of
  Dragon reads its CoCo category folders (`CategoryFolderOf`) and no longer takes them for
  publishers.

- **Links as data.** `OnlineSourcesFile` reads and writes `Media/online-sources.json` under the
  RetroCore root: entries of machine id (or `*`), site id, root, description and enabled. The
  registry lays it over the machines' `[OnlineMediaSource]` attributes (`UseUserSources`): an
  enabled entry adds a site, a disabled one switches a shipped site off. `MediaCatalogueSource.Origin`
  says which is which; `MediaCatalogueService.ReloadSources` picks up a saved change.
- **bbcmicro.co.uk provider** (`bbcmicro`, root `games`): the Complete BBC Micro Games Archive
  read through its search page, each card a typed `.ssd` release with its screenshot. No API, so
  the parser is pinned to a page recorded 2026-10-31.
- **The index streams.** `BuildIndex` hands over the releases found so far after every listing
  (`MediaCatalogueItemsAvailable`), so a host shows the list growing. The Internet Archive search
  is ordered most downloaded first, so a search with no words lists the well-known titles.
- `MediaCatalogueItem.Cover`: a screenshot the listing already named.

- **Every release has a type, for every machine.** `MediaTypeMap.FromMachine` turns the
  machine's own declarations (storage slots, cartridge port, program loader) into an
  extension-to-kind map; `MediaPickRequest.ForSlot(machine, slot, unit)` and `ForCartridge`
  carry it. The Internet Archive provider reads `emulator_ext` from the search reply, so its
  releases are typed at once. World of Dragon records a release's extensions in its index
  when the folder is listed (`RecordExtensions`) and offers the rest through `UntypedItems`;
  `MediaCatalogueService.TypeRelease`, `ResolveFilesAndRecordTypes` and `UntypedBacklog`
  drive a background typer. Measured 2026-10-31: 1547 Dragon title folders to type, once.
- **Index change check.** The World of Dragon index keeps every folder's `mtime`.
  `CheckForUpdates(root, deep)` lists the root and re-lists only the publishers whose time
  moved (deep: all of them), adds new releases, removes vanished ones, and drops recorded
  types only where a title folder changed. `IndexCheckedAtUtc` says when it last happened;
  `MediaCatalogueService.IsUpdateCheckDue` applies the seven-day interval, `BuildIndexes`
  builds what is missing. The index no longer expires; it is checked instead.

- **Media picker support.** `MediaPickRequest` says what a storage row or the cartridge port
  takes. The service lists local files from the machine's media folder and the recent files,
  prepares a chosen file for mounting, remembers what was mounted, and saves a download into
  the machine's `[MediaDirectory]` folder for its kind. Saving never overwrites: the same bytes
  reuse the file already there, a different file of the same name is saved as `Name (2).ext`.

- **Internet Archive provider** (`internetarchive`). Search-first: one live
  `advancedsearch.php` query per search, with every query word a required title
  word and user text stripped to letters and digits so it cannot change the query.
  An item's files come from `/metadata/<identifier>`; the archive's own files
  are dropped and pictures are kept apart, cover first. Missing year and
  publisher fields are filled from titles written as `Title (1984)(Publisher)[cr]`.
  Tests run on replies recorded from archive.org; one `[Explicit]` live test.
- **md5 check on download.** A download whose file carries an md5 is hashed
  before the `.part` file is renamed; a mismatch deletes it and throws, and a good
  copy already on disk is kept. Both providers now share this download step.
- **World of Dragon provider** (`worldofdragon`), registry, service, slot matcher,
  zip extractor, name parser and HTTP transport: the first slice, serving the
  Dragon 32/64 and CoCo 1/2/3.
