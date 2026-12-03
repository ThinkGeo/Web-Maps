using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// The smallest map a Web API serves: one shapefile, cut into vector tiles on the server as
    /// the browser asks for them. Everything the server needs is in this file - the overlay, the
    /// tile route, and the TileJSON that tells the browser where the tiles are.
    /// </summary>
    public class GettingStarted : ISampleGroup
    {
        // Made once and kept for the life of the site: the overlay keeps the shapefile open and
        // its tile cutter warm, which is what makes the second tile fast.
        private static readonly Lazy<VectorTileOverlay> Parks = new Lazy<VectorTileOverlay>(() =>
        {
            // Frisco's parks, stored in Texas state plane feet (EPSG:2276); vector tiles are in
            // Web Mercator meters (EPSG:3857), so the source converts as it reads.
            var parks = new ShapeFileFeatureSource(SampleData.Path("Shapefile/Parks.shp"))
            {
                ProjectionConverter = new ProjectionConverter(2276, 3857),
            };

            // The name the shapefile goes by inside each tile: a style layer refers to it as its
            // "source-layer".
            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("parks", parks);
            return new VectorTileOverlay(tileSource);
        });

        public void Register(OverlayCatalog catalog)
        {
        }

        public void MapEndpoints(IEndpointRouteBuilder app)
        {
            // One vector tile. The overlay hands it out gzipped, so the response says so and the
            // browser unpacks it. A tile with no parks in it is null, answered with 204: the map
            // takes that as an empty tile, not an error.
            app.MapGet("/samples/getting-started/tiles/{z:int}/{x:int}/{y:int}.mvt",
                async (int z, int x, int y, HttpResponse response, CancellationToken cancellationToken) =>
                {
                    var tile = await Parks.Value.GetTileAsync(z, x, y, cancellationToken);
                    if (tile == null) return Results.NoContent();

                    response.Headers.ContentEncoding = "gzip";
                    return Results.Bytes(tile, "application/vnd.mapbox-vector-tile");
                });

            // TileJSON (https://github.com/mapbox/tilejson-spec): where the tiles are and what
            // they cover. MapLibre, OpenLayers and Leaflet all read it, so a page needs only this
            // one address.
            app.MapGet("/samples/getting-started/tiles.json", (HttpRequest request) =>
            {
                var parks = new ShapeFileFeatureSource(SampleData.Path("Shapefile/Parks.shp"))
                {
                    ProjectionConverter = new ProjectionConverter(2276, 3857),
                };
                parks.Open();
                var extent = parks.GetBoundingBox();
                parks.Close();

                // TileJSON bounds are in degrees: west, south, east, north.
                var degrees = ProjectionConverter.DecimalDegreesToSphericalMercator.ConvertToInternalProjection(extent);
                var site = $"{request.Scheme}://{request.Host}{request.PathBase}";
                return Results.Json(new
                {
                    tilejson = "3.0.0",
                    tiles = new[] { site + "/samples/getting-started/tiles/{z}/{x}/{y}.mvt" },
                    bounds = new[] { degrees.LowerLeftPoint.X, degrees.LowerLeftPoint.Y, degrees.UpperRightPoint.X, degrees.UpperRightPoint.Y },
                    vector_layers = new[] { new { id = "parks" } },
                });
            });
        }
    }
}
