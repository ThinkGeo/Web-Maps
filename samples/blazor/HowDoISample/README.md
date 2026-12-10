# The How Do I Gallery for Blazor

One Blazor Server app with a menu of 58 samples, each showing one thing a ThinkGeo map can do in
a Razor page, with its source a click away. The map is the `MapView` component: the browser draws
it, and the page's C# - reading data, styling it, querying it - runs on the server. Built with
`ThinkGeo.UI.Blazor` and `ThinkGeo.Core` **15.2.0-beta008**.

To see the samples running without building them, open the [online gallery](https://samples.thinkgeo.com/blazor/).

| 3D Terrain | Lane-Level Navigation | The Globe | Vehicle Navigation |
|---|---|---|---|
| <img src="Screenshots/3D-Terrain.webp" width="240" alt="3D Terrain"> | <img src="Screenshots/Lane-Level-Navigation.webp" width="240" alt="Lane-Level Navigation"> | <img src="Screenshots/The-Globe.webp" width="240" alt="The Globe"> | <img src="Screenshots/Vehicle-Navigation.webp" width="240" alt="Vehicle Navigation"> |
| **Heatmap** | **US Demographic Map** | **Cross the Dateline** | **Cluster Points** |
| <img src="Screenshots/Heatmap.jpg" width="240" alt="Heatmap"> | <img src="Screenshots/US-Demographic-Map.jpg" width="240" alt="US Demographic Map"> | <img src="Screenshots/Cross-the-Dateline.jpg" width="240" alt="Cross the Dateline"> | <img src="Screenshots/Cluster-Points.jpg" width="240" alt="Cluster Points"> |

Many samples draw their data from a style document - a style.json - shown beside the map and
editable while it runs: change a color or a filter and the map follows.

## The samples

| Group | Sample | What it shows | Where to look |
|---|---|---|---|
| Start Here | [Migrate a Classic Layer](Pages/StartHere/Migrate_A_Classic_Layer.razor) | Five classic FeatureLayers drawn on the server on one map and put through the translator on the other, with the style.json it wrote and what it could not carry | `FeatureLayerTranslator` |
| Maps from a Service - Vector | [Vector Map Providers](Pages/MapsFromAServiceVector/Vector_Map_Providers.razor) | ThinkGeo Maps light and dark over the same tiles, OpenFreeMap, and any other server by its style URL alone | `ThinkGeoCloudVectorMapsOverlay` |
|  | [WFS](Pages/MapsFromAServiceVector/WFS.razor) | Cadastral parcels from a WFS 2.0 service, fetched by the server as each tile needs them and drawn in the browser | `WfsV2AsyncFeatureSource` |
|  | [OGC API - Features](Pages/MapsFromAServiceVector/OGC_API_Features.razor) | Named places from an OGC API - Features service, read in latitude and longitude and projected on the server before the tiles are cut | `OgcApiAsyncFeatureSource` |
|  | [NOAA Weather](Pages/MapsFromAServiceVector/NOAA_Weather.razor) | Live weather stations colored by temperature, or active warnings colored by severity, each style editable while the map runs | `NoaaWeatherStationFeatureSource` |
| Maps from a Service - Raster | [Raster Map Providers](Pages/MapsFromAServiceRaster/Raster_Map_Providers.razor) | ThinkGeo Cloud light, dark, aerial and hybrid, and OpenStreetMap, as raster sources in a style document | `MapStyle.AddRasterLayer` |
|  | [WMS](Pages/MapsFromAServiceRaster/WMS.razor) | NASA GIBS true-color imagery from two days ago beneath roads and labels on a dark basemap | `WmsRasterTileSource` |
|  | [WMTS](Pages/MapsFromAServiceRaster/WMTS.razor) | The Swiss national map served by swisstopo over WMTS | `WmtsTileOverlay` |
| Your Data | [Vector File Formats](Pages/YourData/Vector_File_Formats.razor) | A shapefile, GeoJSON, KML, GPX, MapInfo TAB, TinyGeo, CAD (DWG), GeoPDF or S-57 chart, or features built in code, all drawn by one editable style | `VectorTileOverlay.FeatureSources` |
|  | [Raster File Formats](Pages/YourData/Raster_File_Formats.razor) | A NAIP GeoTIFF, JPEG 2000, a plain JPEG with a world file, MrSID or another GDAL format, drawn over the same basemap | `GdalRasterLayer` |
|  | [Databases](Pages/YourData/Databases.razor) | SQLite and GeoPackage tables, each opened by its own feature source | `SqliteFeatureSource` |
|  | [Offline Tiles](Pages/YourData/Offline_Tiles.razor) | Vector or raster MBTiles and PMTiles, or a QGIS folder of z/x/y image tiles | `MbTilesVectorTileSource` |
| Styling | [Render Points, Lines and Polygons](Pages/Styling/Render_Points_Lines_And_Polygons.razor) | Points, lines and polygons from three shapefiles, styled and labeled from the style document beside the map | `VectorTileOverlay` |
|  | [Render Based on Rules](Pages/Styling/Render_Based_On_Rules.razor) | One dataset, four expressions - match, step, filter and case: value, class-break, filter and boolean styling as one mechanism | `VectorTileOverlay` |
|  | [Hatch Styles](Pages/Styling/Hatch_Styles.razor) | Every GeoHatchStyle drawn from the SDK's SVG hatch into an image and tiled across the parks | `GeoHatchStyle` |
|  | [Advanced Labels](Pages/Styling/Advanced_Labels.razor) | Seven label lessons: text along its line, anchors, priority, wrapping, icons that stay when the name cannot fit, vertical CJK, several columns in one label | `MapStyle` |
|  | [Style Layer Toggles](Pages/Styling/Style_Layer_Toggles.razor) | Every layer of the basemap's style with a checkbox; switching one fetches no tile again | `SetLayerVisibility` |
|  | [Insert a Layer Under the Labels](Pages/Styling/Insert_Under_Labels.razor) | A translucent wash above the streets and below the labels - a spot in the layer stack an overlay can never reach | `StyleLayerSlot.UnderLabels` |
|  | [Heatmap](Pages/Styling/Heatmap.razor) | A heatmap over point sightings, with radius, intensity, opacity and the color ramp as live controls | `VectorTileOverlay` |
|  | [Isolines](Pages/Styling/Isolines.razor) | Contours over scattered mosquito readings: point count, interpolation, color bands and labels on live controls | `GetIsolineFieldAsync` |
|  | [Display Dot Density](Pages/Styling/Display_Dot_Density.razor) | Owner- and renter-occupied housing as dots inside each state, one per 25,000 units | `InMemoryFeatureSource` |
|  | [US Demographic Map](Pages/Styling/US_Demographic.razor) | A choropleth of the 2010 US census, the breaks taken from the data, with a legend read from the same breaks | `LegendAdornmentLayer` |
|  | [Your Features, Two Ways](Pages/Styling/Features_Two_Ways.razor) | The same shapes, markers and labels drawn the classic way on the server and the new way in the browser - and what each costs | `LayerOverlay`, `VectorTileOverlay` |
| Dynamic Data | [Dynamic Rendering](Pages/DynamicData/Dynamic_Rendering.razor) | State populations since 1900 as circles that grow and change color with a year slider; only the style expressions change | `VectorTileOverlay` |
|  | [Vehicle Navigation](Pages/DynamicData/Vehicle_Navigation.razor) | A vehicle along a GPS route, the camera turned to its heading and tilted, the trail growing behind it | `ZoomToAsync` |
|  | [NEXRAD Weather Radar](Pages/DynamicData/Nexrad_Radar.razor) | Live US weather radar from the last 25 minutes, refreshed every five | `MapStyle.AddRaster` |
|  | [Wind as a Vector Field](Pages/DynamicData/Wind_Field.razor) | NDFD surface wind read from two GeoTIFF bands with GDAL, drawn as arrows or as moving particles | `VectorFieldSource` |
| 3D & Camera | [3D Terrain](Pages/Camera3D/Terrain_3D.razor) | The Grand Canyon raised from elevation tiles with aerial imagery draped over it | `MapStyle.SetTerrain` |
|  | [Lane-Level Navigation](Pages/Camera3D/Lane_Level_Navigation.razor) | An OpenDRIVE HD map of Wolfsburg, lane by lane, with the camera following a vehicle and lane-level instructions | `InMemoryFeatureSource` |
| Map Navigation | [Map Navigation](Pages/MapNavigation/Map_Navigation.razor) | Midtown Manhattan with the map's own gestures - pan, zoom, rotate and tilt - and the view read back | `GetBearingAsync` |
|  | [Zoom to Extents and Scales](Pages/MapNavigation/Zoom_To_Extents.razor) | Every way to tell the map where to look - a step, a scale, a layer's bounds, a point, a bearing | `ZoomToAsync` |
|  | [Restrict Map Extent](Pages/MapNavigation/Restrict_Map_Extent.razor) | Panning kept inside a box and zooming between two scales, each limit switchable | `SetNavigationLimitsAsync` |
|  | [Overview Map](Pages/MapNavigation/Overview_Map.razor) | A small map that shows where the big one is looking and takes it somewhere else with a click | `GetCurrentExtentAsync` |
| Markers & Popups | [Markers](Pages/MarkersAndPopups/Markers.razor) | Markers added and removed, a pulsing SVG marker, and markers that stay on their places as the map tilts | `SimpleMarkerOverlay` |
|  | [Popups](Pages/MarkersAndPopups/Popups.razor) | A popup per hotel from a shapefile, kept on its place by the browser | `PopupOverlay` |
|  | [Cluster Points](Pages/MarkersAndPopups/Display_Cluster_Points.razor) | Sightings clustered in the browser into numbered circles that split as you zoom in | `VectorTileOverlay` |
|  | [Mark the Places](Pages/MarkersAndPopups/Mark_the_Places.razor) | Places marked with icons that open their details | `SimpleMarkerOverlay`, `PopupOverlay` |
| Map Tools & Adornments | [Map Tool Controls](Pages/MapToolsAndAdornments/Map_Tool_Controls.razor) | Pan and zoom, compass, home, magnetic north, logo, scale line and pointer coordinates, each switched on and off | `SetMapToolVisibilityAsync` |
|  | [Scale Line and Scale Bar](Pages/MapToolsAndAdornments/Scale_Line_And_Scale_Bar.razor) | A scale line and a scale bar that follow the zoom, in the units and text styles you pick | `ScaleBarAdornmentLayer` |
|  | [Measure Distance and Area](Pages/MapToolsAndAdornments/Measure_Distance_Area.razor) | Distances and areas measured as you draw on the map | `MeasureMapTool` |
| Draw & Edit | [Edit Features](Pages/DrawAndEdit/Draw_and_Modify_Geometries.razor) | Points, lines and polygons drawn and their vertices edited | `EditOverlay` |
| Shapes & Spatial Queries | [Get Data from Features](Pages/ShapesAndSpatialQueries/Get_Data_From_One_Feature.razor) | Click a park for every column of its record, found with a point-in-polygon query | `GetFeaturesContaining` |
|  | [Find Features by Spatial Relation](Pages/ShapesAndSpatialQueries/Find_Features_By_Spatial_Relation.razor) | Draw a shape to find zoning parcels by spatial relation, or click a parcel for the ones topologically equal to it | `QueryTools` |
|  | [Shape Operations](Pages/ShapesAndSpatialQueries/Shape_Operations.razor) | Buffer, union, intersection, difference, simplify, convex hull and more, animated as the parameter changes | `BaseShape` |
|  | [Shape Measurements](Pages/ShapesAndSpatialQueries/Shape_Measurements.razor) | Area, length, perimeter, distance and the nearest point to a click, on Frisco's parks and trails | `GetLength` |
|  | [Validate Topology](Pages/ShapesAndSpatialQueries/Validate_Topology.razor) | Twenty-five topology rules, each checked and drawn with the shapes that break it | `TopologyValidator` |
| Projections | [Project Features](Pages/Projections/Project_Features.razor) | Features projected through their data source, an explicit converter or the ThinkGeo Cloud, compared on the map and as WKT | `ProjectionConverter` |
|  | [Reproject a Raster](Pages/Projections/Project_A_Raster.razor) | A WGS84 GeoTIFF warped into US National Atlas Equal Area as it is drawn | `GdalProjectionConverter` |
|  | [Any Projection, Satellite Imagery](Pages/Projections/Any_Projection_Satellite.razor) | ThinkGeo Cloud aerial imagery reprojected on the server with GDAL and shown by OpenLayers | `GdalProjectionConverter` |
|  | [The Globe](Pages/Projections/The_Globe.razor) | The map eased between a globe, Web Mercator and a vertical perspective; no tile is fetched again | `DisplayProjection` |
|  | [Cross the Dateline](Pages/Projections/Cross_The_Dateline.razor) | A Los Angeles to Shanghai route across the antimeridian, stored with continuous longitudes and drawn whole | `DisplayProjection.Globe` |
| Cloud Services | [Geocoding](Pages/CloudServices/Geocoding.razor) | Find a place by its address, or click the map for the addresses, roads and places around a point | `GeocodingCloudClient` |
|  | [Routing](Pages/CloudServices/Routing.razor) | Stops visited in order, a round trip optimized, or the areas reachable in 15 to 60 minutes | `RoutingCloudClient` |
|  | [Elevation](Pages/CloudServices/Elevation.razor) | A point, a line or an area sampled for elevation; a line draws as a profile | `ElevationCloudClient` |
|  | [Time Zone](Pages/CloudServices/Timezone.razor) | Click the map for its time zone, local time, daylight saving and the zone's boundary | `TimeZoneCloudClient` |
|  | [Color Utilities](Pages/CloudServices/Color_Utilities.razor) | Six coordinated colors from the cloud to classify Frisco's census block groups | `ColorCloudClient` |
| Printing & Export | [Map Export](Pages/PrintingAndExport/Export_To_Pdf.razor) | The current map as a PNG or a PDF, or an aerial image drawn on the server at the size you choose | `ExportImageAsync` |
| Extending the SDK | [Custom Feature Source](Pages/ExtendingTheSdk/Custom_Feature_Sources.razor) | A FeatureSource of your own: one class and one overridden method that reads a CSV, used like any shapefile | `SimpleCsvFeatureSource` |

## How the source is laid out

| | |
|---|---|
| [`Pages`](Pages) | The samples, one Razor page each, in a folder named after its group: *3D & Camera > 3D Terrain* is `Pages/Camera3D/Terrain_3D.razor`. |
| [`wwwroot/menus.json`](wwwroot/menus.json) | The menu: each sample's title, description, group and page. |
| [`Shared`](Shared) | The layout and the menu, and the ThinkGeo Cloud keys in `GlobalSettings.cs`. |
| [`Models`](Models) | The services behind the menu and the code pane. |
| [`Data`](Data) | The sample data, copied to the output folder. |

## Building it

Open `ThinkGeo.UI.Blazor.HowDoI.sln` in Visual Studio and press F5. From a command line, in this
folder:

```
dotnet run
```

then open the address it prints.

- It needs the .NET 10 SDK. The ThinkGeo packages themselves support .NET 8 and later.
- The project builds against the published NuGet packages, so a clone of this repository is all
  it needs. Samples that show ThinkGeo Cloud maps or other online services need an internet
  connection.
- On Linux, CAD (DWG) files and the GDAL formats need `ThinkGeo.Cad.Dependency.Linux` and
  `ThinkGeo.Gdal.Dependency.Linux`, which the project adds when it is built on Linux or published
  for Linux (`dotnet publish -r linux-x64`).

The samples carry ThinkGeo Cloud keys for evaluation, in `Shared/GlobalSettings.cs`. Sign up at
[https://cloud.thinkgeo.com](https://cloud.thinkgeo.com) for keys of your own.
