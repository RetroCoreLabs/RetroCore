#!/usr/bin/env python3
"""Writes src/docfx/packages/toc.yml: the package and guide pages of the documentation site.

One command regenerates the list, from the files git tracks (an untracked note must never reach the
site's navigation, or the clean checkout that CI builds has a link to a file it does not have):

    python src/docfx/gen_toc.py            write src/docfx/packages/toc.yml
    python src/docfx/gen_toc.py --check    exit 1 when the file on disk is not what this script writes (CI runs this)

What is on the site, and what stays off (the policy):

  ON   README.md of every package: a folder RetroCore.<Name>/ that has a project under src/*.csproj,
       grouped by the folder it stands in (CPU, Chips, Machines, ...)
  ON   the written help of every machine, under the machine's package in the menu. The chapters come in
       the order of CHAPTERS below (about, start, media, cards, install, login, network, problems). They are
       the files of
         - the package's own help sets:   Machines/<Family>/RetroCore.<Name>/src/Help/<Set>/<chapter>.md
         - the help sets of the family that the package's project file takes in as embedded resources:
                                          Machines/<Family>/Help/<Set>/<chapter>.md
       A family set is shown under every package that takes it in, after the package's own file of
       the same chapter. The title is the page's first "# " heading. A page without one is a part that
       the program adds to another page: it gets the chapter's name and its first lower heading.
  ON   the other machine pages that docfx.json names one by one under Machines/ (an install guide, a
       network guide). A page in a package folder stands under that package. A page in a family folder
       stands under every package of the family whose README or help pages link to it.
  ON   the guides about using the program: GUIDES below
  OFF  everything else under src/docs/ (plans, handoffs, bug reports, work logs, design notes),
       BUGS.md and TODO.md files, tests/, the programs under Apps/ (they are not packages),
       the repository front page README.md (the site's home page is index.md)

A help page or a machine page that fits under no package stops the script with its name: nothing is
left out without a word.

The API reference is not listed here: DocFX writes it from the XML comments of the projects.
"""
import json
import os
import re
import subprocess
import sys

REPO = subprocess.check_output(["git", "rev-parse", "--show-toplevel"], text=True).strip()
SRC = "src"
OUT = os.path.join(REPO, SRC, "docfx", "packages", "toc.yml")
DOCFX_JSON = os.path.join(REPO, SRC, "docfx", "docfx.json")

# Guides: path under src/, then the title shown in the menu.
GUIDES = [
    ("docs/Tour.md", "A tour of RetroCore"),
    ("docs/Adding_ROM_Files.md", "Adding ROM files"),
    ("docs/RetroCore.Cli.UserGuide.md", "The command window"),
    ("docs/Debug_Commands_Guide.md", "Debugger commands"),
    ("docs/Debugger_Window.md", "The debugger window"),
    ("docs/Debugging_With_VS_Code.md", "Debugging with Visual Studio Code"),
    ("docs/MCP.md", "Controlling RetroCore through MCP"),
    ("docs/Bus_Filter.md", "Filtering the bus monitor"),
    ("docs/Ethernet_Networking_Guide.md", "Ethernet networking"),
]

# The folders that hold packages, in menu order, with the heading each gets.
AREAS = [
    ("Core", "Core"),
    ("CPU", "Processors"),
    ("Chips", "Chips"),
    ("Buses", "Buses"),
    ("Devices", "Devices"),
    ("Machines", "Machines"),
    ("Media", "Media"),
    ("Hosting", "Hosting"),
    ("Debugger", "Debugger"),
    ("Commands", "Commands"),
    ("UI", "User interface"),
]

# The chapters of a machine's written help, in menu order: file name without ".md", then the name a
# page without a "# " heading gets.
CHAPTERS = [
    ("about", "About this machine"),
    ("start", "First start"),
    ("media", "Media"),
    ("cards", "Cards in the slots"),
    ("install", "Install"),
    ("login", "Log in"),
    ("network", "Network"),
    ("problems", "Problems"),
]

# In a project file: <EmbeddedResource Include="..\..\Help\<Set>\*.md" .../> takes in a help set of the family.
FAMILY_SET_IN_PROJECT = re.compile(r'Include="\.\.[\\/]\.\.[\\/]Help[\\/]([^\\/"]+)[\\/]\*\.md"')
HTML_COMMENT = re.compile(r"<!--.*?-->")


def tracked():
    out = subprocess.check_output(["git", "-C", REPO, "ls-files", SRC], text=True)
    return set(out.splitlines())


def read(path):
    """The text of a tracked file; path starts with src/."""
    with open(os.path.join(REPO, path), encoding="utf-8-sig") as f:
        return f.read()


def headings(path):
    """The first "# " heading and the first lower heading of a page, without the marks the program
    fills in; None for one that is not there. Lines inside a code block are not headings."""
    first = lower = None
    in_code = False
    for line in read(path).splitlines():
        if line.startswith("```"):
            in_code = not in_code
            continue
        if in_code:
            continue
        if first is None and line.startswith("# "):
            first = HTML_COMMENT.sub("", line[2:]).strip()
        elif lower is None and re.match(r"#{2,6} ", line):
            lower = HTML_COMMENT.sub("", line.lstrip("#")).strip()
        if first is not None:
            break
    return first, lower


def has_fill_in_mark(path):
    """True when the page's first "# " heading holds a mark the program replaces per machine."""
    for line in read(path).splitlines():
        if line.startswith("# "):
            return "<!--=" in line
    return False


def quoted(text):
    """A YAML string in double quotes: a title may hold a colon or a hash."""
    return '"' + text.replace("\\", "\\\\").replace('"', '\\"') + '"'


def chapter_title(path, chapter_name, shared):
    first, lower = headings(path)
    if first and not (shared and has_fill_in_mark(path)):
        return first
    if first or not lower:
        # A shared page whose heading is filled in per machine, or a page without any heading.
        return chapter_name
    return chapter_name + ": " + lower


def machine_pages_named_in_docfx(files):
    """The pages under Machines/ that docfx.json names one by one (no wildcard), as paths under src/."""
    with open(DOCFX_JSON, encoding="utf-8-sig") as f:
        config = json.load(f)
    pages = []
    for group in config["build"]["content"]:
        for entry in group.get("files", []):
            if entry.startswith("Machines/") and entry.endswith(".md") and "*" not in entry and SRC + "/" + entry in files:
                pages.append(entry)
    return sorted(pages)


def machine_help(files, packages):
    """For the machine packages: package folder (under src/) -> list of (title, path under src/)."""
    package_folders = sorted(folder for _, folder in packages)
    help_pages = sorted(
        f for f in files
        if f.endswith(".md") and (re.match(SRC + r"/Machines/[^/]+/Help/[^/]+/[^/]+\.md$", f)
                                  or re.match(SRC + r"/Machines/[^/]+/RetroCore\.[^/]+/src/Help/[^/]+/[^/]+\.md$", f)))
    known_chapters = [key for key, _ in CHAPTERS]
    for page in help_pages:
        if os.path.basename(page)[:-3] not in known_chapters:
            raise SystemExit("help page with a chapter gen_toc.py does not know: " + page)

    placed = set()
    result = {}
    sources = {}  # package folder -> the files whose links say which family pages belong to it
    for folder in package_folders:
        full = SRC + "/" + folder
        family = "/".join(full.split("/")[:-1])
        own = [p for p in help_pages if p.startswith(full + "/src/Help/")]
        shared = []
        for f in sorted(files):
            if f.startswith(full + "/src/") and f.endswith(".csproj") and f.count("/") == full.count("/") + 2:
                for name in FAMILY_SET_IN_PROJECT.findall(read(f)):
                    shared += [p for p in help_pages if p.startswith(family + "/Help/" + name + "/")]
        entries = []
        for key, chapter_name in CHAPTERS:
            for page in own:
                if os.path.basename(page) == key + ".md":
                    entries.append((chapter_title(page, chapter_name, False), page[len(SRC) + 1:]))
            for page in shared:
                if os.path.basename(page) == key + ".md":
                    entries.append((chapter_title(page, chapter_name, True), page[len(SRC) + 1:]))
        placed.update(own)
        placed.update(shared)
        result[folder] = entries
        sources[folder] = [full + "/README.md"] + own + shared

    left = [p for p in help_pages if p not in placed]
    if left:
        raise SystemExit("help pages that no machine package takes in: " + ", ".join(left))

    for page in machine_pages_named_in_docfx(files):
        title = headings(SRC + "/" + page)[0] or os.path.basename(page)[:-3]
        owners = [folder for folder in package_folders if page.startswith(folder + "/")]
        if not owners:
            # A page of the family: under each package of that family that links to it.
            family = os.path.dirname(page)
            name = os.path.basename(page)
            link = re.compile(r"\]\((?:[^)\s]*/)?" + re.escape(name) + r"(?:#[^)\s]*)?\)")
            for folder in package_folders:
                if os.path.dirname(folder) != family:
                    continue
                if any(link.search(read(source)) for source in sources[folder]):
                    owners.append(folder)
        if not owners:
            raise SystemExit("machine page that fits under no package: " + page)
        for folder in owners:
            result[folder].append((title, page))
    return result


def build():
    files = tracked()
    by_area = {}
    for path in sorted(files):
        parts = path.split("/")
        # src/<Area>/[<Group>/]RetroCore.<Name>/README.md, the package having a project in its src folder
        if parts[-1] != "README.md" or len(parts) not in (4, 5) or not parts[-2].startswith("RetroCore."):
            continue
        folder = "/".join(parts[:-1])
        has_project = any(f.startswith(folder + "/src/") and f.endswith(".csproj") and f.count("/") == folder.count("/") + 2 for f in files)
        if has_project:
            by_area.setdefault(parts[1], []).append((parts[-2], path[len(SRC) + 1:]))

    help_of = machine_help(files, [(name, os.path.dirname(readme)) for name, readme in by_area.get("Machines", [])])

    lines = [
        "# Generated by src/docfx/gen_toc.py from the files git tracks. Edit the script or the README files, then run it again.",
        "- name: Overview",
        "  href: index.md",
    ]
    for area, heading in AREAS:
        packages = sorted(by_area.pop(area, []))
        if not packages:
            continue
        lines.append("- name: " + heading)
        lines.append("  items:")
        for name, readme in packages:
            lines.append("  - name: " + name)
            lines.append("    href: ../../" + readme)
            pages = help_of.get(os.path.dirname(readme), []) if area == "Machines" else []
            if pages:
                lines.append("    items:")
                for title, page in pages:
                    lines.append("    - name: " + quoted(title))
                    lines.append("      href: ../../" + page)
    if by_area:
        raise SystemExit("packages in a folder gen_toc.py does not know: " + ", ".join(sorted(by_area)))

    present = [(g, t) for g, t in GUIDES if SRC + "/" + g in files]
    if present:
        lines.append("- name: Guides")
        lines.append("  items:")
        for guide, title in present:
            lines.append("  - name: " + title)
            lines.append("    href: ../../" + guide)

    return "\n".join(lines) + "\n"


def main():
    wanted = build()
    if "--check" in sys.argv:
        current = open(OUT, encoding="utf-8").read() if os.path.exists(OUT) else ""
        if current.replace("\r\n", "\n") != wanted:
            print("src/docfx/packages/toc.yml is out of date: run  python src/docfx/gen_toc.py  and commit the result.")
            return 1
        print("src/docfx/packages/toc.yml is current.")
        return 0
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write(wanted)
    print("wrote", os.path.relpath(OUT, REPO), "-", wanted.count("\n"), "lines")
    return 0


if __name__ == "__main__":
    sys.exit(main())
