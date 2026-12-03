using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// The map as one picture, drawn on the server at the size and sharpness asked for: the
    /// ThinkGeo basemap, Frisco's zoning, and a legend and a scale bar drawn into the picture
    /// itself. No map control and no browser are needed to draw it, so the same call serves a
    /// report generator or a scheduled job. The zoning on the page's map comes from the same
    /// overlay, cut into tiles.
    /// </summary>
    [ApiController]
    [Route("samples/export-the-map")]
    public class ExportTheMapController : ControllerBase
    {
        // The largest picture drawn, in pixels along either side.
        private const int MaxPixels = 4000;

        // The zoning classes drawn and listed in the legend; any other class is drawn in the
        // colour for the rest.
        private static readonly (string Code, string Name, string Colour)[] Classes =
        {
            ("AG", "Agricultural", "#D7E3BE"),
            ("SF-7", "Single family, 7,000 sq ft", "#F3E1B0"),
            ("SF-8.5", "Single family, 8,500 sq ft", "#EDD48A"),
            ("SF-10", "Single family, 10,000 sq ft", "#E5C566"),
            ("PH", "Patio home", "#E8C49A"),
            ("TH", "Townhome", "#E0B183"),
            ("MF-19", "Multifamily", "#D89393"),
            ("O-1", "Office", "#C6B4DC"),
            ("R", "Retail", "#F2A7A7"),
            ("C-1", "Commercial", "#E38787"),
            ("I", "Industrial", "#B2A3C4"),
        };
        private const string OtherColour = "#E9E4DA";

        // ThinkGeo's vector basemap, drawn on the server from the same style the page's map
        // uses. The layer keeps its compiled style and its tiles between pictures.
        private static readonly Lazy<LayerOverlay> Basemap = new Lazy<LayerOverlay>(() =>
            new LayerOverlay(new[] { new ThinkGeoVectorTileAsyncLayer(GlobalSettings.ThinkGeoApiKey) }));

        // The zoning, coloured by class. The page's map shows it as tiles of this overlay, and
        // the export draws it again over the basemap.
        private static readonly Lazy<LayerOverlay> Zoning = new Lazy<LayerOverlay>(() =>
        {
            var zoning = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Zoning.shp"));
            zoning.FeatureSource.ProjectionConverter = new ProjectionConverter(2276, 3857);
            var outline = new GeoPen(GeoColor.FromHtml("#8C8C8C"), 1);
            var styles = zoning.ZoomLevelSet.ZoomLevel01.CustomStyles;
            styles.Add(new AreaStyle(outline, new GeoSolidBrush(GeoColor.FromArgb(170, GeoColor.FromHtml(OtherColour)))));
            styles.Add(new ValueStyle("ZONING", new Collection<ValueItem>(Classes
                .Select(c => new ValueItem(c.Code, new AreaStyle(outline, new GeoSolidBrush(GeoColor.FromArgb(170, GeoColor.FromHtml(c.Colour))))))
                .ToList())));
            zoning.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;
            return new LayerOverlay(new[] { zoning });
        });

        // The adornments: a legend of the classes in the lower right, a scale bar in the lower
        // left. They are drawn at the picture's own scale, so the bar measures what is in it.
        private static readonly Lazy<AdornmentOverlay> Adornments = new Lazy<AdornmentOverlay>(() =>
        {
            var legend = new LegendAdornmentLayer
            {
                Title = new LegendItem { Width = 200, TextStyle = new TextStyle("Zoning", new GeoFont("Arial", 10, DrawingFontStyles.Bold), GeoBrushes.Black) },
                Location = AdornmentLocation.LowerRight,
                BackgroundMask = new AreaStyle(new GeoPen(GeoColors.DimGray, 1), new GeoSolidBrush(GeoColor.FromArgb(230, GeoColors.White))),
            };
            foreach (var (code, name, colour) in Classes)
            {
                legend.LegendItems.Add(new LegendItem
                {
                    Width = 200,
                    ImageStyle = new AreaStyle(new GeoPen(GeoColors.DimGray, 1), new GeoSolidBrush(GeoColor.FromHtml(colour))),
                    TextStyle = new TextStyle(code + "  " + name, new GeoFont("Arial", 8), GeoBrushes.Black),
                });
            }

            // The scale bar measures on the ground, so it is told the map's projection.
            var scaleBar = new ScaleBarAdornmentLayer { Location = AdornmentLocation.LowerLeft, Projection = new Projection(3857) };

            var overlay = new AdornmentOverlay();
            overlay.Layers.Add(legend);
            overlay.Layers.Add(scaleBar);
            return overlay;
        });

        // One 512-pixel tile of the zoning for the page's map.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (z < 0 || z > 20 || x < 0 || y < 0 || x >= 1 << z || y >= 1 << z) return BadRequest();

            var png = await Zoning.Value.GetTileImageAsync(z, x, y, cancellationToken);
            return File(png, "image/png");
        }

        [HttpGet("tiles.json")]
        public IActionResult GetTileJson()
        {
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { site + "/samples/export-the-map/tiles/{z}/{x}/{y}.png" },
            });
        }

        // The picture. bbox is the view in degrees (west,south,east,north), width and height the
        // view's size in screen pixels, and scale how many picture pixels to draw for each of
        // those: 2 draws a picture twice as wide and high, with every line and label twice the
        // size, so it looks like the screen, only sharper.
        [HttpGet("image.png")]
        public async Task<IActionResult> GetImage(string bbox, int width, int height, float scale, CancellationToken cancellationToken)
        {
            var degrees = ParseBbox(bbox);
            if (degrees == null) return BadRequest("bbox is west,south,east,north in degrees.");
            if (width < 1 || height < 1 || width > MaxPixels || height > MaxPixels) return BadRequest($"width and height are 1 to {MaxPixels} pixels.");
            if (!(scale >= 1 && scale <= 4)) return BadRequest("scale is 1 to 4.");

            // However sharp it was asked for, the picture stays within MaxPixels a side.
            scale = Math.Min(scale, (float)MaxPixels / Math.Max(width, height));
            var pixelWidth = (int)Math.Round(width * scale);
            var pixelHeight = (int)Math.Round(height * scale);

            var meters = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToExternalProjection(degrees);
            var extent = MapUtil.GetDrawingExtent(meters, pixelWidth, pixelHeight);

            using var image = new GeoImage(pixelWidth, pixelHeight);
            var canvas = GeoCanvas.CreateDefaultGeoCanvas();
            // Pen widths, fonts and the basemap's own scale all follow the canvas's scale factor.
            canvas.ScaleFactor = scale;
            canvas.BeginDrawing(image, extent, GeographyUnit.Meter);
            await Basemap.Value.DrawAsync(canvas, cancellationToken);
            await Zoning.Value.DrawAsync(canvas, cancellationToken);
            await Adornments.Value.DrawAsync(canvas, cancellationToken);
            canvas.EndDrawing();

            return File(image.GetImageBytes(GeoImageFormat.Png), "image/png");
        }

        // west,south,east,north in degrees, inside the Web Mercator world; null if it is not.
        private static RectangleShape ParseBbox(string bbox)
        {
            var parts = (bbox ?? "").Split(',');
            var v = new double[4];
            if (parts.Length != 4) return null;
            for (var i = 0; i < 4; i++)
            {
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
            }
            if (v[0] < -180 || v[2] > 180 || v[1] < -85.05 || v[3] > 85.05 || v[0] >= v[2] || v[1] >= v[3]) return null;
            return new RectangleShape(v[0], v[3], v[2], v[1]);
        }
    }
}
