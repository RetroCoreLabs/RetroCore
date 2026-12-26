# RetroCore.Cli.IntegrationTests

End-to-end integration tests that wire up the full `RetroCore.Cli.*`
stack and exercise real scenarios automatically: script execution, REPL
exit flow, dynamic module activation, help routing, tab completion,
error handling.

Each scenario that previously required a human sitting at a console is
now a single `dotnet test` target away.

## Run

```powershell
cd E:\Dev\Repos\Ronny\RetroCore\src\tests\RetroCore.Cli.IntegrationTests\tests
dotnet test -c Release
```

## License

MIT

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Cli.IntegrationTests
```

## Usage

```csharp
using RetroCore.Cli.IntegrationTests;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Cli.IntegrationTests/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Cli.IntegrationTests/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Cli.IntegrationTests/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
