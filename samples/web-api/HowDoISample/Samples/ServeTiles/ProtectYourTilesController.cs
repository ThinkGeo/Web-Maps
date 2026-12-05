using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Tiles only for clients that hold a key. Every route checks the key before it does any
    /// work, and answers 401 without it. A browser map can put the key in the query string; any
    /// other client can send it in a header instead.
    /// </summary>
    /// <remarks>
    /// Serving the tiles to pages on another site also takes CORS: [EnableCors] names a policy
    /// that Program.cs registers with builder.Services.AddCors(...), and app.UseCors() runs
    /// before the controllers. A key in a header makes the browser ask first with an OPTIONS
    /// request, which that middleware answers too.
    /// </remarks>
    [ApiController]
    [EnableCors("TileClients")]
    [Route("samples/protect-your-tiles")]
    public class ProtectYourTilesController : ControllerBase
    {
        private const int MaxZoom = 19;

        // The key a client must hold. A real site keeps its keys in configuration or a database,
        // one per client, so a key can be withdrawn on its own.
        private const string ApiKey = "frisco-sample-key";

        // Frisco's zoning, parks and streets, the same as Getting Started serves.
        private static readonly Lazy<VectorTileOverlay> Frisco = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("zoning", Shapefile("Zoning.shp"));
            tileSource.FeatureSources.Add("parks", Shapefile("Parks.shp"));
            tileSource.FeatureSources.Add("streets", Shapefile("Streets.shp"));
            return new VectorTileOverlay(tileSource);
        });

        // The TileJSON is behind the key too, and writes the key into the tile address it hands
        // out, so a map given this one address can fetch every tile.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson(string key = null)
        {
            key = KeyOf(key);
            if (!IsValid(key)) return Unauthorized();

            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { $"{site}/samples/protect-your-tiles/tiles/{{z}}/{{x}}/{{y}}.mvt?key={Uri.EscapeDataString(key)}" },
                maxzoom = MaxZoom,
                vector_layers = new[] { new { id = "zoning" }, new { id = "parks" }, new { id = "streets" } },
            });
        }

        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken, string key = null)
        {
            if (!IsValid(KeyOf(key))) return Unauthorized();
            if (z < 0 || z > MaxZoom || x < 0 || y < 0 || x >= (1L << z) || y >= (1L << z)) return BadRequest();

            var tile = await Frisco.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // One of Frisco's shapefiles, read in Texas state plane feet (EPSG:2276) and cut in Web
        // Mercator meters (EPSG:3857).
        private static ShapeFileFeatureSource Shapefile(string name) =>
            new ShapeFileFeatureSource(SampleData.Path("Shapefile/" + name)) { ProjectionConverter = new ProjectionConverter(2276, 3857) };

        // The key from the query string, or else from the X-Api-Key header.
        private string KeyOf(string key) => key ?? Request.Headers["X-Api-Key"].ToString();

        // The comparison takes the same time however much of the key is right, so timing the
        // answers tells nothing about the key.
        private static bool IsValid(string key) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(ApiKey));
    }
}
