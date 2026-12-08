# AGENTS.md (thinkgeo-web-maps)

Repository root: `.`

## 1) Path Convention

- Use repository-relative paths in this file and command examples.

## 2) Common Solutions

- `quick-start-guide/QuickStartGuide_Blazor/BlazorSample.sln`
- `quick-start-guide/QuickStartGuide_WebAPI/WebApiSample.sln`
- `samples/blazor/HowDoISample/ThinkGeo.UI.Blazor.HowDoI.sln`
- `samples/blazor/WebAssemblySample/ThinkGeo.UI.Blazor.WebAssembly.Sample.sln` (needs the `wasm-tools` workload)
- `samples/web-api/HowDoISample/ThinkGeo.UI.WebApi.HowDoI.csproj`

## 3) Main Areas

- Blazor quick starts and samples
- Web API quick starts and samples

## 4) Typical Validation

- Build the affected solution.
- Run the sample and verify map tile/layer requests and UI interactions in browser.

## 5) Release Tags

- A release tag is the plain version number, without `v`: `15.1.0`, not `v15.1.0`. It matches the ThinkGeo package version and the thinkgeosdk tags.
- It is an annotated tag (`Finish 15.1.0`) on master's `Finish 15.1.0` merge, as git-flow's release finish makes it.
- Older tags with `v` are not renamed.
