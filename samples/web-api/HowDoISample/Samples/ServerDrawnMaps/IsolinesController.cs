using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Contour lines from scattered readings: the server interpolates a grid across the points
    /// by inverse distance weighting and traces the isolines through it. The browser gets the
    /// lines as GeoJSON, each with its level, and draws them.
    /// </summary>
    [ApiController]
    [Route("samples/isolines")]
    public class IsolinesController : ControllerBase
    {
        // The interpolated grid is this many cells across; bands read a coarser grid, as closing
        // the lines into polygons costs far more than tracing them.
        private const int GridCells = 120;
        private const int MaxPoints = 2000;

        // Mosquito counts at sixteen traps in Frisco, in Web Mercator meters: x, y, count.
        private static readonly Lazy<Dictionary<PointShape, double>> Traps = new Lazy<Dictionary<PointShape, double>>(() =>
        {
            var traps = new Dictionary<PointShape, double>();
            foreach (var line in System.IO.File.ReadLines(SampleData.Path("Csv/Frisco_Mosquitos.csv")))
            {
                var parts = line.Split(',');
                if (parts.Length < 3) continue;
                traps[new PointShape(double.Parse(parts[0], CultureInfo.InvariantCulture), double.Parse(parts[1], CultureInfo.InvariantCulture))] = double.Parse(parts[2], CultureInfo.InvariantCulture);
            }
            return traps;
        });

        // The isolines for the readings - the traps themselves, or up to 2,000 synthetic points
        // drawn from them - at the number of levels and the weighting power asked for. Every
        // input is held to a range, so no request can ask for an unbounded amount of work.
        [HttpGet("isolines")]
        public IActionResult GetIsolines(int points = 0, int levels = 20, bool bands = false, double power = 2)
        {
            points = Math.Clamp(points, 0, MaxPoints);
            levels = Math.Clamp(levels, 2, 40);
            power = double.IsFinite(power) ? Math.Clamp(power, 1, 4) : 2;

            var traps = Traps.Value;
            var readings = points == 0 ? traps : Synthetic(traps, points);
            var dataExtent = new RectangleShape(traps.Keys.Min(p => p.X), traps.Keys.Max(p => p.Y), traps.Keys.Max(p => p.X), traps.Keys.Min(p => p.Y));

            // The grid reaches well past the readings, so the lines close around them.
            var gridExtent = (RectangleShape)dataExtent.CloneDeep();
            gridExtent.ScaleUp(20);
            var cells = bands ? GridCells / 2 : GridCells;

            var watch = Stopwatch.StartNew();
            var grid = GridFeatureSource.GenerateGridMatrix(new GridDefinition(gridExtent, gridExtent.Width / cells, -9999, readings), new InverseDistanceWeightedGridInterpolationModel(power, double.MaxValue));
            var levelValues = IsoLineLayer.GetIsoLineLevels(readings, levels).Distinct().OrderBy(level => level).ToList();
            var isolines = IsoLineLayer.GetIsoFeatures(grid, levelValues, "level", bands ? IsoLineType.ClosedLinesAsPolygons : IsoLineType.LinesOnly, -9999);
            watch.Stop();

            // Each line carries its level as a number for the colour, and every second one a
            // label to print along it.
            foreach (var feature in isolines)
            {
                var level = double.Parse(feature.ColumnValues["level"], CultureInfo.InvariantCulture);
                var index = levelValues.FindIndex(candidate => Math.Abs(candidate - level) < 1e-9);
                feature.ColumnValues["label"] = index % 2 == 0 ? level.ToString("0.#", CultureInfo.InvariantCulture) : "";
            }

            return Ok(new
            {
                isolines = JsonDocument.Parse(GeoJson.Collection(isolines)).RootElement,
                points = JsonDocument.Parse(GeoJson.Collection(readings.Keys.Cast<BaseShape>())).RootElement,
                min = levelValues.First(),
                max = levelValues.Last(),
                count = readings.Count,
                lines = isolines.Count,
                ms = watch.ElapsedMilliseconds,
                bounds = GeoJson.Bounds(dataExtent),
            });
        }

        // Synthetic readings across the traps' extent: the field the traps describe, plus noise.
        // The same seed every time, so the same request draws the same lines.
        private static Dictionary<PointShape, double> Synthetic(Dictionary<PointShape, double> traps, int count)
        {
            var random = new Random(42);
            var minX = traps.Keys.Min(p => p.X);
            var maxX = traps.Keys.Max(p => p.X);
            var minY = traps.Keys.Min(p => p.Y);
            var maxY = traps.Keys.Max(p => p.Y);
            var synthetic = new Dictionary<PointShape, double>(count);
            while (synthetic.Count < count)
            {
                var x = minX + random.NextDouble() * (maxX - minX);
                var y = minY + random.NextDouble() * (maxY - minY);
                double top = 0, bottom = 0;
                foreach (var trap in traps)
                {
                    var weight = 1.0 / (Math.Pow(x - trap.Key.X, 2) + Math.Pow(y - trap.Key.Y, 2) + 1.0);
                    top += weight * trap.Value;
                    bottom += weight;
                }
                synthetic[new PointShape(x, y)] = top / bottom + (random.NextDouble() - 0.5) * 12.0;
            }
            return synthetic;
        }
    }
}
