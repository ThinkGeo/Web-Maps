using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Edit features and save them: the browser draws a new park or moves one, and the server
    /// writes the shapes into a shapefile in one transaction. Every visitor edits a copy of their
    /// own, so nobody sees another's changes.
    /// </summary>
    [ApiController]
    [Route("samples/edit-and-save")]
    public class EditAndSaveController : ControllerBase
    {
        private static readonly string Copies = Path.Combine(Path.GetTempPath(), "howdoi-edit-and-save");
        private const int MaxCopies = 200;
        private const int MaxParksPerSave = 50;
        private const int MaxGeometryLength = 200_000;

        // A shapefile is written by one request at a time; one lock over all the copies keeps
        // the sample simple, and a save takes milliseconds.
        private static readonly object Gate = new object();

        // The visitor's parks, as GeoJSON in degrees.
        [HttpGet("parks")]
        public IActionResult GetParks(string visitor)
        {
            if (!IsVisitor(visitor)) return BadRequest();

            lock (Gate)
            {
                var parks = Parks(visitor, FileAccess.Read);
                parks.Open();
                try
                {
                    return Content(GeoJson.Collection(parks.GetAllFeatures(new[] { "NAME" })), "application/json");
                }
                finally
                {
                    parks.Close();
                }
            }
        }

        // The parks the browser drew or moved, written in one transaction: a park with no id is
        // added, a park with an id has its shape replaced. The shapes arrive in degrees; the
        // source converts them to the file's state plane feet as it writes.
        [HttpPost("save")]
        public IActionResult Save(SaveRequest request)
        {
            if (!IsVisitor(request?.Visitor) || request.Parks == null || request.Parks.Count == 0 || request.Parks.Count > MaxParksPerSave) return BadRequest();

            // Every shape is read before the file is touched: one that is not a polygon is
            // refused, and so is the whole save.
            var shapes = new List<AreaBaseShape>();
            foreach (var park in request.Parks)
            {
                if (park.Geometry.ValueKind != JsonValueKind.Object || park.Geometry.GetRawText().Length > MaxGeometryLength) return BadRequest("A park's shape is missing or too large.");
                try
                {
                    if (GeoJson.Shape(park.Geometry) is not AreaBaseShape shape) return BadRequest("A park has to be a polygon.");
                    shapes.Add(shape);
                }
                catch (Exception)
                {
                    return BadRequest("A park's shape could not be read.");
                }
            }

            lock (Gate)
            {
                var parks = Parks(request.Visitor, FileAccess.ReadWrite);
                parks.Open();
                try
                {
                    var ids = parks.GetAllFeatures(ReturningColumnsType.NoColumns).Select(feature => feature.Id).ToHashSet();
                    if (request.Parks.Any(park => park.Id != null && !ids.Contains(park.Id))) return BadRequest("There is no park with that id.");

                    parks.BeginTransaction();
                    for (var i = 0; i < shapes.Count; i++)
                    {
                        var id = request.Parks[i].Id;
                        if (id == null)
                        {
                            parks.AddFeature(new Feature(shapes[i], new Dictionary<string, string> { ["NAME"] = "New park", ["ACRES"] = Acres(parks, shapes[i]) }));
                        }
                        else
                        {
                            // The park keeps its other columns; its acres are measured again.
                            var values = parks.GetFeatureById(id, ReturningColumnsType.AllColumns).ColumnValues;
                            values["ACRES"] = Acres(parks, shapes[i]);
                            parks.UpdateFeature(new Feature(shapes[i], values) { Id = id });
                        }
                    }
                    var result = parks.CommitTransaction();
                    return Ok(new { saved = result.TotalSuccessCount, failed = result.TotalFailureCount });
                }
                finally
                {
                    // A save that fails part way never leaves the file in a transaction: what was
                    // not committed is dropped, and the file is closed either way.
                    if (parks.IsInTransaction) parks.RollbackTransaction();
                    parks.Close();
                }
            }
        }

        // The visitor's copy goes, and the next request makes a fresh one from the original.
        [HttpPost("reset")]
        public IActionResult Reset(ResetRequest request)
        {
            if (!IsVisitor(request?.Visitor)) return BadRequest();

            lock (Gate)
            {
                var folder = Path.Combine(Copies, request.Visitor);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            return Ok(new { reset = true });
        }

        // Measured in the file's own state plane feet, not in Web Mercator, which stretches areas.
        private static string Acres(FeatureSource parks, AreaBaseShape shape)
        {
            var feet = (AreaBaseShape)parks.ProjectionConverter.ConvertToInternalProjection(shape);
            return feet.GetArea(GeographyUnit.Feet, AreaUnit.Acres).ToString("0.000", CultureInfo.InvariantCulture);
        }

        // The visitor's copy of Frisco's parks shapefile, made from the original the first time
        // they come. Called under the lock.
        private static ShapeFileFeatureSource Parks(string visitor, FileAccess access)
        {
            var folder = Path.Combine(Copies, visitor);
            if (!Directory.Exists(folder))
            {
                RemoveOldCopies();
                Directory.CreateDirectory(folder);
                foreach (var file in Directory.GetFiles(Path.GetDirectoryName(SampleData.Path("Shapefile/Parks.shp")), "Parks.*"))
                {
                    System.IO.File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
                }
            }
            Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow);
            return new ShapeFileFeatureSource(Path.Combine(folder, "Parks.shp"), access) { ProjectionConverter = new ProjectionConverter(2276, 3857) };
        }

        // Copies left alone for a day go, and the oldest go while there are too many.
        private static void RemoveOldCopies()
        {
            if (!Directory.Exists(Copies)) return;
            var copies = new DirectoryInfo(Copies).GetDirectories().OrderBy(folder => folder.LastWriteTimeUtc).ToList();
            var left = copies.Count;
            foreach (var copy in copies)
            {
                if (copy.LastWriteTimeUtc >= DateTime.UtcNow.AddDays(-1) && left < MaxCopies) break;
                copy.Delete(true);
                left--;
            }
        }

        // The page makes up its own id: 32 hex digits, which is also a safe folder name.
        private static bool IsVisitor(string visitor) => visitor != null && Regex.IsMatch(visitor, "^[0-9a-f]{32}$");

        public sealed record SaveRequest(string Visitor, List<ParkEdit> Parks);

        public sealed record ParkEdit(string Id, JsonElement Geometry);

        public sealed record ResetRequest(string Visitor);
    }
}
