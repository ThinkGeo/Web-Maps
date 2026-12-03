using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// A data format of your own: a FeatureSource that reads a CSV of GPS points, written below in
    /// this file. Once it hands out features, the SDK does the rest - the projection, the
    /// bounding box, the tile cutting - and the map treats it like any shapefile.
    /// </summary>
    [ApiController]
    [Route("samples/custom-data-source")]
    public class CustomDataSourceController : ControllerBase
    {
        // Made once and kept, like any other source's overlay.
        private static readonly Lazy<VectorTileOverlay> Route = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("route", RouteSource());
            return new VectorTileOverlay(tileSource);
        });

        // One vector tile. A tile with no points in it is null, answered with 204.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!OnGrid(z, x, y)) return BadRequest();

            var tile = await Route.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // TileJSON: the tile address, and the ground the points cover - worked out by the base
        // class from the features the CSV source handed it.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson()
        {
            var route = RouteSource();
            route.Open();
            var extent = route.GetBoundingBox();
            var count = route.GetCount();
            route.Close();

            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                description = $"{count} GPS points read from vehicle-route.csv",
                tiles = new[] { site + "/samples/custom-data-source/tiles/{z}/{x}/{y}.mvt" },
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
                vector_layers = new[] { new { id = "route" } },
            });
        }

        // The CSV is in latitude and longitude; the tiles are in Web Mercator meters.
        private static SimpleCsvFeatureSource RouteSource() =>
            new SimpleCsvFeatureSource(SampleData.Path("Csv/vehicle-route.csv"))
            {
                ProjectionConverter = new ProjectionConverter(4326, 3857),
            };

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;

        /// <summary>
        /// A FeatureSource over a CSV of "latitude,longitude" lines. Reading them is the whole
        /// job: one method returns every feature, and the base class answers every other
        /// question - by extent, by id, the count - from it.
        /// </summary>
        public class SimpleCsvFeatureSource : FeatureSource
        {
            private readonly string path;
            private Collection<Feature> features;

            public SimpleCsvFeatureSource(string csvPath)
            {
                path = csvPath;
            }

            // Read once and kept: the file is small, and the source is read for every tile.
            protected override Collection<Feature> GetAllFeaturesCore(IEnumerable<string> returningColumnNames)
            {
                if (features != null) return features;

                var read = new Collection<Feature>();
                foreach (var line in System.IO.File.ReadLines(path))
                {
                    var parts = line.Split(',');
                    if (parts.Length < 2) continue;
                    read.Add(new Feature(double.Parse(parts[1], CultureInfo.InvariantCulture), double.Parse(parts[0], CultureInfo.InvariantCulture)));
                }
                return features = read;
            }
        }
    }
}
