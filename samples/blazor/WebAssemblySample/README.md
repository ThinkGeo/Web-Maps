# Your File in the Browser - a Blazor WebAssembly Sample

One sample of what Blazor WebAssembly adds: ThinkGeo's C# code running in the browser itself, on
data that never reaches a server. Open a GeoJSON, a GPX or a shapefile from your own computer - or
start with Frisco's parks and schools - click a feature, and save the map as a vector PDF. The file
is read, queried and printed in the browser, and never uploaded.

<img src="Screenshots/Your-File-in-the-Browser.jpg" width="720" alt="Your File in the Browser: Frisco's parks and schools on the map, and the three steps - Open, Click, Print - beside it">

The whole sample is one Razor page,
[`Pages/Your_File_In_The_Browser.razor`](Pages/Your_File_In_The_Browser.razor), in three steps.

## 1. Open

`InputFile` hands the page the files the user picks. They are copied into the browser's own
in-memory file system, so ThinkGeo opens them by path like any file on a disk:
`GeoJsonFeatureSource`, `GpxFeatureSource`, or `ShapeFileFeatureSource` for a shapefile picked
with its .shx and .dbf. A shapefile's projection is read from its .prj with
`Projection.ConvertWktToProjString`; GeoJSON and GPX are in latitude and longitude.

Every feature is then read once, projected into the map's Spherical Mercator, and kept in an
`InMemoryFeatureSource`. The map shows it through a `VectorTileOverlay`: the vector tiles are cut
in the browser and drawn by a style.json that colors any polygon, line or point.

## 2. Click

A click on the map is answered from the features in memory: those whose bounding box is near
the click are measured for their distance to it, and the nearest within 8 pixels is picked. The
page lists its attributes and its size on the ground - acres and hectares for an area, miles and
kilometers for a line - from `GetArea` and `GetLength`, which measure in the local UTM zone rather
than in Web Mercator's stretched meters.

## 3. Print

The PDF is laid out with a `PrinterLayoutDocument`: a title, the map in a frame and a scale line
on one landscape sheet. The map on the page is drawn again in C#, as vectors - the basemap from
ThinkGeo's vector tiles with `MvtTilesAsyncLayer`, the data and the picked feature with
`MapStyleFeatureAsyncLayer` and the same style documents as on screen - so lines and areas are
paths and labels are text. The finished PDF is handed to the browser as a download.

## What to expect in the browser

- Everything runs on one thread, so a file is read once into memory and kept small: up to 5 MB.
  Bigger data belongs on a server - see the [WebAPI samples](../../web-api).
- KML needs GDAL, which does not run in the browser; GeoJSON, GPX and shapefiles do.
- The first load downloads the .NET runtime and ThinkGeo, about 13 MB compressed; the browser
  keeps them after that. A published (Release) build is several times faster than `dotnet run`.
- Map services still need the internet, and requests go from the browser, so a map service of
  your own must allow cross-origin requests (CORS).

For basemaps, styling, markers, popups and more, see the [How Do I gallery for Blazor](../HowDoISample):
the map components and their code are the same in both.

## Run it

ThinkGeo draws with SkiaSharp, whose native library is linked into the app's WebAssembly, so the
app needs the `wasm-tools` workload. With the .NET 10 SDK, in this folder:

```
dotnet workload install wasm-tools
dotnet run
```

then open the address it prints. To see it at full speed, publish it and serve the `wwwroot`
folder of the output with any static web server:

```
dotnet publish -c Release
```

The basemap needs a ThinkGeo Cloud key; the one in `Shared/GlobalSettings.cs` is for evaluation.
Sign up at [https://cloud.thinkgeo.com](https://cloud.thinkgeo.com) for a key of your own.
