# The How Do I Gallery for WebAPI

An ASP.NET Core Web API with 26 samples, each showing what the **server** does with ThinkGeo: cut
vector tiles and draw raster tiles from any data source ThinkGeo reads, answer features and
analysis as JSON, reproject, export and print. The browser only shows the result, on a MapLibre GL
page (Leaflet and OpenLayers where a sample says so). Built with `ThinkGeo.UI.WebApi` and
`ThinkGeo.Core` **15.1.0**.

To see the samples running without building them, open the [online gallery](https://samples.thinkgeo.com/webapi/).

| Getting Started | Vehicle Navigation | Nautical Charts | Isolines |
|---|---|---|---|
| <img src="Screenshots/Getting-Started.webp" width="240" alt="Getting Started"> | <img src="Screenshots/Vehicle-Navigation.webp" width="240" alt="Vehicle Navigation"> | <img src="Screenshots/Nautical-Charts.webp" width="240" alt="Nautical Charts"> | <img src="Screenshots/Isolines.webp" width="240" alt="Isolines"> |
| **Export and Print** | **From WFS and OGC API Services** | **Identify and Query** | **Any Client** |
| <img src="Screenshots/Export-and-Print.jpg" width="240" alt="Export and Print"> | <img src="Screenshots/From-WFS-and-OGC-API-Services.jpg" width="240" alt="From WFS and OGC API Services"> | <img src="Screenshots/Identify-and-Query.jpg" width="240" alt="Identify and Query"> | <img src="Screenshots/Any-Client.jpg" width="240" alt="Any Client"> |

Every sample is one controller. It holds everything the server does for that sample - its
overlays, its tile routes and its JSON routes - so it can be copied into a project of your own as
it is; only the data path changes. The gallery shows the page and the controller side by side.

Start with **Getting Started**: four shapefiles served as vector tiles, with the tile route and a
TileJSON in one short controller.

## The samples

The data is always read on the server. What the server answers decides the group:

| Group | The server answers |
|---|---|
| Serving Tiles | tiles, and how to serve them |
| Your Data as Vector Tiles | vector tiles the browser draws, from data only the server reads |
| Your Data as Raster Tiles | raster tiles it draws itself, and how to size and hook them |
| Computed on the Server | JSON it works out, or a sheet it lays out |

| Group | Sample | What it shows | Where to look |
|---|---|---|---|
| Serving Tiles | [Getting Started](Samples/ServeTiles/GettingStartedController.cs) | Four shapefiles - zoning, parks, streets and hotels - served as vector tiles with a TileJSON, and drawn in the browser | `FeatureSourceVectorTileSource` |
|  | [Vector or Raster Tiles](Samples/ServeTiles/VectorOrRasterTilesController.cs) | The same data as vector tiles the browser draws and raster tiles a LayerOverlay draws on the server | `GetTileAsync`, `GetTileImageAsync` |
|  | [Cache Tiles](Samples/ServeTiles/CacheTilesController.cs) | Raster and vector tiles kept on the server's disk, and Cache-Control and ETag so the browser keeps them too | `FileRasterTileCache`, `FileTileCache` |
|  | [Any Client](Samples/ServeTiles/AnyClientController.cs) | The same server under MapLibre, Leaflet and OpenLayers | `LayerOverlay`, `VectorTileOverlay` |
|  | [Migrate a Classic Layer](Samples/ServeTiles/MigrateAClassicLayerController.cs) | Classic v14 FeatureLayers drawn on the server beside the style.json the translator writes for them: an upgrade path to vector tiles | `FeatureLayerTranslator` |
| Your Data as Vector Tiles | [From Files](Samples/VectorTiles/VectorFileFormatsController.cs) | Shapefile, GeoJSON, KML, GPX and MapInfo TAB files read on the server and served as vector tiles | `FeatureSourceVectorTileSource` |
|  | [From Databases](Samples/VectorTiles/DatabasesController.cs) | SQLite, GeoPackage, file geodatabase, PostgreSQL/PostGIS and SQL Server tables read on the server and served as vector tiles | `PostgreSqlFeatureSource`, `SqlServerFeatureSource` |
|  | [From Tile Archives](Samples/VectorTiles/MbTilesAndPmTilesController.cs) | MBTiles and PMTiles archives, their tiles served as they are stored | `MbTilesVectorTileSource`, `PmTilesVectorTileSource` |
|  | [From WFS and OGC API Services](Samples/VectorTiles/FeatureServicesController.cs) | WFS 2.0 and OGC API Features services, read by the server and served as vector tiles; the browser never calls them | `WfsV2AsyncFeatureSource`, `OgcApiAsyncFeatureSource` |
|  | [From Your Own Data Format](Samples/VectorTiles/CustomDataSourceController.cs) | A FeatureSource of your own that reads a CSV, served as vector tiles | `GetAllFeaturesCore` |
|  | [Vector Tiles in Any Projection](Samples/VectorTiles/VectorTilesInAnyProjectionController.cs) | The world's countries projected on the server into Robinson, Mollweide or a regional projection, sent as vector tiles on that projection's own grid or as one GeoJSON, and drawn by OpenLayers | `GdalProjectionConverter` |
|  | [Style It in the Browser](Samples/VectorTiles/StyleInTheBrowserController.cs) | The same Frisco data drawn plain, colored by value and sized by class breaks - style.json layers the browser applies to the server's vector tiles | `VectorTileOverlay` |
| Your Data as Raster Tiles | [From Raster Files](Samples/RasterTiles/RasterFileFormatsController.cs) | GeoTIFF, MrSID, JPEG 2000 and a JPEG with a world file, read and drawn on the server as raster tiles | `GeoTiffRasterLayer`, `GdalRasterLayer` |
|  | [From WMS and WMTS Services](Samples/RasterTiles/ImageryServicesController.cs) | A WMS or a WMTS proxied by the server and served as raster tiles; the browser never calls them | `WmsAsyncLayer`, `WmtsAsyncLayer` |
|  | [Raster Tiles in Any Projection](Samples/RasterTiles/RasterTilesInAnyProjectionController.cs) | A world GeoTIFF warped on the server into Robinson, Mollweide or a regional projection, as tiles on that projection's own grid, drawn by OpenLayers | `GdalProjectionConverter` |
|  | [Tile Size and HiDPI](Samples/RasterTiles/TileSizeController.cs) | Raster tiles of 256 or 512 pixels, and 512-pixel tiles for a 256 slot on a high-DPI screen | `TileWidth`, `ScaleFactor` |
|  | [Tile Hooks](Samples/RasterTiles/TileHooksController.cs) | Stamp each tile in the overlay's Drawn event, skip tiles away from the data in Drawing, and see what a failing layer does under each DrawingExceptionMode | `Drawing`, `Drawn`, `DrawingExceptionMode` |
| Computed on the Server | [Serve Features as GeoJSON](Samples/ComputedOnTheServer/ServeFeaturesAsGeoJsonController.cs) | Features queried by the map's extent, filtered, paged and simplified by zoom on the server, and sent as GeoJSON | `GetFeaturesInsideBoundingBox` |
|  | [Identify and Query](Samples/ComputedOnTheServer/SpatialQueriesController.cs) | Spatial queries - within a distance, crossing a line, intersecting an area - and attribute queries by SQL; click any parcel for its record and its area on the ground | `QueryTools`, `ExecuteQuery` |
|  | [Geometry Analysis](Samples/ComputedOnTheServer/GeometryAnalysisController.cs) | Buffer, simplify, union and intersection run on the server, in the data's own state plane feet | `Buffer`, `Union`, `GetIntersection` |
|  | [Isolines](Samples/ComputedOnTheServer/IsolinesController.cs) | Scattered readings interpolated onto a grid by kriging or inverse distance weighting; the browser colors the surface and traces the contours | `GridDefinition`, `ExponentialKrigingGridInterpolationModel` |
|  | [Vehicle Navigation](Samples/ComputedOnTheServer/VehicleNavigationController.cs) | A drive through Manhattan replayed by the server as GPS fixes, with the heading and the distance left worked out there; the map follows the vehicle | `GetDistanceTo` |
|  | [Nautical Charts](Samples/ComputedOnTheServer/NauticalChartsController.cs) | An S-57 chart drawn with S-52 symbology for a ship's draft, and the ship told at every step what the water holds: depth, water under the keel, hazards, aids and restricted areas | `NauticalChartsFeatureLayer` |
|  | [Edit and Save](Samples/ComputedOnTheServer/EditAndSaveController.cs) | Points, lines and polygons drawn and edited in the browser, saved in one transaction to a SQLite database on the server, and shown as the vector tiles it cuts from it | `BeginTransaction`, `CommitTransaction` |
|  | [Export and Print](Samples/ComputedOnTheServer/ExportAndPrintController.cs) | A sheet laid out on the server with map, title, legend, scale bar and table, as a PNG at 150 or 300 dpi or a vector PDF | `PrinterLayoutDocument` |
|  | [ThinkGeo Cloud Through Your Server](Samples/ComputedOnTheServer/CloudServicesController.cs) | Geocoding, routing with turn-by-turn directions, drive-time areas and elevation from ThinkGeo Cloud, with the client id and secret kept on the server | `GeocodingCloudClient`, `RoutingCloudClient` |

## How the source is laid out

| | |
|---|---|
| [`Samples`](Samples) | The controllers, one per sample, in a folder named after its group: *Computed on the Server > Isolines* is `Samples/ComputedOnTheServer/IsolinesController.cs`. |
| [`wwwroot/samples`](wwwroot/samples) | The page of each sample, named after its id: `wwwroot/samples/isolines.html`. |
| [`wwwroot/menus.json`](wwwroot/menus.json) | The menu: each sample's title, description, group, and the controller the code pane shows. |
| [`Infrastructure`](Infrastructure) | What the samples share: the sample data's path and the ThinkGeo Cloud keys (`SampleData.cs`), the tile grid check, GeoJSON writing, and the gallery's code pane route. |
| [`Data`](Data) | The sample data, copied next to the binaries on build. |

## Building it

Open `ThinkGeo.UI.WebApi.HowDoI.sln` in Visual Studio and press F5. From a command line, in this
folder:

```
dotnet run
```

then open the address it prints.

- It needs the .NET 10 SDK. The ThinkGeo packages themselves support .NET 8 and later.
- The project builds against the published NuGet packages, so a clone of this repository is all
  it needs.
- On Linux, the GDAL formats need `ThinkGeo.Gdal.Dependency.Linux`, which the project adds when
  it is built on Linux or published for Linux (`dotnet publish -r linux-x64`). Esri File
  Geodatabase is read on Windows only, so the Databases sample's File Geodatabase choice does not
  work on Linux.
- Some samples read online services - ThinkGeo Cloud, PDOK, IGN, mundialis, swisstopo, and the
  PostGIS and SQL Server demo databases at demodb.thinkgeo.com (ports 5432 and 1433) - and need the
  server to reach them.

The samples carry ThinkGeo Cloud keys for evaluation, in `Infrastructure/SampleData.cs` and
`wwwroot/js/tg.js`. Sign up at [https://cloud.thinkgeo.com](https://cloud.thinkgeo.com) for keys of
your own.
