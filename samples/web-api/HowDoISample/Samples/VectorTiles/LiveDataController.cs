using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Data that changes on the server while the site runs - vehicle positions, sensor readings,
    /// a table another system keeps writing to - served as vector tiles that are never stale.
    /// Here forty vehicles drive along Frisco's streets, moved by the server every two seconds.
    /// Each round of positions is a new version: the tiles are cut from that round, and the
    /// version is part of the tile address, so a browser asks again only when the data has
    /// changed, and no cache can hand it a tile from an earlier round.
    /// </summary>
    [ApiController]
    [Route("samples/live-data")]
    public class LiveDataController : ControllerBase
    {
        private const int VehicleCount = 40;
        private static readonly TimeSpan MoveEvery = TimeSpan.FromSeconds(2);

        // Nobody watching for a minute and the vehicles stop: the timer keeps ticking, but a
        // round costs nothing until a page asks again.
        private static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(1);

        // One round of positions and the tiles cut from it. A round is never changed once
        // made; the next one replaces it whole, so a tile being cut while the vehicles move
        // reads one consistent set of positions.
        private sealed record Round(int Version, DateTime At, VectorTileOverlay Tiles);

        private static readonly object Gate = new object();
        private static Round current;
        private static Vehicle[] vehicles;
        private static Timer mover;
        private static DateTime lastAsked;

        // A vehicle: the street it is on, how far along it is, which way it is going and how fast.
        private sealed class Vehicle
        {
            public LineShape Street;
            public double Length;
            public double Along;
            public int Direction;
            public double MetersPerSecond;
        }

        // One vector tile of the round named in the address. Its address is unique to that
        // round, so it can be cached for long; a tile asked for under an older version is cut
        // from the current round and not cached at all.
        [HttpGet("tiles/{z:int}/{x:int}/{y:int}.mvt")]
        public async Task<IActionResult> GetTile(int z, int x, int y, int v, CancellationToken cancellationToken)
        {
            if (!OnGrid(z, x, y)) return BadRequest();

            var round = Current();
            var tile = await round.Tiles.GetTileAsync(z, x, y, cancellationToken);
            Response.Headers.CacheControl = v == round.Version ? "public, max-age=3600" : "no-store";
            if (tile == null) return NoContent();

            Response.Headers.ContentEncoding = "gzip";
            return File(tile, "application/vnd.mapbox-vector-tile");
        }

        // TileJSON, with the current version in the tile address.
        [HttpGet("tiles.json")]
        public IActionResult GetTileJson()
        {
            var round = Current();
            var site = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return Ok(new
            {
                tilejson = "3.0.0",
                tiles = new[] { $"{site}/samples/live-data/tiles/{{z}}/{{x}}/{{y}}.mvt?v={round.Version}" },
                vector_layers = new[] { new { id = "vehicles" } },
            });
        }

        // What the page polls: the version of the data, and when it changed.
        [HttpGet("status")]
        public IActionResult GetStatus()
        {
            var round = Current();
            Response.Headers.CacheControl = "no-store";
            return Ok(new { version = round.Version, updatedAt = round.At, vehicles = VehicleCount, everySeconds = MoveEvery.TotalSeconds });
        }

        // The current round, starting the vehicles on the first request.
        private static Round Current()
        {
            lastAsked = DateTime.UtcNow;
            lock (Gate)
            {
                if (current == null)
                {
                    vehicles = PlaceVehicles();
                    current = Cut(1);
                    mover = new Timer(_ => Move(), null, MoveEvery, MoveEvery);
                }
                return current;
            }
        }

        // Moves every vehicle on by two seconds of driving, turning back at the end of its
        // street, and makes the next round.
        private static void Move()
        {
            if (DateTime.UtcNow - lastAsked > IdleAfter) return;
            lock (Gate)
            {
                foreach (var vehicle in vehicles)
                {
                    vehicle.Along += vehicle.Direction * vehicle.MetersPerSecond * MoveEvery.TotalSeconds;
                    if (vehicle.Along <= 0 || vehicle.Along >= vehicle.Length)
                    {
                        vehicle.Direction = -vehicle.Direction;
                        vehicle.Along = Math.Clamp(vehicle.Along, 0, vehicle.Length);
                    }
                }
                current = Cut(current.Version + 1);
            }
        }

        // The vehicles where they are now, as a source of their own, cut into tiles. Each
        // round gets a new source and a new overlay rather than changing the old ones, which
        // a request may still be reading.
        private static Round Cut(int version)
        {
            var features = vehicles.Select((vehicle, i) =>
            {
                var position = PointAt(vehicle, vehicle.Along);
                // The way the vehicle faces, in degrees clockwise from north: towards a point
                // a few meters further on in the direction it is driving.
                var ahead = PointAt(vehicle, vehicle.Along + vehicle.Direction * 5);
                var heading = Math.Atan2(ahead.X - position.X, ahead.Y - position.Y) * 180 / Math.PI;
                return new Feature(position, new Dictionary<string, string>
                {
                    ["id"] = (i + 1).ToString(),
                    ["speed"] = Math.Round(vehicle.MetersPerSecond * 3.6).ToString(),
                    ["heading"] = Math.Round((heading + 360) % 360).ToString(),
                });
            });
            var columns = new[] { new FeatureSourceColumn("id"), new FeatureSourceColumn("speed"), new FeatureSourceColumn("heading") };
            var source = new InMemoryFeatureSource(columns, features);

            var tileSource = new FeatureSourceVectorTileSource();
            tileSource.FeatureSources.Add("vehicles", source);
            return new Round(version, DateTime.UtcNow, new VectorTileOverlay(tileSource));
        }

        // The point a distance along the vehicle's street, kept on the street at its ends.
        private static PointShape PointAt(Vehicle vehicle, double along)
        {
            var percent = (float)(100 * Math.Clamp(along, 0, vehicle.Length) / vehicle.Length);
            return vehicle.Street.GetPointOnALine(StartingPoint.FirstPoint, percent);
        }

        // Forty vehicles on forty of Frisco's longer streets, each starting somewhere along it.
        // The streets are in Texas state plane feet (EPSG:2276) and read in Web Mercator meters.
        private static Vehicle[] PlaceVehicles()
        {
            var streets = new ShapeFileFeatureSource(SampleData.Path("Shapefile/Streets.shp"))
            {
                ProjectionConverter = new ProjectionConverter(2276, 3857),
            };
            streets.Open();
            var lines = streets.GetAllFeatures(ReturningColumnsType.NoColumns)
                .Select(feature => feature.GetShape())
                .Select(shape => shape as LineShape ?? (shape as MultilineShape)?.Lines.FirstOrDefault())
                .Where(line => line != null && line.Vertices.Count > 1)
                .Select(line => (Line: line, Length: line.GetLength(GeographyUnit.Meter, DistanceUnit.Meter)))
                .Where(street => street.Length > 800)
                .ToList();
            streets.Close();

            var random = new Random(7);
            return lines.OrderBy(_ => random.Next()).Take(VehicleCount).Select(street => new Vehicle
            {
                Street = street.Line,
                Length = street.Length,
                Along = random.NextDouble() * street.Length,
                Direction = random.Next(2) == 0 ? 1 : -1,
                MetersPerSecond = 10 + random.NextDouble() * 15,
            }).ToArray();
        }

        // A tile on the grid: a zoom from 0 to 22, and a column and row inside it.
        private static bool OnGrid(int z, int x, int y) => z >= 0 && z <= 22 && x >= 0 && y >= 0 && x < 1 << z && y < 1 << z;
    }
}
