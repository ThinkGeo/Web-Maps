using System.Text.Json;

namespace ThinkGeo.UI.WebApi.HowDoI
{
    /// <summary>
    /// The gallery's own route: the sources the code pane shows. The samples' routes are on
    /// their controllers.
    /// </summary>
    public static class GalleryEndpoints
    {
        public static void MapGalleryEndpoints(this WebApplication app)
        {
            // The code pane: the sample's page as written, and the server source it runs.
            app.MapGet("/source/{sample}", async (string sample, IWebHostEnvironment environment) =>
            {
                var menu = await MenuOf(sample, environment);
                if (menu == null) return Results.NotFound();

                var pagePath = Path.Combine(environment.WebRootPath, "samples", sample + ".html");
                var serverPath = Path.Combine(environment.ContentRootPath, "Samples", menu.Value.Source + ".cs");
                return Results.Json(new
                {
                    client = File.Exists(pagePath) ? await File.ReadAllTextAsync(pagePath) : "",
                    server = File.Exists(serverPath) ? await File.ReadAllTextAsync(serverPath) : "",
                    serverFile = menu.Value.Source + ".cs",
                });
            });
        }

        private static async Task<(string Id, string Source)?> MenuOf(string sample, IWebHostEnvironment environment)
        {
            var menusPath = Path.Combine(environment.WebRootPath, "menus.json");
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(menusPath));
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (string.Equals(entry.GetProperty("id").GetString(), sample, StringComparison.OrdinalIgnoreCase))
                {
                    return (sample, entry.TryGetProperty("source", out var source) ? source.GetString() : "");
                }
            }
            return null;
        }
    }
}
