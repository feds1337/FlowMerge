# Publishing a Windows release

Local builds need no publisher credentials. Follow [the build instructions](../README.md#build-from-source) to create an unsigned MSI and standalone executable. The steps below are for maintainers of the update channel.

## Prepare

1. Use Windows x64, .NET Framework 4.8 with WPF, Go 1.27, PowerShell 7.3 or later, Git and the [GitHub CLI](https://cli.github.com/).
2. Increment `version` in `desktop/release.json`. Use three numeric fields and a matching tag, such as `1.2.0` and `v1.2.0`. Preserve the MSI upgrade code and the published verification key.
3. Update [the changelog](../CHANGELOG.md) and [release notes](release.md), including the versioned links.
4. Run the [test checklist](../CONTRIBUTING.md#checks). Use only the synthetic `dist/merge.png` for `docs/dashboard.png`. Never upload the local monitor capture or any private configuration.
5. Commit and push to `main`. Sign in with `gh auth login` as the repository owner before using the publish switch.

## Build and sign

```powershell
.\scripts\release.ps1
```

The script checks the pinned public key, runs tests and builds the EXE and MSI. The installer script downloads WiX 3.14.1 from the pinned WixSharp binary package, verifies the archive hash, creates the artwork and runs MSI validation. Tools stay under `dist/setup`.

| Asset | Purpose |
| --- | --- |
| `FlowMerge-Setup-x64.msi` | Primary Windows installer |
| `FlowMerge.exe` | Standalone launcher and in-app update payload |
| `flowmerge.json` | Repository, version, size and SHA-256 of the EXE |
| `flowmerge.sig` | Ed25519 signature over the exact manifest bytes |
| `SHA256SUMS.txt` | Download checksums for the EXE and MSI |

The Ed25519 manifest covers the signed EXE. Authenticode covers the worker, dashboard and installer separately. Keep the asset names and case unchanged. The launcher checks signatures and file integrity again before running a saved update.

## Windows signing

Install the Windows SDK and use its x64 SignTool. Provide a code signing certificate from the current user’s Personal store. Set `$thumbprint` to its Windows certificate thumbprint and `$tool` to the path of SignTool. No private key or password belongs in the source tree.

The release script signs the worker before embedding it in the dashboard, signs the dashboard before packaging and signs the MSI before computing release hashes. It requests SHA-256 timestamps from DigiCert. For this project's self-signed builds, add `-AllowSelfSigned` explicitly, disclose the trust limitation and verify the signatures with the pinned project certificate. This does not modify Windows trust. Use a publicly trusted certificate for verified publisher identity.

## Publish

```powershell
.\scripts\release.ps1 -Publish -CertificateThumbprint $thumbprint -SignTool $tool
```

This command rebuilds the artifacts from a clean checkout whose commit matches GitHub’s `main`. It publishes a stable release and compares the sizes and digests of all five assets against that build. Do not mix artifacts from different runs. If a version already exists, inspect the release and publish a higher version for corrections.

Check the MSI link from the README and the update check from a previous version. Confirm that the new build reports no newer stable release.

## Publisher key

The signing seed is protected by Windows DPAPI in `%LOCALAPPDATA%\FlowMergePublisher\release.key.dpapi`. Keep the Windows account and its DPAPI recovery material backed up securely. Losing the key requires a manual migration to a new trusted build.

For a separate channel, use a different Windows user and run `go run ./cmd/flow-sign init` once. Copy only the printed public key into `desktop/release.json` and set `repo` to `OWNER/FlowMerge`. Update the release links. For side-by-side installations, change the product identity, MSI component and upgrade GUIDs, filesystem locations, mutexes and service names.
