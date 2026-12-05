using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;
using ThinkGeo.Core.Styling;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// A v14 map moved to v15 without rewriting its styles: five classic FeatureLayers with their
    /// ZoomLevelSet styles are drawn on the server as before, and FeatureLayerTranslator writes the
    /// style.json that draws the same layers from vector tiles in the browser. The page shows the
    /// two side by side. What the translator cannot carry over it says in its warnings, which the
    /// style.json keeps in its metadata; for these layers that is the underlined and struck-through
    /// label text, noted where those styles are made.
    /// </summary>
    [ApiController]
    [Route("samples/migrate-a-classic-layer")]
    public class MigrateAClassicLayerController : ControllerBase
    {
        // The classic layers as a v14 map had them, drawn into PNG tiles.
        private static readonly Lazy<LayerOverlay> Classic = new Lazy<LayerOverlay>(() => new LayerOverlay(ClassicLayers()));

        // The same layers translated. Each layer translates against one tile source over all their
        // data, so the style layers all name the source the vector tiles are cut from. The layers
        // are a second set: a feature source is not shared between a classic draw and the cutter.
        private static readonly Lazy<(MapStyle Style, List<string> Warnings, VectorTileOverlay Tiles)> Translated = new Lazy<(MapStyle, List<string>, VectorTileOverlay)>(() =>
        {
            var source = new FeatureSourceVectorTileSource { SourceId = "features" };
            var layers = ClassicLayers().ToList();
            foreach (var layer in layers)
            {
                source.FeatureSources.Add(layer.Name, layer.FeatureSource);
            }

            var style = new MapStyle().SetBackground(GeoColor.FromHtml("#EAE8E2"));
            var warnings = new List<string>();
            var zoomScales = new ZoomLevelSet().GetScales();
            foreach (var layer in layers)
            {
                var translation = FeatureLayerTranslator.TranslateInto(layer, source, zoomScales);
                style.AddFeatureLayer(translation);
                warnings.AddRange(translation.Warnings);
                warnings.AddRange(translation.JsonWarnings);
            }
            return (style, warnings, new VectorTileOverlay(source));
        });

        // One classic tile, drawn by the five layers' own styles.
        [HttpGet("classic/tiles/{z:int}/{x:long}/{y:long}.png")]
        public async Task<IActionResult> GetClassicTile(int z, long x, long y, CancellationToken cancellationToken)
        {
            if (!IsTile(z, x, y)) return BadRequest("No such tile.");
            return File(await Classic.Value.GetTileImageAsync(z, x, y, cancellationToken), "image/png");
        }

        [HttpGet("classic/tiles.json")]
        public IActionResult GetClassicTileJson() => Ok(new
        {
            tilejson = "3.0.0",
            tiles = new[] { Site() + "/samples/migrate-a-classic-layer/classic/tiles/{z}/{x}/{y}.png" },
            tileSize = Classic.Value.TileWidth,
        });

        // One vector tile of the five layers' data, gzipped as the cutter hands it out; a tile
        // with nothing in it is 204, which the map takes as empty.
        [HttpGet("translated/tiles/{z:int}/{x:long}/{y:long}.mvt")]
        public async Task<IActionResult> GetTranslatedTile(int z, long x, long y, CancellationToken cancellationToken)
        {
            if (!IsTile(z, x, y)) return BadRequest("No such tile.");
            var tile = await Translated.Value.Tiles.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // The five layers' names, read once.
        private static readonly Lazy<string[]> LayerNames = new Lazy<string[]>(() => ClassicLayers().Select(layer => layer.Name).ToArray());

        [HttpGet("translated/tiles.json")]
        public IActionResult GetTranslatedTileJson() => Ok(new
        {
            tilejson = "3.0.0",
            tiles = new[] { Site() + "/samples/migrate-a-classic-layer/translated/tiles/{z}/{x}/{y}.mvt" },
            vector_layers = LayerNames.Value.Select(id => new { id }),
        });

        // The style.json the translator wrote, made whole: its source points at the vector tiles
        // above, and what could not be carried over rides along in its metadata. A map can be
        // given this address as its style.
        [HttpGet("style.json")]
        public IActionResult GetStyle()
        {
            var (style, warnings, _) = Translated.Value;
            var document = JsonNode.Parse(style.ToJson()).AsObject();
            document["sources"]["features"] = new JsonObject
            {
                ["type"] = "vector",
                ["url"] = Site() + "/samples/migrate-a-classic-layer/translated/tiles.json",
            };
            document["metadata"] = new JsonObject
            {
                ["warnings"] = new JsonArray(warnings.Select(warning => (JsonNode)warning).ToArray()),
            };
            return Content(document.ToJsonString(), "application/json");
        }

        // The images the translator drew for the classic symbols - the hatch, the star - which
        // the style names by id.
        [HttpGet("images/{id}.png")]
        public IActionResult GetImage(string id)
        {
            if (!Translated.Value.Style.Images.TryGetImage(id, out var image, out _)) return NotFound();
            return File(image.GetImageBytes(GeoImageFormat.Png), "image/png");
        }

        private static bool IsTile(int z, long x, long y) => z >= 0 && z <= 20 && x >= 0 && y >= 0 && x < 1L << z && y < 1L << z;

        private string Site() => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

        // Five classic layers as a v14 map would have them: a value style, a hatch with labels,
        // a dashed line, a casing line with labels from zoom level 17, and stars from level 15.
        // The shapefiles are in Texas state plane feet (EPSG:2276); the map is in Web Mercator.
        private static IEnumerable<FeatureLayer> ClassicLayers()
        {
            ShapeFileFeatureLayer Layer(string file, string name) =>
                new ShapeFileFeatureLayer(SampleData.Path("Shapefile/" + file)) { Name = name, FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };

            var zoning = Layer("Zoning.shp", "zoning");
            zoning.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new ValueStyle("ZONING", new Collection<ValueItem>
            {
                new ValueItem("C-1", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#F2C9B4")))),
                new ValueItem("I", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#CBC3D8")))),
                new ValueItem("AG", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#D7E3BE")))),
                new ValueItem("O-1", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#F4E2A6")))),
                new ValueItem("O-2", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#F4E2A6")))),
            })
            {
                DefaultStyle = new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#E9E4DA"))),
            });
            zoning.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var parks = Layer("Parks.shp", "parks");
            parks.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(AreaStyle.CreateHatchStyle(GeoHatchStyle.DiagonalCross, GeoColor.FromHtml("#5E9E62"), GeoColor.FromArgb(110, 180, 224, 182), GeoColor.FromHtml("#3F7F45")));
            // Not carried over: style.json has no underlined text, so the translated names are plain.
            parks.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new TextStyle("NAME", new GeoFont("Arial", 12, DrawingFontStyles.Bold | DrawingFontStyles.Underline), new GeoSolidBrush(GeoColors.DarkGreen)) { HaloPen = new GeoPen(GeoColors.White, 2) });
            parks.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var trails = Layer("Hike_Bike.shp", "trails");
            trails.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new LineStyle(new GeoPen(GeoColor.FromHtml("#8C5A2B"), 2) { DashStyle = LineDashStyle.Dash }));
            trails.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var streets = Layer("Streets.shp", "streets");
            GeoPen Road(GeoColor color, float width) => new GeoPen(color, width) { StartCap = DrawingLineCap.Round, EndCap = DrawingLineCap.Round };
            streets.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new LineStyle(Road(GeoColors.DimGray, 6), Road(GeoColors.WhiteSmoke, 4)));
            streets.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;
            // Not carried over: style.json has no struck-through text, so the translated names are plain.
            streets.ZoomLevelSet.ZoomLevel17.CustomStyles.Add(new TextStyle("FULL_NAME", new GeoFont("Arial", 11, DrawingFontStyles.Bold | DrawingFontStyles.Strikeout), new GeoSolidBrush(GeoColors.MidnightBlue)) { HaloPen = new GeoPen(GeoColors.White, 2) });
            streets.ZoomLevelSet.ZoomLevel17.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var schools = Layer("Schools.shp", "schools");
            schools.ZoomLevelSet.ZoomLevel15.CustomStyles.Add(new PointStyle(PointSymbolType.Star, 14, new GeoSolidBrush(GeoColor.FromHtml("#F5B301")), new GeoPen(GeoColor.FromHtml("#8A5A00"), 1)));
            // Not carried over: style.json has no underlined text, so the translated names are plain.
            schools.ZoomLevelSet.ZoomLevel15.CustomStyles.Add(new TextStyle("NAME", new GeoFont("Arial", 11, DrawingFontStyles.Bold | DrawingFontStyles.Underline), new GeoSolidBrush(GeoColor.FromHtml("#8A5A00"))) { TextPlacement = TextPlacement.Lower, YOffsetInPixel = 2, HaloPen = new GeoPen(GeoColors.White, 2) });
            schools.ZoomLevelSet.ZoomLevel15.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            yield return zoning;
            yield return parks;
            yield return trails;
            yield return streets;
            yield return schools;
        }
    }
}
