using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Raster tiles in three sizes from the same layers: 256-pixel tiles, 512-pixel tiles, and
    /// 512-pixel tiles drawn for a 256-pixel slot, which is what a high-DPI screen needs to show
    /// sharp lines and text.
    /// </summary>
    [ApiController]
    [Route("samples/tile-size")]
    public class TileSizeController : ControllerBase
    {
        // The classic styles have 20 zoom levels: zooms 0 to 19 on either grid.
        private const int MaxZoom = 19;

        // A LayerOverlay draws tiles TileWidth by TileHeight pixels, on the grid of tiles that
        // size: zoom 0 is the world in one 256-pixel tile here, in one 512-pixel tile below. An
        // overlay has one size, so each size is an overlay of its own.
        private static readonly Lazy<LayerOverlay> Tiles256 = new Lazy<LayerOverlay>(() => Overlay(256));
        private static readonly Lazy<LayerOverlay> Tiles512 = new Lazy<LayerOverlay>(() => Overlay(512));

        // One tile. "256" and "512" are the overlays' own tiles. "hidpi" is a tile of the 256 grid
        // drawn into 512 pixels with ScaleFactor 2: the same place, the same zoom level and the
        // same styles, with every line and letter twice as many pixels wide.
        [HttpGet("tiles/{size}/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetTile(string size, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!IsTile(z, x, y)) return BadRequest();

            switch (size)
            {
                case "256":
                    return File(await Tiles256.Value.GetTileImageAsync(z, x, y, cancellationToken), "image/png");
                case "512":
                    return File(await Tiles512.Value.GetTileImageAsync(z, x, y, cancellationToken), "image/png");
                case "hidpi":
                    var extent = WebApiExtentHelper.GetBoundingBoxForXyz(x, y, z, 256, 256, GeographyUnit.Meter, null, null);
                    using (var image = new GeoImage(512, 512))
                    {
                        // ScaleFactor has to be set before BeginDrawing. The canvas then picks
                        // the zoom level for 256 pixels, and draws pens, fonts and symbols at
                        // twice their size.
                        var canvas = GeoCanvas.CreateDefaultGeoCanvas();
                        canvas.ScaleFactor = 2;
                        canvas.BeginDrawing(image, extent, GeographyUnit.Meter);
                        await Tiles256.Value.DrawAsync(canvas, cancellationToken);
                        canvas.EndDrawing();
                        return File(image.GetImageBytes(GeoImageFormat.Png), "image/png");
                    }
                default:
                    return BadRequest();
            }
        }

        // The TileJSON for a size, with the tileSize the map has to lay the tiles out at: the
        // slot a tile fills on screen, which for "hidpi" is 256 although the picture is 512.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson(string size = "512")
        {
            int tileSize;
            switch (size)
            {
                case "256": tileSize = 256; break;
                case "512": tileSize = 512; break;
                case "hidpi": tileSize = 256; break;
                default: return BadRequest();
            }

            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { $"{site}/samples/tile-size/tiles/{size}/{{z}}/{{x}}/{{y}}.png" },
                maxzoom = MaxZoom,
                tileSize,
            });
        }

        // Parks and streets with their names, the streets named from zoom level 15: thin lines
        // and small text show the difference between the sizes best.
        private static LayerOverlay Overlay(int tileSize)
        {
            var parks = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Parks.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            parks.ZoomLevelSet.ZoomLevel01.DefaultAreaStyle = new AreaStyle(new GeoPen(GeoColor.FromHtml("#2E7D32"), 1), new GeoSolidBrush(GeoColor.FromArgb(150, 76, 175, 80)));
            parks.ZoomLevelSet.ZoomLevel01.DefaultTextStyle = new TextStyle("NAME", new GeoFont("Arial", 10, DrawingFontStyles.Bold), new GeoSolidBrush(GeoColors.DarkGreen)) { HaloPen = new GeoPen(GeoColors.White, 2) };
            parks.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var streets = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Streets.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            streets.ZoomLevelSet.ZoomLevel01.DefaultLineStyle = new LineStyle(new GeoPen(GeoColors.Gray, 1));
            streets.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level14;
            streets.ZoomLevelSet.ZoomLevel15.DefaultLineStyle = new LineStyle(new GeoPen(GeoColors.Gray, 1));
            streets.ZoomLevelSet.ZoomLevel15.DefaultTextStyle = new TextStyle("FULL_NAME", new GeoFont("Arial", 8), new GeoSolidBrush(GeoColors.Black)) { HaloPen = new GeoPen(GeoColors.White, 1) };
            streets.ZoomLevelSet.ZoomLevel15.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var overlay = new LayerOverlay { TileWidth = tileSize, TileHeight = tileSize };
            overlay.Layers.Add(parks);
            overlay.Layers.Add(streets);
            return overlay;
        }

        // A tile address on the grid at a zoom this sample serves; anything else is a bad request.
        private static bool IsTile(int z, int x, int y) =>
            z >= 0 && z <= MaxZoom && x >= 0 && y >= 0 && x < (1L << z) && y < (1L << z);
    }
}
