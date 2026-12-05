using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Vector data in Robinson, Mollweide or any other projection, projected on the server with a
    /// GdalProjectionConverter and handed to the browser two ways. As vector tiles: a tile grid
    /// need not be Web Mercator's, so the server lays one over the projection's own world and
    /// cuts the tiles on it - the way for data too large to send whole. Or as one GeoJSON
    /// document in the projection's meters - simpler, for data as small as this. Either way the
    /// browser's map - OpenLayers, which takes any projection - is set up in the same projection
    /// and draws what comes; it converts nothing.
    /// </summary>
    [ApiController]
    [Route("samples/vector-tiles-in-any-projection")]
    public class VectorTilesInAnyProjectionController : ControllerBase
    {
        private const int TileSize = 512;
        private const int MaxZoom = 10;

        // The projections offered, as proj strings; null is Web Mercator. Each has the area of the
        // world, in degrees, its data is cut to: all of it for the world projections, the latitudes
        // Web Mercator can show, and North America for the US National Atlas - far from its center
        // a regional projection folds the world over on itself.
        private static readonly Dictionary<string, (string Name, string Proj4, RectangleShape Area)> Projections = new Dictionary<string, (string, string, RectangleShape)>
        {
            ["spherical-mercator"] = ("Spherical Mercator", null, new RectangleShape(-180, 85, 180, -85)),
            ["robinson"] = ("Robinson", "+proj=robin +lon_0=0 +x_0=0 +y_0=0 +datum=WGS84 +units=m +no_defs", new RectangleShape(-180, 90, 180, -90)),
            ["mollweide"] = ("Mollweide", "+proj=moll +lon_0=0 +x_0=0 +y_0=0 +datum=WGS84 +units=m +no_defs", new RectangleShape(-180, 90, 180, -90)),
            ["us-national-atlas"] = ("US National Atlas Equal Area", "+proj=laea +lat_0=45 +lon_0=-100 +x_0=0 +y_0=0 +a=6370997 +b=6370997 +units=m +no_defs", new RectangleShape(-170, 80, -50, 10)),
        };

        // Each projection's grid, tiles and GeoJSON, made on first use and kept.
        private static readonly Dictionary<string, Lazy<(RectangleShape Grid, RectangleShape View, VectorTileOverlay Tiles, byte[] GeoJson)>> Worlds = Projections
            .ToDictionary(pair => pair.Key, pair => new Lazy<(RectangleShape, RectangleShape, VectorTileOverlay, byte[])>(() => WorldIn(pair.Value.Proj4, pair.Value.Area)));

        // The projections, for the page's list.
        [HttpGet("projections")]
        public IActionResult GetProjections() =>
            Ok(Projections.Select(pair => new { id = pair.Key, name = pair.Value.Name }));

        // The grid of a projection: its world made square, cut into 512-pixel tiles from the top
        // left, halving at each zoom; and the part of it the data covers, for the map to open on.
        // The browser builds the same grid from this answer, so both sides mean the same tile by
        // z/x/y.
        [HttpGet("{projection}/grid.json")]
        public IActionResult GetGrid(string projection)
        {
            if (!Worlds.TryGetValue(projection, out var world)) return BadRequest();

            var (grid, view, _, _) = world.Value;
            return Ok(new
            {
                proj4 = Projections[projection].Proj4,
                extent = new[] { grid.MinX, grid.MinY, grid.MaxX, grid.MaxY },
                view = new[] { view.MinX, view.MinY, view.MaxX, view.MaxY },
                resolutions = Enumerable.Range(0, MaxZoom + 1).Select(zoom => grid.Width / TileSize / Math.Pow(2, zoom)),
                tileSize = TileSize,
            });
        }

        // One vector tile on the projection's grid, gzipped as the overlay hands it out.
        [HttpGet("{projection}/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(string projection, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!Worlds.TryGetValue(projection, out var world)) return BadRequest();
            if (z < 0 || z > MaxZoom || x < 0 || y < 0 || x >= 1 << z || y >= 1 << z) return BadRequest();

            var tile = await world.Value.Tiles.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // The same four layers as one GeoJSON document of feature collections, in the projection's
        // meters, gzipped.
        [HttpGet("{projection}/world.json")]
        public IActionResult GetGeoJson(string projection)
        {
            if (!Worlds.TryGetValue(projection, out var world)) return BadRequest();

            Response.Headers.ContentEncoding = "gzip";
            return File(world.Value.GeoJson, "application/json");
        }

        // The world in a projection, as four layers: the edge of the area shown, a graticule every
        // 30 degrees, the countries, and a point inside each country to hang its name on - cut
        // into tiles on that projection's grid, and written out whole as GeoJSON.
        private static (RectangleShape Grid, RectangleShape View, VectorTileOverlay Tiles, byte[] GeoJson) WorldIn(string proj4, RectangleShape area)
        {
            var converter = proj4 == null ? new GdalProjectionConverter(4326, 3857) : new GdalProjectionConverter(4326, proj4);
            converter.Open();
            try
            {
                // Each country cut to the area and simplified to a tenth of a degree, which the
                // world at this size cannot tell apart, before it is projected.
                var countries = new List<Feature>();
                var labels = new List<Feature>();
                var source = new ShapeFileFeatureSource(SampleData.Path("Shapefile/Countries02.shp"));
                source.Open();
                foreach (var country in source.GetFeaturesInsideBoundingBox(area, new[] { "CNTRY_NAME", "COLOR_MAP" }))
                {
                    if (country.GetShape() is not AreaBaseShape shape) continue;
                    var inside = shape.GetIntersection(area);
                    if (inside == null || inside.Polygons.Count == 0) continue;
                    // An island smaller than the tolerance simplifies to nothing, and stays as it is.
                    var simple = inside.Simplify(0.1, SimplificationType.DouglasPeucker);
                    var projected = converter.ConvertToExternalProjection(simple == null || simple.Polygons.Count == 0 ? inside : simple);

                    var name = country.ColumnValues["CNTRY_NAME"];
                    countries.Add(new Feature(projected, new Dictionary<string, string> { ["name"] = name, ["color"] = country.ColumnValues["COLOR_MAP"] }));

                    // The name goes inside the country's largest part, found on the country as it
                    // was read - simplifying can leave a part crossing itself - and only that point
                    // projected. Its size goes with it, so the browser can leave the names of small
                    // countries for when it zooms in.
                    var largest = inside.Polygons.OrderByDescending(polygon => polygon.GetArea(GeographyUnit.DecimalDegree, AreaUnit.SquareMeters)).First();
                    var center = largest.GetCenterPoint();
                    var point = largest.Contains(center) ? center : largest.GetClosestPointTo(center, GeographyUnit.DecimalDegree);
                    var size = Math.Sqrt(((AreaBaseShape)converter.ConvertToExternalProjection(largest)).GetArea(GeographyUnit.Meter, AreaUnit.SquareMeters));
                    labels.Add(new Feature(converter.ConvertToExternalProjection(point), new Dictionary<string, string> { ["name"] = name, ["size"] = size.ToString("0", CultureInfo.InvariantCulture) }));
                }
                source.Close();

                // Meridians and parallels every 30 degrees, a point a degree, so they bend as the
                // projection bends them; and the edge of the area, the same way.
                var graticule = new List<Feature>();
                for (var lon = Math.Ceiling(area.MinX / 30) * 30; lon <= area.MaxX; lon += 30)
                    graticule.Add(new Feature(converter.ConvertToExternalProjection(Line(lon, area.MinY, lon, area.MaxY))));
                for (var lat = Math.Ceiling(area.MinY / 30) * 30; lat <= area.MaxY; lat += 30)
                    graticule.Add(new Feature(converter.ConvertToExternalProjection(Line(area.MinX, lat, area.MaxX, lat))));
                var edge = new RingShape(Line(area.MinX, area.MinY, area.MinX, area.MaxY).Vertices
                    .Concat(Line(area.MinX, area.MaxY, area.MaxX, area.MaxY).Vertices)
                    .Concat(Line(area.MaxX, area.MaxY, area.MaxX, area.MinY).Vertices)
                    .Concat(Line(area.MaxX, area.MinY, area.MinX, area.MinY).Vertices));
                var outline = (PolygonShape)converter.ConvertToExternalProjection(new PolygonShape(edge));

                // The tiles are cut on a grid over this projection's world, from sources already in
                // its meters. Each layer goes by its name inside a tile.
                var grid = proj4 == null ? MaxExtents.SphericalMercator : GridOf(converter);
                var tiles = new FeatureSourceVectorTileSource(grid, GeographyUnit.Meter);
                tiles.FeatureSources.Add("outline", new InMemoryFeatureSource(new FeatureSourceColumn[0], new[] { new Feature(outline) }));
                tiles.FeatureSources.Add("graticule", new InMemoryFeatureSource(new FeatureSourceColumn[0], graticule));
                tiles.FeatureSources.Add("countries", new InMemoryFeatureSource(new[] { new FeatureSourceColumn("name"), new FeatureSourceColumn("color") }, countries));
                tiles.FeatureSources.Add("labels", new InMemoryFeatureSource(new[] { new FeatureSourceColumn("name"), new FeatureSourceColumn("size") }, labels));
                // To the meter, which is plenty for the world and a third of the text.
                var json = $"{{\"outline\":{Collection(new[] { new Feature(outline) })},\"graticule\":{Collection(graticule)},\"countries\":{Collection(countries)},\"labels\":{Collection(labels)}}}";
                return (grid, outline.GetBoundingBox(), new VectorTileOverlay(tiles), Gzip(Regex.Replace(json, @"(-?\d+)\.\d+", "$1")));
            }
            finally
            {
                converter.Close();
            }
        }

        private static string Collection(IEnumerable<Feature> features) =>
            "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", features.Select(feature => feature.GetGeoJson())) + "]}";

        private static byte[] Gzip(string text)
        {
            using var zipped = new MemoryStream();
            using (var gzip = new GZipStream(zipped, CompressionLevel.Optimal))
            {
                gzip.Write(System.Text.Encoding.UTF8.GetBytes(text));
            }
            return zipped.ToArray();
        }

        // A line from one point to another in degrees, a point every degree of the way.
        private static LineShape Line(double fromLon, double fromLat, double toLon, double toLat)
        {
            var steps = (int)Math.Ceiling(Math.Max(Math.Abs(toLon - fromLon), Math.Abs(toLat - fromLat)));
            return new LineShape(Enumerable.Range(0, steps + 1).Select(i => new Vertex(fromLon + (toLon - fromLon) * i / steps, fromLat + (toLat - fromLat) * i / steps)));
        }

        // The square around the world in a projection other than Web Mercator, whose own square
        // is MaxExtents.SphericalMercator. The world's bounds there are found by
        // putting a lattice of points, one every degree, through the projection: in an azimuthal
        // projection the edge of the world is not the dateline or a pole, so the corners of the
        // degree box would not do.
        private static RectangleShape GridOf(ProjectionConverter converter)
        {
            var lattice = new List<Vertex>();
            for (var lat = -90; lat <= 90; lat++)
                for (var lon = -180; lon <= 180; lon++)
                    lattice.Add(new Vertex(lon, lat));
            var projected = converter.ConvertToExternalProjection(lattice).Where(v => double.IsFinite(v.X) && double.IsFinite(v.Y)).ToList();
            var world = new RectangleShape(projected.Min(v => v.X), projected.Max(v => v.Y), projected.Max(v => v.X), projected.Min(v => v.Y));

            var side = Math.Max(world.Width, world.Height);
            var center = world.GetCenterPoint();
            return new RectangleShape(center.X - side / 2, center.Y + side / 2, center.X + side / 2, center.Y - side / 2);
        }
    }
}
