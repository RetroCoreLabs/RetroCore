using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using RetroCore.Hosting.Machines.Wasm;
using RetroCore.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

// The emulation host is process-wide state (one attached machine, one engine): register it as a
// singleton so every page/component shares the same engine, catalogue and session.
//
// The browser runtime loads assemblies lazily and the compiler elides untouched references, so the
// host must be told the machine packages to force-load by name (these mirror the machine
// <ProjectReference>s in this app's .csproj — keep the two lists in step). Pilot = C64; Phase 5 adds
// the rest of the catalogue here.
string[] machineAssemblies =
{
    "RetroCore.Machines.C64",
    "RetroCore.Machines.Amiga",
    "RetroCore.Machines.BBCMicro",
    "RetroCore.Machines.AppleI",
    "RetroCore.Machines.AppleII",
    "RetroCore.Machines.Dragon",
    "RetroCore.Machines.Coco",
    "RetroCore.Machines.CommodoreLCD",
    "RetroCore.Machines.ZXSpectrum",
    "RetroCore.Machines.C128",
    "RetroCore.Machines.Generic8080",
    "RetroCore.Machines.PCXT",
    "RetroCore.Machines.PCAT",
    "RetroCore.Machines.CPM80",
    "RetroCore.Machines.Tiki100",
    "RetroCore.Machines.RiscV",
    "RetroCore.Machines.ND100",
};
// Scoped (not Singleton): the host depends on the scoped HttpClient, and resolving a scoped service from
// the root provider is rejected in Development (dotnet run). In Blazor WebAssembly there is a single
// scope, so Scoped is effectively a singleton — one host shared by every page/component.
builder.Services.AddScoped(sp => new RetroCoreWasmHost(sp.GetRequiredService<HttpClient>(), machineAssemblies));

await builder.Build().RunAsync();
