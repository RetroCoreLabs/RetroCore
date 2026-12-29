# Contributing to RetroCore

Thanks for looking. This file says how to get a build running, what the code is expected to look
like, and what will get a change sent back.

---

## Getting a build

| # | Requirement | How to check |
|---|---|---|
| 1 | The .NET SDK version pinned in `src/global.json` | `dotnet --info` |
| 2 | A GitHub login that may read packages | see the next section |

```
# from the src folder
dotnet build RetroCore.slnx -c Release -nodeReuse:false
```

To build the RetroCore program as one file, use `build.ps1` (Windows) or `build.sh` (Linux, macOS)
in the repository root; `--help` shows the choices.

### The part that will stop you first: the package login

Some packages RetroCore uses (RetroIO and RetroFrame) are on GitHub Packages, and GitHub asks for a
login even to read a public package. Before the first build, either run
`gh auth login --scopes read:packages`, or set two environment variables: `RETROCORE_NUGET_USER`
(your GitHub user name) and `RETROCORE_NUGET_TOKEN` (a personal access token with the
`read:packages` scope). Without one of them `dotnet restore` fails with an error that names the
GitHub feed.

> [!IMPORTANT]
> Pass **`-nodeReuse:false`** on every `dotnet build` and `dotnet test` you run by hand. Node reuse
> is on by default and leaves MSBuild worker processes behind that hold a lock on the output DLL;
> the next build then quietly keeps the old binary and **the tests report green against stale
> code.**

### Tests

Each package has its tests beside it, in a `tests` folder:

```
dotnet test <path to a .Tests.csproj> -c Release -nodeReuse:false
```

Many machine tests start a real ROM or a real disk image. Those files are not in this repository
and never will be: you supply them yourself, in the RetroCore data folder
([Adding ROM files](../src/docs/Adding_ROM_Files.md)). A test that needs a file you do not have
fails and names the file; it is not skipped.

---

## ROM files, disk images and other people's software

**Never send them in.** No ROM dump, no disk, tape or CD image, no copy of a manufacturer's
program, not as a file and not as a table of bytes in the source code. A machine names the file
it needs (name, size, checksum) and looks for it in the user's data folder. A pull request that
carries such content is closed, and the branch has to be made again without it.

---

## What the code is expected to look like

 - **Emulate the mechanism, not the answer.** A chip or a processor does what the data sheet, the
   manual or the schematic says, step by step. A shortcut that lands on the same value in the cases
   somebody tried is not accepted. Cite the source (document, section, page) in a comment.
 - **What is not built fails loudly.** An unmodelled register or mode throws with a message that
   names it. It never returns a plausible default.
 - **No LINQ, and avoid `foreach`.** Use index-based `for` loops. Where a hot path allocates, use
   `Span<T>`, `ArrayPool<T>`, `stackalloc` or a ring buffer. An enumerator allocation per
   instruction is a real cost.
 - **Unit tests only**, in the existing test projects. Never add a standalone program that prints
   something and exits - it cannot fail a build.
 - **No FluentAssertions.** Use NUnit's own asserts.
 - **Keep the comments, and add more.** A comment that records a data sheet reference or the
   reason a thing is NOT done the obvious way is the most valuable line in the file. Never delete
   one because a style guide prefers less; replace one only when it has become factually wrong.
 - **XML documentation comments on every public member.** The documentation site is built from
   them, and its build fails on a comment that is not valid.
 - **Plain words.** In code, comments, commit messages and documentation alike.
 - **Run `dotnet format`** if whitespace drifts.

### Naming

Package id = root namespace = folder name, and all start with `RetroCore.`. The organisation is
**RetroCoreLabs**.

---

## Documentation changes

The documentation site is built with DocFX from `src/docfx`. Before you send in a change to a
README, a guide or an XML comment:

```
# from the src folder
python docfx/gen_toc.py --check
docfx docfx/docfx.json --warningsAsErrors
```

Both must pass; the second must end with 0 warnings. A page on the site may link only to pages
that are on the site.

> [!WARNING]
> **Never put an absolute path in anything committed here.** A drive letter or a home directory is
> correct on exactly one machine, and this repository is public. A path inside the repository goes
> repo-relative. A variable such as `%USERPROFILE%` or `~` is fine.

Documentation here is for the people who use the programs and the packages. Plans, to-do lists and
notes from the making of a change do not belong in this repository; put what a reviewer needs in
the pull request.

---

## Submitting a change

 1. Branch off `main`. Do not commit to `main` directly.
 2. One logical change per commit. A commit message says **what changed and why**, in plain
    words. If you measured something, put the number in the message.
 3. The solution builds and the tests of the packages you touched pass before you open the pull
    request.
 4. Say in the pull request what you verified and how. "Tests pass" on its own is not useful;
    "the three floppy timing tests now cover the 300 kbit/s case, 42 tests, all green" is.
 5. If something is still broken or unfinished, say so plainly. A known gap that is written down
    is fine. One that is hidden is not.

---

## Licence

By contributing you agree your work is licensed under the MIT licence in [LICENSE](../LICENSE).
