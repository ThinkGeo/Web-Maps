using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Data that changes on the server, and a browser that follows. The server reads NOAA's
    /// weather stations and asks NOAA again on a timer; when what it has changed, it moves a
    /// version number on. The page asks for that number now and then, and when it moves, asks
    /// for the tiles again under the new number.
    /// </summary>
    [ApiController]
    [Route("samples/live-data")]
    public class LiveDataController : ControllerBase
    {
        // NOAA adds observations through the hour, so most refreshes find something new.
        private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(5);

        // The stations and what each is reading now, in latitude and longitude. The source is
        // safe to read from several requests at once, and to update while they read.
        private static readonly NoaaWeatherStationFeatureSource Stations = new NoaaWeatherStationFeatureSource
        {
            ProjectionConverter = new ProjectionConverter(4326, 3857),
        };

        // The timer is kept in a field so that it is not collected while it runs.
        private static Timer refresher;
        private static int refreshing;
        private static int version;
        private static int fingerprint;
        private static DateTime checkedAt;
        private static DateTime changedAt;

        // Made once, on the first request: the stations are read, and the timer that reads
        // them again is started.
        private static readonly Lazy<VectorTileOverlay> Overlay = new Lazy<VectorTileOverlay>(() =>
        {
            Stations.Open();
            Remember();
            refresher = new Timer(_ => Refresh(), null, RefreshEvery, RefreshEvery);

            // A tile is cut from the stations as they are now, never kept from an earlier cut.
            // Past zoom 8 the browser enlarges the zoom 8 tiles itself.
            var tileSource = new FeatureSourceVectorTileSource { MaxCachedCutTiles = 0, MaxDataZoom = 8 };
            tileSource.FeatureSources.Add("stations", Stations);
            return new VectorTileOverlay(tileSource);
        });

        // One vector tile. The version in its address is the browser's, to tell one round of
        // data from the next; the tile is always cut from the data as it is now.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!OnGrid(z, x, y)) return BadRequest();

            var tile = await Overlay.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // TileJSON, with the current version in the tile address.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson()
        {
            // The first request waits for the first read of NOAA, so the version is a real one.
            _ = Overlay.Value;
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { $"{site}/samples/live-data/tiles/{{z}}/{{x}}/{{y}}.mvt?v={version}" },
                maxzoom = 8,
                vector_layers = new[] { new { id = "stations" } },
            });
        }

        // What the page polls: the version, when NOAA was last asked, and when the answer last
        // differed from the one before.
        [HttpGet("status")]
        public IActionResult GetStatus()
        {
            _ = Overlay.Value;
            Response.Headers.CacheControl = "no-store";
            return Ok(new { version, checkedAt, changedAt, refreshMinutes = RefreshEvery.TotalMinutes, stations = Stations.GetCount() });
        }

        // Asks NOAA for the latest observations. A refresh still running when the timer comes
        // round again is left to finish; one that fails leaves the last good data in place.
        private static void Refresh()
        {
            if (Interlocked.Exchange(ref refreshing, 1) == 1) return;
            try
            {
                Stations.UpdateWeatherStations();
                Remember();
            }
            finally
            {
                Interlocked.Exchange(ref refreshing, 0);
            }
        }

        // Notes the time, and moves the version on when the readings differ from the last ones.
        private static void Remember()
        {
            var readings = Stations.GetStationFeatures().Values
                .Select(feature => feature.ColumnValues["StationId"] + ":" + feature.ColumnValues["Temperature"] + ":" + feature.ColumnValues["Description"])
                .OrderBy(reading => reading, StringComparer.Ordinal);
            var latest = string.Join("|", readings).GetHashCode();
            checkedAt = DateTime.UtcNow;
            if (latest != fingerprint || version == 0)
            {
                fingerprint = latest;
                changedAt = checkedAt;
                Interlocked.Increment(ref version);
            }
        }

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;
    }
}
