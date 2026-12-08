using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Zoning parcels found on the server: the one under a click, within a few pixels; those
    /// within a distance of a point, crossing a line or intersecting an area, with QueryTools on
    /// the shapefile; or by SQL over its attribute table, from a fixed list of queries. The map
    /// shows the parcels as vector tiles; what is found comes back as GeoJSON with its record.
    /// </summary>
    [ApiController]
    [Route("samples/spatial-queries")]
    public class SpatialQueriesController : ControllerBase
    {
        private const int MaxGeometryLength = 50_000;

        // How near a click has to be, on screen: a finger or a mouse is not exact.
        private const int TolerancePixels = 8;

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

        // The parcel under a click, within the tolerance, with its record, its shape and its area.
        // The area is the SDK's: measured in the UTM zone around the parcel, so it is the area on
        // the ground. Measured in the Web Mercator meters the map is drawn in, it would be about
        // 40% too large this far north - the figure is sent too, to show the difference.
        [HttpGet("identify")]
        public IActionResult Identify(double lng, double lat, double zoom)
        {
            if (!double.IsFinite(lng) || !double.IsFinite(lat) || Math.Abs(lng) > 180 || Math.Abs(lat) > 85) return BadRequest("lng and lat are degrees.");
            zoom = double.IsFinite(zoom) ? Math.Clamp(zoom, 0, 22) : 0;

            // The tolerance in the map's Web Mercator meters: pixels times the meters one pixel
            // covers at this zoom. The default zoom levels are on 512-pixel tiles, as MapLibre's are.
            var scale = MapUtil.GetScale(zoom, new ZoomLevelSet().GetScales());
            var tolerance = TolerancePixels * MapUtil.GetResolutionFromScale(scale, GeographyUnit.Meter);
            var click = (PointShape)ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToExternalProjection(new PointShape(lng, lat));

            var zoning = Zoning();
            zoning.Open();
            Feature nearest;
            try
            {
                nearest = zoning.GetFeaturesWithinDistanceOf(click, GeographyUnit.Meter, DistanceUnit.Meter, tolerance, ReturningColumnsType.AllColumns)
                    .OrderBy(feature => feature.GetShape().GetDistanceTo(click, GeographyUnit.Meter, DistanceUnit.Meter))
                    .FirstOrDefault();
            }
            finally
            {
                zoning.Close();
            }
            if (nearest == null) return Ok(new { found = false });

            var parcel = (AreaBaseShape)nearest.GetShape();
            return Ok(new
            {
                found = true,
                attributes = nearest.ColumnValues.Select(column => new { name = column.Key, value = column.Value.Trim() }),
                geometry = JsonDocument.Parse(ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(parcel).GetGeoJson()).RootElement,
                acres = parcel.GetArea(3857, AreaUnit.Acres),
                squareMeters = parcel.GetArea(3857, AreaUnit.SquareMeters),
                mercatorSquareMeters = parcel.GetArea(GeographyUnit.Meter, AreaUnit.SquareMeters),
            });
        }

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
            if (query == null) return BadRequest("Unknown relation.");
            var radius = double.IsFinite(query.Radius) ? Math.Clamp(query.Radius, 10, 2000) : 500;

            BaseShape drawn = null;
            if (query.Geometry is JsonElement geometry && geometry.ValueKind == JsonValueKind.Object)
            {
                if (geometry.GetRawText().Length > MaxGeometryLength) return BadRequest("The shape is too large.");
                try
                {
                    drawn = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToExternalProjection(BaseShape.CreateShapeFromGeoJson(geometry.GetRawText()));
                }
                catch (Exception)
                {
                    return BadRequest("The shape is not GeoJSON geometry.");
                }
            }

            var shape = drawn ?? Seed(query.Relation);
            switch (query.Relation)
            {
                case "crossing": return Answer(shape, Query(tools => tools.GetFeaturesCrossing(shape, ReturningColumnsType.NoColumns)), "crossing");
                case "intersecting": return Answer(shape, Query(tools => tools.GetFeaturesIntersecting(shape, ReturningColumnsType.NoColumns)), "intersecting");
                case "within-distance": return Answer(shape, WithinDistance(shape, radius), $"within {radius:0} m of");
                default: return BadRequest("Unknown relation.");
            }
        }

        // A query with QueryTools on the zoning, in the map's Web Mercator meters.
        private static List<Feature> Query(Func<QueryTools, IEnumerable<Feature>> ask)
        {
            var zoning = Zoning();
            zoning.Open();
            try
            {
                return ask(new QueryTools(zoning)).ToList();
            }
            finally
            {
                zoning.Close();
            }
        }

        // The parcels within a distance of a shape, measured in the shapefile's own state plane
        // feet, where a meter is a meter on the ground; measured in the map's Web Mercator meters,
        // 500 would be about 420 on the ground here. The shape goes in, and the parcels come out,
        // through the converter.
        private static List<Feature> WithinDistance(BaseShape shape, double meters)
        {
            var converter = new ProjectionConverter(2276, 3857);
            converter.Open();
            var zoning = new ShapeFileFeatureSource(SampleData.Path("Shapefile/Zoning.shp"));
            zoning.Open();
            try
            {
                return zoning.GetFeaturesWithinDistanceOf(converter.ConvertToInternalProjection(shape), GeographyUnit.Feet, DistanceUnit.Meter, meters, ReturningColumnsType.NoColumns)
                    .Select(feature => converter.ConvertToExternalProjection(feature))
                    .ToList();
            }
            finally
            {
                zoning.Close();
                converter.Close();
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
                    matches = JsonDocument.Parse(ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(parcels).GetGeoJson()).RootElement,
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
                query = JsonDocument.Parse(ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(query).GetGeoJson()).RootElement,
                matches = JsonDocument.Parse(ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(found).GetGeoJson()).RootElement,
                result = $"{found.Count} parcels {verb} the query shape",
            });
        }

        // Where each relation starts, in Web Mercator meters: a shape that has something to find.
        private static BaseShape Seed(string relation)
        {
            switch (relation)
            {
                case "crossing": return new LineShape("LINESTRING(-10774628 3914024,-10776902 3915582,-10778030 3914368,-10778708 3914445)");
                case "intersecting": return new PolygonShape("POLYGON((-10778718 3914865,-10778746 3913709,-10777103 3913766,-10777179 3914942,-10778718 3914865))");
                default: return new PointShape(-10779430, 3914970);
            }
        }

        // Frisco's zoning, stored in Texas state plane feet (EPSG:2276), read in Web Mercator
        // meters (EPSG:3857) to match the map.
        private static ShapeFileFeatureSource Zoning() =>
            SampleData.Frisco("Zoning.shp");
    }
}
