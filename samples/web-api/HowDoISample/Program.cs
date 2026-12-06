using System.Text;
using ThinkGeo.UI.WebApi.HowDoI;

// Shapefile attribute tables can be in a Windows code page; the provider has to be registered
// before the first one is read.
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();

var app = builder.Build();
app.UseDefaultFiles();
// A page or script is asked for again each time and answered 304 when unchanged, so an edit
// shows on the next load; a browser left to itself keeps a page for a while.
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache" });

app.MapGalleryEndpoints();

// Each sample is a controller under Samples/: its routes are on it.
app.MapControllers();

app.Run();
