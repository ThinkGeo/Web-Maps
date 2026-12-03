using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Features as GeoJSON for the part of the map on screen: the server queries the shapefile by
    /// the map's extent, keeps the zoning the page picked from a fixed list, hands the answer out a
    /// page at a time, and thins each outline to what one pixel at the map's zoom can show.
    /// </summary>
    [ApiController]
    [Route("samples/serve-features-as-geojson")]
    public class ServeFeaturesAsGeoJsonController : ControllerBase
    {
        private const int MaxLimit = 1000;

        // The zoning a page may ask for, by name. A name is all the browser sends: the test it
        // stands for is written here.
        private static readonly Dictionary<string, Func<string, bool>> Zonings = new Dictionary<string, Func<string, bool>>
        {
            ["all"] = zoning => true,
            ["residential"] = zoning => new[] { "SF", "MF", "TH", "PH", "2F" }.Any(prefix => zoning.StartsWith(prefix, StringComparison.Ordinal)),
            ["commercial"] = zoning => zoning.StartsWith("C-", StringComparison.Ordinal) || zoning == "BC",
            ["office"] = zoning => zoning.StartsWith("O-", StringComparison.Ordinal),
            ["industrial"] = zoning => zoning == "I",
            ["agricultural"] = zoning => zoning == "AG",
        };

        // The zoning parcels inside bbox (west,south,east,north in degrees), as a GeoJSON
        // FeatureCollection. Its extra members say how many matched in all and which page this
        // is, so the page can ask for the next one with offset.
        [HttpGet("features")]
        public IActionResult GetFeatures(string bbox, double zoom, string zoning = "all", int limit = 500, int offset = 0)
        {
            if (!TryParseBox(bbox, out var degrees)) return BadRequest("bbox is west,south,east,north in degrees.");
            if (zoning == null || !Zonings.TryGetValue(zoning, out var keep)) return BadRequest("Unknown zoning.");
            zoom = double.IsFinite(zoom) ? Math.Clamp(zoom, 0, 22) : 0;
            limit = Math.Clamp(limit, 1, MaxLimit);
            offset = Math.Max(offset, 0);

            // The query is in the map's Web Mercator meters; the source converts its state plane
            // feet to them as it reads.
            var extent = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToExternalProjection(degrees).GetBoundingBox();
            var source = new ShapeFileFeatureSource(SampleData.Path("Shapefile/Zoning.shp")) { ProjectionConverter = new ProjectionConverter(2276, 3857) };
            source.Open();
            List<Feature> matched;
            try
            {
                matched = source.GetFeaturesInsideBoundingBox(extent, ReturningColumnsType.AllColumns)
                    .Where(feature => keep(feature.ColumnValues["ZONING"].Trim()))
                    .OrderBy(feature => int.TryParse(feature.Id, out var id) ? id : 0)
                    .ToList();
            }
            finally
            {
                source.Close();
            }

            // One pixel at this zoom, in meters: no detail finer than that can be seen, so none is
            // sent. The default zoom levels are on 512-pixel tiles, as MapLibre's zooms are.
            var scale = MapUtil.GetScale(zoom, new ZoomLevelSet().GetScales());
            var tolerance = MapUtil.GetResolutionFromScale(scale, GeographyUnit.Meter);

            var page = new List<Feature>();
            int verticesRead = 0, verticesSent = 0;
            foreach (var feature in matched.Skip(offset).Take(limit))
            {
                var shape = (AreaBaseShape)feature.GetShape();
                verticesRead += Vertices(shape);
                var simplified = AreaBaseShape.Simplify(shape, tolerance, SimplificationType.DouglasPeucker);
                // A parcel smaller than a pixel thins away to nothing, and is left out.
                if (simplified == null || simplified.Polygons.Count == 0) continue;
                verticesSent += Vertices(simplified);
                page.Add(new Feature(simplified, feature.ColumnValues) { Id = feature.Id });
            }

            return Ok(new
            {
                type = "FeatureCollection",
                features = JsonDocument.Parse(GeoJson.Collection(page)).RootElement.GetProperty("features"),
                total = matched.Count,
                offset,
                limit,
                returned = page.Count,
                tolerance = Math.Round(tolerance, 2),
                verticesRead,
                verticesSent,
            });
        }

        // west,south,east,north in degrees, inside the range Web Mercator can draw.
        private static bool TryParseBox(string bbox, out RectangleShape box)
        {
            box = null;
            var parts = (bbox ?? "").Split(',');
            if (parts.Length != 4) return false;
            var values = new double[4];
            for (var i = 0; i < 4; i++)
            {
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || !double.IsFinite(values[i])) return false;
            }
            var (west, south, east, north) = (Math.Clamp(values[0], -180, 180), Math.Clamp(values[1], -85, 85), Math.Clamp(values[2], -180, 180), Math.Clamp(values[3], -85, 85));
            if (west >= east || south >= north) return false;
            box = new RectangleShape(west, north, east, south);
            return true;
        }

        private static int Vertices(AreaBaseShape shape) => shape is MultipolygonShape multipolygon
            ? multipolygon.Polygons.Sum(polygon => polygon.OuterRing.Vertices.Count + polygon.InnerRings.Sum(ring => ring.Vertices.Count))
            : shape is PolygonShape polygon ? polygon.OuterRing.Vertices.Count + polygon.InnerRings.Sum(ring => ring.Vertices.Count) : 0;
    }
}
