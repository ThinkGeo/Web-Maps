using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// The smallest map a Web API serves: four shapefiles - zoning, parks, streets and hotels - cut into
    /// vector tiles on the server as the browser asks for them. Everything the server needs is in
    /// this controller - the overlay, the tile route, and the TileJSON that tells the browser
    /// where the tiles are.
    /// </summary>
    [ApiController]
    [Route("samples/getting-started")]
    public class GettingStartedController : ControllerBase
    {
        // Made once and kept for the life of the site: the overlay keeps the shapefiles open and
        // its tile cutter warm, which is what makes the second tile fast.
        private static readonly Lazy<VectorTileOverlay> Frisco = new Lazy<VectorTileOverlay>(() =>
        {
            // The name each shapefile goes by inside a tile: a style layer refers to it as its
            // "source-layer".
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("zoning", Shapefile("Zoning.shp"));
            tileSource.FeatureSources.Add("parks", Shapefile("Parks.shp"));
            tileSource.FeatureSources.Add("streets", Shapefile("Streets.shp"));
            tileSource.FeatureSources.Add("hotels", Shapefile("Hotels.shp"));
            return new VectorTileOverlay(tileSource);
        });

        // One vector tile. The overlay hands it out gzipped, so the response says so and the
        // browser unpacks it. A tile with nothing in it is null, answered with 204: the map
        // takes that as an empty tile, not an error.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (z < 0 || z > 22 || x < 0 || y < 0 || x >= 1L << z || y >= 1L << z) return BadRequest();

            var tile = await Frisco.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // TileJSON (https://github.com/mapbox/tilejson-spec): where the tiles are and what they
        // cover. MapLibre reads it, so a page needs only this one address; a client that does not
        // can take the tile address in it directly.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson()
        {
            // The zoning covers the whole city, so its extent is the data's.
            var zoning = Shapefile("Zoning.shp");
            zoning.Open();
            var extent = zoning.GetBoundingBox();
            zoning.Close();

            // TileJSON bounds are in degrees: west, south, east, north.
            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { site + "/samples/getting-started/tiles/{z}/{x}/{y}.mvt" },
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
                vector_layers = new[] { new { id = "zoning" }, new { id = "parks" }, new { id = "streets" }, new { id = "hotels" } },
            });
        }

        // One of Frisco's shapefiles, stored in Texas state plane feet (EPSG:2276). Vector tiles
        // are in Web Mercator meters (EPSG:3857), so the source converts as it reads.
        private static ShapeFileFeatureSource Shapefile(string name) =>
            new ShapeFileFeatureSource(SampleData.Path("Shapefile/" + name))
            {
                ProjectionConverter = new ProjectionConverter(2276, 3857),
            };
    }
}
