# WebAPI Samples

These are the samples for ThinkGeo Web Maps for ASP.NET Core Web API. Your server reads the data
with ThinkGeo and answers with tiles, GeoJSON, analysis and printable sheets; the browser shows
them with the map library of your choice - MapLibre GL, Leaflet or OpenLayers.

| Getting Started | Vehicle Navigation | Nautical Charts | Isolines |
|---|---|---|---|
| <img src="HowDoISample/Screenshots/Getting-Started.webp" width="240" alt="Getting Started"> | <img src="HowDoISample/Screenshots/Vehicle-Navigation.webp" width="240" alt="Vehicle Navigation"> | <img src="HowDoISample/Screenshots/Nautical-Charts.webp" width="240" alt="Nautical Charts"> | <img src="HowDoISample/Screenshots/Isolines.webp" width="240" alt="Isolines"> |
| **Export and Print** | **From WFS and OGC API Services** | **Identify and Query** | **Any Client** |
| <img src="HowDoISample/Screenshots/Export-and-Print.jpg" width="240" alt="Export and Print"> | <img src="HowDoISample/Screenshots/From-WFS-and-OGC-API-Services.jpg" width="240" alt="From WFS and OGC API Services"> | <img src="HowDoISample/Screenshots/Identify-and-Query.jpg" width="240" alt="Identify and Query"> | <img src="HowDoISample/Screenshots/Any-Client.jpg" width="240" alt="Any Client"> |

- [`HowDoISample`](HowDoISample) is the How Do I gallery: 26 samples, each one ASP.NET Core
  controller and the page that shows what it answers, in four groups - serving tiles, your data as
  vector tiles, your data as raster tiles, and what the server computes. Its
  [README](HowDoISample/README.md) lists every sample with a link to its controller.

The gallery targets .NET 10, but the ThinkGeo packages themselves support .NET 8 and later. All
ThinkGeo components come from NuGet packages.

## Build and run

You need the .NET 10 SDK (or Visual Studio 2026). In Visual Studio, open
`HowDoISample/ThinkGeo.UI.WebApi.HowDoI.sln` and press F5. From the command line, in this folder:

```
dotnet run --project HowDoISample/ThinkGeo.UI.WebApi.HowDoI.csproj
```

then open the address it prints. The sample data is in `HowDoISample/Data` and is copied next to
the binaries. Samples that read ThinkGeo Cloud or other online services need the server to reach
them.

## More

- [ThinkGeo Web Maps documentation](https://docs.thinkgeo.com/products/web-maps/quickstart/)
- The Blazor samples, where the map is a Razor component instead: [`../blazor`](../blazor)
