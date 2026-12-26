# RetroCore.Commands.Scripting

Script interpreter for the RetroCoreLabs CLI framework. Ports the RetroCore
debugger's `.ini` DSL (labels, GOTO/GOSUB, menus, variables, includes)
verbatim onto the new `ICommandDispatcher` + `ICommandPrompter` contracts so
the same script runs in any UI.

## Directives

| Directive | Semantics |
|---|---|
| `LABEL:` | Named jump target |
| `GOTO label` | Unconditional jump |
| `GOSUB label` / `RETURN` | Stack-based subroutine (depth cap 16) |
| `VAR NAME=value` / `UNSET NAME` | Script variables |
| `%VAR%` | Case-insensitive variable expansion |
| `IF a op b THEN …` | Conditional (`= != < > <= >=`) |
| `INCLUDE file` | Merge included script (wildcards, depth cap 10) |
| `MENUSTART title;defaultKey;timeout` | Begin menu definition |
| `MENUCHOICE key;label;description` | Menu entry |
| `MENUVAR name=value` | Menu-scoped variable |
| `MENUEND` | Close menu |
| `SHOWMENU name` / `MENU name` | Render menu and jump to chosen label |
| `@text` | Echo |
| `# …` | Line comment |
| `EOF` | Stop script |

## License

MIT — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Commands.Scripting
```

## Usage

```csharp
using RetroCore.Commands.Scripting;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Commands.Scripting/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Commands.Scripting/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Commands.Scripting/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
