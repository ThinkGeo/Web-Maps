using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// The world drawn in Robinson, Mollweide or any other projection, on the server. Raster data
    /// comes in one projection - ThinkGeo Cloud's aerial tiles in Web Mercator, a GeoTIFF in
    /// WGS84 - and a GdalProjectionConverter on the layer warps it into the projection asked for
    /// as it is drawn. The tiles are cut on a grid laid over that projection's own world, which
    /// this controller also describes, so the browser's map can be set up in the same projection.
    /// </summary>
    [ApiController]
    [Route("samples/any-projection")]
    public class AnyProjectionController : ControllerBase
    {
        private const int TileSize = 512;
        private const int MaxZoom = 8;

        // The projections offered, as proj strings; null is the tiles' own Web Mercator. Any
        // projection GDAL knows can be added the same way.
        private static readonly Dictionary<string, (string Name, string Proj4)> Projections = new Dictionary<string, (string, string)>
        {
            ["spherical-mercator"] = ("Spherical Mercator", null),
            ["us-national-atlas"] = ("US National Atlas Equal Area", "+proj=laea +lat_0=45 +lon_0=-100 +x_0=0 +y_0=0 +a=6370997 +b=6370997 +units=m +no_defs"),
            ["robinson"] = ("Robinson", "+proj=robin +lon_0=0 +x_0=0 +y_0=0 +datum=WGS84 +units=m +no_defs"),
            ["mollweide"] = ("Mollweide", "+proj=moll +lon_0=0 +x_0=0 +y_0=0 +datum=WGS84 +units=m +no_defs"),
            ["equal-earth"] = ("Equal Earth", "+proj=eqearth +lon_0=0 +x_0=0 +y_0=0 +datum=WGS84 +units=m +no_defs"),
            ["cylindrical-equal-area"] = ("Equal Area - Cylindrical", "+proj=cea +lon_0=0 +lat_ts=0 +x_0=0 +y_0=0 +datum=WGS84 +units=m +no_defs"),
            ["sinusoidal"] = ("Equal Area - Sinusoidal", "+proj=sinu +lon_0=0 +x_0=0 +y_0=0 +datum=WGS84 +units=m +no_defs"),
        };

        private static readonly string[] Sources = { "aerial", "geotiff" };

        // One overlay per source and projection, made on first use and kept: the aerial layer
        // keeps its OAuth token and its downloaded tiles, the GeoTIFF layer keeps its file open.
        private static readonly Dictionary<string, Lazy<LayerOverlay>> Overlays = Projections.Keys
            .SelectMany(projection => Sources.Select(source => (projection, source)))
            .ToDictionary(pair => pair.projection + "/" + pair.source, pair => new Lazy<LayerOverlay>(() => NewOverlay(pair.source, Projections[pair.projection].Proj4)));

        // The tile grid of each projection, worked out once.
        private static readonly Dictionary<string, Lazy<RectangleShape>> Grids = Projections
            .ToDictionary(pair => pair.Key, pair => new Lazy<RectangleShape>(() => GridOf(pair.Value.Proj4)));

        // The projections, for the page's list.
        [HttpGet("projections")]
        public IActionResult GetProjections() =>
            Ok(Projections.Select(pair => new { id = pair.Key, name = pair.Value.Name }));

        // The grid of a projection: its world made square, cut into 512-pixel tiles from the top
        // left, halving at each zoom. The browser builds the same grid from this answer, so both
        // sides mean the same tile by z/x/y.
        [HttpGet("{projection}/grid.json")]
        public IActionResult GetGrid(string projection)
        {
            if (!Grids.TryGetValue(projection, out var grid)) return NotFound();

            var square = grid.Value;
            return Ok(new
            {
                proj4 = Projections[projection].Proj4,
                extent = new[] { square.MinX, square.MinY, square.MaxX, square.MaxY },
                resolutions = Enumerable.Range(0, MaxZoom + 1).Select(zoom => square.Width / TileSize / Math.Pow(2, zoom)),
                tileSize = TileSize,
            });
        }

        // One tile of the world in a projection, drawn by that projection's overlay at the
        // tile's extent on the grid above.
        [HttpGet("{projection}/{source}/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetTile(string projection, string source, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!Overlays.TryGetValue(projection + "/" + source, out var overlay)) return NotFound();
            if (z < 0 || z > MaxZoom || x < 0 || y < 0 || x >= 1 << z || y >= 1 << z) return BadRequest();

            // The grid is not Web Mercator's, so the tile's extent is worked out on it here.
            var grid = Grids[projection].Value;
            var size = grid.Width / (1 << z);
            var extent = new RectangleShape(grid.MinX + x * size, grid.MaxY - y * size, grid.MinX + (x + 1) * size, grid.MaxY - (y + 1) * size);

            var png = await overlay.Value.GetImageAsync(TileSize, TileSize, extent, cancellationToken);
            return File(png, "image/png");
        }

        private static LayerOverlay NewOverlay(string source, string proj4)
        {
            if (source == "aerial")
            {
                // ThinkGeo Cloud's aerial imagery, in Web Mercator; the layer signs in with the
                // client id and secret and fetches the tiles under the view. Its converter warps
                // them into the target projection.
                var aerial = new ThinkGeoRasterMapsAsyncLayer(GlobalSettings.ThinkGeoCloudClientId, GlobalSettings.ThinkGeoCloudClientSecret, ThinkGeoCloudRasterMapsMapType.Aerial_V2_X1);
                if (proj4 != null) aerial.ProjectionConverter = new GdalProjectionConverter(3857, proj4);
                return new LayerOverlay(new[] { aerial });
            }

            // A GeoTIFF stored in WGS84 (EPSG:4326): the converter sits on its image source.
            var geotiff = new GeoTiffRasterLayer(SampleData.Path("GeoTiff/World.tif"));
            geotiff.ImageSource.ProjectionConverter = proj4 == null ? new GdalProjectionConverter(4326, 3857) : new GdalProjectionConverter(4326, proj4);
            return new LayerOverlay(new[] { geotiff });
        }

        // The square around the world in a projection. The world's bounds there are found by
        // putting a lattice of points, one every degree, through the projection: in an azimuthal
        // projection the edge of the world is not the dateline or a pole, so the corners of the
        // degree box would not do.
        private static RectangleShape GridOf(string proj4)
        {
            var world = MaxExtents.SphericalMercator;
            if (proj4 != null)
            {
                var lattice = new List<Vertex>();
                for (var lat = -90; lat <= 90; lat++)
                    for (var lon = -180; lon <= 180; lon++)
                        lattice.Add(new Vertex(lon, lat));

                var converter = new GdalProjectionConverter(4326, proj4);
                converter.Open();
                var projected = converter.ConvertToExternalProjection(lattice)
                    .Where(v => double.IsFinite(v.X) && double.IsFinite(v.Y))
                    .ToList();
                converter.Close();
                world = new RectangleShape(projected.Min(v => v.X), projected.Max(v => v.Y), projected.Max(v => v.X), projected.Min(v => v.Y));
            }

            var side = Math.Max(world.Width, world.Height);
            var center = world.GetCenterPoint();
            return new RectangleShape(center.X - side / 2, center.Y + side / 2, center.X + side / 2, center.Y - side / 2);
        }
    }
}
