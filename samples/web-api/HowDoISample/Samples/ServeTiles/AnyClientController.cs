using System.Collections.ObjectModel;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// What the server hands out is plain web map data - PNG tiles, Mapbox vector tiles and
    /// GeoJSON at ordinary addresses - so any map library can show it. The page shows the same
    /// routes under MapLibre, Leaflet and OpenLayers.
    /// </summary>
    [ApiController]
    [Route("samples/any-client")]
    public class AnyClientController : ControllerBase
    {
        private const int MaxZoom = 19;

        // Zoning and streets, drawn on the server into 512-pixel PNG tiles.
        private static readonly Lazy<LayerOverlay> Streets = new Lazy<LayerOverlay>(() =>
        {
            var zoning = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Zoning.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            zoning.ZoomLevelSet.ZoomLevel01.CustomStyles.Add(new ValueStyle("ZONING", new Collection<ValueItem>
            {
                new ValueItem("C-1", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#F2C9B4")))),
                new ValueItem("I", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#CBC3D8")))),
                new ValueItem("AG", new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#D7E3BE")))),
            })
            {
                DefaultStyle = new AreaStyle(new GeoSolidBrush(GeoColor.FromHtml("#E9E4DA"))),
            });
            zoning.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var streets = new ShapeFileFeatureLayer(SampleData.Path("Shapefile/Streets.shp")) { FeatureSource = { ProjectionConverter = new ProjectionConverter(2276, 3857) } };
            streets.ZoomLevelSet.ZoomLevel01.DefaultLineStyle = new LineStyle(new GeoPen(GeoColors.DimGray, 4), new GeoPen(GeoColors.White, 2));
            streets.ZoomLevelSet.ZoomLevel01.ApplyUntilZoomLevel = ApplyUntilZoomLevel.Level20;

            var overlay = new LayerOverlay();
            overlay.Layers.Add(zoning);
            overlay.Layers.Add(streets);
            return overlay;
        });

        // The parks, cut into vector tiles for the libraries that draw them.
        private static readonly Lazy<VectorTileOverlay> Parks = new Lazy<VectorTileOverlay>(() =>
        {
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("parks", ParksSource());
            return new VectorTileOverlay(tileSource);
        });

        [HttpGet("streets/{z:int}/{x:int}/{y:int}.png")]
        public async Task<IActionResult> GetStreetsTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!IsTile(z, x, y)) return BadRequest();

            return File(await Streets.Value.GetTileImageAsync(z, x, y, cancellationToken), "image/png");
        }

        [HttpGet("parks/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetParksTile(int z, int x, int y, CancellationToken cancellationToken)
        {
            if (!IsTile(z, x, y)) return BadRequest();

            var tile = await Parks.Value.GetTileAsync(z, x, y, cancellationToken);
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // The parks whole, as GeoJSON in degrees: for a library with no vector tile reader of its
        // own, such as Leaflet. Fine for a few hundred features; a big layer is better as tiles.
        [HttpGet("parks.geojson")]
        public IActionResult GetParks()
        {
            var parks = ParksSource();
            parks.Open();
            var features = parks.GetAllFeatures(new[] { "NAME" });
            parks.Close();
            return Content(GeoJson.Collection(features), "application/geo+json");
        }

        // A tile address on the grid at a zoom this sample serves; anything else is a bad request.
        private static bool IsTile(int z, int x, int y) =>
            z >= 0 && z <= MaxZoom && x >= 0 && y >= 0 && x < (1L << z) && y < (1L << z);

        private static ShapeFileFeatureSource ParksSource() =>
            new ShapeFileFeatureSource(SampleData.Path("Shapefile/Parks.shp"))
            {
                ProjectionConverter = new ProjectionConverter(2276, 3857),
            };
    }
}
