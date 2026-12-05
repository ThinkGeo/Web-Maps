using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// A zoning plan sheet laid out on the server, exported as a picture or written to PDF.
    /// Printer layout layers place the map, the title, the legend, the scale bar, the north
    /// arrow, a table and notes in inches on the paper, so they keep their size and their place
    /// on any sheet. The same layout is drawn into a PNG at the resolution asked for, and into a
    /// PDF page of the paper's own size, where the basemap, the zoning, the table and the text
    /// stay paths and text. No map control and no browser are needed, so the same calls serve a
    /// report generator or a scheduled job. Everything a sheet needs comes in with the request,
    /// so the server keeps nothing between requests.
    /// </summary>
    [ApiController]
    [Route("samples/export-and-print")]
    public class ExportAndPrintController : ControllerBase
    {
        private const int MaxTitleLength = 80;

        // The resolutions a picture is drawn at, and the largest side it may have: an ANSI E
        // sheet at 300 dpi would be over 130 million pixels.
        private static readonly int[] Resolutions = { 72, 150, 300 };
        private const int MaxPictureSide = 8000;

        // The paper sizes offered, by the names the page sends.
        private static readonly Dictionary<string, PrinterPageSize> Papers = new Dictionary<string, PrinterPageSize>
        {
            ["AnsiA"] = PrinterPageSize.AnsiA,
            ["AnsiB"] = PrinterPageSize.AnsiB,
            ["AnsiC"] = PrinterPageSize.AnsiC,
            ["AnsiD"] = PrinterPageSize.AnsiD,
            ["AnsiE"] = PrinterPageSize.AnsiE,
        };

        private static readonly Dictionary<string, PrinterOrientation> Orientations = new Dictionary<string, PrinterOrientation>
        {
            ["Landscape"] = PrinterOrientation.Landscape,
            ["Portrait"] = PrinterOrientation.Portrait,
        };

        // The zoning classes the sheet colours and lists; any other class is drawn in the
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

        // The zoning as vector tiles, for the page's map to show what the sheet will.
        private static readonly Lazy<VectorTileOverlay> ZoningTiles = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("zoning", new ShapeFileFeatureSource(SampleData.Path("Shapefile/Zoning.shp")) { ProjectionConverter = new ProjectionConverter(2276, 3857) });
            return new VectorTileOverlay(tileSource);
        });

        // What each class covers, read once from the shapefile in its own state plane feet so
        // the acres are the county's own.
        private static readonly Lazy<DataTable> Parcels = new Lazy<DataTable>(() =>
        {
            var table = new DataTable();
            foreach (var column in new[] { "Zoning", "Description", "Parcels", "Acres" }) table.Columns.Add(column);
            var source = new ShapeFileFeatureSource(SampleData.Path("Shapefile/Zoning.shp"));
            source.Open();
            var features = source.GetAllFeatures(new[] { "ZONING" });
            source.Close();
            foreach (var (code, name, _) in Classes)
            {
                var mine = features.Where(feature => feature.ColumnValues["ZONING"].Trim() == code).ToList();
                if (mine.Count == 0) continue;
                var acres = mine.Sum(feature => ((AreaBaseShape)feature.GetShape()).GetArea(GeographyUnit.Feet, AreaUnit.Acres));
                table.Rows.Add(code, name, mine.Count.ToString(CultureInfo.InvariantCulture), acres.ToString("N0", CultureInfo.InvariantCulture));
            }
            return table;
        });

        // One vector tile of the zoning, gzipped as the overlay hands it out.
        [HttpGet("zoning/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetZoningTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (z < 0 || z > 22 || x < 0 || y < 0 || x >= 1L << z || y >= 1L << z) return BadRequest();

            var tile = await ZoningTiles.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // The colours the sheet gives each zoning class, for the page's map to give the same.
        [HttpGet("zoning/classes")]
        public IActionResult GetClasses() => Ok(new
        {
            classes = Classes.Select(c => new { code = c.Code, colour = c.Colour }),
            other = OtherColour,
        });

        // The sheet as a picture: at 72 dpi, one pixel per point, for the page to preview; at
        // 150 or 300 dpi for a picture to keep. The layout is the same; the canvas draws it
        // sharper by its ScaleFactor.
        [HttpGet("sheet.png")]
        public async Task<IActionResult> GetPicture(string bbox, string paper, string orientation, string title, CancellationToken cancellationToken, int dpi = 72)
        {
            var error = TryRead(bbox, paper, orientation, title, out var sheet);
            if (error != null) return BadRequest(error);
            if (!Resolutions.Contains(dpi)) return BadRequest("dpi is one of " + string.Join(", ", Resolutions) + ".");

            using var compass = new GeoImage(SampleData.Path("Images/Compass.png"));
            var layout = Layout(sheet, compass);
            layout.IncludePageBackground = true;
            var page = layout.Pages[0].Page.GetPosition(PrintingUnit.Point);

            var scale = dpi / 72f;
            var width = (int)Math.Round(page.Width * scale);
            var height = (int)Math.Round(page.Height * scale);
            if (Math.Max(width, height) > MaxPictureSide) return BadRequest($"At {dpi} dpi this sheet is over {MaxPictureSide} pixels a side; pick a smaller paper or dpi.");

            using var image = new GeoImage(width, height);
            var canvas = GeoCanvas.CreateDefaultGeoCanvas();
            canvas.ScaleFactor = scale;
            canvas.BeginDrawing(image, page, GeographyUnit.Meter);
            canvas.CancellationToken = cancellationToken;
            await layout.DrawAsync(canvas);
            canvas.EndDrawing();
            return File(image.GetImageBytes(GeoImageFormat.Png), "image/png");
        }

        // The same sheet written to a PDF page of the paper's size.
        [HttpGet("sheet.pdf")]
        public async Task<IActionResult> GetPdf(string bbox, string paper, string orientation, string title, CancellationToken cancellationToken)
        {
            var error = TryRead(bbox, paper, orientation, title, out var sheet);
            if (error != null) return BadRequest(error);

            using var compass = new GeoImage(SampleData.Path("Images/Compass.png"));
            using var stream = new MemoryStream();
            await Layout(sheet, compass).ExportPdfAsync(stream, cancellationToken);
            return File(stream.ToArray(), "application/pdf", "Frisco Zoning Plan.pdf");
        }

        private sealed record Sheet(RectangleShape Extent, PrinterPageSize Paper, PrinterOrientation Orientation, string Title);

        // The request read into a sheet, or the reason it cannot be: every value is checked
        // against what is offered before anything is drawn.
        private static string TryRead(string bbox, string paper, string orientation, string title, out Sheet sheet)
        {
            sheet = null;
            var degrees = ParseBbox(bbox);
            if (degrees == null) return "bbox is west,south,east,north in degrees.";
            if (!Papers.TryGetValue(paper ?? "", out var paperSize)) return "paper is one of " + string.Join(", ", Papers.Keys) + ".";
            if (!Orientations.TryGetValue(orientation ?? "", out var turned)) return "orientation is Landscape or Portrait.";
            title = string.IsNullOrWhiteSpace(title) ? "City of Frisco, Texas - Zoning Plan" : title.Trim();
            if (title.Length > MaxTitleLength) return $"title is at most {MaxTitleLength} characters.";

            var extent = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToExternalProjection(degrees);
            sheet = new Sheet(extent, paperSize, turned, title);
            return null;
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

        // The sheet: the title across the top, the map filling what is left of the paper, the
        // legend down the right, the scale bar and north arrow under the map, the table and the
        // notes along the bottom. Every position is in inches on the paper, so the same layout
        // holds on any sheet size.
        private static PrinterLayoutDocument Layout(Sheet sheet, GeoImage compass)
        {
            var paperLayer = new PagePrinterLayoutAsyncLayer(sheet.Paper, sheet.Orientation);
            var page = new PrinterLayoutPage(paperLayer);
            var paper = paperLayer.GetPosition(PrintingUnit.Inch);

            const double margin = 0.45, gap = 0.16, titleHeight = 0.5, legendWidth = 2.1, bottomHeight = 1.5, barHeight = 0.42;
            var left = paper.MinX + margin;
            var right = paper.MaxX - margin;
            var top = paper.MaxY - margin;
            var bottom = paper.MinY + margin;

            var title = new LabelPrinterLayoutAsyncLayer(sheet.Title, new GeoFont("Arial", 15, DrawingFontStyles.Bold), new GeoSolidBrush(GeoColors.Black));
            title.SetPosition(right - left, titleHeight, (left + right) / 2, top - titleHeight / 2, PrintingUnit.Inch);
            page.Layers.Add(title);

            var mapTop = top - titleHeight - gap;
            var mapRight = right - legendWidth - gap;
            var mapBottom = bottom + bottomHeight + gap + barHeight + gap;

            // The map: ThinkGeo's vector basemap with the zoning over it, at the extent asked
            // for, fitted to its frame. The map layer opens and closes its layers for each draw,
            // so each sheet has layers of its own.
            var zoning = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Zoning.shp"));
            zoning.FeatureSource.ProjectionConverter = new ProjectionConverter(2276, 3857);
            var outline = new GeoPen(GeoColor.FromHtml("#8C8C8C"), 0.5f);
            var styles = zoning.ZoomLevelSet.ZoomLevel01.CustomStyles;
            // Each parcel drawn once: in its class's colour, or the "other" colour.
            styles.Add(new ValueStyle("ZONING", new Collection<ValueItem>(Classes
                .Select(c => new ValueItem(c.Code, new AreaStyle(outline, new GeoSolidBrush(GeoColor.FromArgb(150, GeoColor.FromHtml(c.Colour))))))
                .ToList()))
            {
                DefaultStyle = new AreaStyle(outline, new GeoSolidBrush(GeoColor.FromArgb(150, GeoColor.FromHtml(OtherColour)))),
            });
            zoning.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var layers = new LayerBase[] { Basemap(), zoning };
            var map = new MapPrinterLayoutAsyncLayer(layers, sheet.Extent, GeographyUnit.Meter)
            {
                BackgroundMask = new AreaStyle(new GeoPen(GeoColors.DimGray, 1), new GeoSolidBrush(GeoColors.White)),
            };
            map.SetPosition(mapRight - left, mapTop - mapBottom, (left + mapRight) / 2, (mapTop + mapBottom) / 2, PrintingUnit.Inch);
            page.Layers.Add(map);

            var legend = new LegendPrinterLayoutAsyncLayer
            {
                Title = new LegendItem { TextStyle = new TextStyle("Zoning", new GeoFont("Arial", 10, DrawingFontStyles.Bold), GeoBrushes.Black) },
                BackgroundMask = new AreaStyle(new GeoPen(GeoColors.DimGray, 1), new GeoSolidBrush(GeoColors.White)),
            };
            foreach (var (code, name, colour) in Classes)
            {
                legend.LegendItems.Add(new LegendItem
                {
                    ImageStyle = new AreaStyle(new GeoPen(GeoColors.DimGray, 1), new GeoSolidBrush(GeoColor.FromHtml(colour))),
                    TextStyle = new TextStyle(code + "  " + name, new GeoFont("Arial", 7), GeoBrushes.Black),
                });
            }
            legend.SetPosition(legendWidth, mapTop - mapBottom, right - legendWidth / 2, (mapTop + mapBottom) / 2, PrintingUnit.Inch);
            page.Layers.Add(legend);

            // The scale bar reads its scale from the map layer it is given.
            var scaleBar = new ScaleBarPrinterLayoutAsyncLayer(map) { Projection = new Projection(3857) };
            scaleBar.SetPosition(1.6, barHeight, left + 0.8, mapBottom - gap - barHeight / 2, PrintingUnit.Inch);
            page.Layers.Add(scaleBar);

            var northArrow = new ImagePrinterLayoutAsyncLayer(compass);
            northArrow.SetPosition(barHeight, barHeight, mapRight - barHeight / 2, mapBottom - gap - barHeight / 2, PrintingUnit.Inch);
            page.Layers.Add(northArrow);

            var tableWidth = (right - left) * 0.62;
            var table = new DataGridPrinterLayoutAsyncLayer(Parcels.Value, new GeoFont("Arial", 7)) { TextHorizontalAlignment = PrinterTextHorizontalAlignment.Left };
            table.SetPosition(tableWidth, bottomHeight, left + tableWidth / 2, bottom + bottomHeight / 2, PrintingUnit.Inch);
            page.Layers.Add(table);

            var notesWidth = (right - left) * 0.36;
            var notes = new LabelPrinterLayoutAsyncLayer(Notes(), new GeoFont("Arial", 7), new GeoSolidBrush(GeoColors.Black))
            {
                PrinterWrapMode = PrinterWrapMode.WrapText,
                BackgroundMask = new AreaStyle(new GeoPen(GeoColors.DimGray, 1), new GeoSolidBrush(GeoColors.White)),
            };
            notes.SetPosition(notesWidth, bottomHeight, right - notesWidth / 2, bottom + bottomHeight / 2, PrintingUnit.Inch);
            page.Layers.Add(notes);

            var layout = new PrinterLayoutDocument();
            layout.Pages.Add(page);
            return layout;
        }

        // ThinkGeo's vector basemap, drawn feature by feature by MvtTilesAsyncLayer so that it
        // is paths and glyphs on the PDF, not a picture.
        private static MvtTilesAsyncLayer Basemap()
        {
            var basemap = new MvtTilesAsyncLayer(ThinkGeoVectorStyles.Light) { TimeoutInSeconds = 60 };
            // The published tile address ends in apiKey={key}, and this layer has no property for the key.
            basemap.SendingHttpRequest += (_, e) => e.HttpRequestMessage.RequestUri = new Uri(e.HttpRequestMessage.RequestUri.OriginalString
                .Replace("{key}", GlobalSettings.ThinkGeoApiKey).Replace("%7Bkey%7D", GlobalSettings.ThinkGeoApiKey));
            return basemap;
        }

        private static string Notes() =>
            "NOTES\n1. Zoning as adopted; see the zoning ordinance for the controlling text.\n" +
            "2. Parcel boundaries are for reference and are not a survey.\n" +
            "3. Areas are in acres, computed in Texas State Plane North Central (EPSG:2276).\n" +
            "4. Sheet drawn " + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".";
    }
}
