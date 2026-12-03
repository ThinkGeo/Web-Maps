using System.Text;
using System.Text.Json;
using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI
{
    /// <summary>
    /// Features and shapes as the GeoJSON the browser's map takes: in latitude and longitude,
    /// with the columns as properties. The samples keep their shapes in Web Mercator meters, so
    /// each is converted on the way out.
    /// </summary>
    public static class GeoJson
    {
        // A converter is not safe to use from two threads at once, and every request here runs on
        // its own; so each conversion opens a converter of its own and closes it afterwards.
        private static T ToDegrees<T>(Func<ProjectionConverter, T> convert) => WithConverter(3857, 4326, convert);

        private static T ToMeters<T>(Func<ProjectionConverter, T> convert) => WithConverter(4326, 3857, convert);

        private static T WithConverter<T>(int fromSrid, int toSrid, Func<ProjectionConverter, T> convert)
        {
            var converter = new ProjectionConverter(fromSrid, toSrid);
            converter.Open();
            try
            {
                return convert(converter);
            }
            finally
            {
                converter.Close();
            }
        }

        /// <summary>A feature collection, as text.</summary>
        public static string Collection(IEnumerable<Feature> features)
        {
            // One converter for the whole collection rather than one per feature.
            var toDegrees = new ProjectionConverter(3857, 4326);
            toDegrees.Open();
            try
            {
                var text = new StringBuilder("{\"type\":\"FeatureCollection\",\"features\":[");
                var first = true;
                foreach (var feature in features)
                {
                    if (!first) text.Append(',');
                    first = false;
                    text.Append(One(feature, toDegrees.ConvertToExternalProjection(feature.GetShape())));
                }
                return text.Append("]}").ToString();
            }
            finally
            {
                toDegrees.Close();
            }
        }

        /// <summary>A feature collection of bare shapes.</summary>
        public static string Collection(IEnumerable<BaseShape> shapes) => Collection(shapes.Select(shape => new Feature(shape)));

        /// <summary>One feature, as text: its shape in degrees and its column values as properties.</summary>
        public static string One(Feature feature) => One(feature, ToDegrees(converter => converter.ConvertToExternalProjection(feature.GetShape())));

        private static string One(Feature feature, BaseShape inDegrees)
        {
            var geometry = inDegrees.GetGeoJson();
            var properties = new Dictionary<string, string>(feature.ColumnValues);
            var text = new StringBuilder("{\"type\":\"Feature\"");
            if (!string.IsNullOrEmpty(feature.Id))
            {
                text.Append(",\"id\":").Append(JsonSerializer.Serialize(feature.Id));
            }
            text.Append(",\"geometry\":").Append(geometry);
            text.Append(",\"properties\":").Append(JsonSerializer.Serialize(properties));
            return text.Append('}').ToString();
        }

        /// <summary>A shape the browser sent as GeoJSON geometry, in the map's meters.</summary>
        public static BaseShape Shape(JsonElement geometry)
        {
            var inDegrees = BaseShape.CreateShapeFromGeoJson(geometry.GetRawText());
            return ToMeters(converter => converter.ConvertToExternalProjection(inDegrees));
        }

        /// <summary>A point the browser sent as [lng, lat], in the map's meters.</summary>
        public static PointShape Point(double lng, double lat) => (PointShape)ToMeters(converter => converter.ConvertToExternalProjection(new PointShape(lng, lat)));

        /// <summary>A point in the map's meters as [lng, lat].</summary>
        public static double[] LngLat(PointShape point)
        {
            var degrees = (PointShape)ToDegrees(converter => converter.ConvertToExternalProjection(point));
            return new[] { degrees.X, degrees.Y };
        }

        /// <summary>A shape in the map's meters as GeoJSON geometry text, in degrees.</summary>
        public static string Geometry(BaseShape shape) => ToDegrees(converter => converter.ConvertToExternalProjection(shape)).GetGeoJson();

        /// <summary>An extent in meters as [minx, miny, maxx, maxy] in degrees, the way the map's fitBounds takes it.</summary>
        public static double[] Bounds(RectangleShape extent)
        {
            var box = (RectangleShape)ToDegrees(converter => converter.ConvertToExternalProjection(extent));
            return new[] { box.LowerLeftPoint.X, box.LowerLeftPoint.Y, box.UpperRightPoint.X, box.UpperRightPoint.Y };
        }

        /// <summary>An extent the browser sent as minx,miny,maxx,maxy in degrees, in the map's meters.</summary>
        public static RectangleShape Extent(string bbox)
        {
            var parts = bbox.Split(',').Select(part => double.Parse(part, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            return (RectangleShape)ToMeters(converter => converter.ConvertToExternalProjection(new RectangleShape(parts[0], parts[3], parts[2], parts[1])));
        }
    }
}
