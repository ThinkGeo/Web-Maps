using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Raster files of many formats, drawn on the server into PNG tiles. Each format has a raster
    /// layer of its own; the overlay that draws it and the tile route are the same for all of them.
    /// </summary>
    [ApiController]
    [Route("samples/raster-file-formats")]
    public class RasterFileFormatsController : ControllerBase
    {
        // The formats the page offers, by the name their route goes by. A file in another
        // projection gets a GdalProjectionConverter and is warped into Web Mercator as it is drawn.
        private static readonly Dictionary<string, Format> Formats = new Dictionary<string, Format>
        {
            ["geotiff"] = new Format("GeoTIFF", "GeoTiff/m_3309650_sw_14_1_20160911_20161121.tif", "A NAIP aerial photo of part of Frisco, taken in September 2016.",
                () => new GeoTiffRasterLayer(SampleData.Path("GeoTiff/m_3309650_sw_14_1_20160911_20161121.tif"))),
            ["jpeg"] = new Format("JPEG with a world file", "Jpg/m_3309650_sw_14_1_20160911_20161121.jpg", "The same NAIP photo as a JPEG, placed on the map by its .jgw world file.",
                () => new GdalRasterLayer(SampleData.Path("Jpg/m_3309650_sw_14_1_20160911_20161121.jpg"))),
            // The MrSID is in Texas state plane feet, which its .prj says.
            ["mrsid"] = new Format("MrSID", "MrSid/US380AndGeeRoad.sid", "An aerial photo where US 380 crosses Gee Road, stored in Texas state plane feet.",
                () => new MrSidGdalRasterLayer(SampleData.Path("MrSid/US380AndGeeRoad.sid"))
                {
                    ImageSource = { ProjectionConverter = new GdalProjectionConverter(Projection.ConvertWktToProjString(System.IO.File.ReadAllText(SampleData.Path("MrSid/US380AndGeeRoad.prj"))), Projection.GetGoogleMapProjString()) },
                }),
            // Placed by its world file, in Web Mercator meters already.
            ["jpeg2000"] = new Format("JPEG 2000", "Jpeg2000/World.jp2", "A picture of the whole world, placed by its .j2w world file.",
                () => new Jpeg2000GdalRasterLayer(SampleData.Path("Jpeg2000/World.jp2"), SampleData.Path("Jpeg2000/World.j2w"))),
        };

        // One overlay per format, made the first time the format is asked for and kept. The
        // overlay draws a layer that is not safe to share one request at a time on its own.
        private static readonly Dictionary<string, Lazy<LayerOverlay>> Overlays = Formats.ToDictionary(pair => pair.Key, pair => new Lazy<LayerOverlay>(() =>
        {
            var overlay = new LayerOverlay();
            overlay.Layers.Add(pair.Value.Layer());
            return overlay;
        }));

        // The formats, for the page to list.
        [HttpGet("formats")]
        public IActionResult GetFormats() => Ok(Formats.Select(pair => new { id = pair.Key, name = pair.Value.Name, file = pair.Value.File, about = pair.Value.About }));

        // One 512-pixel PNG tile of a format.
        [HttpGet("{format}/tiles/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetTile(string format, int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!Overlays.TryGetValue(format, out var overlay) || !OnGrid(z, x, y)) return BadRequest();

            return File(await overlay.Value.GetTileImageAsync(z, x, y, cancellationToken), "image/png");
        }

        // The TileJSON of a format: its tile address, and the ground the picture covers, so the
        // map asks only for tiles with something in them.
        [HttpGet("{format}/tiles.json")]
        public IActionResult GetTileJson(string format)
        {
            if (!Formats.TryGetValue(format, out var entry)) return BadRequest();

            // A layer of its own for the question, so the served one is left to its tiles.
            var layer = entry.Layer();
            layer.Open();
            RectangleShape extent;
            try
            {
                extent = layer.GetBoundingBox();
            }
            finally
            {
                layer.Close();
            }

            // A picture of the whole world reaches past the poles Web Mercator stops at.
            const double edge = 20037508.34;
            extent = new RectangleShape(Math.Max(extent.UpperLeftPoint.X, -edge), Math.Min(extent.UpperLeftPoint.Y, edge), Math.Min(extent.LowerRightPoint.X, edge), Math.Max(extent.LowerRightPoint.Y, -edge));
            var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                name = entry.Name,
                tiles = new[] { $"{site}/samples/raster-file-formats/{format}/tiles/{{z}}/{{x}}/{{y}}.png" },
                bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
            });
        }

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;

        // A format: its name, the file the sample reads under Data/, what is in it, and the layer
        // that draws it.
        private sealed record Format(string Name, string File, string About, Func<RasterLayer> Layer);
    }
}
