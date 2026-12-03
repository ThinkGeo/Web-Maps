using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// Twenty-five topology rules, each checked by TopologyValidator on a few crafted shapes: blue
    /// is what is checked against, green what the rule checks, red what breaks it. The shapes are
    /// in meters about the origin; the browser draws the three sets as GeoJSON.
    /// </summary>
    [ApiController]
    [Route("samples/validate-topology")]
    public class ValidateTopologyController : ControllerBase
    {
        // Every rule, by group and name, for the page's list.
        [HttpGet("rules")]
        public IActionResult GetRules() => Ok(Rules.Select(rule => new { group = rule.Group, name = rule.Name }));

        // One rule checked. Lines and Polygons each have a "Must not overlap": the group tells
        // them apart.
        [HttpGet("check")]
        public IActionResult Check(string group, string rule)
        {
            var chosen = Rules.FirstOrDefault(candidate => candidate.Group == group && candidate.Name == rule);
            if (chosen == null) return BadRequest("Unknown rule.");

            var subject = Wkt(chosen.Subject);
            var against = chosen.Against == null ? new Collection<Feature>() : Wkt(chosen.Against);
            var broken = chosen.Broken(subject, against);
            var bounds = MapUtil.GetBoundingBoxOfItems(against.Concat(subject).Concat(broken).Select(feature => feature.GetShape()));
            bounds.ScaleUp(50);
            return Ok(new
            {
                against = JsonDocument.Parse(GeoJson.Collection(against)).RootElement,
                @checked = JsonDocument.Parse(GeoJson.Collection(subject)).RootElement,
                broken = JsonDocument.Parse(GeoJson.Collection(broken)).RootElement,
                result = broken.Count == 0 ? "Nothing breaks this rule. " + chosen.Note : broken.Count + " in red. " + chosen.Note,
                bounds = GeoJson.Bounds(bounds),
            });
        }

        // A rule: the shapes it checks, the shapes it checks them against (if any), the
        // TopologyValidator call, and a word on what the red means.
        private sealed class Rule
        {
            public string Group;
            public string Name;
            public string[] Subject;
            public string[] Against;
            public Func<Collection<Feature>, Collection<Feature>, Collection<Feature>> Broken;
            public string Note;
        }

        private static readonly Rule[] Rules =
        {
            new Rule { Group = "Points", Name = "Must touch lines", Subject = new[] { "POINT(0 0)", "POINT(50 0)", "POINT(150 0)" }, Against = new[] { "LINESTRING(0 0,100 0)" },
                Broken = (s, a) => TopologyValidator.PointsMustTouchLines(s, a).InvalidFeatures, Note = "Points that miss the line are red." },
            new Rule { Group = "Points", Name = "Must touch line endpoints", Subject = new[] { "POINT(0 0)", "POINT(50 0)", "POINT(100 0)" }, Against = new[] { "LINESTRING(0 0,100 0,100 100,0 100)" },
                Broken = (s, a) => TopologyValidator.PointsMustTouchLineEndpoints(s, a).InvalidFeatures, Note = "A point on the line but not at an end is still wrong." },
            new Rule { Group = "Points", Name = "Must touch polygon boundaries", Subject = new[] { "POINT(150 0)", "POINT(50 50)", "POINT(0 0)" }, Against = new[] { "POLYGON((0 0,100 0,100 100,0 100,0 0))" },
                Broken = (s, a) => TopologyValidator.PointsMustTouchPolygonBoundaries(s, a).InvalidFeatures, Note = "Inside is not on the boundary; nor is outside." },
            new Rule { Group = "Points", Name = "Must be within polygons", Subject = new[] { "POINT(150 0)", "POINT(0 0)", "POINT(50 50)" }, Against = new[] { "POLYGON((0 0,100 0,100 100,0 100,0 0))" },
                Broken = (s, a) => TopologyValidator.PointsMustBeWithinPolygons(s, a).InvalidFeatures, Note = "A point on the corner is not within." },

            new Rule { Group = "Lines", Name = "Endpoints must touch points", Subject = new[] { "LINESTRING(0 0,100 0,100 50)" }, Against = new[] { "POINT(0 0)" },
                Broken = (s, a) => TopologyValidator.LineEndPointsMustTouchPoints(s, a).InvalidFeatures, Note = "One end has its point, the other does not." },
            new Rule { Group = "Lines", Name = "Must overlap polygon boundaries", Subject = new[] { "LINESTRING(-50 0,150 0)" }, Against = new[] { "POLYGON((0 0,100 0,100 100,0 100,0 0))" },
                Broken = (s, a) => TopologyValidator.LinesMustOverlapPolygonBoundaries(s, a).InvalidFeatures, Note = "Only the stretch that runs along the boundary counts." },
            new Rule { Group = "Lines", Name = "Must be covered by other lines", Subject = new[] { "LINESTRING(0 0,100 0,100 100,0 100)" }, Against = new[] { "LINESTRING(0 -50,50 0,100 0,100 150)" },
                Broken = (s, a) => TopologyValidator.LinesMustBeCoveredByLines(a, s).InvalidFeatures, Note = "The parts with nothing under them are red." },
            new Rule { Group = "Lines", Name = "Must be a single part", Subject = new[] { "MULTILINESTRING((0 -50,100 -50,100 -100,0 -100))", "MULTILINESTRING((0 0,100 0),(100 50,0 50))" },
                Broken = (s, a) => TopologyValidator.LinesMustBeSinglePart(s).InvalidFeatures, Note = "One multiline is really one strand; the other is two." },
            new Rule { Group = "Lines", Name = "Must form a closed polygon", Subject = new[] { "LINESTRING(0 0,100 0,100 100,20 100)", "LINESTRING(0 0,-50 0,-50 100,0 100)" },
                Broken = (s, a) => TopologyValidator.LinesMustFormClosedPolygon(s).InvalidFeatures, Note = "The ends that do not meet are red." },
            new Rule { Group = "Lines", Name = "Must not have pseudonodes", Subject = new[] { "LINESTRING(0 0,50 0,50 50,0 0)", "LINESTRING(-50 0,-50 50)", "LINESTRING(-100 0,-50 50)", "LINESTRING(-50 -50,-50 -100)", "LINESTRING(-100 -50,-50 -100)", "LINESTRING(-50 -100,0 -100)" },
                Broken = (s, a) => TopologyValidator.LinesMustNotHavePseudonodes(s).InvalidFeatures, Note = "A node joining exactly two lines is a pseudonode." },
            new Rule { Group = "Lines", Name = "Must not intersect", Subject = new[] { "LINESTRING(0 0,100 0,100 100)", "LINESTRING(0 -50,30 0,60 0,100 50)", "LINESTRING(20 50,20 -50)" },
                Broken = (s, a) => TopologyValidator.LinesMustNotIntersect(s).InvalidFeatures, Note = "Each crossing comes back as a point." },
            new Rule { Group = "Lines", Name = "Must not self-intersect or touch", Subject = new[] { "LINESTRING(0 0,100 0,100 100)", "LINESTRING(0 -50,30 0,60 0,100 50)", "LINESTRING(20 50,20 -50)" },
                Broken = (s, a) => TopologyValidator.LinesMustNotSelfIntersectOrTouch(s).InvalidFeatures, Note = "Crossings and shared stretches both count." },
            new Rule { Group = "Lines", Name = "Must not overlap", Subject = new[] { "LINESTRING(0 0,100 0,100 100)", "LINESTRING(0 -50,30 0,60 0,100 50)", "LINESTRING(20 50,20 -50)" },
                Broken = (s, a) => TopologyValidator.LinesMustNotOverlap(s).InvalidFeatures, Note = "Only the shared stretches, not the crossings." },
            new Rule { Group = "Lines", Name = "Must not overlap other lines", Subject = new[] { "LINESTRING(150 0,100 30,100 60,150 100)" }, Against = new[] { "LINESTRING(0 0,100 0,100 100,0 100)" },
                Broken = (s, a) => TopologyValidator.LinesMustNotOverlapLines(a, s).InvalidFeatures, Note = "The stretch lying on the blue line is red." },
            new Rule { Group = "Lines", Name = "Must not self-intersect", Subject = new[] { "LINESTRING(0 0,100 0,100 100,50 100,50 -50)" },
                Broken = (s, a) => TopologyValidator.LinesMustNotSelfIntersect(s).InvalidFeatures, Note = "One line, crossing itself once." },
            new Rule { Group = "Lines", Name = "Must not self-overlap", Subject = new[] { "LINESTRING(0 0,100 0,100 100,0 100,20 0,40 0,40 -50)" },
                Broken = (s, a) => TopologyValidator.LinesMustNotSelfOverlap(s).InvalidFeatures, Note = "One line, doubling back along itself." },

            new Rule { Group = "Polygons", Name = "Boundaries must overlap boundaries", Subject = new[] { "POLYGON((0 0,50 0,50 50,0 50,0 0))" }, Against = new[] { "POLYGON((0 0,100 0,100 100,0 100,0 0))" },
                Broken = (s, a) => TopologyValidator.PolygonBoundariesMustOverlapPolygonBoundaries(a, s).InvalidFeatures, Note = "Two corners are shared; the rest of the boundary is not." },
            new Rule { Group = "Polygons", Name = "Boundaries must overlap lines", Subject = new[] { "POLYGON((0 0,100 0,100 100,0 100,0 0))" }, Against = new[] { "LINESTRING(-50 0,100 0,100 150)" },
                Broken = (s, a) => TopologyValidator.PolygonBoundariesMustOverlapLines(s, a).InvalidFeatures, Note = "The line covers two sides; the other two are red." },
            new Rule { Group = "Polygons", Name = "Must overlap other polygons", Subject = new[] { "POLYGON((25 25,50 25,50 50,25 50,25 25))", "POLYGON((75 25,125 25,125 75,75 75,75 25))", "POLYGON((150 25,200 25,200 75,150 75,150 25))" }, Against = new[] { "POLYGON((0 0,100 0,100 100,0 100,0 0))" },
                Broken = (s, a) => TopologyValidator.PolygonsMustOverlapPolygons(a, s).InvalidFeatures, Note = "The one that never meets the blue square is red." },
            new Rule { Group = "Polygons", Name = "Must be within other polygons", Subject = new[] { "POLYGON((25 25,50 25,50 50,25 50,25 25))", "POLYGON((75 25,125 25,125 75,75 75,75 25))", "POLYGON((150 25,200 25,200 75,150 75,150 25))" }, Against = new[] { "POLYGON((0 0,100 0,100 100,0 100,0 0))" },
                Broken = (s, a) => TopologyValidator.PolygonsMustBeWithinPolygons(a, s).InvalidFeatures, Note = "Overlapping is not enough - it has to be all the way inside." },
            new Rule { Group = "Polygons", Name = "Must contain points", Subject = new[] { "POLYGON((150 0,250 0,250 100,150 100,150 0))", "POLYGON((0 0,100 0,100 100,0 100,0 0))" }, Against = new[] { "POINT(50 50)" },
                Broken = (s, a) => TopologyValidator.PolygonsMustContainPoint(s, a).InvalidFeatures, Note = "The empty polygon is red." },
            new Rule { Group = "Polygons", Name = "Must overlap each other", Subject = new[] { "POLYGON((0 0,100 0,100 100,0 100,0 0))", "POLYGON((-50 -50,50 -50,50 50,-50 50,-50 -50))" },
                Broken = (s, a) => TopologyValidator.PolygonsMustOverlapEachOther(Wkt(s[0].GetWellKnownText()), Wkt(s[1].GetWellKnownText())).InvalidFeatures, Note = "This one reports from both sets: everything outside the shared corner." },
            new Rule { Group = "Polygons", Name = "Must not leave gaps", Subject = new[] { "POLYGON((0 0,40 0,40 40,0 40,0 0))", "POLYGON((30 30,70 30,70 70,30 70,30 30))", "POLYGON((60 0,100 0,100 40,60 40,60 0))", "POLYGON((30 10,70 10,70 -30,30 -30,30 10))" },
                Broken = (s, a) => TopologyValidator.PolygonsMustNotHaveGaps(s).InvalidFeatures, Note = "The hole left between them comes back as its own shape." },
            new Rule { Group = "Polygons", Name = "Must not overlap", Subject = new[] { "POLYGON((25 25,50 25,50 50,25 50,25 25))", "POLYGON((75 25,125 25,125 75,75 75,75 25))", "POLYGON((150 25,200 25,200 75,150 75,150 25))", "POLYGON((0 0,100 0,100 100,0 100,0 0))" },
                Broken = (s, a) => TopologyValidator.PolygonsMustNotOverlap(s).InvalidFeatures, Note = "Red is the overlap itself, not the polygons that made it." },
            new Rule { Group = "Polygons", Name = "Must not overlap other polygons", Subject = new[] { "POLYGON((25 25,50 25,50 50,25 50,25 25))", "POLYGON((75 25,125 25,125 75,75 75,75 25))", "POLYGON((150 25,200 25,200 75,150 75,150 25))" }, Against = new[] { "POLYGON((0 0,100 0,100 100,0 100,0 0))" },
                Broken = (s, a) => TopologyValidator.PolygonsMustNotOverlapPolygons(a, s).InvalidFeatures, Note = "The reverse of the rule above: overlapping is the fault." },
        };

        private static Collection<Feature> Wkt(params string[] wellKnownText)
        {
            var features = new Collection<Feature>();
            foreach (var text in wellKnownText)
            {
                features.Add(new Feature(text));
            }
            return features;
        }
    }
}
