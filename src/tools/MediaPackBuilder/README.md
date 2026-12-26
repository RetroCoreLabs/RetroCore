# MediaPackBuilder

`media-pack-builder.exe` builds `media-catalogue-pack.zip`: the site indexes of every machine
in the media catalogue's shipped `online-sources.json`, zipped with a `pack.json`. The pack
ships beside `retrocore.exe`, and at start the program fills an empty catalogue cache from it,
so a new user's first search is answered from disk instead of walking a web archive.

It is a release tool. It is not a NuGet package and it is not run by a normal build, because
building the indexes walks every site the catalogue knows: it needs the network and it takes a
long time.

## Use

```
media-pack-builder.exe
media-pack-builder.exe --machines dragon32,c64 --out release\media-catalogue-pack.zip
media-pack-builder.exe --noindex
media-pack-builder.exe --help
```

Then give the zip to the RetroCore publish script as its second argument:

```
src\Apps\RetroCore.Desktop\build.bat win-x64 release\media-catalogue-pack.zip
```

`build.bat` copies it beside `retrocore.exe` in `publish`, which is where the program looks
for it (`MediaCataloguePack.DefaultPackPath`). Without it the program still works; each
machine's first search builds that index from the web.

## Options

Every option is a command-line flag, a key in `MediaPackBuilder.ini` beside the program, and a
line in `--help`. The ini file is read first and the command line wins. A key or flag the tool
does not know is an error, so a mistyped option is reported instead of doing nothing.

| Flag | Ini key | What it does |
|---|---|---|
| `--out <path>` | `out=` | Where to write the pack. Default: `media-catalogue-pack.zip` in the current folder. |
| `--cache <folder>` | `cache=` | The folder the indexes are built in, kept between runs so the next run only refreshes them. Default: `MediaPackBuilder-cache` in the current folder. |
| `--machines <id,id>` | `machines=` | Only these machines, by `[Machine]` id. Default: every machine in the shipped list. An id the list does not name stops the run. |
| `--noindex` | `noindex=true` | Pack the cache folder as it is, without building any index. |
| `--demozoo-key <key>` | `demozoo-key=` | Your own Demozoo API key. Demozoo needs one from 1 November 2026; without it the Demozoo indexes fail and are left out of the pack. Never commit a real key. |
| `--help`, `-h`, `/?` | | Show the help text. |

## What goes in, and what does not

- Only the shipped sources. The tool builds its registry with `MediaCatalogueRegistry.CreateDefault`
  over its own cache folder and never reads the user's own `online-sources.json`, so a pack
  never carries one person's private sites or keys.
- The `ratings` folder is never packed. Ronny, 2026-10-31, on shipping the LaunchBox ratings:
  "either autodownload or skip". Each copy of RetroCore fetches them itself.
- A site that fails is listed and the next one is built; the pack is still written with what
  did build.
- Only sites with an index are packed. A search site (the Internet Archive, bbcmicro.co.uk) is
  asked on every search and keeps no index; the report names those "searched on the web
  (nothing to pack)". The Mac, PC/AT and SPARCstation LX models have only such sites.

Measured 2026-11-01, all 34 machines, empty cache, no Demozoo key: 10.5 minutes, 12 index
files, a 910 KiB pack, no site failed. Most of the time is Demozoo's C64 list (429 s).

## Exit code

- `0`: every site was built and the pack was written.
- `1`: the pack was written, but some sites failed (each one is listed on the error output).
- `2`: the options are wrong, a machine id is unknown, or no pack was written.

## Code and tests

- `src/PackBuilderOptions.cs`: the options, the ini reader and the help text.
- `src/PackBuilder.cs`: one run. The index building and the zip itself are in the catalogue
  package (`MediaCataloguePack.BuildIndexes` and `MediaCataloguePack.Build`), shared with the
  `media.pack` command.
- `tests/PackBuilderTests.cs`: every option is a flag, an ini key, a help line and a line in the
  sample ini; the command line wins over the ini; a mistyped option is an error; `--noindex`;
  a refusing site gives exit code 1 and still writes the pack; a machine with only search
  sites is reported as searched; an unknown machine gives exit code 2. No test reaches the
  network.

The full design is `src/docs/architecture/online-media-catalogue-SPEC.md`,
section 12.
