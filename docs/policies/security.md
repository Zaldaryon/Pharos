# Security and supply chain

Pharos application code has no product usage telemetry client. CI and release workflows also set the .NET SDK and code coverage telemetry opt-out variables. The smoke integration checks run the client-server scenarios in a Linux network namespace with loopback enabled and no external network interface; one test mod attempts a non-loopback TCP connection and catches the sandbox exception to check that the CLI still fails the run. This does not audit telemetry behavior in the Vintage Story engine or third-party dependencies.

That check covers the scenario and packages used in the CI smoke test. It does not prove that every mod behaves safely, that native calls from an arbitrary mod are intercepted, or that Pharos never connects to a user-configured remote server. A Pharos command that targets a remote server uses the endpoint the user supplied.

The mod sandbox records and blocks common managed file, network, process, and secret-environment operations. It is not an operating-system security boundary. Run untrusted mod packs in a separate container or runner with no credentials mounted.

Each release `.nupkg` includes an SPDX 2.2 SBOM and GitHub build provenance; the same SBOM is also published separately. Symbol `.snupkg` files receive build provenance but do not contain an SBOM. The package workflow checks the expected contents of every NuGet and symbol package and confirms two consecutive package builds in the same job have matching contents. NuGet.org adds its repository signature on upload; the release workflow verifies that signature and compares the downloaded package with the built package, accounting for NuGet.org's signature metadata.

The release workflow builds packages with a read-only token. Separate jobs attest the packages, publish to NuGet.org with OIDC, and create the GitHub release. Those publishing jobs do not check out or build repository code.

Verify a downloaded package with `dotnet nuget verify --all <package.nupkg>` and its build provenance with `gh attestation verify <package.nupkg> -R Zaldaryon/Pharos`. The release also provides each SPDX file separately and includes the same SBOM inside its NuGet package.
