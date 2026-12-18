# Blazor Samples

These are the samples for ThinkGeo Web Maps for Blazor. The map is a Razor component, `MapView`,
and the code that feeds it is C# in the page. Each folder is a separate application with its own
solution.

| Terrain and Hillshade | Lane-Level Navigation | The Globe | GPS Navigation |
|---|---|---|---|
| <img src="HowDoISample/Screenshots/Terrain-and-Hillshade.webp" width="240" alt="Terrain and Hillshade"> | <img src="HowDoISample/Screenshots/Lane-Level-Navigation.webp" width="240" alt="Lane-Level Navigation"> | <img src="HowDoISample/Screenshots/The-Globe.webp" width="240" alt="The Globe"> | <img src="HowDoISample/Screenshots/GPS-Navigation.webp" width="240" alt="GPS Navigation"> |

| Folder | |
|---|---|
| [`HowDoISample`](HowDoISample) | The How Do I gallery: 58 samples in a Blazor Server app, where the page's C# runs on the server and the browser draws the map. Start here; its [README](HowDoISample/README.md) lists every sample with a link to its source. |
| [`WebAssemblySample`](WebAssemblySample) | One Blazor WebAssembly sample, where ThinkGeo itself runs in the browser: a GeoJSON, GPX or shapefile of your own read, queried and printed to a vector PDF without leaving your computer. Its [README](WebAssemblySample/README.md) walks through how. |

Which to choose for your own app: Blazor Server can read any data the server can reach - files,
databases, services - of any size. Blazor WebAssembly needs no server beyond static files, but
everything runs on one thread in the browser, so it suits small data and work that must stay on
the user's machine.

Both target .NET 10, but the ThinkGeo packages themselves support .NET 8 and later. All ThinkGeo
components come from NuGet packages.

## Build and run

You need the .NET 10 SDK (or Visual Studio 2026). In Visual Studio, open the solution and press F5:

- `HowDoISample/ThinkGeo.UI.Blazor.HowDoI.sln`
- `WebAssemblySample/ThinkGeo.UI.Blazor.WebAssembly.Sample.sln`

From the command line, in this folder:

```
dotnet run --project HowDoISample/ThinkGeo.UI.Blazor.HowDoI.csproj

dotnet workload install wasm-tools
dotnet run --project WebAssemblySample/ThinkGeo.UI.Blazor.WebAssembly.Sample.csproj
```

then open the address each prints. The WebAssembly sample needs the `wasm-tools` workload once,
because ThinkGeo's drawing library is linked into the app's WebAssembly. Samples that show
ThinkGeo Cloud maps or other online services need an internet connection.

## More

- [ThinkGeo Web Maps documentation](https://docs.thinkgeo.com/products/web-maps/quickstart/)
- The WebAPI samples, for a server that hands tiles and JSON to any map library: [`../web-api`](../web-api)
