using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// A vehicle reporting where it is: the server replays a drive recorded in lower Manhattan as
    /// GPS fixes, one a second, and works out from them what a navigation screen needs - which
    /// way the vehicle is heading and how far it still has to go along its route. The browser
    /// asks for the latest fix and follows the vehicle with the map; the recording stays on the
    /// server, as a real feed would.
    /// </summary>
    [ApiController]
    [Route("samples/vehicle-navigation")]
    public class VehicleNavigationController : ControllerBase
    {
        private static readonly TimeSpan FixEvery = TimeSpan.FromSeconds(1);

        // At the destination the vehicle stays put for this many fixes before it drives again.
        private const int FixesAtTheDestination = 5;

        // The recorded drive: a latitude and a longitude a line.
        private static readonly Lazy<PointShape[]> Drive = new Lazy<PointShape[]>(() => System.IO.File.ReadLines(SampleData.Path("Csv/vehicle-route.csv"))
            .Select(line => line.Split(','))
            .Where(parts => parts.Length >= 2)
            .Select(parts => new PointShape(double.Parse(parts[1], CultureInfo.InvariantCulture), double.Parse(parts[0], CultureInfo.InvariantCulture)))
            .ToArray());

        // Every viewer sees the same vehicle, on a clock that started with the server.
        private static readonly DateTime Started = DateTime.UtcNow;

        // The route the vehicle follows and where it ends, for the page to draw once.
        [HttpGet("route")]
        public IActionResult GetRoute()
        {
            var drive = Drive.Value;
            var line = new LineShape(drive.Select(point => new Vertex(point)));
            var box = line.GetBoundingBox();
            return Ok(new
            {
                route = drive.Select(point => new[] { point.X, point.Y }),
                destination = new[] { drive[^1].X, drive[^1].Y },
                bounds = new[] { box.MinX, box.MinY, box.MaxX, box.MaxY },
                everySeconds = FixEvery.TotalSeconds,
            });
        }

        // The latest fix: where the vehicle is, which way it is heading in degrees clockwise from
        // north, how many meters of the route are left, and which fix of the drive it is.
        [HttpGet("fix")]
        public IActionResult GetFix()
        {
            var drive = Drive.Value;
            var tick = (long)((DateTime.UtcNow - Started) / FixEvery) % (drive.Length + FixesAtTheDestination);
            var index = (int)Math.Min(tick, drive.Length - 1);
            var here = drive[index];

            // Heading the way it came; at the start, the way it is about to go.
            var heading = index == 0 ? Bearing(drive[0], drive[1]) : Bearing(drive[index - 1], here);
            var remaining = 0d;
            for (var i = index; i < drive.Length - 1; i++)
            {
                remaining += drive[i].GetDistanceTo(drive[i + 1], GeographyUnit.DecimalDegree, DistanceUnit.Meter);
            }

            Response.Headers.CacheControl = "no-store";
            return Ok(new
            {
                lng = here.X,
                lat = here.Y,
                heading = Math.Round(heading, 1),
                remaining = Math.Round(remaining),
                fix = index + 1,
                fixes = drive.Length,
                arrived = index == drive.Length - 1,
            });
        }

        // The initial bearing from one point to another on the sphere, in degrees clockwise from north.
        private static double Bearing(PointShape from, PointShape to)
        {
            var lat1 = from.Y * Math.PI / 180;
            var lat2 = to.Y * Math.PI / 180;
            var dLon = (to.X - from.X) * Math.PI / 180;
            var y = Math.Sin(dLon) * Math.Cos(lat2);
            var x = Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dLon);
            return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
        }
    }
}
