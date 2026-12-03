using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// An S-57 chart of Chicago Harbor, drawn on the server with its S-52 symbology into raster
    /// tiles, and read by the server to say what the chart holds at a point: the charted depth,
    /// the clearance under a ship's keel, the hazards and aids to navigation nearby. The browser
    /// only has the picture; the chart's objects and their attributes stay on the server.
    /// </summary>
    [ApiController]
    [Route("samples/nautical-charts")]
    public class NauticalChartsController : ControllerBase
    {
        private static readonly string ChartFile = SampleData.Path("S57/US4IL10M/US4IL10M.000");

        // S-57 object classes, by their acronym in the catalogue.
        private static readonly HashSet<string> Aids = new HashSet<string> { "LIGHTS", "BOYLAT", "BOYSAW", "BOYSPP", "BOYCAR", "BOYISD", "BCNLAT", "BCNSPP", "BCNCAR", "BCNISD", "DAYMAR", "LNDMRK" };
        private static readonly HashSet<string> Hazards = new HashSet<string> { "UWTROC", "WRECKS", "OBSTRN" };

        // The chart drawn as the S-52 presentation library has it, made once and kept.
        private static readonly Lazy<LayerOverlay> Chart = new Lazy<LayerOverlay>(() =>
        {
            var chart = new NauticalChartsFeatureLayer(ChartFile)
            {
                StylingType = NauticalChartsStylingType.EmbeddedStyling,
                DefaultColorSchema = NauticalChartsDefaultColorSchema.DayBright,
                DisplayCategory = NauticalChartsDisplayCategory.All,
                SymbolDisplayMode = NauticalChartsSymbolDisplayMode.Simplified,
                BoundaryDisplayMode = NauticalChartsBoundaryDisplayMode.Plain,
                SymbolTextDisplayMode = NauticalChartsSymbolTextDisplayMode.None,
                DrawingMode = NauticalChartsDrawingMode.Optimized,
                IsDepthContourTextVisible = true,
                IsLightDescriptionVisible = true,
                IsFullLightLineVisible = true,
                IsMetaObjectsVisible = false,
                // The depths, in meters, that decide the colour of the water.
                ShallowDepthInMeter = 3,
                SafetyContourDepthInMeter = 10,
                DeepDepthInMeter = 10,
                SafetyDepthInMeter = 28,
            };
            // The chart is in latitude and longitude; the tiles are in Web Mercator meters.
            chart.FeatureSource.ProjectionConverter = new ProjectionConverter(4326, 3857);
            var overlay = new LayerOverlay();
            overlay.Layers.Add(chart);
            return overlay;
        });

        // The chart again, as a source to ask questions of, opened once. It answers one
        // question at a time, so the questions take turns.
        private static readonly Lazy<NauticalChartsFeatureSource> Source = new Lazy<NauticalChartsFeatureSource>(() =>
        {
            var source = new NauticalChartsFeatureSource(ChartFile) { ProjectionConverter = new ProjectionConverter(4326, 3857) };
            source.Open();
            return source;
        });
        private static readonly object Asking = new object();

        // One 512-pixel PNG tile of the chart.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!OnGrid(z, x, y)) return BadRequest();

            return File(await Chart.Value.GetTileImageAsync(z, x, y, cancellationToken), "image/png");
        }

        // TileJSON: the tile address, and the waters the chart covers.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson()
        {
            RectangleShape extent;
            lock (Asking)
            {
                extent = Source.Value.GetBoundingBox();
            }

            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { site + "/samples/nautical-charts/tiles/{z}/{x}/{y}.png" },
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
            });
        }

        // What the chart says about one point, for a ship of the draft given in meters: the depth
        // area the point is in and the water that leaves under the keel, the hazards within 500 m
        // and the aids to navigation within 800 m, nearest first.
        [HttpGet("here")]
        public IActionResult GetHere(double lng, double lat, double draft = 6.5)
        {
            if (lng < -180 || lng > 180 || lat < -85 || lat > 85 || draft < 0 || draft > 30) return BadRequest();

            var here = (PointShape)ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToExternalProjection(new PointShape(lng, lat));
            double? shallowest = null, deepest = null;
            var aids = new List<Nearby>();
            var hazards = new List<Nearby>();
            lock (Asking)
            {
                var chart = Source.Value;
                foreach (var feature in chart.GetFeaturesWithinDistanceOf(here, GeographyUnit.Meter, DistanceUnit.Meter, 800, ReturningColumnsType.AllColumns))
                {
                    var kind = feature.ColumnValues.TryGetValue("OBJCLS", out var acronym) ? acronym : "";
                    var shape = feature.GetShape();
                    if (kind == "DEPARE" && shape is AreaBaseShape area && area.Contains(here))
                    {
                        // A depth area gives its range: DRVAL1 is the shallowest, DRVAL2 the deepest.
                        if (Number(feature, "DRVAL1") is double low && (shallowest == null || low < shallowest)) shallowest = low;
                        if (Number(feature, "DRVAL2") is double high && (deepest == null || high > deepest)) deepest = high;
                    }
                    else if (Aids.Contains(kind) || Hazards.Contains(kind))
                    {
                        var distance = Math.Round(here.GetDistanceTo(shape, GeographyUnit.Meter, DistanceUnit.Meter));
                        if (Aids.Contains(kind) && distance <= 800) aids.Add(new Nearby(Name(chart, feature), distance));
                        else if (Hazards.Contains(kind) && distance <= 500) hazards.Add(new Nearby(Name(chart, feature), distance));
                    }
                }
            }

            var underKeel = shallowest == null ? (double?)null : Math.Round(shallowest.Value - draft, 1);
            return Ok(new
            {
                depth = shallowest == null ? null : new { min = shallowest, max = deepest },
                underKeel,
                hazards = hazards.OrderBy(hazard => hazard.Distance).Take(5),
                aids = aids.OrderBy(aid => aid.Distance).Take(5),
            });
        }

        private static double? Number(Feature feature, string column) =>
            feature.ColumnValues.TryGetValue(column, out var text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

        // The object's class name from the S-57 catalogue - "Light", "Lateral buoy", "Underwater
        // rock" - and its own name when the chart gives it one.
        private static string Name(NauticalChartsFeatureSource chart, Feature feature)
        {
            var kind = chart.GetFeatureDescription(feature)?.ObjectClassName ?? feature.ColumnValues.GetValueOrDefault("OBJCLS", "Object");
            return feature.ColumnValues.TryGetValue("OBJNAM", out var own) && !string.IsNullOrWhiteSpace(own) ? kind + " " + own.Trim() : kind;
        }

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;

        private sealed record Nearby(string Name, double Distance);
    }
}
