using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Contours from scattered readings, with the work split where each side is best at it: the
    /// server interpolates the readings onto a grid - by kriging or by inverse distance
    /// weighting - and answers only the numbers; the browser colours the surface and traces the
    /// contour lines through it, so they are drawn as sharply as the screen allows, and a new
    /// number of levels needs no new request.
    /// </summary>
    [ApiController]
    [Route("samples/isolines")]
    public class IsolinesController : ControllerBase
    {
        // The interpolated grid is this many cells across.
        private const int GridColumns = 180;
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

        // The interpolated values for the readings - the traps themselves, or up to 2,000 synthetic
        // points drawn from them - on a grid laid over them and well past them, so the surface
        // fills the map. Every input is held to a range, so no request can ask for an unbounded
        // amount of work.
        [HttpGet("grid")]
        public IActionResult GetGrid(int points = 0, string model = "kriging")
        {
            if (model != "kriging" && model != "idw") return BadRequest();
            points = Math.Clamp(points, 0, MaxPoints);

            var traps = Traps.Value;
            var readings = points == 0 ? traps : Synthetic(traps, points);
            var dataExtent = new RectangleShape(traps.Keys.Min(p => p.X), traps.Keys.Max(p => p.Y), traps.Keys.Max(p => p.X), traps.Keys.Min(p => p.Y));
            var gridExtent = (RectangleShape)dataExtent.CloneDeep();
            gridExtent.ScaleUp(60);
            var cellSize = gridExtent.Width / GridColumns;

            // Kriging weighs the nearest readings by how alike readings that far apart turn out
            // to be, and draws a smooth surface; inverse distance weighting rings every reading.
            GridInterpolationModel interpolation = model == "kriging"
                ? new ExponentialKrigingGridInterpolationModel(readings, 8)
                : new InverseDistanceWeightedGridInterpolationModel(2, double.MaxValue);

            var watch = Stopwatch.StartNew();
            var grid = GridFeatureSource.GenerateGridMatrix(new GridDefinition(gridExtent, cellSize, -9999, readings), interpolation);
            watch.Stop();
            if (grid == null) return Problem("The grid could not be interpolated.");

            // The values row by row from the top, to two decimals: all the browser needs.
            var rows = grid.GetLength(0);
            var columns = grid.GetLength(1);
            var values = new double[rows * columns];
            for (var row = 0; row < rows; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    values[row * columns + column] = Math.Round(grid[row, column].Value, 2);
                }
            }

            return Ok(new
            {
                columns,
                rows,
                // The grid's top-left corner and the size of a cell, in Web Mercator meters.
                left = gridExtent.UpperLeftPoint.X,
                top = gridExtent.UpperLeftPoint.Y,
                cellSize,
                values,
                min = readings.Values.Min(),
                max = readings.Values.Max(),
                points = JsonDocument.Parse(GeoJson.Collection(readings.Keys.Cast<BaseShape>())).RootElement,
                count = readings.Count,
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
