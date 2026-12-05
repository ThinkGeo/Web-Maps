using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// An S-57 chart of Chicago Harbor, drawn on the server with its S-52 symbology into raster
    /// tiles with the water colored for a ship's draft, and read by the server at every step of
    /// the ship's route to say what the water there holds for it: the charted depth, the water
    /// under the keel, the hazards and aids to navigation nearby, any restricted area, and from
    /// those whether the water is clear, calls for caution, or grounds the ship. The browser only
    /// has the picture; the chart's objects and their attributes stay on the server.
    /// </summary>
    [ApiController]
    [Route("samples/nautical-charts")]
    public class NauticalChartsController : ControllerBase
    {
        private static readonly string ChartFile = SampleData.Path("S57/US4IL10M/US4IL10M.000");

        // S-57 object classes, by their acronym in the catalogue.
        private static readonly HashSet<string> Aids = new HashSet<string> { "LIGHTS", "BOYLAT", "BOYSAW", "BOYSPP", "BOYCAR", "BOYISD", "BCNLAT", "BCNSPP", "BCNCAR", "BCNISD", "DAYMAR", "LNDMRK" };
        private static readonly HashSet<string> Hazards = new HashSet<string> { "UWTROC", "WRECKS", "OBSTRN" };

        // The water under the keel that a ship should keep, in meters: less than this is caution.
        private const double ClearanceInMeters = 2;

        // The chart drawn as the S-52 presentation library has it, one for each draft asked for,
        // made the first time and kept. The draft is taken in half meters, so there are few.
        private static readonly ConcurrentDictionary<double, Lazy<LayerOverlay>> Charts = new ConcurrentDictionary<double, Lazy<LayerOverlay>>();

        private static LayerOverlay Chart(double draft) => Charts.GetOrAdd(draft, _ => new Lazy<LayerOverlay>(() =>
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
                // The water is colored for this ship: shallower than its draft is where it grounds,
                // shallower than the draft and the clearance is where it should not go.
                ShallowDepthInMeter = draft,
                SafetyDepthInMeter = draft + ClearanceInMeters,
                SafetyContourDepthInMeter = draft + ClearanceInMeters,
                DeepDepthInMeter = 2 * (draft + ClearanceInMeters),
            };
            // The chart is in latitude and longitude; the tiles are in Web Mercator meters.
            chart.FeatureSource.ProjectionConverter = new ProjectionConverter(4326, 3857);
            var overlay = new LayerOverlay();
            overlay.Layers.Add(chart);
            return overlay;
        })).Value;

        // The chart again, as a source to ask questions of, opened once. It answers one
        // question at a time, so the questions take turns.
        private static readonly Lazy<NauticalChartsFeatureSource> Source = new Lazy<NauticalChartsFeatureSource>(() =>
        {
            var source = new NauticalChartsFeatureSource(ChartFile) { ProjectionConverter = new ProjectionConverter(4326, 3857) };
            source.Open();
            return source;
        });
        private static readonly object Asking = new object();

        // One 512-pixel PNG tile of the chart, its water colored for a ship of the draft given.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken, double draft = 6.5)
        {
            if (!OnGrid(z, x, y) || !DraftIsValid(draft)) return BadRequest();

            return File(await Chart(Math.Round(draft * 2) / 2).GetTileImageAsync(z, x, y, cancellationToken), "image/png");
        }

        // TileJSON: the tile address for the draft given, and the waters the chart covers.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson(double draft = 6.5)
        {
            if (!DraftIsValid(draft)) return BadRequest();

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
                tiles = new[] { site + "/samples/nautical-charts/tiles/{z}/{x}/{y}.png?draft=" + (Math.Round(draft * 2) / 2).ToString(CultureInfo.InvariantCulture) },
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
            });
        }

        // What the chart says about where the ship is, for its draft in meters: the depth area it
        // is in and the water that leaves under the keel, the hazards within 500 m and the aids to
        // navigation within 800 m, nearest first, and any restricted area it is in. From those,
        // the status: "danger" where it grounds, "caution" with less than the clearance under the
        // keel or a hazard within 300 m, "ok" otherwise, and "unknown" where no depth is charted.
        [HttpGet("here")]
        public IActionResult GetHere(double lng, double lat, double draft = 6.5)
        {
            if (lng < -180 || lng > 180 || lat < -85 || lat > 85 || !DraftIsValid(draft)) return BadRequest();

            var here = GeoJson.Point(lng, lat);
            // The chart is read in Web Mercator meters, which this far north are a third longer than
            // meters on the ground - 1/cos(latitude) of them to one - so distances are asked and
            // answered through that stretch.
            var stretch = 1 / Math.Cos(lat * Math.PI / 180);
            double? shallowest = null, deepest = null;
            var aids = new List<Nearby>();
            var hazards = new List<Nearby>();
            var restricted = new List<string>();
            lock (Asking)
            {
                var chart = Source.Value;
                foreach (var feature in chart.GetFeaturesWithinDistanceOf(here, GeographyUnit.Meter, DistanceUnit.Meter, 800 * stretch, ReturningColumnsType.AllColumns))
                {
                    var kind = feature.ColumnValues.TryGetValue("OBJCLS", out var acronym) ? acronym : "";
                    var shape = feature.GetShape();
                    if (kind == "DEPARE" && shape is AreaBaseShape area && area.Contains(here))
                    {
                        // A depth area gives its range: DRVAL1 is the shallowest, DRVAL2 the deepest.
                        if (Number(feature, "DRVAL1") is double low && (shallowest == null || low < shallowest)) shallowest = low;
                        if (Number(feature, "DRVAL2") is double high && (deepest == null || high > deepest)) deepest = high;
                    }
                    else if (kind == "RESARE" && shape is AreaBaseShape zone && zone.Contains(here))
                    {
                        restricted.Add(Restriction(chart, feature));
                    }
                    else if (Aids.Contains(kind) || Hazards.Contains(kind))
                    {
                        var distance = Math.Round(here.GetDistanceTo(shape, GeographyUnit.Meter, DistanceUnit.Meter) / stretch);
                        if (Aids.Contains(kind) && distance <= 800) aids.Add(new Nearby(Name(chart, feature), distance));
                        else if (Hazards.Contains(kind) && distance <= 500) hazards.Add(new Nearby(Name(chart, feature), distance));
                    }
                }
            }

            var underKeel = shallowest == null ? (double?)null : Math.Round(shallowest.Value - draft, 1);
            var nearestHazard = hazards.Count == 0 ? double.MaxValue : hazards.Min(hazard => hazard.Distance);
            var status = underKeel == null ? "unknown"
                : underKeel < 0 ? "danger"
                : underKeel < ClearanceInMeters || nearestHazard < 300 ? "caution" : "ok";
            return Ok(new
            {
                status,
                depth = shallowest == null ? null : new { min = shallowest, max = deepest },
                underKeel,
                hazards = hazards.OrderBy(hazard => hazard.Distance).Take(3),
                aids = aids.OrderBy(aid => aid.Distance).Take(3),
                restricted,
            });
        }

        private static bool DraftIsValid(double draft) => draft >= 0 && draft <= 30;

        private static double? Number(Feature feature, string column) =>
            feature.ColumnValues.TryGetValue(column, out var text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

        // What a restricted area restricts - "Discharging prohibited", "Entry restricted" - in the
        // catalogue's words for its restriction, or else its category, and the regulation that
        // says so: "Discharging prohibited - 40 CFR 140".
        private static string Restriction(NauticalChartsFeatureSource chart, Feature feature)
        {
            var attributes = chart.GetFeatureDescription(feature)?.Attributes;
            string Value(string acronym) => attributes?.FirstOrDefault(attribute => attribute.Acronym == acronym)?.Value;

            var what = Value("RESTRN") ?? Value("CATREA") ?? "restricted area";
            what = char.ToUpperInvariant(what[0]) + what.Substring(1);
            // The chart's note leads with the regulation, then says where it is published.
            var rule = Value("INFORM")?.Split(':')[0].Trim();
            return string.IsNullOrEmpty(rule) ? what : what + " - " + rule;
        }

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
