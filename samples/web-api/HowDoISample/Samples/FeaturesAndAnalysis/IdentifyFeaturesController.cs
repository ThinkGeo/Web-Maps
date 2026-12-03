using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// What is at the point clicked: the server looks for a hotel, a trail or a park within a few
    /// pixels of the click - the pixels turned into meters at the map's zoom - and answers the
    /// feature's record and its shape. The map shows the same shapefiles as vector tiles.
    /// </summary>
    [ApiController]
    [Route("samples/identify-features")]
    public class IdentifyFeaturesController : ControllerBase
    {
        // How near a click has to be, on screen: a finger or a mouse is not exact.
        private const int TolerancePixels = 8;

        // The layers, in the order a click tries them: a point beside a trail in a park is meant
        // to be the point.
        private static readonly (string Name, string File)[] Layers = { ("hotels", "Hotels.shp"), ("trails", "Hike_Bike.shp"), ("parks", "Parks.shp") };

        private static readonly Lazy<VectorTileOverlay> Tiles = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            foreach (var (name, file) in Layers.Reverse())
            {
                tileSource.FeatureSources.Add(name, Frisco(file));
            }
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
            tiles = new[] { $"{Request.Scheme}://{Request.Host}{Request.PathBase}/samples/identify-features/tiles/{{z}}/{{x}}/{{y}}.mvt" },
            vector_layers = Layers.Select(layer => new { id = layer.Name }),
        });

        // The feature nearest the click, within the tolerance, from the first layer that has one.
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

            foreach (var (name, file) in Layers)
            {
                var source = Frisco(file);
                source.Open();
                Feature nearest;
                try
                {
                    nearest = source.GetFeaturesWithinDistanceOf(click, GeographyUnit.Meter, DistanceUnit.Meter, tolerance, ReturningColumnsType.AllColumns)
                        .OrderBy(feature => feature.GetShape().GetDistanceTo(click, GeographyUnit.Meter, DistanceUnit.Meter))
                        .FirstOrDefault();
                }
                finally
                {
                    source.Close();
                }
                if (nearest == null) continue;

                return Ok(new
                {
                    found = true,
                    layer = name,
                    tolerance = Math.Round(tolerance, 1),
                    attributes = nearest.ColumnValues.Select(column => new { name = column.Key, value = column.Value.Trim() }),
                    geometry = JsonDocument.Parse(GeoJson.Geometry(nearest.GetShape())).RootElement,
                });
            }
            return Ok(new { found = false, tolerance = Math.Round(tolerance, 1) });
        }

        // The Frisco shapefiles are in Texas state plane feet (EPSG:2276); the map is in Web
        // Mercator meters (EPSG:3857), so each source converts as it reads.
        private static ShapeFileFeatureSource Frisco(string file) =>
            new ShapeFileFeatureSource(SampleData.Path("Shapefile/" + file)) { ProjectionConverter = new ProjectionConverter(2276, 3857) };
    }
}
