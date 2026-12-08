using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Geometry done on the server: buffer, simplify, union and intersection run on Frisco's city
    /// limits, in the data's own state plane feet, and the areas measured there.
    /// </summary>
    [ApiController]
    [Route("samples/geometry-analysis")]
    public class GeometryAnalysisController : ControllerBase
    {
        private static readonly string[] Operations = { "buffer", "simplify", "union", "intersection" };

        // The western half of the city, in the map's Web Mercator meters: the area the
        // intersection uses.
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
                    case "union": result = AreaBaseShape.Union(pieces); break;
                    default: result = piece.GetIntersection(region); break;
                }

                // The input is both pieces for a union, the first piece otherwise; the blue area
                // only for the intersection.
                var input = name == "union" ? pieces.Select(feature => feature.GetShape()) : new[] { (BaseShape)piece };
                var paired = name == "intersection";
                var empty = result == null || (result is MultipolygonShape multipolygon && multipolygon.Polygons.Count == 0);
                // State plane feet to the map's Web Mercator meters, then to the degrees the browser takes.
                var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator;
                return Ok(new
                {
                    input = JsonDocument.Parse(degrees.ConvertToInternalProjection(input.Select(shape => new Feature(converter.ConvertToExternalProjection(shape)))).GetGeoJson()).RootElement,
                    region = paired ? JsonDocument.Parse(degrees.ConvertToInternalProjection(converter.ConvertToExternalProjection(region)).GetGeoJson()).RootElement : (JsonElement?)null,
                    result = empty ? (JsonElement?)null : JsonDocument.Parse(degrees.ConvertToInternalProjection(converter.ConvertToExternalProjection(result)).GetGeoJson()).RootElement,
                    area = empty ? 0 : Math.Round(result.GetArea(GeographyUnit.Feet, AreaUnit.SquareKilometers), 2),
                    inputArea = Math.Round(input.Cast<AreaBaseShape>().Sum(shape => shape.GetArea(GeographyUnit.Feet, AreaUnit.SquareKilometers)), 2),
                });
            }
            finally
            {
                converter.Close();
            }
        }
    }
}
