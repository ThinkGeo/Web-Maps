namespace ThinkGeo.UI.WebApi.HowDoI.Samples
{
    /// <summary>
    /// What a group of samples asks of the server: the overlays it serves through the shared
    /// tile routes, and any routes of its own.
    /// </summary>
    public interface ISampleGroup
    {
        // Only a sample that serves its tiles through the shared routes registers anything; one
        // that maps its own routes leaves this out.
        void Register(OverlayCatalog catalog)
        {
        }

        void MapEndpoints(IEndpointRouteBuilder app);
    }

    public static class SampleGroups
    {
        // Every group in the project, found rather than listed, so a group that is removed as its
        // samples become controllers leaves nothing behind here.
        public static readonly ISampleGroup[] All = typeof(ISampleGroup).Assembly.GetTypes()
            .Where(type => typeof(ISampleGroup).IsAssignableFrom(type) && type.IsClass && !type.IsAbstract)
            .Select(type => (ISampleGroup)Activator.CreateInstance(type))
            .ToArray();
    }
}
