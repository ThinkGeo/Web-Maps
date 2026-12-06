# Quick Start: a ThinkGeo map in a Blazor app

`BlazorSample` is the finished project of the Blazor quick start: a Blazor Server page with a
`MapView` that shows the ThinkGeo Cloud Light basemap, and the world's capitals cut into vector
tiles on the server and drawn in the browser.

<img src="assets/quick_start_zoom.webp" width="560" alt="The finished quick start: the world's capitals over the base map, zooming in to Europe and back out">

## Run it

- .NET 10 SDK.
- Open `BlazorSample.sln` in Visual Studio and press F5, or run
  `dotnet run --project BlazorSample/BlazorSample.csproj` and open the address it prints.
- The map is all in `Components/Pages/Home.razor`. Its C# runs on the server and the browser
  draws the map, so the page needs `@rendermode InteractiveServer`: without it the map stays
  empty.
- The sample carries a ThinkGeo Cloud key for evaluation. To use your own, sign up at
  https://cloud.thinkgeo.com and replace the key in `Home.razor`.

## In Blazor WebAssembly

The same `MapView` also runs in the browser with Blazor WebAssembly; what changes is where the
data comes from. [Blazor WebAssembly](https://docs.thinkgeo.com/products/web-maps/quickstart/#blazor-webassembly)
at the end of the quick start builds this map that way, and the
[WebAssembly sample](../../samples/blazor/WebAssemblySample) shows more.

## Build it step by step

The guide that builds this project from an empty Blazor Web App is at
https://docs.thinkgeo.com/products/web-maps/quickstart/ (the Blazor tab).
The [How Do I samples](../../samples/blazor/HowDoISample) show what else the map can do.
