# Testing an unpublished LibMtpSharp in legimi.mobile (local NuGet feed)

legimi.mobile restores `LibMtpSharpStandardMacOS` from NuGet (version pinned in `Directory.Packages.props`). To build
the app against a version that is not on `nuget4-dev` yet, pack it into a folder and point NuGet at that folder for this
one package.

## 1. Pack

```bash
cd LibMtpSharp                      # branch with the changes, e.g. sprint206_45333
dotnet build src/LibMtpSharpStandardMacOS -c Release --no-incremental
dotnet pack  src/LibMtpSharpStandardMacOS -c Release --no-build -o ~/LocalNuget
```
`--no-incremental` matters: an incremental build can skip the nuspec step and pack stale binaries.
The version comes from `<Version>` in `src/LibMtpSharpStandardMacOS/LibMtpSharpStandardMacOS.csproj`.

## 2. Point legimi.mobile at the folder (local change, never commit it)

In `legimi.mobile/NuGet.config` add a source and map only this package to it. With `packageSourceMapping`, the specific
pattern wins over `*`, so this package comes only from the local folder and everything else as before:

```xml
<packageSources>
  ...
  <add key="local-nuget" value="/Users/<you>/LocalNuget" />
</packageSources>
<packageSourceMapping>
  ...
  <packageSource key="local-nuget">
    <package pattern="LibMtpSharpStandardMacOS" />
  </packageSource>
</packageSourceMapping>
```
Make sure `Directory.Packages.props` asks for the version you packed.

## 3. Clear the cached copy, then build

NuGet caches a package by id + version and never re-downloads it. Every time you re-pack the same version:
```bash
rm -rf ~/.nuget/packages/libmtpsharpstandardmacos/<version>
cd legimi.mobile
dotnet build Platform/src/Mobile/Legimi.Client.Mac/Legimi.Client.Mac.csproj -f net10.0-maccatalyst
```
If the app still shows old behaviour, also remove `Platform/src/Mobile/Legimi.Client.Mac/obj/Debug/net10.0-maccatalyst`.

## 4. Before merging

Publish the package to `nuget4-dev` (CI cannot see your folder), revert the `NuGet.config` change, and bump the
version if a package with the same version was ever published or shared with different content.
