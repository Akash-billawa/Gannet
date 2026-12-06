## Summary

<!-- What changed and why. Link the issue being fixed. -->

## Verification

<!-- Commands you actually ran and their results. -->

- [ ] `dotnet build Gannet.sln -c Release` (warning-free)
- [ ] Relevant .NET tests run (full suite before opening the PR where practical)
- [ ] `node --test "extension/*.test.mjs"` if the connector changed
- [ ] `flutter analyze` and `flutter test` if `android-app/` changed
- [ ] Documentation and links updated where behaviour or setup changed

## Checklist

- [ ] No secrets, keys, local databases, logs, personal data or third-party binaries included
- [ ] No new external service, telemetry channel or startup network call (Gannet is local-first)
- [ ] User-facing strings added to every catalog in `local/`
- [ ] Third-party notices updated if a component or version changed
