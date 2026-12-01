# Security Policy

## Reporting a vulnerability

Report suspected vulnerabilities privately through the repository's **Security** tab with **Report a vulnerability**. Do not open a public issue or pull request with exploit details. If GitHub does not offer private reporting to you, send a private message to a moderator in the Stratum Community Discord asking for a secure reporting route. Do not share exploit details until maintainers provide one.

The maintainers will acknowledge a report, investigate it, and coordinate a fix and disclosure with the reporter. Do not include credentials, personal data, or unrelated mod source in a report.

## Supported versions

The [compatibility matrix](docs/compatibility.md) is the current source for tested and best-effort Vintage Story versions and platforms. Use the latest Pharos release for security fixes. The project has not yet adopted a long-term support schedule; see [the open support-policy proposal](https://github.com/Zaldaryon/Pharos/issues/289).

## Scope and limitations

Report vulnerabilities in Pharos code, packages, and documented tooling. The managed mod sandbox blocks common file, network, process, and secret-environment operations, but it is not an operating-system security boundary. Do not use it as isolation for untrusted mods. Use a separate container or runner without credentials for untrusted code. See [the sandbox security notes](docs/policies/security.md).

Vintage Story, third-party mods, and their dependencies have separate security contacts. A Pharos test that connects to a remote server uses the endpoint supplied by the test author.
