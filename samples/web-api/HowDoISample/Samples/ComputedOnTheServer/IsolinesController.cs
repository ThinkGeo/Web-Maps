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
    /// number of levels needs no new request. Zoomed in, the browser asks again for just the
    /// part it shows, on a grid as fine as the screen, and draws more levels from it.
    /// </summary>
    [ApiController]
    [Route("samples/isolines")]
    public class IsolinesController : ControllerBase
    {
        // The interpolated grid is this many cells across, unless the browser asks for its own.
        private const int GridColumns = 180;
        private const int MinColumns = 32;
        private const int MaxColumns = 256;
        private const int MaxPoints = 2000;

        // Mosquito counts at fifteen traps in Frisco, in Web Mercator meters: x, y, count.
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
        // fills the map; or, given a bbox in degrees, on a grid over just that part of it, as many
        // cells across as asked. Every input is held to a range, so no request can ask for an
        // unbounded amount of work.
        [HttpGet("grid")]
        public IActionResult GetGrid(CancellationToken cancellationToken, int points = 0, string model = "kriging", string bbox = null, int columns = GridColumns)
        {
            if (model != "kriging" && model != "idw") return BadRequest();
            points = Math.Clamp(points, 0, MaxPoints);
            columns = Math.Clamp(columns, MinColumns, MaxColumns);

            var traps = Traps.Value;
            var readings = points == 0 ? traps : Synthetic(traps, points);
            var dataExtent = new RectangleShape(traps.Keys.Min(p => p.X), traps.Keys.Max(p => p.Y), traps.Keys.Max(p => p.X), traps.Keys.Min(p => p.Y));
            var gridExtent = (RectangleShape)dataExtent.CloneDeep();
            // Web Mercator meters here, degrees in the browser.
            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator;
            gridExtent.ScaleUp(60);
            if (bbox != null)
            {
                // The part of the whole grid the map shows.
                RectangleShape view;
                try
                {
                    var parts = bbox.Split(',').Select(part => double.Parse(part, CultureInfo.InvariantCulture)).ToArray();
                    view = degrees.ConvertToExternalProjection(new RectangleShape(parts[0], parts[3], parts[2], parts[1]));
                }
                catch (Exception)
                {
                    return BadRequest("bbox is minx,miny,maxx,maxy in degrees.");
                }
                if (!gridExtent.Intersects(view)) return BadRequest("bbox is outside the readings.");
                gridExtent = new RectangleShape(Math.Max(view.MinX, gridExtent.MinX), Math.Min(view.MaxY, gridExtent.MaxY), Math.Min(view.MaxX, gridExtent.MaxX), Math.Max(view.MinY, gridExtent.MinY));
            }
            var cellSize = gridExtent.Width / columns;

            // Kriging weighs the nearest readings by how alike readings that far apart turn out
            // to be, and draws a smooth surface; inverse distance weighting rings every reading.
            // Kriging takes the sixteen nearest - every trap, when the traps are all there is:
            // with fewer, the set of nearest readings changes from one cell to the next and
            // leaves a seam, which a fine grid draws as a kink in the lines.
            GridInterpolationModel interpolation = model == "kriging"
                ? new ExponentialKrigingGridInterpolationModel(readings, 16)
                : new InverseDistanceWeightedGridInterpolationModel(2, double.MaxValue);

            var watch = Stopwatch.StartNew();
            var grid = GridFeatureSource.GenerateGridMatrix(new GridDefinition(gridExtent, cellSize, -9999, readings), interpolation, cancellationToken);
            watch.Stop();
            // The browser moved on and gave up on this part; nobody is waiting for it.
            if (cancellationToken.IsCancellationRequested) return NoContent();
            if (grid == null) return Problem("The grid could not be interpolated.");

            // The values row by row from the top, to two decimals: all the browser needs.
            var rows = grid.GetLength(0);
            columns = grid.GetLength(1);
            var values = new double[rows * columns];
            for (var row = 0; row < rows; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    values[row * columns + column] = Math.Round(grid[row, column].Value, 2);
                }
            }

            var bounds = degrees.ConvertToInternalProjection(dataExtent);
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
                // The readings go with the whole grid only; a part of it adds nothing to them.
                points = bbox == null ? JsonDocument.Parse(degrees.ConvertToInternalProjection(readings.Keys.Select(point => new Feature(point))).GetGeoJson()).RootElement : (JsonElement?)null,
                count = readings.Count,
                ms = watch.ElapsedMilliseconds,
                // [minx, miny, maxx, maxy] in degrees, the way the map's fitBounds takes it.
                bounds = new[] { bounds.MinX, bounds.MinY, bounds.MaxX, bounds.MaxY },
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
