# RetroCore.Media.Catalogue

Finds software images for an emulated machine on the web archives that publish
them, downloads the chosen file into the machine's folder and mounts it in a
storage slot. One generic window and one set of `media.*` commands serve every
machine; the machine package says nothing about websites.

## How a machine joins

Add its `[Machine]` id to a group in `src/Sources/online-sources.json`, which is
shipped inside this package as an embedded resource:

```json
{ "name": "Dragon 32 and 64",
  "machines": [ "dragon32", "dragon64" ],
  "sources": [
    { "site": "worldofdragon", "root": "downloads/Software/Dragon",
      "description": "World of Dragon software archive, Dragon section",
      "about": "why it is there and what was measured" } ] }
```

Every machine in a group gets every source in it. Each machine package has a
test that its `[Machine]` classes are all named with the sources they should
have, and a test in the desktop app checks every id in the file is a real
machine. Moved here from attributes on the machine classes on 2026-11-01
(Ronny: "Move them into shipped JSON"). The user's own `Media/online-sources.json`
under the RetroCore root is laid over this list: it adds sources, switches one
off, or adds params to one (Demozoo's `apikey`).

| Site id | Root | Machines |
|---|---|---|
| `worldofdragon` | `downloads/Software/Dragon` | Dragon 32, Dragon 64 |
| `worldofdragon` | `downloads/Software/CoCo` | CoCo 1, 2, 3 |
| `internetarchive` | `collection:softwarelibrary_apple` | every Apple II model |
| `internetarchive` | `collection:softwarelibrary_mac` | Mac 128K, 512K, Plus, SE, IIci |
| `internetarchive` | `collection:softwarelibrary_msdos` | PC/AT 286, 386, 486 |

The site id names a provider in this package. The root is read by that provider
alone: a folder path for a directory-style site, a query fragment for a
search-style site. The machine packages do not reference this package. The
table shows a few of the 91 machine-source pairs; the file has them all.

## What's in here

- `ShippedOnlineSources` — reads `Sources/online-sources.json`; `ForMachine(id)`
  gives a machine's `MediaSourceDeclaration`s (site, root, description, params,
  about).
- `MediaCatalogueRegistry` — the site providers by id, and the lookup that turns a
  machine's shipped sources, with the user's file laid over them, into
  `MediaCatalogueSource` pairs (provider + root).
- `MediaCatalogueService` — one per machine type. Merges a search across every
  source the machine declared, resolves a release's files, downloads into
  `<machine home>/Downloads/<site>/...`, unpacks zips, matches a file to a slot
  by extension, and mounts through `IStorageMountable` (or the cartridge /
  program routes).
- `Providers/WorldOfDragonProvider` — the World of Dragon archive
  (`archive.worldofdragon.org`), a folder tree with a JSON listing endpoint.
  Search walks the tree two folders deep once, then answers from an on-disk index
  until `InvalidateIndex` or the index is seven days old.
- `Providers/InternetArchiveProvider` — the Internet Archive software
  collections (`archive.org`). Search only, live on every query, through
  `advancedsearch.php`; an item's files come from `/metadata/<identifier>`, which
  gives every file an md5. The archive's own files (thumbnails, item tile,
  torrent, `Metadata`) are dropped; pictures are kept apart, cover first.
- `MediaFileNameParser` — splits `Title (1983)(Publisher)[!].cas` into title,
  year, publisher and flags.
- `MediaArchiveExtractor` — lists and unpacks the members of a zip that match the
  machine's slot extensions.
- `IMediaCatalogueTransport` / `HttpMediaCatalogueTransport` — the HTTP seam.
  Synchronous `HttpClient.Send`, one `User-Agent`, no parallel requests. Tests
  swap in a fake transport fed with recorded JSON; nothing in the unit test suite
  touches the network.

## Rules this package follows

- Synchronous everywhere. A host that must not block runs calls on its own worker
  thread and listens to `MediaCatalogueProgress`.
- A download goes to a `.part` file first. When the site gives an md5, the
  `.part` file is hashed before it gets its real name, and a mismatch deletes it
  and fails the download; a good copy already on disk is never replaced by a bad
  one.
- A download is never repeated when the file is already present with the right
  size. Because of the rule above, a file with its real name has passed the md5
  check whenever the site gave one.
- A disk mounted writable is first copied into the machine's `Media/Disks`
  folder so the downloaded original stays untouched.
- One request per folder, never a parallel crawl. The archives are run by
  volunteers.
