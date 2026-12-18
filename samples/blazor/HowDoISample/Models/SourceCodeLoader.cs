using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;

namespace ThinkGeo.UI.Blazor.HowDoI
{
    public class SourceCodeLoader
    {
        private readonly string contentRoot;

        public SourceCodeLoader(IWebHostEnvironment environment)
        {
            contentRoot = environment.ContentRootPath;
        }

        public async Task<string> LoadRazorCodeAsync(string sample)
        {
            if (string.IsNullOrWhiteSpace(sample) || !Regex.IsMatch(sample, "^[A-Za-z0-9_]+$"))
                return string.Empty;

            var folder = Path.Combine(contentRoot, "Pages");
            if (!Directory.Exists(folder))
                return string.Empty;

            foreach (var file in Directory.EnumerateFiles(folder, sample + ".razor", SearchOption.AllDirectories))
            {
                var code = await File.ReadAllTextAsync(file);
                if (sample.Equals("Weather_Radar_Grids_and_Alerts", System.StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var component in new[] { "WeatherRadar", "WeatherWind", "WeatherNoaa" })
                        code += $"\n@* {component}.razor *@\n" + await LoadRazorCodeAsync(component);
                }
                return code;
            }
            return string.Empty;
        }
    }
}
