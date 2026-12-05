using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Features from a web service - a WFS 2.0 or an OGC API Features service - read by the
    /// server as each tile needs them and cut into vector tiles. The browser never calls the
    /// service: it only sees this server's tiles.
    /// </summary>
    [ApiController]
    [Route("samples/feature-services")]
    public class FeatureServicesController : ControllerBase
    {
        private static readonly Dictionary<string, Service> Services = new Dictionary<string, Service>
        {
            // Cadastral parcels of the Netherlands from PDOK's WFS 2.0 service, asked for in Web
            // Mercator so nothing is converted on the way.
            ["wfs"] = new Service("WFS 2.0 - parcels of the Netherlands, PDOK", "parcels", 16, 17, new[] { 4.8954, 52.3719, 16.0 }, () =>
                new WfsV2AsyncFeatureSource("https://service.pdok.nl/kadaster/kadastralekaart/wfs/v5_0", "kadastralekaart:Perceel")
                {
                    TimeoutInSeconds = 120,
                    Crs = "urn:ogc:def:crs:EPSG::3857",
                }),
            // Named places of Spain from the IGN's OGC API Features service, in latitude and
            // longitude and converted before the tiles are cut.
            ["ogc-api"] = new Service("OGC API Features - named places of Spain, IGN", "places", 13, 14, new[] { 2.1172, 41.3045, 13.0 }, () =>
                new OgcApiAsyncFeatureSource("https://api-features.ign.es", "namedplace")
                {
                    ProjectionConverter = new ProjectionConverter(4326, 3857),
                }),
        };

        // One overlay per service, made the first time it is asked for and kept. A low-zoom tile
        // would be a query for half a country, so tiles are cut only from MinDataZoom; past
        // MaxDataZoom the browser enlarges the deepest tiles rather than asking the service again.
        private static readonly Dictionary<string, Lazy<VectorTileOverlay>> Overlays = Services.ToDictionary(pair => pair.Key, pair => new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource
            {
                MinDataZoom = pair.Value.MinZoom,
                MaxDataZoom = pair.Value.MaxZoom,
            };
            tileSource.FeatureSources.Add(pair.Value.Layer, pair.Value.Source());
            return new VectorTileOverlay(tileSource);
        }));

        // One vector tile. Outside the zoom range, or with nothing there, it is 204; a service
        // that does not answer is 502.
        [HttpGet("{service}/tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(string service, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!Overlays.TryGetValue(service, out var overlay) || !OnGrid(z, x, y)) return BadRequest();
            var entry = Services[service];
            if (z < entry.MinZoom || z > entry.MaxZoom) return NoContent();

            byte[] tile;
            try
            {
                tile = await overlay.Value.GetTileAsync(z, x, y, cancellationToken);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                return StatusCode(StatusCodes.Status502BadGateway);
            }
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // TileJSON: the tile address, the zoom range the tiles are cut in, and where to look.
        [HttpGet("{service}/tiles.json")]
        public IActionResult GetTileJson(string service)
        {
            if (!Services.TryGetValue(service, out var entry)) return BadRequest();

            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                name = entry.Name,
                tiles = new[] { $"{site}/samples/feature-services/{service}/tiles/{{z}}/{{x}}/{{y}}.mvt" },
                minzoom = entry.MinZoom,
                maxzoom = entry.MaxZoom,
                center = entry.Center,
                vector_layers = new[] { new { id = entry.Layer } },
            });
        }

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;

        private sealed record Service(string Name, string Layer, int MinZoom, int MaxZoom, double[] Center, Func<AsyncFeatureSource> Source);
    }
}
