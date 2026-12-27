# Contributing to FlowMerge

Start with a Windows x64 checkout. Use Go 1.27, PowerShell 7.3 or later and .NET Framework 4.8. The build scripts use the x64 .NET Framework compiler and WPF.

## Code map

| Path | Responsibility |
| --- | --- |
| [desktop](desktop) | WPF dashboard, graph, tray, local preferences and update controls |
| [cmd/flow](cmd/flow) | Session controller, adapter reports, mode changes and update commands |
| [internal/engine](internal/engine) | Connection scheduling and traffic accounting |
| [internal/nics](internal/nics) and [internal/tun](internal/tun) | Adapter discovery and route management |
| [internal/flowvpn](internal/flowvpn) | WireGuard profile validation, storage and service control |
| [internal/flowupdate](internal/flowupdate) and [cmd/flow-sign](cmd/flow-sign) | Release verification and offline signing |
| [scripts](scripts) | Driver download, installer packaging and release automation |

The Go module retains the upstream import path. Use English for code, documentation and default UI strings. Add Russian translations in [desktop/ru.json](desktop/ru.json). Preserve format placeholders and the spacing of any message fragments.

## Checks

```powershell
go mod verify
.\desktop\build.ps1 -Test
.\desktop\build.ps1 -Preview
.\scripts\installer.ps1
git diff --check
```

The test build runs Go vet and unit tests. Preview mode launches the worker in read-only monitoring mode, then uses synthetic data for the dashboard states. It checks language switching, address masking, chart intervals, standby, VPN route and handshake states, update formatting, all four window corners and settings synchronization. Preview never registers the app for startup. Test mode switching separately on a machine where a connection drop is acceptable.

For visual changes, check the settings drawer in both languages. Test **Transparency** and **Animations** independently, then try reduced motion in Windows. Verify that hovering over the chart shows recorded samples at each time range. Minimize to the tray and restore the window to check that animations stop and the graph catches up.

Use only synthetic dashboard and settings captures in public documentation. Keep local addresses, profiles, tokens and signing material out of screenshots, logs, issues and commits.

## Measuring scheduling overhead

```powershell
go test ./internal/engine -run '^$' -bench BenchmarkSchedule -benchmem -count 3
```

FlowMerge caches idle TCP counts at sampling time so selecting a link does not scan every established flow. This benchmark measures scheduler overhead with simulated adapters. Use repeated multi-connection transfers on independent links to measure actual throughput.

## Pull requests

Explain the behavior you changed, list the checks you ran and include a synthetic screenshot for visual changes. For networking changes, describe how the application recovers if an adapter or service disappears. For release work, follow [the maintainer guide](docs/publishing.md).
