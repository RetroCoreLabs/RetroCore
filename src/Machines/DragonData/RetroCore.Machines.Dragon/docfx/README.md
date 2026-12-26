# DocFX configuration

This folder builds the API documentation site for
`RetroCore.Machines.Dragon`. The site is published to GitHub
Pages by `.github/workflows/docs.yml` on every push to `master` (only after
this package moves out of the Azure DevOps mono-repo into its own GitHub repo).

## Build locally

```powershell
# One-time
dotnet tool install -g docfx

# Each build (run from the repo root, i.e. the package root)
docfx docfx/docfx.json --serve
```

The `--serve` flag boots a local web server at <http://localhost:8080/>. Drop
the flag for a one-shot build into `docfx/_site/`.

## Layout

- `docfx.json` — DocFX project file. Scans `../src/*.csproj` and writes
  YAML metadata into `api/`, then renders the site to `_site/`.
- `index.md` — landing page.
- `toc.yml` — top-level navigation.
- `api/index.md` — API reference landing (the actual member pages are
  generated from XML doc comments and `.gitignore`d).

## Live URL (after migration to GitHub)

<https://retrocorelabs.github.io/RetroCore.Machines.Dragon/>
