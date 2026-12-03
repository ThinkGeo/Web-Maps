using System.Collections.ObjectModel;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// The same three shapefiles served two ways from one controller. As vector tiles, the server
    /// only cuts the features and the browser draws them with a style of its own. As raster tiles,
    /// a LayerOverlay draws them on the server with classic ThinkGeo styles and the browser only
    /// lays the pictures down.
    /// </summary>
    [ApiController]
    [Route("samples/vector-or-raster-tiles")]
    public class VectorOrRasterTilesController : ControllerBase
    {
        // The deepest zoom either kind is served at. The classic styles have 20 zoom levels,
        // which on the grid of 512-pixel tiles are zooms 0 to 19.
        private const int MaxZoom = 19;

        // Vector: the features only. Each feature source goes by a name inside the tile, which a
        // style layer in the browser refers to as its "source-layer".
        private static readonly Lazy<VectorTileOverlay> Vector = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("zoning", Frisco("Zoning.shp"));
            tileSource.FeatureSources.Add("parks", Frisco("Parks.shp"));
            tileSource.FeatureSources.Add("streets", Frisco("Streets.shp"));
            return new VectorTileOverlay(tileSource);
        });

        // Raster: the same shapefiles as feature layers with their styles, drawn in this order
        // into 512-pixel PNG tiles. The layers read through feature sources of their own: one
        // source is not shared between the tile cutter and a layer.
        private static readonly Lazy<LayerOverlay> Raster = new Lazy<LayerOverlay>(() =>
        {
            var zoning = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Zoning.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            zoning.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new ValueStyle("ZONING", new Collection<ValueItem>
            {
                new ValueItem("C-1", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#F2C9B4")))),
                new ValueItem("I", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#CBC3D8")))),
                new ValueItem("AG", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#D7E3BE")))),
            })
            {
                DefaultStyle = new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#E9E4DA"))),
            });
            zoning.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var parks = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Parks.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            parks.ZoomLevelSet.ZoomLevel01.DefaultAreaStyle = new AreaStyle(new GeoPen(GeoColor.FromHtml("#2E7D32"), 1), new GeoSolidBrush(GeoColor.FromArgb(150, 76, 175, 80)));
            parks.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var streets = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Streets.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            streets.ZoomLevelSet.ZoomLevel01.DefaultLineStyle = new LineStyle(new GeoPen(GeoColors.DimGray, 4), new GeoPen(GeoColors.White, 2));
            streets.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level15;
            // From zoom level 16 the streets are wider and carry their names.
            streets.ZoomLevelSet.ZoomLevel16.CustomStyles.Add(new LineStyle(new GeoPen(GeoColors.DimGray, 7), new GeoPen(GeoColors.White, 5)));
            streets.ZoomLevelSet.ZoomLevel16.CustomStyles.Add(new TextStyle("FULL_NAME", new GeoFont("Arial", 10), new GeoSolidBrush(GeoColors.Black)) { HaloPen = new GeoPen(GeoColors.White, 2) });
            streets.ZoomLevelSet.ZoomLevel16.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var overlay = new LayerOverlay();
            overlay.Layers.Add(zoning);
            overlay.Layers.Add(parks);
            overlay.Layers.Add(streets);
            return overlay;
        });

        // One vector tile, gzipped as the overlay hands it out. A tile with nothing in it is
        // answered with 204, which the map takes as an empty tile.
        [HttpGet("vector/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetVectorTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!IsTile(z, x, y)) return BadRequest();

            var tile = await Vector.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // One raster tile: the layers drawn on the server into a 512-pixel PNG.
        [HttpGet("raster/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetRasterTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!IsTile(z, x, y)) return BadRequest();

            var png = await Raster.Value.GetTileImageAsync(z, x, y, cancellationToken);
            return File(png, "image/png");
        }

        // A TileJSON for each kind. The raster one says its tiles are 512 pixels, which is what
        // LayerOverlay draws unless its TileWidth and TileHeight are set.
        [HttpGet("vector/tiles.json")]
        public IActionResult GetVectorTileJson() => Ok(new
        {
            tilejson = "3.0.0",
            tiles = new[] { Site + "/samples/vector-or-raster-tiles/vector/{z}/{x}/{y}.mvt" },
            bounds = Bounds.Value,
            maxzoom = MaxZoom,
            vector_layers = new[] { new { id = "zoning" }, new { id = "parks" }, new { id = "streets" } },
        });

        [HttpGet("raster/tiles.json")]
        public IActionResult GetRasterTileJson() => Ok(new
        {
            tilejson = "3.0.0",
            tiles = new[] { Site + "/samples/vector-or-raster-tiles/raster/{z}/{x}/{y}.png" },
            bounds = Bounds.Value,
            maxzoom = MaxZoom,
            tileSize = Raster.Value.TileWidth,
        });

        private string Site => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

        // What the data covers, in degrees (west, south, east, north), read once.
        private static readonly Lazy<double[]> Bounds = new Lazy<double[]>(() =>
        {
            var zoning = Frisco("Zoning.shp");
            zoning.Open();
            var extent = zoning.GetBoundingBox();
            zoning.Close();
            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
            return new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y };
        });

        // A tile address on the grid at a zoom this sample serves; anything else is a bad request.
        private static bool IsTile(int z, int x, int y) =>
            z >= 0 && z <= MaxZoom && x >= 0 && y >= 0 && x < (1L << z) && y < (1L << z);

        // Frisco's shapefiles are in Texas state plane feet (EPSG:2276); tiles are in Web
        // Mercator meters (EPSG:3857), so the source converts as it reads.
        private static ShapeFileFeatureSource Frisco(string shapefile) =>
            new ShapeFileFeatureSource(SampleData.Path("Shapefile/" + shapefile))
            {
                ProjectionConverter = new ProjectionConverter(2276, 3857),
            };
    }
}
