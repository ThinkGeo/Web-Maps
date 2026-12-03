using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Data in one projection, shown on a map in another. A ProjectionConverter does the work in
    /// two places: called on shapes the server holds, it hands back new shapes in the target
    /// projection; set on a feature source, it converts every feature the source reads, so a
    /// whole layer is reprojected without the rest of the code knowing.
    /// </summary>
    [ApiController]
    [Route("samples/reproject-your-data")]
    public class ReprojectYourDataController : ControllerBase
    {
        // Enough for a page of hand-typed shapes, and a cap on what one request can ask for.
        private const int MaxShapes = 50;
        private const int MaxTextLength = 20_000;

        // Frisco's zoning, stored in Texas state plane feet (EPSG:2276) and cut into Web Mercator
        // vector tiles. Made once and kept: the overlay keeps the shapefile open.
        private static readonly Lazy<VectorTileOverlay> Zoning = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("zoning", ZoningSource());
            return new VectorTileOverlay(tileSource);
        });

        public record ShapesRequest(string Wkt);

        // Shapes the browser typed as well-known text in longitude and latitude (EPSG:4326), one
        // per line, converted to the map's Web Mercator meters (EPSG:3857). The answer holds the
        // converted text, and the same shapes as GeoJSON for the map to draw.
        [HttpPost("shapes")]
        public IActionResult ConvertShapes(ShapesRequest request)
        {
            if (string.IsNullOrWhiteSpace(request?.Wkt) || request.Wkt.Length > MaxTextLength)
                return BadRequest($"Send up to {MaxTextLength} characters of well-known text, one shape per line.");

            var lines = request.Wkt.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
            if (lines.Count > MaxShapes) return BadRequest($"Send at most {MaxShapes} shapes.");

            var shapes = new List<BaseShape>();
            for (var i = 0; i < lines.Count; i++)
            {
                try
                {
                    shapes.Add(BaseShape.CreateShapeFromWellKnownData(lines[i]));
                }
                catch (Exception)
                {
                    return BadRequest($"Line {i + 1} is not well-known text.");
                }
            }

            // A converter is not safe to share between requests, so each request opens its own.
            var converter = new ProjectionConverter(4326, 3857);
            converter.Open();
            var converted = shapes.Select(shape => converter.ConvertToExternalProjection(shape)).ToList();
            converter.Close();

            return Ok(new
            {
                converted = converted.Select(shape => shape.GetWellKnownText()),
                features = JsonSerializer.Deserialize<JsonElement>(GeoJson.Collection(converted)),
                bounds = GeoJson.Bounds(MapUtil.GetBoundingBoxOfItems(converted)),
            });
        }

        // One vector tile of the zoning, already in Web Mercator: the source's converter did it
        // as the features were read.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (z < 0 || z > 22 || x < 0 || y < 0 || x >= 1 << z || y >= 1 << z) return BadRequest();

            var tile = await Zoning.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // TileJSON for the zoning tiles. The bounds come from the same converted source, so they
        // are in meters too before they are turned into the degrees TileJSON wants.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson()
        {
            var zoning = ZoningSource();
            zoning.Open();
            var extent = zoning.GetBoundingBox();
            zoning.Close();

            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { site + "/samples/reproject-your-data/tiles/{z}/{x}/{y}.mvt" },
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
                vector_layers = new[] { new { id = "zoning" } },
            });
        }

        // The converter on the source is the whole of the reprojection: from the file's
        // projection to the map's.
        private static ShapeFileFeatureSource ZoningSource() =>
            new ShapeFileFeatureSource(SampleData.Path("Shapefile/Zoning.shp"))
            {
                ProjectionConverter = new ProjectionConverter(2276, 3857),
            };
    }
}
