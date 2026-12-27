# FlowMerge

Use Ethernet and a phone hotspot together for parallel downloads, or route IPv4 and IPv6 through one WireGuard tunnel. FlowMerge puts both controls and a live traffic graph in a single Windows dashboard.

**[Download the Windows x64 installer](https://github.com/feds1337/FlowMerge/releases/latest/download/FlowMerge-Setup-x64.msi)** · [Release notes](https://github.com/feds1337/FlowMerge/releases/latest) · [User guide](docs/guide.md) · [Build from source](#build-from-source)

![FlowMerge showing two active links, their traffic shares and a 60-second speed graph with example data](docs/dashboard.png)

## Get started

1. Install **FlowMerge-Setup-x64.msi** on Windows 10 or 11 x64 with .NET Framework 4.8. Close any running copy of FlowMerge first.
2. Open **FlowMerge** from Start. Windows requests administrator access for network routing and service management.
3. Choose a mode. If net-merge is running, FlowMerge asks before closing it. Switching modes may interrupt active connections.

| Goal | What to do |
| --- | --- |
| Download several files over two independent links | Connect both adapters and select **Combine links**. Check **Traffic share** while the downloads run. |
| Keep a game or call responsive | Enable **Game mode** while balancing. FlowMerge steers new downloads to another link when possible. |
| Route traffic through a VPN | Install [WireGuard for Windows](https://www.wireguard.com/install/), choose **Import .conf** and select **Connect VPN**. Wait for **VPN connected**. |

**One TCP connection stays on one adapter.** A single transfer may use several connections, depending on the application and server. Two connections to the same router can share a bottleneck.

**Balancing and VPN are separate modes.** WireGuard pauses balancing. Traffic may travel directly before a tunnel connects, during a switch or after the service stops. See [routing and recovery](docs/guide.md#wireguard) before relying on the VPN.

## Customize the dashboard

The solid line shows downloads. The dashed line shows uploads. FlowMerge starts with a solid black background. Under **Settings → Appearance**, you can turn on **Transparency** or turn off **Animations**. FlowMerge respects the Windows reduced motion setting.

- Choose **15s**, **30s** or **60s**. Hover over the graph to read both rates at a recorded sample. The graph includes traffic from all apps on the physical adapters.
- Use **Hide IPs** before sharing a screenshot. This masks adapter addresses and the VPN endpoint in the dashboard.
- Switch between English and Russian with **RU** or **EN**. The dashboard remembers your preference.

## Startup and tray settings

Press **Ctrl+,** or select **Settings** in the title bar or tray menu to open the settings drawer. Enable **Start with Windows** to monitor traffic after sign-in. You can also start in the tray, keep connections active when you close the window and manage update notifications. Preferences save automatically.

Sign-in monitoring runs without requesting administrator access. To change routing, choose **Enable controls** and approve the Windows prompt. FlowMerge never starts a VPN or load balancing just because you signed in.

![FlowMerge settings drawer with appearance, startup, privacy and update controls](docs/settings.png)

## Install and update

The MSI adds a Start menu shortcut, an optional desktop shortcut and a Windows uninstall entry. The [standalone executable](https://github.com/feds1337/FlowMerge/releases/latest/download/FlowMerge.exe) remains available for existing installations and the in-app updater.

**Updates** checks GitHub Releases once a day by default. You decide when to install. The updater verifies an Ed25519 signature over the release manifest, then checks the downloaded executable against its size and SHA-256. The MSI, dashboard and worker also carry timestamped, self-signed Authenticode signatures. Windows may warn about the publisher. [Check the certificate fingerprint](docs/guide.md#verify-the-signature). Compare your download with [SHA256SUMS.txt](https://github.com/feds1337/FlowMerge/releases/latest/download/SHA256SUMS.txt).

## Build from source

Use Windows x64, PowerShell 7.3 or later, Go 1.27 and .NET Framework 4.8 with WPF. Run these commands in the repository root.

```powershell
.\desktop\build.ps1 -Test
.\scripts\installer.ps1
```

The outputs are `dist\FlowMerge.exe` and `dist\FlowMerge-Setup-x64.msi`. The scripts verify Wintun and fetch a pinned WiX toolset into the build folder. No publisher key is required for local builds.

[Architecture and tests](CONTRIBUTING.md) · [Publishing a release](docs/publishing.md) · [Changelog](CHANGELOG.md)

## Credits

FlowMerge is an independent Windows fork of [net-merge 0.4.7](https://github.com/net-merge/net-merge/tree/e775c7d58e0ecaff4e8ecf7a1d84e7fd109284ae) by Rohit Mahto. This fork adds the WPF dashboard, WireGuard controls, standby logic, scheduler changes and signed update manifests.

[MIT license](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md)
