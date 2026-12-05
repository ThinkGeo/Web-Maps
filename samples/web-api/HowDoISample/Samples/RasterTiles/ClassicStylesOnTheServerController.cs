using System.Collections.ObjectModel;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Classic ThinkGeo styles - area, line and point styles, a value style, class breaks,
    /// hatches and labels - drawn by the server into PNG tiles. The browser only lays the
    /// pictures down, so what it shows is what a raster client, or a printed map, gets.
    /// Each choice is a LayerOverlay of its own with its own tile address.
    /// </summary>
    [ApiController]
    [Route("samples/classic-styles-on-the-server")]
    public class ClassicStylesOnTheServerController : ControllerBase
    {
        // The census classes, people per square mile: the style and the legend read the same list.
        private static readonly (double From, string Color)[] DensityClasses =
        {
            (0, "#FFFFCC"), (25, "#FED976"), (60, "#FD8D3C"), (120, "#E31A1C"), (250, "#800026"),
        };

        // Each overlay is made the first time its tiles are asked for, and kept: it holds its
        // shapefiles open between requests. Where the map opens for it is [lng, lat, zoom]: a whole
        // zoom, where a raster tile is shown at the size it was drawn.
        private static readonly Dictionary<string, (Lazy<LayerOverlay> Overlay, double[] Center)> Choices = new Dictionary<string, (Lazy<LayerOverlay>, double[])>
        {
            ["points-lines-polygons"] = (new Lazy<LayerOverlay>(PointsLinesAndPolygons), new[] { -96.805, 33.135, 13.0 }),
            ["value-style"] = (new Lazy<LayerOverlay>(ZoningByCode), new[] { -96.80, 33.14, 13.0 }),
            ["class-breaks"] = (new Lazy<LayerOverlay>(StatesByDensity), new[] { -96.0, 38.5, 3.0 }),
            ["hatch-patterns"] = (new Lazy<LayerOverlay>(ParksByType), new[] { -96.805, 33.135, 14.0 }),
            ["labels"] = (new Lazy<LayerOverlay>(StreetsAndSchools), new[] { -96.822, 33.134, 14.0 }),
        };

        // One tile of the choice, drawn by its classic layers into a 512-pixel PNG.
        [HttpGet("{choice}/tiles/{z:int}/{x:long}/{y:long}.png")]
        public async Task<IActionResult> GetTile(string choice, int z, long x, long y, CancellationToken cancellationToken)
        {
            if (!Choices.TryGetValue(choice, out var picked)) return BadRequest("Unknown choice.");
            if (z < 0 || z > 20 || x < 0 || y < 0 || x >= 1L << z || y >= 1L << z) return BadRequest("No such tile.");

            var png = await picked.Overlay.Value.GetTileImageAsync(z, x, y, cancellationToken);
            return File(png, "image/png");
        }

        // TileJSON for the choice: its tile address, the tiles' size, and where to look first.
        [HttpGet("{choice}/tiles.json")]
        public IActionResult GetTileJson(string choice)
        {
            if (!Choices.TryGetValue(choice, out var picked)) return BadRequest("Unknown choice.");

            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { $"{site}/samples/classic-styles-on-the-server/{choice}/tiles/{{z}}/{{x}}/{{y}}.png" },
                tileSize = picked.Overlay.Value.TileWidth,
                center = picked.Center,
            });
        }

        // The census classes as the legend shows them, from the list the style was built from.
        [HttpGet("class-breaks/legend")]
        public IActionResult GetLegend() => Ok(DensityClasses.Select((item, i) => new
        {
            label = i == DensityClasses.Length - 1 ? $"{item.From:N0} and over" : $"{item.From:N0} to {DensityClasses[i + 1].From:N0}",
            color = item.Color,
        }));

        // Area, line and point styles: parks filled, trails dashed, schools as stars and
        // hotels as circles.
        private static LayerOverlay PointsLinesAndPolygons()
        {
            var parks = Frisco("Parks.shp");
            parks.ZoomLevelSet.ZoomLevel01.DefaultAreaStyle = new AreaStyle(new GeoPen(GeoColor.FromHtml("#2E7D32"), 1), new GeoSolidBrush(GeoColor.FromArgb(120, 76, 175, 80)));
            parks.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var trails = Frisco("Hike_Bike.shp");
            trails.ZoomLevelSet.ZoomLevel01.DefaultLineStyle = new LineStyle(new GeoPen(GeoColor.FromHtml("#8C5A2B"), 2) { DashStyle = LineDashStyle.Dash });
            trails.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var schools = Frisco("Schools.shp");
            schools.ZoomLevelSet.ZoomLevel01.DefaultPointStyle = new PointStyle(PointSymbolType.Star, 14, new GeoSolidBrush(GeoColor.FromHtml("#F5B301")), new GeoPen(GeoColor.FromHtml("#8A5A00"), 1));
            schools.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var hotels = Frisco("Hotels.shp");
            hotels.ZoomLevelSet.ZoomLevel01.DefaultPointStyle = PointStyle.CreateSimpleCircleStyle(GeoColor.FromHtml("#6A1B9A"), 10, GeoColors.White, 2);
            hotels.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            return new LayerOverlay(new LayerBase[] { parks, trails, schools, hotels });
        }

        // A value style: each zoning code its own colour, anything not listed in grey.
        private static LayerOverlay ZoningByCode()
        {
            AreaStyle Fill(string color) => new AreaStyle(new GeoPen(GeoColors.White, 0.5f), new GeoSolidBrush(GeoColor.FromHtml(color)));
            var zoning = Frisco("Zoning.shp");
            zoning.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new ValueStyle("ZONING", new Collection<ValueItem>
            {
                new ValueItem("SF-7", Fill("#F6E58D")),
                new ValueItem("SF-8.5", Fill("#F9CA24")),
                new ValueItem("SF-10", Fill("#F0932B")),
                new ValueItem("C-1", Fill("#EB4D4B")),
                new ValueItem("C-2", Fill("#B33939")),
                new ValueItem("I", Fill("#8E44AD")),
                new ValueItem("AG", Fill("#6AB04C")),
                new ValueItem("O-1", Fill("#4834D4")),
                new ValueItem("O-2", Fill("#686DE0")),
            })
            {
                DefaultStyle = Fill("#C8C8C8"),
            });
            zoning.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;
            return new LayerOverlay(new LayerBase[] { zoning });
        }

        // Class breaks: the 2010 census, each state coloured by its population density. The
        // shapefile is already in Web Mercator, so it needs no converter.
        private static LayerOverlay StatesByDensity()
        {
            var states = new ShapeFileFeatureLayer(SampleData.Path("usStatesCensus2010.shp"));
            var style = new ClassBreakStyle("PopDensity", BreakValueInclusion.IncludeValue);
            foreach (var (from, color) in DensityClasses)
            {
                style.ClassBreaks.Add(new ClassBreak(from, new AreaStyle(new GeoPen(GeoColors.White, 1), new GeoSolidBrush(GeoColor.FromHtml(color)))));
            }
            states.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(style);
            states.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;
            return new LayerOverlay(new LayerBase[] { states });
        }

        // Hatch patterns: the parks by their type, each type a pattern of its own.
        private static LayerOverlay ParksByType()
        {
            var green = GeoColor.FromHtml("#2E7D32");
            var under = GeoColor.FromArgb(90, 200, 230, 201);
            AreaStyle Hatch(GeoHatchStyle hatch) => AreaStyle.CreateHatchStyle(hatch, green, under, green);
            var parks = Frisco("Parks.shp");
            parks.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new ValueStyle("P_TYPE", new Collection<ValueItem>
            {
                new ValueItem("NP", Hatch(GeoHatchStyle.DiagonalCross)),
                new ValueItem("GB", Hatch(GeoHatchStyle.Horizontal)),
                new ValueItem("SP", Hatch(GeoHatchStyle.LargeGrid)),
                new ValueItem("NA", Hatch(GeoHatchStyle.Weave)),
                new ValueItem("CP", Hatch(GeoHatchStyle.Sphere)),
            })
            {
                DefaultStyle = Hatch(GeoHatchStyle.DottedGrid),
            });
            parks.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;
            return new LayerOverlay(new LayerBase[] { parks });
        }

        // Labels: street names follow their lines, every label has a white halo, and the high
        // schools are labelled before the other schools, so where two names would collide the
        // high school's wins. Labels within one layer never overlap; the first style to place
        // one keeps its place.
        private static LayerOverlay StreetsAndSchools()
        {
            var halo = new GeoPen(GeoColors.White, 3);

            var streets = Frisco("Streets.shp");
            streets.ZoomLevelSet.ZoomLevel01.DefaultLineStyle = new LineStyle(new GeoPen(GeoColor.FromHtml("#9E9E9E"), 2));
            streets.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level14;
            // A zoom level with custom styles draws only those, so the line is one of them.
            streets.ZoomLevelSet.ZoomLevel15.CustomStyles.Add(new LineStyle(new GeoPen(GeoColor.FromHtml("#BDBDBD"), 3)));
            streets.ZoomLevelSet.ZoomLevel15.CustomStyles.Add(new TextStyle("FULL_NAME", new GeoFont("Arial", 9, DrawingFontStyles.Bold), new GeoSolidBrush(GeoColor.FromHtml("#37474F")))
            {
                HaloPen = halo,
                DuplicateRule = LabelDuplicateRule.NoDuplicateLabels,
                // The streets are stored a block at a time; a name may run past its block.
                TextLineSegmentRatio = 3,
            });
            streets.ZoomLevelSet.ZoomLevel15.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var schools = Frisco("Schools.shp");
            var highSchoolsFirst = new FilterStyle();
            highSchoolsFirst.Conditions.Add(new SimpleFilterCondition("NAME", SimpleFilterConditionType.Contains, "High"));
            highSchoolsFirst.Styles.Add(new TextStyle("NAME", new GeoFont("Arial", 12, DrawingFontStyles.Bold), new GeoSolidBrush(GeoColor.FromHtml("#B71C1C"))) { HaloPen = halo, YOffsetInPixel = 12 });
            schools.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new PointStyle(PointSymbolType.Star, 14, new GeoSolidBrush(GeoColor.FromHtml("#F5B301")), new GeoPen(GeoColor.FromHtml("#8A5A00"), 1)));
            schools.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(highSchoolsFirst);
            schools.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new TextStyle("NAME", new GeoFont("Arial", 9), new GeoSolidBrush(GeoColor.FromHtml("#5D4037"))) { HaloPen = halo, YOffsetInPixel = 12 });
            schools.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            return new LayerOverlay(new LayerBase[] { streets, schools });
        }

        // The Frisco shapefiles are in Texas state plane feet (EPSG:2276); the tiles are in Web
        // Mercator meters (EPSG:3857), so each layer converts as it reads.
        private static ShapeFileFeatureLayer Frisco(string file) =>
            new ShapeFileFeatureLayer(SampleData.Path("Shapefile/" + file))
            {
                FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) },
            };
    }
}
