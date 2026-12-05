using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// The server cuts the data into vector tiles and does nothing else; every style - colours by
    /// value, class breaks, hatch patterns, labels and which of them wins - is a style.json layer
    /// the browser applies. A new style is a change to the page, not to the server, and the same
    /// tiles serve every one of them.
    /// </summary>
    [ApiController]
    [Route("samples/style-in-the-browser")]
    public class StyleInTheBrowserController : ControllerBase
    {
        private const int MaxZoom = 19;

        // Frisco's parks, trails, schools, hotels, zoning and streets, and the 2010 census of the
        // US states. Each goes by its name inside a tile, which a style layer names as its
        // "source-layer".
        private static readonly Lazy<VectorTileOverlay> Data = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("parks", Frisco("Parks.shp"));
            tileSource.FeatureSources.Add("trails", Frisco("Hike_Bike.shp"));
            tileSource.FeatureSources.Add("schools", Frisco("Schools.shp"));
            tileSource.FeatureSources.Add("hotels", Frisco("Hotels.shp"));
            tileSource.FeatureSources.Add("zoning", Frisco("Zoning.shp"));
            tileSource.FeatureSources.Add("streets", Frisco("Streets.shp"));
            // The census shapefile is in Web Mercator already.
            tileSource.FeatureSources.Add("states", new ShapeFileFeatureSource(SampleData.Path("usStatesCensus2010.shp")));
            return new VectorTileOverlay(tileSource);
        });

        // One vector tile, gzipped as the overlay hands it out; a tile with nothing in it is 204.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (z < 0 || z > MaxZoom || x < 0 || y < 0 || x >= (1L << z) || y >= (1L << z)) return BadRequest();

            var tile = await Data.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        [HttpGet("tiles.json")]
        public IActionResult GetTileJson() => Ok(new
        {
            tilejson = "3.0.0",
            tiles = new[] { $"{Request.Scheme}://{Request.Host}{Request.PathBase}/samples/style-in-the-browser/tiles/{{z}}/{{x}}/{{y}}.mvt" },
            maxzoom = MaxZoom,
            vector_layers = new[] { "parks", "trails", "schools", "hotels", "zoning", "streets", "states" }.Select(id => new { id }),
        });

        // Frisco's shapefiles are in Texas state plane feet (EPSG:2276); the tiles are in Web
        // Mercator meters (EPSG:3857), so each source converts as it reads.
        private static ShapeFileFeatureSource Frisco(string file) =>
            new ShapeFileFeatureSource(SampleData.Path("Shapefile/" + file)) { ProjectionConverter = new ProjectionConverter(2276, 3857) };
    }
}
