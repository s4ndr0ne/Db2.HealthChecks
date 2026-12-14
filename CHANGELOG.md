# Changelog

All notable changes to this project are documented here.

## 1.2.0

- Fixed timeout classification so provider-originated cancellations are not reported as timeouts.
- Added a hard timeout guard for asynchronous probe operations, including late async factory completions.
- Fixed a timeout race that could leak connections when an asynchronous factory completed after the probe had already returned.
- Avoided replacing successful probe results when connection disposal fails.
- Hardened default Db2 provider discovery and connection creation.
- Added `AsyncConnectionFactory` for asynchronous, cancellable connection creation.
- Snapshotted options and tags at registration time.
- Switched cache expiration to a monotonic clock.
- Added tests for cache expiration/failure/concurrency, timeout edge cases, provider factories, and the `netstandard2.0` runtime asset.
- Added package consumer validation, centralized package versions, NuGet vulnerability gating, and pinned CI actions.
- Upgraded NuGet dependencies to their latest compatible versions and migrated the test projects to xUnit v3.

## 1.0.0

- Removed OS-conditional IBM provider references from the library package.
- Added `netstandard2.0` + `net8.0` + `net10.0` multi-targeting.
- Added `Db2HealthCheckOptions`.
- Added configurable health check timeout and command timeout.
- Added configurable failure status, tags, and result descriptions.
- Added DI-friendly `DbConnection` factory support.
- Added optional `DbProviderFactory` support.
- Added logging hooks.
- Added SourceLink, deterministic build, analyzers, and package metadata.
- Added unit tests for registration, success, failure, and validation paths.
