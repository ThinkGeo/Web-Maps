using System.Collections.ObjectModel;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Hooks into the drawing of a server-side tile. A LayerOverlay raises Drawing before it draws
    /// a tile, which can skip the tile, and Drawn after, which can draw over it: here each tile
    /// gets its border and its z/x/y. And when a layer fails, the overlay's DrawingExceptionMode
    /// decides what the tile becomes.
    /// </summary>
    [ApiController]
    [Route("samples/tile-hooks")]
    public class TileHooksController : ControllerBase
    {
        private const int MaxZoom = 19;

        // The overlay is shared by every request, so the tile being drawn reaches its events
        // through an AsyncLocal: set in the action, it flows into the draw the action awaits.
        private static readonly AsyncLocal<string> TileName = new AsyncLocal<string>();

        // Where there is data: a tile outside it is not worth drawing.
        private static readonly Lazy<RectangleShape> DataExtent = new Lazy<RectangleShape>(() =>
        {
            var streets = Frisco("Streets.shp");
            streets.Open();
            var extent = streets.GetBoundingBox();
            streets.Close();
            return extent;
        });

        private static readonly Lazy<LayerOverlay> Stamped = new Lazy<LayerOverlay>(() =>
        {
            var overlay = Overlay();

            // Before the layers draw: a tile that does not touch the data is cancelled, and
            // comes back an empty picture without a layer being asked.
            overlay.Drawing += (sender, e) =>
            {
                if (!e.GeoCanvas.CurrentWorldExtent.Intersects(DataExtent.Value)) e.Cancel = true;
            };

            // After the layers draw: the tile's border and its address, over everything.
            overlay.Drawn += (sender, e) =>
            {
                var canvas = e.GeoCanvas;
                canvas.DrawArea(canvas.CurrentWorldExtent, new GeoPen(GeoColor.FromArgb(180, 200, 30, 30), 2), DrawingLevel.LabelLevel);
                canvas.DrawTextWithScreenCoordinate(TileName.Value, new GeoFont("Arial", 16, DrawingFontStyles.Bold), new GeoSolidBrush(GeoColor.FromArgb(220, 200, 30, 30)), new GeoPen(GeoColors.White, 3), canvas.Width / 2, canvas.Height / 2, DrawingLevel.LabelLevel);
            };
            return overlay;
        });

        // The same layers and one that always fails, under each DrawingExceptionMode.
        private static readonly Dictionary<DrawingExceptionMode, Lazy<LayerOverlay>> Failing = Enum.GetValues<DrawingExceptionMode>()
            .ToDictionary(mode => mode, mode => new Lazy<LayerOverlay>(() =>
            {
                var overlay = Overlay();
                // A layer has a DrawingExceptionMode of its own. This one passes its exception
                // up, so the overlay's mode is the one that decides.
                overlay.Layers.Add(new FailingLayer { DrawingExceptionMode = DrawingExceptionMode.ThrowException });
                overlay.DrawingExceptionMode = mode;
                return overlay;
            }));

        [HttpGet("stamped/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetStampedTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!IsTile(z, x, y)) return BadRequest();

            TileName.Value = $"{z}/{x}/{y}";
            return File(await Stamped.Value.GetTileImageAsync(z, x, y, cancellationToken), "image/png");
        }

        // DrawException: the tile is marked with the overlay's error picture. IgnoreException:
        // the tile has what drew before the failure. ThrowException and DrawAndThrowException:
        // the exception reaches the action, and the browser gets a 500 and no tile.
        // (DrawAndThrowException draws the error first, which shows when the overlay draws onto
        // a canvas of your own through DrawAsync.)
        [HttpGet("failing/{mode}/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetFailingTile(string mode, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!IsTile(z, x, y) || !Enum.TryParse<DrawingExceptionMode>(mode, out var exceptionMode) || !Failing.TryGetValue(exceptionMode, out var overlay)) return BadRequest();

            try
            {
                return File(await overlay.Value.GetTileImageAsync(z, x, y, cancellationToken), "image/png");
            }
            catch (InvalidOperationException)
            {
                // Where a real site logs what went wrong. The browser is told only that it did.
                return StatusCode(StatusCodes.Status500InternalServerError);
            }
        }

        // The TileJSON for the stamped tiles, or for the failing ones under a mode.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson(string mode = null)
        {
            if (mode != null && !(Enum.TryParse<DrawingExceptionMode>(mode, out var exceptionMode) && Failing.ContainsKey(exceptionMode))) return BadRequest();

            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            var path = mode == null ? "stamped" : $"failing/{mode}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { $"{site}/samples/tile-hooks/{path}/{{z}}/{{x}}/{{y}}.png" },
                maxzoom = MaxZoom,
                tileSize = 512,
            });
        }

        // Parks and streets, see-through enough that the basemap shows under them.
        private static LayerOverlay Overlay()
        {
            var parks = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Parks.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            parks.ZoomLevelSet.ZoomLevel01.DefaultAreaStyle = new AreaStyle(new GeoPen(GeoColor.FromHtml("#2E7D32"), 1), new GeoSolidBrush(GeoColor.FromArgb(150, 76, 175, 80)));
            parks.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var streets = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Streets.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            streets.ZoomLevelSet.ZoomLevel01.DefaultLineStyle = new LineStyle(new GeoPen(GeoColor.FromArgb(200, 70, 90, 160), 1.5f));
            streets.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var overlay = new LayerOverlay();
            overlay.Layers.Add(parks);
            overlay.Layers.Add(streets);
            return overlay;
        }

        // A layer that cannot draw, as a layer over a database that is down would be.
        private class FailingLayer : Layer
        {
            protected override void DrawCore(GeoCanvas canvas, Collection<SimpleCandidate> labelsInAllLayers) =>
                throw new InvalidOperationException("The database is down.");
        }

        // A tile address on the grid at a zoom this sample serves; anything else is a bad request.
        private static bool IsTile(int z, int x, int y) =>
            z >= 0 && z <= MaxZoom && x >= 0 && y >= 0 && x < (1L << z) && y < (1L << z);

        private static ShapeFileFeatureSource Frisco(string shapefile) =>
            new ShapeFileFeatureSource(SampleData.Path("Shapefile/" + shapefile))
            {
                ProjectionConverter = new ProjectionConverter(2276, 3857),
            };
    }
}
