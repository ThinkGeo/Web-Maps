# ThinkGeo Web Maps for WebAPI - How Do I samples

An ASP.NET Core Web API on ThinkGeo.UI.WebApi and ThinkGeo.Core, with a MapLibre GL page for each
sample. The samples show what the **server** does: cut vector tiles and draw raster tiles from any
data source ThinkGeo reads, answer features and analysis as JSON, reproject, export and print.
The browser only shows the result.

Every sample is one controller in `Samples/<Group>/`, with its page in `wwwroot/samples/`. The
controller holds everything the server does for that sample - its overlays, its tile routes and
its JSON routes - so it can be copied into a project of your own as it is; only the data path
changes. The gallery shows the page and the controller side by side.

## Run it

Requires the .NET 10 SDK and a ThinkGeo license or evaluation.

```
dotnet run
```

then open the address it prints. The sample data is under `Data/` and is copied next to the
binaries on build. Some samples read online services - ThinkGeo Cloud, PDOK, IGN, NOAA,
mundialis, swisstopo, and the PostGIS and SQL Server demo databases at demodb.thinkgeo.com
(ports 5432 and 1433) - and need the server to reach them.

## The samples

The data is always read on the server. What the server answers decides the group:

| Group | The server answers | Samples |
|---|---|---|
| Serving Tiles | tiles, and how to serve them | Getting Started, Vector or Raster Tiles, Protect Your Tiles, Any Client, Migrate a Classic Layer |
| Your Data as Vector Tiles | vector tiles the browser draws, from data only the server reads | From Files, From Databases, From Tile Archives, From WFS and OGC API Services, From Your Own Data Format, Data That Changes |
| Your Data as Raster Tiles | raster tiles it draws itself, and how to size, cache and hook them | From Raster Files, From WMS and WMTS Services, Nautical Charts, Classic Styles on the Server, Any Projection, Tile Size and HiDPI, Cache Tiles, Tile Hooks |
| Computed on the Server | JSON it works out, or a sheet it lays out | Serve Features as GeoJSON, Identify Features, Spatial Queries, Geometry Analysis and Measurement, Validate Topology, Isolines, Edit and Save, Export and Print, ThinkGeo Cloud Through Your Server |

Start with **Getting Started**: one shapefile served as vector tiles, with the tile route and
a TileJSON in one short controller.
