using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// A lane-level HD road map, served as vector tiles: the lanes, lane edges and markings of an
    /// OpenDRIVE map of Wolfsburg, converted to GeoJSON. Eleven thousand pieces are read into
    /// memory once and cut into tiles from there. Each piece names its kind in a "layer"
    /// property and its height in "level", which the page's style draws by.
    /// </summary>
    [ApiController]
    [Route("samples/hd-road-maps")]
    public class HdRoadMapsController : ControllerBase
    {
        private const string Attribution = "DLR 5G Living Lab HD map of Wolfsburg, surveyed by atlatec (ASAM OpenDRIVE 1.5), CC BY 4.0";

        // Made once and kept. The GeoJSON is in latitude and longitude; the tiles are in Web
        // Mercator meters, and the source converts as it reads. Lane markings are a few
        // centimeters wide, so tiles are cut down to zoom 20 before the browser enlarges them.
        private static readonly Lazy<VectorTileOverlay> Lanes = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource { MaxDataZoom = 20 };
            tileSource.FeatureSources.Add("lanes", LanesSource());
            return new VectorTileOverlay(tileSource);
        });

        // The ground the map covers, in degrees. Reading the file takes a second, so it is read
        // for this once and kept.
        private static readonly Lazy<RectangleShape> Extent = new Lazy<RectangleShape>(() =>
        {
            var lanes = LanesSource();
            lanes.Open();
            var extent = lanes.GetBoundingBox();
            lanes.Close();
            return ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
        });

        // One vector tile. A tile with no road in it is null, answered with 204.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!OnGrid(z, x, y)) return BadRequest();

            var tile = await Lanes.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // TileJSON: the tile address, the ground the map covers, and the credit its licence asks for.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson()
        {
            var degrees = Extent.Value;
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { site + "/samples/hd-road-maps/tiles/{z}/{x}/{y}.mvt" },
                maxzoom = 20,
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
                attribution = Attribution,
                vector_layers = new[] { new { id = "lanes" } },
            });
        }

        private static GeoJsonFeatureSource LanesSource() =>
            new GeoJsonFeatureSource(SampleData.Path("OpenDrive/XodrWolfsburgLanes.geojson"))
            {
                ProjectionConverter = new ProjectionConverter(4326, 3857),
            };

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;
    }
}
