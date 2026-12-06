# Quick Start: a ThinkGeo map from an ASP.NET Core Web API

`WebApiSample` is the finished project of the WebAPI quick start: an ASP.NET Core service cuts the
world's capitals into vector tiles, and MapLibre GL JS draws them in the browser over the ThinkGeo
Cloud Light basemap.

<img src="assets/quick_start_zoom.webp" width="560" alt="The finished quick start: the world's capitals over the base map, zooming in to Europe and back out">

## Run it

- .NET 10 SDK.
- Open `WebApiSample.sln` in Visual Studio and press F5, or run
  `dotnet run --project WebApiSample/WebApiSample.csproj` and open the address it prints.
- The code is in two files: `Program.cs` serves the tiles, and `wwwroot/index.html` is the page
  that draws them. The tiles are standard Mapbox vector tiles, so any map library that reads
  them can use the service instead of MapLibre.
- The sample carries a ThinkGeo Cloud key for evaluation. To use your own, sign up at
  https://cloud.thinkgeo.com and replace the key in `wwwroot/index.html`.

## Run it in Docker

From this folder:

```
docker build -f WebApiSample/Dockerfile -t thinkgeo-webapi-quickstart .
docker run --rm -p 8080:8080 thinkgeo-webapi-quickstart
```

then open http://localhost:8080. ThinkGeo checks its license when the image is built; see
[Build Servers, CI and Containers](https://docs.thinkgeo.com/products/misc/license-guide-v15/#build-servers-ci-and-containers)
for passing your key to the build, and the
[Deployment Guide](https://docs.thinkgeo.com/products/web-maps/deployment-guide/#docker) for
running on Linux.

## Build it step by step

The guide that builds this project from an empty Web API project is at
https://docs.thinkgeo.com/products/web-maps/quickstart/ (the WebAPI tab).
The [How Do I samples](../../samples/web-api) show what else the service can do.
