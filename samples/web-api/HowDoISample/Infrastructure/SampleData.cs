using ThinkGeo.Core;

namespace ThinkGeo.UI.WebApi.HowDoI
{
    /// <summary>Where the sample data is: next to the binaries, copied there from the Data folder on build.</summary>
    public static class SampleData
    {
        public static string Path(string relative) => System.IO.Path.Combine(AppContext.BaseDirectory, "Data", relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

        /// <summary>The Frisco shapefiles are in Texas state plane feet; the map is in Web Mercator meters.</summary>
        public static ShapeFileFeatureSource Frisco(string shapefile) =>
            new ShapeFileFeatureSource(Path("Shapefile/" + shapefile)) { ProjectionConverter = new ProjectionConverter(2276, 3857) };
    }

    /// <summary>The keys the samples use with ThinkGeo Cloud: for these samples only. Create your own at https://cloud.thinkgeo.com.</summary>
    public static class GlobalSettings
    {
        public const string ThinkGeoApiKey = "PIbGd76RyHKod99KptWTeb-Jg9JUPEPUBFD3SZJYLDE~";
        public const string ThinkGeoCloudClientId = "FSDgWMuqGhZCmZnbnxh-Yl1HOaDQcQ6mMaZZ1VkQNYw~";
        public const string ThinkGeoCloudClientSecret = "IoOZkBJie0K9pz10jTRmrUclX6UYssZBeed401oAfbxb9ufF1WVUvg~~";
    }
}
