using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Zoning parcels found by their spatial relation to a shape - containing, crossing,
    /// disjoint, intersecting, overlapping, touching, within, within a distance - with QueryTools
    /// on the shapefile; or by SQL over its attribute table, from a fixed list of queries. The map
    /// shows the parcels as vector tiles, and the matches come back as GeoJSON.
    /// </summary>
    [ApiController]
    [Route("samples/spatial-queries")]
    public class SpatialQueriesController : ControllerBase
    {
        private const int MaxGeometryLength = 50_000;

        private static readonly string[] Relations = { "containing", "crossing", "disjoint", "intersecting", "overlapping", "touching", "within", "within-distance" };

        // The queries the page offers, by the name it sends. SQL typed by a visitor never reaches
        // the server: only these names do.
        private static readonly Dictionary<string, string> SqlQueries = new Dictionary<string, string>
        {
            ["agricultural"] = "SELECT FID, ZONING, PD, SUP FROM Zoning WHERE ZONING = 'AG'",
            ["single-family"] = "SELECT FID, ZONING FROM Zoning WHERE ZONING LIKE 'SF%'",
            ["planned-development"] = "SELECT FID, ZONING, PD FROM Zoning WHERE PD <> 'PD000'",
            ["special-use-permit"] = "SELECT FID, ZONING, SUP FROM Zoning WHERE SUP <> 'SUP000'",
        };

        private static readonly Lazy<VectorTileOverlay> Tiles = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("zoning", Zoning());
            return new VectorTileOverlay(tileSource);
        });

        [HttpGet("tiles/{z:int}/{x:long}/{y:long}.mvt")]
        public async Task<IActionResult> GetTile(int z, long x, long y, CancellationToken cancellationToken)
        {
            if (z < 0 || z > 22 || x < 0 || y < 0 || x >= 1L << z || y >= 1L << z) return BadRequest("No such tile.");
            var tile = await Tiles.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        [HttpGet("tiles.json")]
        public IActionResult GetTileJson() => Ok(new
        {
            tilejson = "3.0.0",
            tiles = new[] { $"{Request.Scheme}://{Request.Host}{Request.PathBase}/samples/spatial-queries/tiles/{{z}}/{{x}}/{{y}}.mvt" },
            vector_layers = new[] { new { id = "zoning" } },
        });

        /// <summary>What the page posts: a relation by name, and a shape the visitor drew or none.</summary>
        public sealed class RelationQuery
        {
            public string Relation { get; set; }
            public JsonElement? Geometry { get; set; }
            public double Radius { get; set; } = 500;
        }

        // The parcels in the relation asked for with the shape sent, or, when none is sent, with
        // a shape that has something to find.
        [HttpPost("relation")]
        public IActionResult PostRelation([FromBody] RelationQuery query)
        {
            if (query == null || !Relations.Contains(query.Relation)) return BadRequest("Unknown relation.");
            var radius = double.IsFinite(query.Radius) ? Math.Clamp(query.Radius, 10, 2000) : 500;

            BaseShape drawn = null;
            if (query.Geometry is JsonElement geometry && geometry.ValueKind == JsonValueKind.Object)
            {
                if (geometry.GetRawText().Length > MaxGeometryLength) return BadRequest("The shape is too large.");
                try
                {
                    drawn = GeoJson.Shape(geometry);
                }
                catch (Exception)
                {
                    return BadRequest("The shape is not GeoJSON geometry.");
                }
            }

            // Touching is exact - a shared edge, not a near one - so it is asked in the file's own
            // state plane feet, with no conversion between, and the answer converted out after.
            if (query.Relation == "touching")
            {
                var outward = new ProjectionConverter(2276, 3857);
                outward.Open();
                var native = new ShapeFileFeatureSource(SampleData.Path("Shapefile/Zoning.shp"));
                native.Open();
                try
                {
                    var asked = drawn == null ? FirstParcelEdge(native) : outward.ConvertToInternalProjection(drawn);
                    var touching = new QueryTools(native).GetFeaturesTouching(asked, ReturningColumnsType.NoColumns);
                    return Answer(outward.ConvertToExternalProjection(asked), touching.Select(feature => outward.ConvertToExternalProjection(feature)), "touching");
                }
                finally
                {
                    native.Close();
                    outward.Close();
                }
            }

            var shape = drawn ?? Seed(query.Relation);
            var zoning = Zoning();
            zoning.Open();
            try
            {
                var tools = new QueryTools(zoning);
                switch (query.Relation)
                {
                    case "crossing": return Answer(shape, tools.GetFeaturesCrossing(shape, ReturningColumnsType.NoColumns), "crossing");
                    case "disjoint": return Answer(shape, tools.GetFeaturesDisjointed(shape, ReturningColumnsType.NoColumns), "disjoint from");
                    case "intersecting": return Answer(shape, tools.GetFeaturesIntersecting(shape, ReturningColumnsType.NoColumns), "intersecting");
                    case "overlapping": return Answer(shape, tools.GetFeaturesOverlapping(shape, ReturningColumnsType.NoColumns), "overlapping");
                    case "within": return Answer(shape, tools.GetFeaturesWithin(shape, ReturningColumnsType.NoColumns), "within");
                    case "within-distance": return Answer(shape, tools.GetFeaturesWithinDistanceOf(shape, GeographyUnit.Meter, DistanceUnit.Meter, radius, ReturningColumnsType.NoColumns), $"within {radius:0} m of");
                    default: return Answer(shape, tools.GetFeaturesContaining(shape, ReturningColumnsType.NoColumns), "containing");
                }
            }
            finally
            {
                zoning.Close();
            }
        }

        // SQL over the attribute table: the shapefile read through GDAL, whose OGR runs the SQL.
        // The rows come back as a table, and the parcels they belong to, by FID, as the matches.
        [HttpGet("sql")]
        public IActionResult GetSql(string query)
        {
            if (query == null || !SqlQueries.TryGetValue(query, out var sql)) return BadRequest("Unknown query.");

            GdalManager.ConfigureGdal();
            var zoning = new GdalFeatureSource(SampleData.Path("Shapefile/Zoning.shp")) { ProjectionConverter = new ProjectionConverter(2276, 3857) };
            zoning.Open();
            try
            {
                var table = zoning.ExecuteQuery(sql);
                var columns = table.Columns.Cast<System.Data.DataColumn>().Select(column => column.ColumnName).ToList();
                var rows = table.Rows.Cast<System.Data.DataRow>().ToList();
                var idColumn = columns.FindIndex(column => string.Equals(column, "FID", StringComparison.OrdinalIgnoreCase));
                var parcels = zoning.GetFeaturesByIds(rows.Select(row => row[idColumn]?.ToString()).Where(id => !string.IsNullOrEmpty(id)), ReturningColumnsType.NoColumns);
                var shown = rows.Take(200).Select(row => row.ItemArray.Select(value => value?.ToString()));
                return Ok(new
                {
                    sql,
                    columns,
                    rows = shown,
                    matches = JsonDocument.Parse(GeoJson.Collection(parcels)).RootElement,
                    result = $"{rows.Count} rows{(rows.Count > 200 ? ", the first 200 shown" : "")}, {parcels.Count} parcels",
                });
            }
            finally
            {
                zoning.Close();
            }
        }

        private IActionResult Answer(BaseShape query, IEnumerable<Feature> matches, string verb)
        {
            var found = matches.ToList();
            return Ok(new
            {
                query = JsonDocument.Parse(GeoJson.Geometry(query)).RootElement,
                matches = JsonDocument.Parse(GeoJson.Collection(found)).RootElement,
                result = $"{found.Count} parcels {verb} the query shape",
            });
        }

        // Where each relation starts, in Web Mercator meters: a shape that has something to find.
        private static BaseShape Seed(string relation)
        {
            switch (relation)
            {
                case "crossing": return new LineShape("LINESTRING(-10774628 3914024,-10776902 3915582,-10778030 3914368,-10778708 3914445)");
                case "disjoint": return new PolygonShape("POLYGON((-10780418 3915973,-10780428 3913422,-10775737 3913413,-10775612 3915954,-10780418 3915973))");
                case "intersecting": return new PolygonShape("POLYGON((-10778718 3914865,-10778746 3913709,-10777103 3913766,-10777179 3914942,-10778718 3914865))");
                case "overlapping": return new PolygonShape("POLYGON((-10779549 3915352,-10777495 3915859,-10776214 3914827,-10776081 3913384,-10777906 3912553,-10779702 3914110,-10779549 3915352))");
                case "within": return new PolygonShape("POLYGON((-10779148 3916088,-10779960 3913862,-10777189 3911913,-10777179 3915754,-10779148 3916088))");
                default: return new PointShape(-10779430, 3914970);
            }
        }

        // One edge of the first parcel, in the file's own plane: a line that touches it exactly.
        private static LineShape FirstParcelEdge(FeatureSource native)
        {
            var parcel = (MultipolygonShape)native.GetAllFeatures(ReturningColumnsType.NoColumns).First().GetShape();
            var vertices = parcel.Polygons.First().OuterRing.Vertices;
            return new LineShape(new Collection<Vertex> { vertices[0], vertices[1] });
        }

        // Frisco's zoning, stored in Texas state plane feet (EPSG:2276), read in Web Mercator
        // meters (EPSG:3857) to match the map.
        private static ShapeFileFeatureSource Zoning() =>
            new ShapeFileFeatureSource(SampleData.Path("Shapefile/Zoning.shp")) { ProjectionConverter = new ProjectionConverter(2276, 3857) };
    }
}
