using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// The world in Robinson, Mollweide or any other projection, projected on the server. Vector
    /// data - the world's countries, in latitude and longitude - is projected by a
    /// GdalProjectionConverter and answered as GeoJSON in the projection's meters, which the
    /// browser draws as it comes. Raster data - ThinkGeo Cloud's aerial tiles in Web Mercator, a
    /// GeoTIFF in WGS84 - can only be warped into a picture, so the server draws it into tiles
    /// cut on a grid laid over the projection's own world, which this controller also describes.
    /// Either way the browser's map is set up in the same projection and converts nothing.
    /// </summary>
    [ApiController]
    [Route("samples/any-projection")]
    public class AnyProjectionController : ControllerBase
    {
        private const int TileSize = 512;
        private const int MaxZoom = 8;

        // The projections offered, as proj strings; null is the tiles' own Web Mercator. Any
        // projection GDAL knows can be added the same way. Each has the area of the world, in
        // degrees, its vector data is cut to: all of it for the world projections, the latitudes
        // Web Mercator can show, and North America for the US National Atlas - far from its
        // center a regional projection folds the world over on itself.
        private static readonly Dictionary<string, (string Name, string Proj4, RectangleShape Area)> Projections = new Dictionary<string, (string, string, RectangleShape)>
        {
            ["spherical-mercator"] = ("Spherical Mercator", null, new RectangleShape(-180, 85, 180, -85)),
            ["robinson"] = ("Robinson", "+proj=robin +lon_0=0 +x_0=0 +y_0=0 +datum=WGS84 +units=m +no_defs", new RectangleShape(-180, 90, 180, -90)),
            ["mollweide"] = ("Mollweide", "+proj=moll +lon_0=0 +x_0=0 +y_0=0 +datum=WGS84 +units=m +no_defs", new RectangleShape(-180, 90, 180, -90)),
            ["us-national-atlas"] = ("US National Atlas Equal Area", "+proj=laea +lat_0=45 +lon_0=-100 +x_0=0 +y_0=0 +a=6370997 +b=6370997 +units=m +no_defs", new RectangleShape(-170, 80, -50, 10)),
        };

        private static readonly string[] Sources = { "aerial", "geotiff" };

        // One overlay per source and projection, made on first use and kept: the aerial layer
        // keeps its OAuth token and its downloaded tiles, the GeoTIFF layer keeps its file open.
        private static readonly Dictionary<string, Lazy<LayerOverlay>> Overlays = Projections.Keys
            .SelectMany(projection => Sources.Select(source => (projection, source)))
            .ToDictionary(pair => pair.projection + "/" + pair.source, pair => new Lazy<LayerOverlay>(() => NewOverlay(pair.source, Projections[pair.projection].Proj4)));

        // The vector data of each projection, projected and gzipped once.
        private static readonly Dictionary<string, Lazy<byte[]>> Vectors = Projections
            .ToDictionary(pair => pair.Key, pair => new Lazy<byte[]>(() => Gzip(VectorOf(pair.Value.Proj4, pair.Value.Area))));

        // The tile grid of each projection, worked out once.
        private static readonly Dictionary<string, Lazy<RectangleShape>> Grids = Projections
            .ToDictionary(pair => pair.Key, pair => new Lazy<RectangleShape>(() => GridOf(pair.Value.Proj4)));

        // The projections, for the page's list.
        [HttpGet("projections")]
        public IActionResult GetProjections() =>
            Ok(Projections.Select(pair => new { id = pair.Key, name = pair.Value.Name }));

        // The grid of a projection: its world made square, cut into 512-pixel tiles from the top
        // left, halving at each zoom. The browser builds the same grid from this answer, so both
        // sides mean the same tile by z/x/y.
        [HttpGet("{projection}/grid.json")]
        public IActionResult GetGrid(string projection)
        {
            if (!Grids.TryGetValue(projection, out var grid)) return NotFound();

            var square = grid.Value;
            return Ok(new
            {
                proj4 = Projections[projection].Proj4,
                extent = new[] { square.MinX, square.MinY, square.MaxX, square.MaxY },
                resolutions = Enumerable.Range(0, MaxZoom + 1).Select(zoom => square.Width / TileSize / Math.Pow(2, zoom)),
                tileSize = TileSize,
            });
        }

        // The world as vector data in a projection: the countries, a graticule every 30 degrees,
        // the outline of the area shown, and a point inside each country to hang its name on - all
        // in the projection's meters, ready to draw.
        [HttpGet("{projection}/vector.json")]
        public IActionResult GetVector(string projection)
        {
            if (!Vectors.TryGetValue(projection, out var vector)) return NotFound();
            Response.Headers.ContentEncoding = "gzip";
            return File(vector.Value, "application/json");
        }

        // One tile of the world in a projection, drawn by that projection's overlay at the
        // tile's extent on the grid above.
        [HttpGet("{projection}/{source}/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetTile(string projection, string source, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!Overlays.TryGetValue(projection + "/" + source, out var overlay)) return NotFound();
            if (z < 0 || z > MaxZoom || x < 0 || y < 0 || x >= 1 << z || y >= 1 << z) return BadRequest();

            // The grid is not Web Mercator's, so the tile's extent is worked out on it here.
            var grid = Grids[projection].Value;
            var size = grid.Width / (1 << z);
            var extent = new RectangleShape(grid.MinX + x * size, grid.MaxY - y * size, grid.MinX + (x + 1) * size, grid.MaxY - (y + 1) * size);

            var png = await overlay.Value.GetImageAsync(TileSize, TileSize, extent, cancellationToken);
            return File(png, "image/png");
        }

        private static LayerOverlay NewOverlay(string source, string proj4)
        {
            if (source == "aerial")
            {
                // ThinkGeo Cloud's aerial imagery, in Web Mercator; the layer signs in with the
                // client id and secret and fetches the tiles under the view. Its converter warps
                // them into the target projection.
                var aerial = new ThinkGeoRasterMapsAsyncLayer(GlobalSettings.ThinkGeoCloudClientId, GlobalSettings.ThinkGeoCloudClientSecret, ThinkGeoCloudRasterMapsMapType.Aerial_V2_X1);
                if (proj4 != null) aerial.ProjectionConverter = new GdalProjectionConverter(3857, proj4);
                return new LayerOverlay(new[] { aerial });
            }

            // A GeoTIFF stored in WGS84 (EPSG:4326): the converter sits on its image source.
            var geotiff = new GeoTiffRasterLayer(SampleData.Path("GeoTiff/World.tif"));
            geotiff.ImageSource.ProjectionConverter = proj4 == null ? new GdalProjectionConverter(4326, 3857) : new GdalProjectionConverter(4326, proj4);
            return new LayerOverlay(new[] { geotiff });
        }

        private static string VectorOf(string proj4, RectangleShape area)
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
                    var projected = (MultipolygonShape)converter.ConvertToExternalProjection(simple == null || simple.Polygons.Count == 0 ? inside : simple);
                    if (projected.Polygons.Count == 0) continue;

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
                var outline = new Feature(converter.ConvertToExternalProjection(new PolygonShape(edge)));

                // To the meter, which is plenty for the world and a third of the text.
                var json = $"{{\"countries\":{Collection(countries)},\"labels\":{Collection(labels)},\"graticule\":{Collection(graticule)},\"outline\":{Collection(new[] { outline })}}}";
                return Regex.Replace(json, @"(-?\d+)\.\d+", "$1");
            }
            finally
            {
                converter.Close();
            }
        }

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

        private static string Collection(IEnumerable<Feature> features) =>
            "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", features.Select(feature => feature.GetGeoJson())) + "]}";

        // The square around the world in a projection. The world's bounds there are found by
        // putting a lattice of points, one every degree, through the projection: in an azimuthal
        // projection the edge of the world is not the dateline or a pole, so the corners of the
        // degree box would not do.
        private static RectangleShape GridOf(string proj4)
        {
            var world = MaxExtents.SphericalMercator;
            if (proj4 != null)
            {
                var lattice = new List<Vertex>();
                for (var lat = -90; lat <= 90; lat++)
                    for (var lon = -180; lon <= 180; lon++)
                        lattice.Add(new Vertex(lon, lat));

                var converter = new GdalProjectionConverter(4326, proj4);
                converter.Open();
                var projected = converter.ConvertToExternalProjection(lattice)
                    .Where(v => double.IsFinite(v.X) && double.IsFinite(v.Y))
                    .ToList();
                converter.Close();
                world = new RectangleShape(projected.Min(v => v.X), projected.Max(v => v.Y), projected.Max(v => v.X), projected.Min(v => v.Y));
            }

            var side = Math.Max(world.Width, world.Height);
            var center = world.GetCenterPoint();
            return new RectangleShape(center.X - side / 2, center.Y + side / 2, center.X + side / 2, center.Y - side / 2);
        }
    }
}
