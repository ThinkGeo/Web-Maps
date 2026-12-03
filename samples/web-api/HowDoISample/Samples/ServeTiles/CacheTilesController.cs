using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Two caches between a tile and the work of drawing it. On the server, a FileRasterTileCache
    /// keeps every tile the overlay draws on disk and hands it back the next time. In the browser,
    /// Cache-Control says how long a tile may be kept, and an ETag lets the browser ask "has it
    /// changed?" and get an empty 304 answer when it has not.
    /// </summary>
    [ApiController]
    [Route("samples/cache-tiles")]
    public class CacheTilesController : ControllerBase
    {
        private const int MaxZoom = 19;

        // The cache folder: {folder}\{cache id}\{z}\{x}\{y}.png. Its tiles must be the size the
        // overlay draws, 512 pixels here.
        private static readonly FileRasterTileCache Cache = new FileRasterTileCache(Path.Combine(Path.GetTempPath(), "ThinkGeo", "howdoi-cache-tiles"), "frisco");

        // The same layers with and without the cache, so the page can compare the two.
        private static readonly Lazy<LayerOverlay> Cached = new Lazy<LayerOverlay>(() => Overlay(Cache));
        private static readonly Lazy<LayerOverlay> Uncached = new Lazy<LayerOverlay>(() => Overlay(null));

        // The version of the tiles, which the ETag carries. Here tiles change only when the cache
        // is cleared, which stands in for the data or the styles changing: a new version, and
        // every copy a browser holds stops matching.
        private static long version = DateTime.UtcNow.Ticks;

        // What the browser is told to do with a tile. no-store: keep nothing. no-cache: keep it,
        // but ask each time, with the ETag. max-age: keep it for five minutes without asking.
        private static readonly Dictionary<string, string> BrowserCaching = new Dictionary<string, string>
        {
            ["no-store"] = "no-store",
            ["no-cache"] = "no-cache",
            ["max-age"] = "public, max-age=300",
        };

        // One tile. The Server-Timing header tells the page where it came from: drawn ("miss"),
        // read from the server's cache ("hit"), or not sent at all because the browser's copy is
        // still good ("not-modified").
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken, bool server = true, string browser = "no-cache")
        {
            if (!IsTile(z, x, y) || !BrowserCaching.TryGetValue(browser, out var cacheControl)) return BadRequest();

            var watch = Stopwatch.StartNew();
            Response.Headers.CacheControl = cacheControl;
            if (browser != "no-store")
            {
                // The browser sends back the ETag it was given; if it is still the current one,
                // nothing is drawn and nothing is sent.
                var etag = $"\"{Interlocked.Read(ref version)}\"";
                Response.Headers.ETag = etag;
                if (Request.Headers.IfNoneMatch.Contains(etag))
                {
                    Response.Headers["Server-Timing"] = Timing("not-modified", watch);
                    return StatusCode(StatusCodes.Status304NotModified);
                }
            }

            // GetTileImageAsync looks in the overlay's TileCache first and saves what it draws
            // there; the file being there already is what makes this a hit.
            var hit = server && System.IO.File.Exists(Cache.GetCacheFilePath(z, x, y));
            var png = await (server ? Cached : Uncached).Value.GetTileImageAsync(z, x, y, cancellationToken);
            Response.Headers["Server-Timing"] = Timing(hit ? "hit" : "miss", watch);
            return File(png, "image/png");
        }

        // The TileJSON for one choice of caches: the choice rides along in the tile address.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson(bool server = true, string browser = "no-cache")
        {
            if (!BrowserCaching.ContainsKey(browser)) return BadRequest();

            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { $"{site}/samples/cache-tiles/tiles/{{z}}/{{x}}/{{y}}.png?server={(server ? "true" : "false")}&browser={browser}" },
                maxzoom = MaxZoom,
                tileSize = 512,
            });
        }

        // Empties the server's cache and starts a new version of the tiles.
        [HttpPost("clear")]
        public IActionResult Clear()
        {
            Cache.ClearCache();
            Interlocked.Exchange(ref version, DateTime.UtcNow.Ticks);
            return NoContent();
        }

        private static string Timing(string source, Stopwatch watch) =>
            $"tile;desc={source};dur={watch.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)}";

        // Zoning and streets: enough drawing that a tile from the cache is clearly quicker.
        private static LayerOverlay Overlay(RasterTileCache cache)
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

            var streets = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Streets.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            streets.ZoomLevelSet.ZoomLevel01.DefaultLineStyle = new LineStyle(new GeoPen(GeoColors.DimGray, 4), new GeoPen(GeoColors.White, 2));
            streets.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var overlay = new LayerOverlay { TileCache = cache };
            overlay.Layers.Add(zoning);
            overlay.Layers.Add(streets);
            return overlay;
        }

        // A tile address on the grid at a zoom this sample serves; anything else is a bad request.
        private static bool IsTile(int z, int x, int y) =>
            z >= 0 && z <= MaxZoom && x >= 0 && y >= 0 && x < (1L << z) && y < (1L << z);
    }
}
