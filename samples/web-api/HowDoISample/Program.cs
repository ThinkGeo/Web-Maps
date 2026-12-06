using System.Text;
using Microsoft.AspNetCore.HttpOverrides;
using ThinkGeo.UI.WebApi.HowDoI;

// Shapefile attribute tables can be in a Windows code page; the provider has to be registered
// before the first one is read.
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();

var app = builder.Build();
// Behind a load balancer that ends HTTPS, as on samples.thinkgeo.com, a request reaches the app as
// http and the scheme the browser used is in X-Forwarded-Proto. The samples write the scheme into
// the tile URLs they hand out, and an http URL on an https page is blocked, so take it from there.
var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedProto };
forwarded.KnownIPNetworks.Clear();
forwarded.KnownProxies.Clear();
app.UseForwardedHeaders(forwarded);
app.UseDefaultFiles();
// A page or script is asked for again each time and answered 304 when unchanged, so an edit
// shows on the next load; a browser left to itself keeps a page for a while.
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache" });

app.MapGalleryEndpoints();

// Each sample is a controller under Samples/: its routes are on it.
app.MapControllers();

app.Run();
