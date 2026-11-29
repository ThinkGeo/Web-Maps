# ThinkGeo Web UI for Blazor WebAssembly Samples

One sample of what Blazor WebAssembly adds: ThinkGeo's C# code working on data in the browser, with no server.
Frisco parks and schools (shapefiles) and trails (GPX) are downloaded into the browser and read there. A click
on the map is queried there: the park under it, the nearest schools, the trails within a distance, measured on
the earth. The map can then be saved as a vector PDF made there too: the basemap's vector tiles and the data
redrawn in C# through the same printer layouts a desktop app uses.

For basemaps, styling, markers and popups, see the server gallery in `../../blazor/HowDoISample`: the map
components and their code are the same in both.

The app uses the server gallery's header, a flat list of sample names, sample descriptions and resizable Code
panel. The index route opens the sample. `wwwroot/menus.json` and the sample Razor sources are embedded
at build time so the gallery and Code panel need no server endpoints. The sample data is in `wwwroot/data`.

Map services still require internet access. Requests originate in the browser, so custom providers must allow
cross-origin requests (CORS).

ThinkGeo draws with SkiaSharp, whose native library is linked into the app's WebAssembly, so this app needs the
`wasm-tools` workload:

```
dotnet workload install wasm-tools
dotnet run
```

Run these commands from this directory with the .NET 10 SDK. No ASP.NET server API or SignalR connection is needed.
