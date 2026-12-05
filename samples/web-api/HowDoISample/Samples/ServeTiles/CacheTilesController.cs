using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Two caches between a tile and the work of making it, for raster and vector tiles alike. On
    /// the server, a tile cache keeps every tile made on disk and hands it back the next time: a
    /// FileRasterTileCache on the LayerOverlay for the PNG tiles it draws, and a FileTileCache on
    /// the FeatureSourceVectorTileSource for the vector tiles it cuts. In the browser,
    /// Cache-Control says how long a tile may be kept, and an ETag lets the browser ask "has it
    /// changed?" and get an empty 304 answer when it has not.
    /// </summary>
    [ApiController]
    [Route("samples/cache-tiles")]
    public class CacheTilesController : ControllerBase
    {
        private const int MaxZoom = 19;
        private static readonly string CacheFolder = Path.Combine(Path.GetTempPath(), "ThinkGeo", "howdoi-cache-tiles");

        // Raster: the cache folder holds {cache id}\{z}\{x}\{y}.png. Its tiles must be the size
        // the overlay draws, 512 pixels here.
        private static readonly FileRasterTileCache RasterCache = new FileRasterTileCache(Path.Combine(CacheFolder, "raster"), "frisco");
        private static readonly Lazy<LayerOverlay> RasterCached = new Lazy<LayerOverlay>(() => Raster(RasterCache));
        private static readonly Lazy<LayerOverlay> RasterUncached = new Lazy<LayerOverlay>(() => Raster(null));

        // Vector: the cache folder holds the cut tiles under the tile source's id.
        private static readonly FileTileCache VectorCache = NewVectorCache();
        private static readonly Lazy<VectorTileOverlay> VectorCached = new Lazy<VectorTileOverlay>(() => Vector(VectorCache));
        private static readonly Lazy<VectorTileOverlay> VectorUncached = new Lazy<VectorTileOverlay>(() => Vector(null));

        // Whether the request in hand got its vector tile from the cache, which says so when it
        // hands one back. The box goes with the request, so requests at the same time keep apart.
        private static readonly AsyncLocal<StrongBox<bool>> FromVectorCache = new AsyncLocal<StrongBox<bool>>();

        // The version of the tiles, which the ETag carries. Here tiles change only when the caches
        // are cleared, which stands in for the data or the styles changing: a new version, and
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

        // One raster tile, drawn by the overlay or read from its cache.
        [HttpGet("raster/tiles/{z:int}/{x:int}/{y:int}.png")]
        public Task<IActionResult> GetRasterTile(int z, int x, int y, CancellationToken cancellationToken, bool server = true, string browser = "no-cache") =>
            Serve(z, x, y, browser, async () =>
            {
                // GetTileImageAsync looks in the overlay's TileCache first and saves what it draws
                // there; the file being there already is what makes this a hit.
                var hit = server && System.IO.File.Exists(RasterCache.GetCacheFilePath(z, x, y));
                var png = await (server ? RasterCached : RasterUncached).Value.GetTileImageAsync(z, x, y, cancellationToken);
                return (png, hit);
            }, "image/png");

        // One vector tile, cut by the tile source or read from its cache.
        [HttpGet("vector/tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public Task<IActionResult> GetVectorTile(int z, int x, int y, CancellationToken cancellationToken, bool server = true, string browser = "no-cache") =>
            Serve(z, x, y, browser, async () =>
            {
                FromVectorCache.Value = new StrongBox<bool>();
                var mvt = await (server ? VectorCached : VectorUncached).Value.GetTileAsync(z, x, y, cancellationToken);
                // A vector tile comes gzipped, from the cache as from the cutter.
                if (mvt != null) Response.Headers.ContentEncoding = "gzip";
                return (mvt, FromVectorCache.Value.Value);
            }, "application/vnd.mapbox-vector-tile");

        // The browser's caching and the ETag, the same for either kind of tile. The Server-Timing
        // header tells the page where a tile came from: made ("miss"), read from the server's
        // cache ("hit"), or not sent at all because the browser's copy is still good
        // ("not-modified").
        private async Task<IActionResult> Serve(int z, int x, int y, string browser, Func<Task<(byte[] Tile, bool Hit)>> make, string contentType)
        {
            if (!IsTile(z, x, y) || !BrowserCaching.TryGetValue(browser, out var cacheControl)) return BadRequest();

            var watch = Stopwatch.StartNew();
            Response.Headers.CacheControl = cacheControl;
            if (browser != "no-store")
            {
                // The browser sends back the ETag it was given; if it is still the current one,
                // nothing is made and nothing is sent.
                var etag = $"\"{Interlocked.Read(ref version)}\"";
                Response.Headers.ETag = etag;
                if (Request.Headers.IfNoneMatch.Contains(etag))
                {
                    Response.Headers["Server-Timing"] = Timing("not-modified", watch);
                    return StatusCode(StatusCodes.Status304NotModified);
                }
            }

            var (tile, hit) = await make();
            Response.Headers["Server-Timing"] = Timing(hit ? "hit" : "miss", watch);
            return tile == null || tile.Length == 0 ? NoContent() : File(tile, contentType);
        }

        // The TileJSON for one kind of tile and one choice of caches: the choice rides along in
        // the tile address.
        [HttpGet("{kind}/tiles.json")]
        public IActionResult GetTileJson(string kind, bool server = true, string browser = "no-cache")
        {
            if ((kind != "raster" && kind != "vector") || !BrowserCaching.ContainsKey(browser)) return BadRequest();

            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            var extension = kind == "raster" ? "png" : "mvt";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { $"{site}/samples/cache-tiles/{kind}/tiles/{{z}}/{{x}}/{{y}}.{extension}?server={(server ? "true" : "false")}&browser={browser}" },
                maxzoom = MaxZoom,
                tileSize = 512,
                vector_layers = kind == "vector" ? new[] { new { id = "zoning" }, new { id = "streets" } } : null,
            });
        }

        // Empties both server caches and starts a new version of the tiles.
        [HttpPost("clear")]
        public IActionResult Clear()
        {
            RasterCache.ClearCache();
            VectorCache.ClearCache();
            Interlocked.Exchange(ref version, DateTime.UtcNow.Ticks);
            return NoContent();
        }

        private static string Timing(string source, Stopwatch watch) =>
            $"tile;desc={source};dur={watch.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)}";

        private static FileTileCache NewVectorCache()
        {
            var cache = new FileTileCache(Path.Combine(CacheFolder, "vector"));
            cache.GottenTile += (_, _) => { if (FromVectorCache.Value != null) FromVectorCache.Value.Value = true; };
            return cache;
        }

        // Zoning and streets: enough work that a tile from the cache is clearly quicker.
        private static LayerOverlay Raster(RasterTileCache cache)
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

        // The same zoning and streets as vector tiles. The source keeps no cut tiles in memory
        // here, so a tile not on disk is really cut again.
        private static VectorTileOverlay Vector(FileTileCache cache)
        {
            var tileSource = new FeatureSourceVectorTileSource { SourceId = "frisco", VectorTileCache = cache, MaxCachedCutTiles = 0 };
            tileSource.FeatureSources.Add("zoning", new ShapeFileFeatureSource(SampleData.Path("Shapefile/Zoning.shp")) { ProjectionConverter = new ProjectionConverter(2276, 3857) });
            tileSource.FeatureSources.Add("streets", new ShapeFileFeatureSource(SampleData.Path("Shapefile/Streets.shp")) { ProjectionConverter = new ProjectionConverter(2276, 3857) });
            return new VectorTileOverlay(tileSource);
        }

        // A tile address on the grid at a zoom this sample serves; anything else is a bad request.
        private static bool IsTile(int z, int x, int y) =>
            z >= 0 && z <= MaxZoom && x >= 0 && y >= 0 && x < (1L << z) && y < (1L << z);
    }
}
