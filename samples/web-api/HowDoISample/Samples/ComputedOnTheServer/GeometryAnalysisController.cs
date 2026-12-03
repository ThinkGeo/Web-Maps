using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Geometry done on the server: buffer, simplify, hull, envelope, union, intersection and
    /// difference run on Frisco's city limits; and areas and lengths measured the right way, beside
    /// what a naive measurement in Web Mercator - the projection the map is drawn in - would say.
    /// Web Mercator stretches lengths by 1/cos(latitude) and areas by its square: little at the
    /// equator, a lot in Texas, enormously in Greenland.
    /// </summary>
    [ApiController]
    [Route("samples/geometry-analysis")]
    public class GeometryAnalysisController : ControllerBase
    {
        private static readonly string[] Operations = { "buffer", "simplify", "convex-hull", "envelope", "union", "intersection", "difference" };
        private static readonly string[] Targets = { "largest-park", "longest-trail", "greenland", "congo" };

        // The western half of the city, in the map's Web Mercator meters: the area the paired
        // operations use.
        private const string WestRegionWkt =
            "POLYGON((-10780139 3918539, -10780206 3915600, -10780037 3913978, -10779176 3913336, " +
            "-10778280 3911934, -10778263 3910684, -10778382 3909569, -10778280 3907356, " +
            "-10785595 3904045, -10786034 3904822, -10786001 3908150, -10785933 3909315, " +
            "-10786001 3911275, -10785832 3914485, -10785832 3917728, -10785460 3919012, " +
            "-10782233 3918995, -10780139 3918539))";

        // The two pieces of the city limits, read once, in the shapefile's own Texas state plane
        // feet (EPSG:2276). The operations run there, where a meter is a meter on the ground.
        private static readonly Lazy<Collection<Feature>> CityLimits = new Lazy<Collection<Feature>>(() =>
        {
            var file = new ShapeFileFeatureSource(SampleData.Path("Shapefile/FriscoCityLimitsDivided.shp"));
            file.Open();
            var pieces = file.GetAllFeatures(ReturningColumnsType.NoColumns);
            file.Close();
            return pieces;
        });

        // One operation on the first piece of the city limits. amount is the buffer distance or
        // the simplification tolerance, in meters, held to a range.
        [HttpGet("operation")]
        public IActionResult Operate(string name, double amount = 500)
        {
            if (name == null || !Operations.Contains(name)) return BadRequest("Unknown operation.");
            amount = double.IsFinite(amount) ? Math.Clamp(amount, 10, 3000) : 500;

            var converter = new ProjectionConverter(2276, 3857);
            converter.Open();
            try
            {
                var pieces = CityLimits.Value;
                var piece = (AreaBaseShape)pieces[0].GetShape();
                var region = (AreaBaseShape)converter.ConvertToInternalProjection(new PolygonShape(WestRegionWkt));
                AreaBaseShape result;
                switch (name)
                {
                    case "buffer": result = piece.Buffer(amount, GeographyUnit.Feet, DistanceUnit.Meter); break;
                    case "simplify": result = AreaBaseShape.Simplify(piece, GeographyUnit.Feet, amount, DistanceUnit.Meter, SimplificationType.DouglasPeucker); break;
                    case "convex-hull": result = (AreaBaseShape)pieces[0].GetConvexHull().GetShape(); break;
                    case "envelope": result = piece.GetBoundingBox(); break;
                    case "union": result = AreaBaseShape.Union(pieces); break;
                    case "intersection": result = piece.GetIntersection(region); break;
                    default: result = piece.GetDifference(region); break;
                }

                // The input is both pieces for a union, the first piece otherwise; the blue area
                // only for the operations that pair with it.
                var input = name == "union" ? pieces.Select(feature => feature.GetShape()) : new[] { (BaseShape)piece };
                var paired = name == "intersection" || name == "difference";
                var empty = result == null || (result is MultipolygonShape multipolygon && multipolygon.Polygons.Count == 0);
                return Ok(new
                {
                    input = JsonDocument.Parse(GeoJson.Collection(input.Select(shape => converter.ConvertToExternalProjection(shape)))).RootElement,
                    region = paired ? JsonDocument.Parse(GeoJson.Geometry(converter.ConvertToExternalProjection(region))).RootElement : (JsonElement?)null,
                    result = empty ? (JsonElement?)null : JsonDocument.Parse(GeoJson.Geometry(converter.ConvertToExternalProjection(result))).RootElement,
                    area = empty ? 0 : Math.Round(result.GetArea(GeographyUnit.Feet, AreaUnit.SquareKilometers), 2),
                    inputArea = Math.Round(input.Cast<AreaBaseShape>().Sum(shape => shape.GetArea(GeographyUnit.Feet, AreaUnit.SquareKilometers)), 2),
                });
            }
            finally
            {
                converter.Close();
            }
        }

        // An area or a length measured twice: naively, in the Web Mercator meters the map is
        // drawn in, and properly, by the SDK, which measures a shape in the local UTM zone of its
        // own projection. The ratio between them is Web Mercator's stretch at that latitude.
        [HttpGet("measure")]
        public IActionResult Measure(string target)
        {
            if (target == null || !Targets.Contains(target)) return BadRequest("Unknown target.");

            var (title, shape, srid) = Read(target);
            var toMercator = new ProjectionConverter(srid, 3857);
            toMercator.Open();
            try
            {
                var onMap = toMercator.ConvertToExternalProjection(shape);
                var isArea = shape is AreaBaseShape;
                var naive = isArea ? ((AreaBaseShape)onMap).GetArea(GeographyUnit.Meter, AreaUnit.SquareKilometers) : ((LineBaseShape)onMap).GetLength(GeographyUnit.Meter, DistanceUnit.Kilometer);
                var right = isArea ? ((AreaBaseShape)shape).GetArea(srid, AreaUnit.SquareKilometers) : ((LineBaseShape)shape).GetLength(srid, DistanceUnit.Kilometer);

                // A country's outline is thinned for drawing to what a whole-country view can show;
                // the measurements above are of the full outline.
                var drawn = isArea && srid == 4326 ? AreaBaseShape.Simplify((AreaBaseShape)onMap, 2000, SimplificationType.DouglasPeucker) : onMap;
                // Its latitude is the middle of its extent in degrees: where the stretch is read.
                var extent = GeoJson.Bounds(onMap.GetBoundingBox());
                var framed = onMap.GetBoundingBox();
                framed.ScaleUp(20);
                return Ok(new
                {
                    title,
                    unit = isArea ? "km²" : "km",
                    onMap = naive,
                    measured = right,
                    ratio = naive / right,
                    latitude = Math.Round((extent[1] + extent[3]) / 2, 1),
                    geometry = JsonDocument.Parse(GeoJson.Geometry(drawn)).RootElement,
                    bounds = GeoJson.Bounds(framed),
                });
            }
            finally
            {
                toMercator.Close();
            }
        }

        // The shape to measure, in its file's own projection, and that projection's EPSG code.
        private static (string Title, BaseShape Shape, int Srid) Read(string target)
        {
            switch (target)
            {
                case "largest-park":
                    return ("The largest park in Frisco", ReadAll("Parks.shp", Array.Empty<string>()).Select(feature => (AreaBaseShape)feature.GetShape()).OrderByDescending(park => park.GetArea(GeographyUnit.Feet, AreaUnit.SquareMeters)).First(), 2276);
                case "longest-trail":
                    return ("The longest trail in Frisco", ReadAll("Hike_Bike.shp", Array.Empty<string>()).Select(feature => (LineBaseShape)feature.GetShape()).OrderByDescending(trail => trail.GetLength(GeographyUnit.Feet, DistanceUnit.Meter)).First(), 2276);
                case "greenland":
                    return ("Greenland", Country("Greenland"), 4326);
                default:
                    return ("Democratic Republic of the Congo", Country("Congo, DRC"), 4326);
            }
        }

        private static Collection<Feature> ReadAll(string file, string[] columns)
        {
            var source = new ShapeFileFeatureSource(SampleData.Path("Shapefile/" + file));
            source.Open();
            try
            {
                return source.GetAllFeatures(columns);
            }
            finally
            {
                source.Close();
            }
        }

        // A country from the world shapefile, in degrees (EPSG:4326).
        private static BaseShape Country(string name) =>
            ReadAll("Countries02.shp", new[] { "CNTRY_NAME" }).First(feature => feature.ColumnValues["CNTRY_NAME"].Trim() == name).GetShape();
    }
}
