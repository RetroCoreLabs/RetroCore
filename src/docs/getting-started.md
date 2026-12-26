# Getting Started with RetroCoreLabs Emulation Packages

## Installing a Package

```bash
dotnet add package RetroCore.CPU.MC68K
```

## Using a Package

```csharp
using RetroCore.CPU.MC68K;

MC68KCpu cpu = new MC68KCpu();
// Architecture and usage TBD as the API stabilizes
```

---

## Creating a New Package

### Quick Steps

1. Copy the `_template\` folder:
   ```
   Copy  src\eng\_template\  →  Nuget\RetroCore.{Category}.{Name}\
   ```

2. Rename all files and folders — replace `TEMPLATE` with `{Category}.{Name}`:
   - Folder names
   - File names (`.csproj`, `.sln`, etc.)
   - Inside file contents (namespaces, PackageId, descriptions, etc.)

3. Update the `.csproj`:
   - Set `<PackageId>` to `RetroCore.{Category}.{Name}`
   - Set `<RootNamespace>` to `RetroCore.{Category}.{Name}`
   - Set `<Description>` to a meaningful description
   - Set `<PackageTags>` to relevant tags
   - Add any `ProjectReference` or `PackageReference` entries needed

4. Update `docs\README.md` and `docs\CHANGELOG.md` with package-specific content

5. Update the solution file with correct project paths and GUIDs

6. Build and test:
   ```
   dotnet build Nuget\RetroCore.{Category}.{Name}\RetroCore.{Category}.{Name}.sln
   dotnet test  Nuget\RetroCore.{Category}.{Name}\RetroCore.{Category}.{Name}.sln
   ```

7. Add to `docs\package-catalog.md`

### Detailed Checklist

- [ ] Folder created under `Nuget\RetroCore.{Category}.{Name}\`
- [ ] All `TEMPLATE` references replaced in file names and content
- [ ] `PackageId`, `RootNamespace`, `Description`, `PackageTags` set in `.csproj`
- [ ] No `RepositoryUrl` line in the `.csproj` (the shared build file sets the one repository address for every package)
- [ ] `docs\README.md` has package description and install command
- [ ] `docs\CHANGELOG.md` has initial `[0.1.0] - Unreleased` entry
- [ ] Solution builds: `dotnet build` succeeds
- [ ] Tests pass: `dotnet test` succeeds
- [ ] Package catalog updated

---

## LLM Prompt for Creating a New Package

Use this prompt with an LLM (Claude, etc.) to create a new package:

```
Create a new RetroCore package with the following details:

- Category: {CATEGORY}        (e.g., CPU, Chips, Machines, Core, IO, Video, Audio, Storage, Formats, Diagnostics)
- Name: {NAME}                (e.g., Z80, VICII, C64)
- Description: {DESCRIPTION}  (e.g., "Zilog Z80 CPU emulator")
- Tags: {TAGS}                (e.g., "emulation;cpu;zilog;z80;retro")

Instructions:
1. Read the package standard at: F:\AI-DEV\RetroCore\src\docs\PACKAGE-STANDARD.md
2. Copy _template\ to Nuget\RetroCore.{CATEGORY}.{NAME}\
3. Replace ALL occurrences of "TEMPLATE" with "{CATEGORY}.{NAME}" in:
   - All folder names
   - All file names
   - All file contents (namespaces, PackageId, project references, etc.)
4. Replace "TEMPLATE_DESCRIPTION" with the description
5. Replace "TEMPLATE_TAGS" with the tags
6. Rename TemplateClass.cs to {NAME}Main.cs (or appropriate class name)
7. Rename TemplateTests.cs to {NAME}MainTests.cs
8. Generate new GUIDs for the .sln file
9. Add any required ProjectReference entries to existing projects
10. Build and verify: dotnet build, dotnet test
11. Update F:\AI-DEV\RetroCore\src\docs\package-catalog.md

Code standards (MANDATORY — read these files FIRST):
- F:\AI-DEV\RetroCore\DOCS\CSharp_Coding_Standards.md (general C# rules)
- F:\AI-DEV\RetroCore\DOCS\CpuEmulation_CodingStandards.md (CPU emulation rules, if Category=CPU)
- F:\AI-DEV\RetroCore\src\docs\PACKAGE-STANDARD.md (package structure rules)

Key rules:
- Block-scoped namespaces (NOT file-scoped) — namespace Foo { ... }
- Explicit types preferred — no var unless type is obvious from new()
- Explicit new TypeName() — not target-typed new()
- Allman brace style, 4-space indentation
- No LINQ anywhere — forbidden in entire codebase
- No foreach() — prefer indexed for loops
- No dynamic — forbidden
- Use Span<T>, ArrayPool<T>, stackalloc for performance
- NUnit only for tests — NO FluentAssertions
- XML doc comments on all public APIs
- Private fields: _camelCase prefix
- Class member ordering: Fields, Constants, Delegates, Events, Constructors, Properties, Methods
- Target: net9.0
```

---

## Repo Extraction (Moving a Package to its Own GitHub Repo)

When a package is mature enough to become its own repository:

### Pre-Extraction Checklist

- [ ] Package builds and all tests pass independently
- [ ] All `ProjectReference` dependencies have published NuGet versions
- [ ] `docs\README.md` is complete and useful
- [ ] `docs\CHANGELOG.md` is up to date
- [ ] Version number is appropriate for first standalone release

### Extraction Steps

1. **Create the GitHub repo:**
   ```
   gh repo create RetroCoreLabs/Emulation.{Category}.{Name} --public
   ```

2. **Copy the package folder** to a new location:
   ```
   Copy Nuget\RetroCore.{Category}.{Name}\  →  new repo root
   ```

3. **Inline the shared build config** — copy `eng\build\*` files into the package root and update `Directory.Build.props`:
   ```xml
   <!-- Before (monorepo) -->
   <Import Project="$([MSBuild]::GetPathOfFileAbove('eng\build\Directory.Build.props', ...))" />

   <!-- After (standalone) -->
   <Import Project="$(MSBuildThisFileDirectory)build\Directory.Build.props" />
   ```

4. **Convert ProjectReferences to PackageReferences:**
   ```xml
   <!-- Before -->
   <ProjectReference Include="..\..\..\..\Emulated.HW\Emulated.HW.csproj" />

   <!-- After -->
   <PackageReference Include="RetroCore.Core" />
   ```

5. **Update RepositoryUrl** in the `.csproj`:
   ```xml
   <RepositoryUrl>https://github.com/RetroCoreLabs/Emulation.{Category}.{Name}</RepositoryUrl>
   ```

6. **Initialize git and push:**
   ```
   git init
   git add .
   git commit -m "Initial commit — extracted from RetroCore monorepo"
   git remote add origin https://github.com/RetroCoreLabs/Emulation.{Category}.{Name}.git
   git push -u origin main
   ```

7. **Set up CI/CD** for automated NuGet publishing (GitHub Actions)

8. **Update the package catalog** at `F:\AI-DEV\RetroCore\src\docs\package-catalog.md`

### LLM Prompt for Repo Extraction

```
Extract the package RetroCore.{CATEGORY}.{NAME} from the RetroCore monorepo to its own GitHub repository.

Source: F:\AI-DEV\RetroCore\Nuget\RetroCore.{CATEGORY}.{NAME}\
Target repo: github.com/RetroCoreLabs/Emulation.{CATEGORY}.{NAME}

Instructions:
1. Read the extraction guide at: F:\AI-DEV\RetroCore\src\docs\PACKAGE-STANDARD.md (section 9)
2. Read the detailed extraction steps at: F:\AI-DEV\RetroCore\src\docs\getting-started.md
3. Copy eng\build\* files into the package's own build\ folder
4. Update Directory.Build.props to reference local build\ instead of ..\eng\build\
5. Replace all ProjectReference entries with PackageReference to published NuGet packages
6. Update RepositoryUrl to https://github.com/RetroCoreLabs/Emulation.{CATEGORY}.{NAME}
7. Build and verify everything still works
8. Create the GitHub repo and push
9. Update package-catalog.md
```

---

## Azure DevOps Artifacts — Private NuGet Feed

Use Azure DevOps Artifacts as a private NuGet feed to test packages before publishing to nuget.org.

### One-Time Setup

1. **Create an Azure DevOps organization** (if you don't have one):
   - Go to https://dev.azure.com/ and sign in
   - Create an organization (e.g., `RetroCoreLabs`)

2. **Create a feed:**
   - Go to **Artifacts** → **Create Feed**
   - Name: `RetroCoreLabs-Emulation` (or whatever you prefer)
   - Visibility: Choose "Members of [org]" for private, or "People in your organization and all connected organizations"
   - Upstream sources: Enable if you want the feed to also proxy nuget.org

3. **Install the Azure Artifacts Credential Provider:**
   ```powershell
   # Windows (PowerShell)
   iex "& { $(irm https://aka.ms/install-artifacts-credprovider.ps1) }"
   ```
   This enables `dotnet` to authenticate with your Azure DevOps feed interactively.

4. **Get your feed URL:**
   - In Azure DevOps → Artifacts → your feed → **Connect to feed** → **NuGet.exe** or **dotnet**
   - The URL looks like: `https://pkgs.dev.azure.com/{ORG}/{PROJECT}/_packaging/{FEED}/nuget/v3/index.json`
   - If the feed is org-scoped (no project): `https://pkgs.dev.azure.com/{ORG}/_packaging/{FEED}/nuget/v3/index.json`

### Configure nuget.config

Update the `nuget.config` in each package (or the shared one) to include your Azure DevOps feed:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="RetroCoreLabs" value="https://pkgs.dev.azure.com/RetroCoreLabs/_packaging/RetroCoreLabs-Emulation/nuget/v3/index.json" />
  </packageSources>
</configuration>
```

### Push a Package to Azure DevOps

```powershell
# Build and pack
dotnet pack src\RetroCore.CPU.MC68K\RetroCore.CPU.MC68K.csproj -c Release

# Push to Azure DevOps feed
# First time: you'll get an interactive browser login prompt from the credential provider
dotnet nuget push `
  "src\RetroCore.CPU.MC68K\bin\Release\RetroCore.CPU.MC68K.0.1.0.nupkg" `
  --source "RetroCoreLabs" `
  --api-key az

# The --api-key value doesn't matter for Azure DevOps (any non-empty string works)
# Authentication is handled by the credential provider
```

### Alternative: Use a PAT (Personal Access Token)

If you prefer non-interactive auth (e.g., CI/CD):

1. Generate a PAT at `https://dev.azure.com/{ORG}/_usersSettings/tokens`
   - Scope: **Packaging → Read & Write**

2. Add the source with credentials:
   ```powershell
   dotnet nuget add source `
     "https://pkgs.dev.azure.com/RetroCoreLabs/_packaging/RetroCoreLabs-Emulation/nuget/v3/index.json" `
     --name "RetroCoreLabs" `
     --username "anything" `
     --password "{YOUR_PAT}" `
     --store-password-in-clear-text
   ```

3. Push:
   ```powershell
   dotnet nuget push "*.nupkg" --source "RetroCoreLabs" --api-key az
   ```

### Consume Packages from Azure DevOps

Once a package is pushed to Azure DevOps, any project with the feed in its `nuget.config` can consume it:

```powershell
dotnet add package RetroCore.CPU.MC68K --version 0.1.0
```

### Recommended Workflow

1. **Develop** in the monorepo with `ProjectReference`
2. **Pack** locally: `dotnet pack -c Release`
3. **Push to Azure DevOps** for testing with other projects/consumers
4. **Test** by consuming the package from the Azure DevOps feed
5. **When ready**, push the final version to nuget.org

### Version Suffixes for Pre-Release

Use version suffixes to mark packages as pre-release on the Azure DevOps feed:

```powershell
# Pack with a pre-release suffix
dotnet pack -c Release /p:VersionSuffix=alpha.1

# This produces: RetroCore.CPU.MC68K.0.1.0-alpha.1.nupkg
```
