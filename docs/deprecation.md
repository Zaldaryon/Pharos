# Deprecation and package support policy

This policy describes how Pharos phases out public APIs and packages. Package and API changes still follow [Semantic Versioning](versioning.md).

## Public APIs

New public APIs scheduled for removal must use `[Obsolete]` with a unique diagnostic ID in the `PHAROSOBS###` range and a `UrlFormat` that points to the matching entry on this page. The message must name the replacement and target release. Keep the obsolete API available for at least one minor release after the warning ships. Remove it only in a major release.

APIs deprecated before 1.0 are scheduled for removal in 1.0. Do not remove them until the 0.x migration guide and `pharos migrate` tool can rewrite supported uses. Those deliverables are tracked in [issue #287](https://github.com/Zaldaryon/Pharos/issues/287). The migration guide must list each removed API, its replacement, and any behavior change.

Existing 0.x `[Obsolete]` annotations predate this policy and do not consistently carry diagnostic IDs or links. Their message text is not a reliable removal schedule. Before 1.0, audit them against the migration guide and assign each a stable diagnostic ID, URL, replacement, and removal version. Do not remove an API based only on an old message that names a release which has already shipped.

## Package support

During the 0.8 release line, `Zaldaryon.Pharos.XUnit` is the stable xUnit v2 package. `Zaldaryon.Pharos.XUnit.V3` is a preview package and is not the default. `Zaldaryon.Pharos.AtlasCompat` also depends on xUnit v2.

When xUnit v3 becomes the default in 1.0, `Zaldaryon.Pharos.XUnit` will contain the v3 integration and the v2 integration will move to `Zaldaryon.Pharos.XUnit.V2`. `AtlasCompat` will remain v2-only and frozen for features. The v2 package and `AtlasCompat` will receive security and critical fixes for 12 months after the 1.0 release makes v3 the default.

The exact end-of-support date cannot be set until the stable v3 package has a release date. The 1.0 release notes must record the 1.0 release date and the calculated end-of-support date, 12 months later. At the end of the support window, mark the retired packages deprecated in NuGet with their replacements and migration link, then unlist them.

## 1.0 release work

The 1.0 release must remove the 0.x-deprecated APIs only after the migration guide and tool are available. It must also switch the xUnit package IDs, publish the package support dates, set NuGet deprecation metadata, and enforce the removal schedule in the release workflow.

This document records the policy. The package switch, API removals, NuGet metadata, deprecation analyzer, and release-workflow gate still need implementation before the 1.0 transition. The current v0.8 package IDs and support state remain unchanged.
