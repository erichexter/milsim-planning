# Tracking contract test (#1306)

Runs Planning's `TrackingApiClient` against the real `FieldCoord.Api` and against the fake the Send tests use.

Run it:

    milsim-platform/tools/fetch-tracking.sh
    cd milsim-platform/src && dotnet test MilsimPlanning.TrackingContract.Tests

- The real server is the airsoft-app commit in `TrackingPin.cs`. It runs in this process over its own Testcontainers Postgres. It binds no port and never touches the live Tracking service.
- To move the pin, change `TrackingPin.Sha`, run the test, and fix Planning or the fake in the same PR.
- The project is not in `milsim-platform.slnx`, so a normal build does not need the Tracking source.
- CI: `.github/workflows/tracking-contract.yml`. It runs only when the client, the fake or this project changes.
