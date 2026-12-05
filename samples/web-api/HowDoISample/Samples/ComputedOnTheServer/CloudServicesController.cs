using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// ThinkGeo Cloud's geocoding, routing, service areas and elevation, called from your own
    /// server. The browser asks this controller; the controller asks the cloud with its client
    /// id and secret, which never leave the server. Each cloud client is made once and kept, so
    /// they sign in once and reuse the token, and an answer is kept for a while, so the same
    /// question asked again does not go to the cloud. Everything is in longitude and latitude
    /// (EPSG:4326), which is what the browser's map works in, so nothing is converted here.
    /// </summary>
    [ApiController]
    [Route("samples/cloud-services")]
    public class CloudServicesController : ControllerBase
    {
        private const int MaxResults = 20;
        private const int MaxStops = 10;
        private const int MaxLineVertices = 50;
        private const double MaxLineKilometers = 5;
        private const int MaxElevationSamples = 200;
        private static readonly int[] ServiceAreaMinutes = { 15, 30, 45, 60 };

        // One client per service for the life of the site: a client signs in on its first call
        // and refreshes its own token, so every request shares one sign-in.
        private static readonly GeocodingCloudClient Geocoding = new GeocodingCloudClient(GlobalSettings.ThinkGeoCloudClientId, GlobalSettings.ThinkGeoCloudClientSecret);
        private static readonly RoutingCloudClient Routing = new RoutingCloudClient(GlobalSettings.ThinkGeoCloudClientId, GlobalSettings.ThinkGeoCloudClientSecret);
        private static readonly ElevationCloudClient Elevation = new ElevationCloudClient(GlobalSettings.ThinkGeoCloudClientId, GlobalSettings.ThinkGeoCloudClientSecret);

        // Answers already given, kept for ten minutes, at most 500 of them.
        private static readonly MemoryCache Answers = new MemoryCache(new MemoryCacheOptions { SizeLimit = 500 });

        // An address or a place name; every match comes back as a point and, for a place with
        // an area, its bounding box.
        [HttpGet("geocode")]
        public async Task<IActionResult> GetGeocode(string text, int max = 10)
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length > 200) return BadRequest("text is 1 to 200 characters.");
            max = Math.Clamp(max, 1, MaxResults);

            return await AnswerAsync($"geocode|{text.ToLowerInvariant()}|{max}", async () =>
            {
                var result = await Geocoding.SearchAsync(text, new CloudGeocodingOptions { MaxResults = max, ResultProjectionInSrid = 4326 });
                if (result.Exception != null) return null;
                return new
                {
                    locations = result.Locations.Select(location => new
                    {
                        name = location.LocationName,
                        type = location.LocationType,
                        point = new[] { location.LocationPoint.X, location.LocationPoint.Y },
                        // A street or an address has a box too small to zoom to; a town has one worth fitting.
                        bounds = location.BoundingBox == null || location.BoundingBox.Width < 0.001 ? null : Bounds(location.BoundingBox),
                    }).ToList(),
                };
            });
        }

        // A route through the stops in the order given, with its turn-by-turn instructions.
        // stops is lng,lat;lng,lat;...
        [HttpGet("route")]
        public async Task<IActionResult> GetRoute(string stops)
        {
            var waypoints = ParsePoints(stops, 2, MaxStops);
            if (waypoints == null) return BadRequest($"stops is 2 to {MaxStops} points as lng,lat;lng,lat.");

            return await AnswerAsync("route|" + Key(waypoints), async () =>
            {
                var result = await Routing.GetRouteAsync(waypoints, 4326, new CloudRoutingGetRouteOptions { TurnByTurn = true });
                if (result.Exception != null) return null;
                var routes = result.RouteResult.Routes;
                return new
                {
                    route = Collection(routes.Select(route => (BaseShape)route.Shape), null),
                    segments = routes.SelectMany(route => route.Segments).Select(segment => new { instruction = segment.Instruction, meters = segment.Distance, seconds = segment.Duration.TotalSeconds }).ToList(),
                    meters = routes.Sum(route => route.Distance),
                    seconds = routes.Sum(route => route.Duration.TotalSeconds),
                    bounds = Bounds(MapUtil.GetBoundingBoxOfItems(routes.Select(route => route.Shape))),
                };
            });
        }

        // How far 15, 30, 45 and 60 minutes of driving reach from a point: one area each.
        [HttpGet("service-area")]
        public async Task<IActionResult> GetServiceArea(double lng, double lat)
        {
            if (!IsLngLat(lng, lat)) return BadRequest("lng and lat are a place in degrees.");
            var start = new PointShape(Math.Round(lng, 5), Math.Round(lat, 5));

            return await AnswerAsync("service-area|" + Key(new[] { start }), async () =>
            {
                var limits = ServiceAreaMinutes.Select(minutes => TimeSpan.FromMinutes(minutes));
                var result = await Routing.GetServiceAreaAsync(start, 4326, limits);
                if (result.Exception != null) return null;
                var areas = result.ServiceAreaResult.ServiceAreas;
                return new
                {
                    areas = Collection(areas, i => new { minutes = ServiceAreaMinutes[Math.Min(i, ServiceAreaMinutes.Length - 1)] }),
                    bounds = Bounds(MapUtil.GetBoundingBoxOfItems(areas)),
                };
            });
        }

        // Heights along a line, sampled every interval meters. line is lng,lat;lng,lat;...
        [HttpGet("elevation")]
        public async Task<IActionResult> GetElevation(string line, int interval = 50)
        {
            var vertices = ParsePoints(line, 2, MaxLineVertices);
            if (vertices == null) return BadRequest($"line is 2 to {MaxLineVertices} points as lng,lat;lng,lat.");
            interval = Math.Clamp(interval, 10, 500);
            var shape = new LineShape(vertices.Select(point => new Vertex(point)));
            var kilometers = shape.GetLength(GeographyUnit.DecimalDegree, DistanceUnit.Kilometer);
            if (kilometers > MaxLineKilometers) return BadRequest($"The line is longer than {MaxLineKilometers} km; draw a shorter one.");
            if (kilometers * 1000 / interval > MaxElevationSamples) return BadRequest($"That is more than {MaxElevationSamples} samples; sample less often.");

            return await AnswerAsync($"elevation|{Key(vertices)}|{interval}", async () =>
            {
                // A double interval: an int would be read as a number of segments.
                var result = await Elevation.GetElevationOfLineInDecimalDegreeAsync(shape, (double)interval, DistanceUnit.Meter, DistanceUnit.Feet);
                return new
                {
                    samples = result.ElevationPoints.Select(sample => new { at = new[] { sample.Point.X, sample.Point.Y }, feet = sample.Elevation }).ToList(),
                    average = result.AverageElevation,
                    highest = result.HighestElevationPoint.Elevation,
                    lowest = result.LowestElevationPoint.Elevation,
                };
            });
        }

        // The answer kept for the question, or the cloud asked and its answer kept. A question
        // the cloud could not answer is not kept, and the browser is told so without the details.
        private async Task<IActionResult> AnswerAsync(string question, Func<Task<object>> ask)
        {
            if (Answers.TryGetValue(question, out object known)) return Ok(known);

            object answer;
            try
            {
                answer = await ask();
            }
            catch (Exception)
            {
                answer = null;
            }
            if (answer == null) return Problem("ThinkGeo Cloud could not answer that.", statusCode: StatusCodes.Status502BadGateway);

            Answers.Set(question, answer, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10) });
            return Ok(answer);
        }

        // lng,lat;lng,lat;... as points, between min and max of them; null if it is not that.
        private static List<PointShape> ParsePoints(string text, int min, int max)
        {
            var pairs = (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
            if (pairs.Length < min || pairs.Length > max) return null;
            var points = new List<PointShape>();
            foreach (var pair in pairs)
            {
                var parts = pair.Split(',');
                if (parts.Length != 2
                    || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lng)
                    || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                    || !IsLngLat(lng, lat)) return null;
                // Rounded to about a meter: close enough to route from, and the same place asked
                // twice is the same question to the cache.
                points.Add(new PointShape(Math.Round(lng, 5), Math.Round(lat, 5)));
            }
            return points;
        }

        private static bool IsLngLat(double lng, double lat) => lng >= -180 && lng <= 180 && lat >= -90 && lat <= 90;

        private static string Key(IEnumerable<PointShape> points) =>
            string.Join(";", points.Select(point => FormattableString.Invariant($"{point.X},{point.Y}")));

        private static double[] Bounds(RectangleShape box) => new[] { box.MinX, box.MinY, box.MaxX, box.MaxY };

        // Shapes as a GeoJSON feature collection, each with the properties given for its index.
        private static object Collection(IEnumerable<BaseShape> shapes, Func<int, object> properties) => new
        {
            type = "FeatureCollection",
            features = shapes.Select((shape, i) => new
            {
                type = "Feature",
                geometry = JsonSerializer.Deserialize<JsonElement>(shape.GetGeoJson()),
                properties = properties?.Invoke(i) ?? new { },
            }).ToList(),
        };
    }
}
