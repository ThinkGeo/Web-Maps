using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Vector files of many formats, each read by its own feature source and cut into vector
    /// tiles on the server. Only the line that makes the source differs from format to format:
    /// the overlay, the tile route and the TileJSON are the same for all of them.
    /// </summary>
    [ApiController]
    [Route("samples/vector-file-formats")]
    public class VectorFileFormatsController : ControllerBase
    {
        // The formats the page offers, by the name their route goes by. Every source hands out
        // Web Mercator meters: the files stored otherwise carry a ProjectionConverter.
        private static readonly Dictionary<string, Format> Formats = new Dictionary<string, Format>
        {
            ["shapefile"] = new Format("Shapefile", () => new ShapeFileFeatureSource(SampleData.Path("Shapefile/Hike_Bike.shp")) { ProjectionConverter = new ProjectionConverter(2276, 3857) }),
            ["geojson"] = new Format("GeoJSON", () => new GeoJsonFeatureSource(SampleData.Path("GeoJson/pittsburghpacity-designated-historic-districts.geojson")) { ProjectionConverter = new ProjectionConverter(4326, 3857) }),
            ["kml"] = new Format("KML", () => new KmlGdalFeatureSource(SampleData.Path("Kml/Frisco.kml")) { ProjectionConverter = new ProjectionConverter(4326, 3857) }),
            ["gpx"] = new Format("GPX", () => new GpxFeatureSource(SampleData.Path("Gpx/Hike_Bike.gpx")) { ProjectionConverter = new ProjectionConverter(4326, 3857) }),
            ["tab"] = new Format("MapInfo TAB", () => new TabFeatureSource(SampleData.Path("Tab/City_ETJ.tab")) { ProjectionConverter = new ProjectionConverter(2276, 3857) }),
            ["tinygeo"] = new Format("TinyGeo", () => new TinyGeoFeatureSource(SampleData.Path("TinyGeo/Zoning.tgeo")) { ProjectionConverter = new ProjectionConverter(2276, 3857) }),
            // The US states, written in Web Mercator meters already.
            ["wkb"] = new Format("WKB", () => new WkbFileFeatureSource(SampleData.Path("Wkb/USStates.wkb"))),
            ["in-memory"] = new Format("In memory, from a CSV", MosquitoTraps),
        };

        // One overlay per format, made the first time the format is asked for and kept: the
        // overlay keeps its file open and its tile cutter warm.
        private static readonly Dictionary<string, Lazy<VectorTileOverlay>> Overlays = Formats.ToDictionary(pair => pair.Key, pair => new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("features", pair.Value.Source());
            return new VectorTileOverlay(tileSource);
        }));

        // The formats, for the page to list.
        [HttpGet("formats")]
        public IActionResult GetFormats() => Ok(Formats.Select(pair => new { id = pair.Key, name = pair.Value.Name }));

        // One vector tile of a format. A tile with nothing in it is null, answered with 204.
        [HttpGet("{format}/tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(string format, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!Overlays.TryGetValue(format, out var overlay) || !OnGrid(z, x, y)) return BadRequest();

            var tile = await overlay.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // The TileJSON of a format: its tile address, and the ground its file covers.
        [HttpGet("{format}/tiles.json")]
        public IActionResult GetTileJson(string format)
        {
            if (!Formats.TryGetValue(format, out var entry)) return BadRequest();

            // A source of its own for the question, so the served one is left to its tiles.
            var source = entry.Source();
            source.Open();
            RectangleShape extent;
            try
            {
                // GDAL reports a KML's extent as the whole world; its features say where it is.
                extent = format == "kml" ? MapUtil.GetBoundingBoxOfItems(source.GetAllFeatures(ReturningColumnsType.NoColumns)) : source.GetBoundingBox();
            }
            finally
            {
                source.Close();
            }

            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                name = entry.Name,
                tiles = new[] { $"{site}/samples/vector-file-formats/{format}/tiles/{{z}}/{{x}}/{{y}}.mvt" },
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
                vector_layers = new[] { new { id = "features" } },
            });
        }

        // Features built in memory are a source like any file: here a count of mosquitoes per
        // trap, read from "x,y,count" lines in Web Mercator meters.
        private static FeatureSource MosquitoTraps()
        {
            var features = new List<Feature>();
            foreach (var line in System.IO.File.ReadLines(SampleData.Path("Csv/Frisco_Mosquitos.csv")))
            {
                var parts = line.Split(',');
                if (parts.Length < 3) continue;
                var x = double.Parse(parts[0], CultureInfo.InvariantCulture);
                var y = double.Parse(parts[1], CultureInfo.InvariantCulture);
                features.Add(new Feature(new PointShape(x, y), new Dictionary<string, string> { ["Count"] = parts[2] }));
            }
            return new InMemoryFeatureSource(new[] { new FeatureSourceColumn("Count") }, features);
        }

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;

        private sealed record Format(string Name, Func<FeatureSource> Source);
    }
}
