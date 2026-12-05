# ThinkGeo Web UI for Blazor WebAssembly Samples

One sample of what Blazor WebAssembly adds: ThinkGeo's C# code working on data in the browser, with no server.
Open GeoJSON, GPX or a shapefile from your own computer - or start with Frisco's parks and schools - and the file
is read in the browser and never uploaded. Click a feature for its attributes and its area or length measured on
the ground, then save the map as a vector PDF made there too: the basemap's vector tiles and the data redrawn in C#
through the same printer layouts a desktop app uses.

Everything runs on one thread in the browser, so a file is read once into memory and kept small (up to 5 MB); bigger
data belongs on a server - see the Web API samples in `../../web-api/HowDoISample`.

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
