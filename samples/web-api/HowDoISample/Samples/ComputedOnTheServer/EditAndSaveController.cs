using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Edit features and save them: the browser draws points, lines and polygons, reshapes them
    /// or deletes them, and the server writes every change into an SQLite database in one
    /// transaction, then cuts what the database holds into the vector tiles the map shows. Every
    /// visitor edits a database of their own, so nobody sees another's changes.
    /// </summary>
    [ApiController]
    [Route("samples/edit-and-save")]
    public class EditAndSaveController : ControllerBase
    {
        // One SQLite file a visitor. A file left alone for a day goes, and the oldest go while
        // there are more than this many; Start over deletes the visitor's own at once.
        private static readonly string Databases = Path.Combine(Path.GetTempPath(), "howdoi-edit-and-save");
        private const int MaxDatabases = 200;
        private const int MaxChangesPerSave = 50;
        private const int MaxGeometryLength = 200_000;
        private const int TolerancePixels = 12;

        // One request at a time reads or writes the files: a save, a tile and a Start over never
        // meet on the same file, and each takes milliseconds.
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        // One vector tile of what the visitor's database holds: the shapes, and one point inside
        // each polygon to hang its name on - a polygon cut across tiles would otherwise get a
        // name in every tile it crosses. The page adds the number of its last save to the
        // address, so a tile from before the save is never shown again.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(int z, int x, int y, string visitor, CancellationToken cancellationToken)
        {
            if (!IsVisitor(visitor) || !OnGrid(z, x, y)) return BadRequest();

            byte[] tile;
            await Gate.WaitAsync(cancellationToken);
            try
            {
                var shapes = Shapes(visitor);
                using var tiles = new FeatureSourceVectorTileSource();
                tiles.FeatureSources.Add("shapes", shapes);
                tiles.FeatureSources.Add("labels", LabelPoints(shapes));
                tile = await new VectorTileOverlay(tiles).GetTileAsync(z, x, y, cancellationToken);
            }
            finally
            {
                Gate.Release();
            }

            Response.Headers.CacheControl = "no-cache";
            if (tile == null) return NoContent();
            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // A point inside each polygon, with its id and name: its center, or where the polygon
        // comes nearest its center when the center falls outside it.
        private static InMemoryFeatureSource LabelPoints(SqliteFeatureSource shapes)
        {
            shapes.Open();
            try
            {
                var points = shapes.GetAllFeatures(new[] { "name" })
                    .Where(feature => feature.GetShape() is AreaBaseShape)
                    .Select(feature =>
                    {
                        var area = (AreaBaseShape)feature.GetShape();
                        var center = area.GetCenterPoint();
                        var inside = area.Contains(center) ? center : area.GetClosestPointTo(center, GeographyUnit.Meter);
                        return new Feature(inside, feature.ColumnValues) { Id = feature.Id };
                    })
                    .ToList();
                return new InMemoryFeatureSource(new[] { new FeatureSourceColumn("name") }, points);
            }
            finally
            {
                shapes.Close();
            }
        }

        // The shape nearest a click, within a few pixels at the map's zoom, exactly as stored: the
        // tiles hold it cut and simplified, which is no shape to edit.
        [HttpGet("at")]
        public async Task<IActionResult> GetShapeAt(string visitor, double lng, double lat, double zoom)
        {
            if (!IsVisitor(visitor) || !double.IsFinite(lng) || !double.IsFinite(lat) || Math.Abs(lng) > 180 || Math.Abs(lat) > 85) return BadRequest();
            zoom = double.IsFinite(zoom) ? Math.Clamp(zoom, 0, 22) : 0;

            var scale = MapUtil.GetScale(zoom, new ZoomLevelSet().GetScales());
            var tolerance = TolerancePixels * MapUtil.GetResolutionFromScale(scale, GeographyUnit.Meter);
            var click = GeoJson.Point(lng, lat);

            Feature nearest;
            await Gate.WaitAsync();
            try
            {
                var shapes = Shapes(visitor);
                shapes.Open();
                try
                {
                    nearest = shapes.GetFeaturesWithinDistanceOf(click, GeographyUnit.Meter, DistanceUnit.Meter, tolerance, ReturningColumnsType.AllColumns)
                        .OrderBy(feature => feature.GetShape().GetDistanceTo(click, GeographyUnit.Meter, DistanceUnit.Meter))
                        .FirstOrDefault();
                }
                finally
                {
                    shapes.Close();
                }
            }
            finally
            {
                Gate.Release();
            }

            return nearest == null ? NoContent() : Content(GeoJson.One(nearest), "application/json");
        }

        // Every change since the last save, written in one transaction: a shape with no id is
        // added, named by its kind and the next number - Polygon 3, Line 1 - and one with an id
        // is reshaped, keeping its name, or deleted. The shapes arrive in degrees and are stored
        // in Web Mercator meters.
        [HttpPost("save")]
        public async Task<IActionResult> Save(SaveRequest request)
        {
            if (!IsVisitor(request?.Visitor) || request.Changes == null || request.Changes.Count == 0 || request.Changes.Count > MaxChangesPerSave) return BadRequest();

            // Every change is read before the file is touched: one that cannot be read is
            // refused, and so is the whole save.
            var features = new List<Feature>();
            foreach (var change in request.Changes)
            {
                if (change.Deleted)
                {
                    if (change.Id == null) return BadRequest("Only a saved shape can be deleted.");
                    features.Add(null);
                    continue;
                }
                if (change.Geometry.ValueKind != JsonValueKind.Object || change.Geometry.GetRawText().Length > MaxGeometryLength) return BadRequest("A shape is missing or too large.");
                BaseShape shape;
                try
                {
                    shape = GeoJson.Shape(change.Geometry);
                }
                catch (Exception)
                {
                    return BadRequest("A shape could not be read.");
                }
                features.Add(new Feature(shape) { Id = Guid.NewGuid().ToString() });
            }

            await Gate.WaitAsync();
            try
            {
                var shapes = Shapes(request.Visitor);
                shapes.Open();
                try
                {
                    var saved = shapes.GetAllFeatures(new[] { "name" }).ToDictionary(feature => feature.Id, feature => feature.ColumnValues["name"]);
                    if (request.Changes.Any(change => change.Id != null && !saved.ContainsKey(change.Id))) return BadRequest("There is no shape with that id.");

                    // The highest number each kind has been given so far.
                    var numbers = new Dictionary<string, int>();
                    foreach (var name in saved.Values)
                    {
                        var parts = (name ?? "").Split(' ');
                        if (parts.Length == 2 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                        {
                            numbers[parts[0]] = Math.Max(numbers.GetValueOrDefault(parts[0]), number);
                        }
                    }

                    shapes.BeginTransaction();
                    for (var i = 0; i < features.Count; i++)
                    {
                        var id = request.Changes[i].Id;
                        if (features[i] == null)
                        {
                            shapes.DeleteFeature(id);
                        }
                        else if (id == null)
                        {
                            var kind = KindOf(features[i].GetShape());
                            numbers[kind] = numbers.GetValueOrDefault(kind) + 1;
                            features[i].ColumnValues["name"] = $"{kind} {numbers[kind]}";
                            shapes.AddFeature(features[i]);
                        }
                        else
                        {
                            shapes.UpdateFeature(new Feature(features[i].GetShape(), new Dictionary<string, string> { ["name"] = saved[id] }) { Id = id });
                        }
                    }
                    var result = shapes.CommitTransaction();
                    return Ok(new { saved = result.TotalSuccessCount, failed = result.TotalFailureCount });
                }
                finally
                {
                    // A save that fails part way never leaves the file in a transaction: what was
                    // not committed is dropped, and the file is closed either way.
                    if (shapes.IsInTransaction) shapes.RollbackTransaction();
                    shapes.Close();
                }
            }
            finally
            {
                Gate.Release();
            }
        }

        private static string KindOf(BaseShape shape) => shape switch
        {
            AreaBaseShape => "Polygon",
            LineBaseShape => "Line",
            _ => "Point",
        };

        // The visitor's database goes, and the next request makes a fresh one.
        [HttpPost("reset")]
        public async Task<IActionResult> Reset(ResetRequest request)
        {
            if (!IsVisitor(request?.Visitor)) return BadRequest();

            await Gate.WaitAsync();
            try
            {
                System.IO.File.Delete(DatabaseOf(request.Visitor));
            }
            finally
            {
                Gate.Release();
            }
            return Ok(new { reset = true });
        }

        // The visitor's shapes: a table of any geometry with a name, in an SQLite file of their
        // own, made the first time they come with Frisco's parks and schools near downtown to
        // start from. Pooling is off, so a closed source leaves no handle on the file and Start
        // over can delete it. Called inside the gate.
        private static SqliteFeatureSource Shapes(string visitor)
        {
            var file = DatabaseOf(visitor);
            var connection = $"Data Source={file};Pooling=False";
            if (!System.IO.File.Exists(file))
            {
                RemoveOldDatabases();
                Directory.CreateDirectory(Databases);

                // Made under another name and moved into place once full, so a database that
                // fails part way is never taken for a finished one.
                var making = file + ".new";
                var makingConnection = $"Data Source={making};Pooling=False";
                System.IO.File.Delete(making);
                try
                {
                    // Opening a connection makes the file; CreateDatabase would open a pooled one
                    // that holds the file after it closes.
                    SqliteFeatureSource.CreateTable(makingConnection, "shapes", new[] { new SqliteColumn("name", SqliteColumnType.Text) }, GeographyUnit.Meter);
                    Fill(new SqliteFeatureSource(makingConnection, "shapes", "id", "geometry"));
                    System.IO.File.Move(making, file);
                }
                finally
                {
                    System.IO.File.Delete(making);
                }
            }
            System.IO.File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
            return new SqliteFeatureSource(connection, "shapes", "id", "geometry");
        }

        // The shapes a new database starts with: the parks and schools within two kilometers of
        // downtown Frisco, read from their shapefiles in state plane feet into Web Mercator.
        private static void Fill(SqliteFeatureSource shapes)
        {
            var downtown = new PointShape(-10778500, 3915500);
            shapes.Open();
            try
            {
                shapes.BeginTransaction();
                foreach (var file in new[] { "Parks.shp", "Schools.shp" })
                {
                    var source = SampleData.Frisco(file);
                    source.Open();
                    try
                    {
                        // The two shapefiles number their records the same way; the database
                        // numbers its own, so each shape goes in under an id nothing else has.
                        foreach (var feature in source.GetFeaturesWithinDistanceOf(downtown, GeographyUnit.Meter, DistanceUnit.Meter, 2000, new[] { "NAME" }))
                        {
                            shapes.AddFeature(new Feature(feature.GetShape(), new Dictionary<string, string> { ["name"] = feature.ColumnValues["NAME"] }) { Id = Guid.NewGuid().ToString() });
                        }
                    }
                    finally
                    {
                        source.Close();
                    }
                }
                shapes.CommitTransaction();
            }
            finally
            {
                if (shapes.IsInTransaction) shapes.RollbackTransaction();
                shapes.Close();
            }
        }

        private static string DatabaseOf(string visitor) => Path.Combine(Databases, visitor + ".sqlite");

        // Files left alone for a day go, and the oldest go while there are too many.
        private static void RemoveOldDatabases()
        {
            if (!Directory.Exists(Databases)) return;
            var files = new DirectoryInfo(Databases).GetFiles("*.sqlite").OrderBy(file => file.LastWriteTimeUtc).ToList();
            var left = files.Count;
            foreach (var file in files)
            {
                if (file.LastWriteTimeUtc >= DateTime.UtcNow.AddDays(-1) && left < MaxDatabases) break;
                file.Delete();
                left--;
            }
        }

        // The page makes up its own id: 32 hex digits, which is also a safe file name.
        private static bool IsVisitor(string visitor) => visitor != null && Regex.IsMatch(visitor, "^[0-9a-f]{32}$");

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;

        public sealed record SaveRequest(string Visitor, List<Change> Changes);

        public sealed record Change(string Id, JsonElement Geometry, bool Deleted);

        public sealed record ResetRequest(string Visitor);
    }
}
