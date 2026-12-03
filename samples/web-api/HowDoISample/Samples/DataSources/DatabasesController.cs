using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Tables in databases, read by their feature sources and cut into vector tiles on the
    /// server. The first three are databases carried as a file; the last two are servers the
    /// site connects to. The connection is the only line that differs.
    /// </summary>
    [ApiController]
    [Route("samples/databases")]
    public class DatabasesController : ControllerBase
    {
        // ThinkGeo's demo server. The account is a read-only demo account, open to everyone
        // running these samples; use your own database and credentials in your application.
        private const string PostgreSqlConnection = "User ID=ThinkGeoTest;Password=ThinkGeoTestPassword;Host=demodb.thinkgeo.com;Port=5432;Database=postgres;Pooling=true;";
        private const string SqlServerConnection = "Server=demodb.thinkgeo.com;Database=thinkgeo;User Id=ThinkGeoTest;Password=ThinkGeoTestPassword;TrustServerCertificate=True;";

        // The databases the page offers, by the name their route goes by. Every source hands out
        // Web Mercator meters through its ProjectionConverter.
        private static readonly Dictionary<string, Database> Databases = new Dictionary<string, Database>
        {
            ["sqlite"] = new Database("SQLite", () => new SqliteFeatureSource("Data Source=" + SampleData.Path("SQLite/frisco-restaurants.sqlite") + ";", "restaurants", "id", "geometry") { ProjectionConverter = new ProjectionConverter(2276, 3857) }),
            ["geopackage"] = new Database("GeoPackage", () => new GdalFeatureSource(SampleData.Path("GeoPackage/mora_surficial_geology.gpkg")) { ProjectionConverter = new ProjectionConverter(26910, 3857) }),
            ["file-geodatabase"] = new Database("Esri File Geodatabase", () => new FileGeoDatabaseFeatureSource(SampleData.Path("FileGeoDatabase/zoning.gdb"), "zoning") { ProjectionConverter = new ProjectionConverter(2276, 3857) }),
            ["postgis"] = new Database("PostgreSQL / PostGIS", () => new PostgreSqlFeatureSource(PostgreSqlConnection, "countries", "gid", 4326) { ProjectionConverter = new ProjectionConverter(4326, 3857) }),
            ["sql-server"] = new Database("SQL Server", () => new SqlServerFeatureSource(SqlServerConnection, "frisco_coyote_sightings", "id") { ProjectionConverter = new ProjectionConverter(2276, 3857) }),
        };

        // One overlay per database, made the first time it is asked for and kept: the overlay
        // keeps its connection open and its tile cutter warm.
        private static readonly Dictionary<string, Lazy<VectorTileOverlay>> Overlays = Databases.ToDictionary(pair => pair.Key, pair => new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("data", pair.Value.Source());
            return new VectorTileOverlay(tileSource);
        }));

        // The databases, for the page to list.
        [HttpGet("databases")]
        public IActionResult GetDatabases() => Ok(Databases.Select(pair => new { id = pair.Key, name = pair.Value.Name }));

        // One vector tile of a table. A tile with nothing in it is null, answered with 204; a
        // database that cannot be reached is 503.
        [HttpGet("{database}/tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(string database, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!Overlays.TryGetValue(database, out var overlay) || !OnGrid(z, x, y)) return BadRequest();

            byte[] tile;
            try
            {
                tile = await overlay.Value.GetTileAsync(z, x, y, cancellationToken);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // The TileJSON of a table: its tile address, and the ground the table covers. Asking a
        // server is a round trip that can fail, and is answered 503 when it does.
        [HttpGet("{database}/tiles.json")]
        public IActionResult GetTileJson(string database)
        {
            if (!Databases.TryGetValue(database, out var entry)) return BadRequest();

            // A source of its own for the question, so the served one is left to its tiles.
            var source = entry.Source();
            RectangleShape extent;
            try
            {
                source.Open();
                extent = source.GetBoundingBox();
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = entry.Name + " could not be reached." });
            }
            finally
            {
                if (source.IsOpen) source.Close();
            }

            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                name = entry.Name,
                tiles = new[] { $"{site}/samples/databases/{database}/tiles/{{z}}/{{x}}/{{y}}.mvt" },
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
                vector_layers = new[] { new { id = "data" } },
            });
        }

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;

        private sealed record Database(string Name, Func<FeatureSource> Source);
    }
}
