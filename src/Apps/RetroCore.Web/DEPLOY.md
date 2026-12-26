# RetroCore WASM — running & deploying

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop.Wasm\DEPLOY.md`

## Local development (fast iteration, slow emulation)

```
.\run.ps1            # = dotnet run -c Release   (http://localhost:5073)
```

`dotnet run` — even `-c Release` — uses the **interpreted** .NET WASM runtime with IL-linking/trimming
**disabled** (hence the console warning `built with linking disabled`). It is fine for editing the UI,
but the emulators run at roughly 5% of native speed. This is expected; use it for iteration, not for
judging performance.

## Production build (near-native speed, small payload)

```
dotnet publish RetroCore.Web.csproj -c Release -o <out>
```

A Release **publish** turns on (see the `.csproj`):

* **AOT compilation** (`RunAOTCompilation`) — ahead-of-time compiles the IL (including the 6502 / VIC-II
  cores) to WebAssembly. This is the real speed fix. Requires the `wasm-tools` **and** `wasm-tools-net9`
  workloads (the app targets net9.0). The AOT build is slow (minutes) — only at publish time.
* **IL linking / trimming** + **InvariantGlobalization** — drops unused IL and ICU data, shrinking the
  download dramatically and removing the dev-mode "linking disabled" warning.

The publish output's `wwwroot/` is a self-contained static site (includes `staticwebapp.config.json`).

## Azure Static Web Apps

`wwwroot/staticwebapp.config.json` is already in place (SPA fallback to `/index.html`, `.wasm`/`.dat`
MIME types, immutable caching for `/_framework`).

1. Create the SWA: `az staticwebapp create -n retrocore -g <rg> --sku Free`.
2. Add its deployment token to your repo secrets as `AZURE_STATIC_WEB_APPS_API_TOKEN`.
3. Copy `deploy/azure-static-web-apps.yml` into `.github/workflows/` of the repo that holds the full
   `Nuget/` source tree (the app builds against sibling `<ProjectReference>`s, so the checkout must
   include them). The workflow installs the wasm workloads, AOT-publishes, and uploads `wwwroot`.

For a one-off manual deploy without CI, use the SWA CLI:

```
npm i -g @azure/static-web-apps-cli
swa deploy <out>/wwwroot --deployment-token <token> --env production
```
