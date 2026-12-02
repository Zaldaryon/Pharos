# Deprecation and package support policy

This policy describes how Pharos phases out public APIs and packages. Package and API changes still follow [Semantic Versioning](versioning.md).

## Public APIs

New public APIs scheduled for removal must use `[Obsolete]` with a unique diagnostic ID in the `PHAROSOBS###` range and a `UrlFormat` that points to the matching entry in the [deprecation catalog](deprecations.md). The C# compiler reports uses with that diagnostic ID and links to the replacement and target release. Keep the obsolete API available through at least one minor release that ships the warning. Remove it only in a major release.

APIs deprecated before 1.0 are scheduled for removal in 1.0. Keep them until the 0.x migration guide lists each removed API and its behavior changes, and `pharos migrate` can rewrite the supported uses. The guide and command are delivered with this policy; unsupported uses produce a manual migration report.

The 79 public 0.x API declarations scheduled for removal in 1.0 are listed in the catalog with stable IDs, replacements, source declarations, and a migration target. Their `PHAROSOBS###` diagnostics ship in 0.9, leaving a full minor release before 1.0 removal. Old 0.8 removal notices were corrected because 0.8 has shipped. Serialization-only constructors and the AtlasCompat shims are not part of this API-removal set: they remain required by test discovery or the package's migration support window.

The release workflow runs `scripts/check_deprecations.py` for the requested version. Before 1.0 it verifies that every catalog entry still exists and that its diagnostic is attached to the cataloged declaration. For 1.0 and later it fails while a scheduled declaration or obsolete diagnostic remains. Its package check also requires the xUnit v3 package to take the `Zaldaryon.Pharos.XUnit` ID, the v2 integration to use `Zaldaryon.Pharos.XUnit.V2`, and AtlasCompat to remain on xUnit v2. The 1.0 gate requires both the 0.9 tag and a published stable GitHub release in that minor line so users receive the warning window.

## Package support

During the 0.8 release line, `Zaldaryon.Pharos.XUnit` is the stable xUnit v2 package. `Zaldaryon.Pharos.XUnit.V3` is a preview package and is not the default. `Zaldaryon.Pharos.AtlasCompat` also depends on xUnit v2.

When xUnit v3 becomes the default in 1.0, `Zaldaryon.Pharos.XUnit` will contain the v3 integration and the v2 integration will move to `Zaldaryon.Pharos.XUnit.V2`. `AtlasCompat` will remain v2-only and frozen for features. The v2 package and `AtlasCompat` will receive security and critical fixes for 12 months after the 1.0 release makes v3 the default.

The exact end-of-support date cannot be set until the stable 1.0 release workflow starts. It captures that UTC calendar date as the 1.0 release date and renders an end-of-support date 12 calendar months later. At the end of the support window, mark all versions of the retired packages deprecated in NuGet with their replacements and migration link, then unlist them. NuGet package deprecation is set through the publisher's package management page; unlisting is a separate action. See Microsoft's [NuGet deprecation guidance](https://learn.microsoft.com/en-us/nuget/nuget-org/deprecate-packages) and [unlisting guidance](https://learn.microsoft.com/en-us/nuget/nuget-org/policies/deleting-packages).

## 1.0 release work

The 1.0 release must remove the 0.x-deprecated APIs only after the migration guide and tool are available. It must also switch the xUnit package IDs and publish the package support dates. NuGet deprecation metadata and unlisting happen when the support window ends, not at 1.0 publication.

The current 0.8 package IDs and support state remain unchanged. The migration command and 1.0 API removals are still prerequisites for passing the 1.0 release gate.
