using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Vector tiles kept in a file on the server - an MBTiles or a PMTiles archive - handed out
    /// as the archive holds them: nothing is cut, the overlay reads the tile and sends it on. The
    /// archive's metadata says which layers it holds and how far it reaches, and the TileJSON
    /// passes that on to the browser.
    /// </summary>
    [ApiController]
    [Route("samples/mbtiles-and-pmtiles")]
    public class MbTilesAndPmTilesController : ControllerBase
    {
        // The two archives, each opened once and kept. MBTiles is a SQLite database of tiles;
        // PMTiles is one file read by byte ranges.
        private static readonly Dictionary<string, Lazy<VectorTileOverlay>> Archives = new Dictionary<string, Lazy<VectorTileOverlay>>
        {
            ["mbtiles"] = new Lazy<VectorTileOverlay>(() => new VectorTileOverlay(new MbTilesVectorTileSource(SampleData.Path("Mbtiles/maplibre.mbtiles")))),
            ["pmtiles"] = new Lazy<VectorTileOverlay>(() => new VectorTileOverlay(new PmTilesVectorTileSource(SampleData.Path("Pmtiles/frisco.pmtiles")))),
        };

        // The style.json each archive came with.
        private static readonly Dictionary<string, string> Styles = new Dictionary<string, string>
        {
            ["mbtiles"] = "Mbtiles/style.json",
            ["pmtiles"] = "Pmtiles/style.json",
        };

        // One tile, as the archive holds it. Past the archive's deepest zoom the overlay answers
        // null, and so does a place the archive has nothing for: 204, which the map takes as
        // empty. TileJSON's maxzoom keeps the map from asking that deep at all.
        [HttpGet("{archive}/tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(string archive, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!Archives.TryGetValue(archive, out var overlay) || !OnGrid(z, x, y)) return BadRequest();

            var tile = await overlay.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // TileJSON from the archive's own metadata: its zoom range, its bounds and its layers.
        [HttpGet("{archive}/tiles.json")]
        public async Task<IActionResult> GetTileJson(string archive, CancellationToken cancellationToken)
        {
            if (!Archives.TryGetValue(archive, out var lazy)) return BadRequest();

            var overlay = lazy.Value;
            await overlay.OpenAsync(cancellationToken);
            var (extent, metadata) = overlay.TileSource switch
            {
                MbTilesVectorTileSource mbtiles => (mbtiles.GetBoundingBox(), mbtiles.MetadataJson),
                PmTilesVectorTileSource pmtiles => (pmtiles.GetBoundingBox(), pmtiles.MetadataJson),
                _ => throw new InvalidOperationException(),
            };

            // The layers the archive declares, as TileJSON lists them.
            var layers = new JsonArray();
            if (!string.IsNullOrEmpty(metadata) && JsonNode.Parse(metadata)?["vector_layers"] is JsonArray declared)
            {
                foreach (var layer in declared) layers.Add(new JsonObject { ["id"] = layer?["id"]?.GetValue<string>() });
            }

            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { $"{site}/samples/mbtiles-and-pmtiles/{archive}/tiles/{{z}}/{{x}}/{{y}}.mvt" },
                minzoom = overlay.TileSource.MinDataZoom,
                maxzoom = overlay.TileSource.MaxDataZoom,
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
                vector_layers = layers,
            });
        }

        // The style.json the archive came with, its source pointed at this server's TileJSON:
        // the page sets it on the map as it is.
        [HttpGet("{archive}/style.json")]
        public async Task<IActionResult> GetStyle(string archive)
        {
            if (!Styles.TryGetValue(archive, out var path)) return BadRequest();

            var style = JsonNode.Parse(await System.IO.File.ReadAllTextAsync(SampleData.Path(path))).AsObject();
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            var sources = style["sources"].AsObject();
            foreach (var name in sources.Select(pair => pair.Key).ToList())
            {
                sources[name] = new JsonObject { ["type"] = "vector", ["url"] = $"{site}/samples/mbtiles-and-pmtiles/{archive}/tiles.json" };
            }
            return Content(style.ToJsonString(), "application/json");
        }

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;
    }
}
