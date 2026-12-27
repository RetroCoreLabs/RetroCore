# RetroCore.Devices.SCSI

SCSI target devices for the RetroCore ecosystem. Ships the data-driven SCSIConfigurableHDD that subclasses SCSIFullDevice from RetroCore.Buses.SCSI and exposes ISCSIConfigurable for runtime introspection. Storage flows through the ISCSIStorageBackend plug-in supplied by the host machine. Sibling devices (SCSIFloppy, SCSIHDD+Micropolis, SCSICDROM, SCSITape) land in subsequent commits.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Devices.SCSI.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Devices.SCSI
```

## Usage

```csharp
using RetroCore.Devices.SCSI;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Devices.SCSI/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Devices.SCSI/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Devices.SCSI/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
