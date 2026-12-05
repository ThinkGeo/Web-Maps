using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Pictures from an OGC image service - a WMS or a WMTS - fetched by the server and served
    /// as this site's own PNG tiles. The browser only ever asks this site: the service's address,
    /// and any key it needs, stay on the server, the service does not have to allow the browser's
    /// origin, and a WMS that draws on demand and a WMTS cut on its own matrix set come out as
    /// the same 512-pixel tiles.
    /// </summary>
    [ApiController]
    [Route("samples/imagery-services")]
    public class ImageryServicesController : ControllerBase
    {
        private static readonly Dictionary<string, Service> Services = new Dictionary<string, Service>
        {
            // A WMS draws on demand: the server asks for the exact extent of every tile, so the
            // service's layer can be drawn at any scale. This one covers Europe.
            ["wms"] = new Service("WMS - OpenStreetMap Europe, mundialis", new[] { 9.8815, 47.3537, 4.0 }, new[] { -31.26, 30.05, 46.69, 80.63 }, () =>
            {
                var wms = new WmsAsyncLayer(new Uri("https://ows.mundialis.de/osm/service")) { Crs = "EPSG:3857" };
                wms.ActiveLayerNames.Add("osm_europe");
                wms.ActiveStyleNames.Add("default");
                return wms;
            }),
            // A WMTS serves tiles already cut on a matrix set it names. The layer is tied to one
            // of them, and the server has to ask on that matrix set and in that format.
            ["wmts"] = new Service("WMTS - national map of Switzerland, swisstopo", new[] { 7.4111, 46.926, 9.0 }, new[] { 5.95, 45.81, 10.5, 47.81 }, () =>
                new WmtsAsyncLayer(new Uri("https://wmts.geo.admin.ch/EPSG/3857/1.0.0/WMTSCapabilities.xml"))
                {
                    ActiveLayerName = "ch.swisstopo.pixelkarte-farbe",
                    ActiveStyleName = "ch.swisstopo.pixelkarte-farbe",
                    TileMatrixSetName = "3857_19",
                    OutputFormat = "image/jpeg",
                }),
        };

        // One overlay per service, made the first time it is asked for and kept: the layer reads
        // the service's capabilities once, when it opens.
        private static readonly Dictionary<string, Lazy<LayerOverlay>> Overlays = Services.ToDictionary(pair => pair.Key, pair => new Lazy<LayerOverlay>(() =>
        {
            var overlay = new LayerOverlay();
            overlay.Layers.Add(pair.Value.Layer());
            return overlay;
        }));

        // One 512-pixel PNG tile, drawn from what the service sent back. A service that does not
        // answer is 502.
        [HttpGet("{service}/tiles/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetTile(string service, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!Overlays.TryGetValue(service, out var overlay) || !OnGrid(z, x, y)) return BadRequest();

            try
            {
                return File(await overlay.Value.GetTileImageAsync(z, x, y, cancellationToken), "image/png");
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                return StatusCode(StatusCodes.Status502BadGateway);
            }
        }

        // TileJSON: the tile address, where to look, and the ground the service covers.
        [HttpGet("{service}/tiles.json")]
        public IActionResult GetTileJson(string service)
        {
            if (!Services.TryGetValue(service, out var entry)) return BadRequest();

            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                name = entry.Name,
                tiles = new[] { $"{site}/samples/imagery-services/{service}/tiles/{{z}}/{{x}}/{{y}}.png" },
                center = entry.Center,
                bounds = entry.Bounds,
            });
        }

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;

        private sealed record Service(string Name, double[] Center, double[] Bounds, Func<AsyncLayer> Layer);
    }
}
