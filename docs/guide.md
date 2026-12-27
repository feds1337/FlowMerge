# Using FlowMerge on Windows

## Install or upgrade

Download [FlowMerge-Setup-x64.msi](https://github.com/feds1337/FlowMerge/releases/latest/download/FlowMerge-Setup-x64.msi) for Windows 10 or 11 x64. The dashboard needs .NET Framework 4.8. To check a download, run the following command in the download folder and compare the result with the checksum published **on the same release**.

```powershell
Get-FileHash .\FlowMerge-Setup-x64.msi -Algorithm SHA256
```

Close any running copy of FlowMerge. Run the MSI, optionally select **Add a desktop shortcut**, and select **Install**. The installer places the application under `%ProgramFiles%\FlowMerge` and adds a Start menu entry. It leaves existing network settings and profiles alone.

Already using a standalone copy? Exit the old copy, install the MSI and launch from Start under the same Windows account. Your saved profile stays in place. The MSI leaves standalone copies in their original locations. Use the Start menu shortcut from now on.

Administrator access is required to manage routes and services. **Minimize** keeps the program running in the system tray. Select its tray icon to restore the window. By default, **Close** asks before disconnecting an active mode and exiting.

## Appearance

Press **Ctrl+,** or select **Settings** in the title bar or tray menu. The drawer opens on the right. Changes apply immediately and are saved for your Windows account. Press **Esc** to close the drawer.

- **Transparency** lets the desktop show through the dark background. The background is opaque by default.
- **Animations** controls transitions in panels, switches, the time range selector and the live chart. Motion stops when you hide the window. FlowMerge respects the Windows reduced motion setting.

These controls work independently. For example, you can keep the translucent panels and turn off motion.

## Startup and tray settings

| Option | Behavior |
| --- | --- |
| Start with Windows | Off by default. Adds a per-user Windows startup entry for monitoring only. Turn it off here to remove that entry. |
| Start in the system tray | Available when startup is enabled. Click the tray icon to open the dashboard. |
| Close to tray | Keeps your current connections running when you close the window. Choose **Quit** in the tray menu to stop and exit. |
| Hide network addresses | Masks the addresses and VPN endpoint displayed in the dashboard. The toolbar shortcut controls the same preference. |
| Check for updates daily | Controls the same daily check as the checkbox under **Updates**. Installation always requires your choice. |
| Update notifications | Shows a tray notification for an available update. Network warnings remain enabled. |

A sign-in session shows adapter activity without changing routes or checking VPN status. Select **Enable controls** and approve the Windows administrator prompt to open the full dashboard, then choose a network mode. The chart remembers its 15, 30 or 60 second window.

If startup is enabled but Windows has disabled the entry, check **Settings → Apps → Startup** in Windows. Before moving a standalone executable, turn off its startup entry. Enable startup again from the new location.

## Verify the signature

The 1.4.0 installer, application and worker have SHA-256 Authenticode signatures with DigiCert timestamps. The project uses a self-signed certificate. Windows does not automatically trust this publisher, and SmartScreen can still show a warning. The timestamp confirms when the file was signed. It does not certify the publisher's identity.

Use PowerShell 7 in the download directory to inspect the public certificate.

```powershell
$signature = Get-AuthenticodeSignature .\FlowMerge-Setup-x64.msi
$signature.SignerCertificate.GetCertHashString('SHA256')
$signature.TimeStamperCertificate.Subject
```

The expected **certificate** SHA-256 fingerprint for 1.3.0 and 1.4.0 is `3780C4EF2FBA165CD868E566EE3C3FDDF805256FE583FF5D7D621C3895E47DFA`. Also compare the **file** checksum with the matching release. Do not install the project certificate as a trusted root or disable Windows security checks.

## Combine two connections

A useful first test is a wired broadband connection plus a phone sharing mobile data over USB. Both need internet access. Mobile data charges may apply.

1. Confirm that the dashboard lists both adapters.
2. Choose **Combine links**. If net-merge is running, FlowMerge offers to stop it. Its startup preference stays unchanged.
3. Start a multi-connection download. Watch the two rows under **Network adapters**. The scheduler assigns new connections according to load and link speed, so the split can be uneven.
4. Choose **Stop balancing** to return to normal Windows routing.

A single TCP stream stays on one link. Some services ask you to sign in again when traffic arrives from different public addresses. For a speed comparison, repeat the same parallel download with each link separately and with both enabled.

### Game mode and standby

**Game mode** tries to keep new downloads off the adapter carrying a game or call. It applies during balancing and resets on exit.

With fewer than two usable links, the engine waits for 12 quiet samples before pausing. A quiet sample is below 50,000 bytes per second of balanced traffic, or zero traffic in Game mode. After three consecutive samples with two usable links, balancing resumes. The engine waits at least 30 seconds between automatic switches.

### Reading the numbers

The solid line shows download speed and the dashed line shows upload speed. Choose **15s**, **30s** or **60s** to change the time range. The graph samples physical adapter counters once a second and includes traffic from other apps. Each new sample briefly scrolls into view. Hover over a point to read the recorded download and upload rates for that second.

The graph and adapter table use Mbps. Large totals switch to Gbps. **Connections** counts flows handled by the balancer. **Traffic share** uses each adapter’s current download plus upload divided by the combined rate. A dash means there is no traffic to divide or no applicable connection count.

**Hide IPs** masks the adapter addresses, their tooltips and the server endpoint on the main panel. Adapter names remain visible. Review the screen before sharing it. The privacy setting and interface language are saved for this Windows user.

### Network changes

While balancing, the engine checks internet reachability with TCP connections to Cloudflare and Google. It can temporarily disable IP forwarding and WeakHostSend on an adapter, which may affect internet sharing. A normal stop restores those settings. If NetSetupSvc is disabled, the engine can change its startup type to Manual to create a virtual adapter.

## WireGuard

Install [WireGuard for Windows](https://www.wireguard.com/install/) separately. Balancing and VPN use different routing policies. Starting one stops the other.

1. Disconnect any other WireGuard tunnel. Choose **Import .conf** and select a single-peer configuration supplied by your VPN provider.
2. Choose **Connect VPN**. Wait for **VPN connected** before relying on the tunnel.
3. To return to Windows routing, choose **Disconnect VPN**. To switch back to balancing, use **Resume balancing** or **Combine links**.

The status checks both default routes on the FlowPersonal interface and a WireGuard handshake within the past 180 seconds. It cannot confirm reachability of every site or IPv6 support at the server. Direct traffic is possible during transitions and when a service stops. The [WireGuard routing rules](https://git.zx2c4.com/wireguard-windows/plain/docs/netquirk.md) may also restrict local network access.

### Profile requirements

Use UTF-8, up to 64 KiB. The importer accepts exactly one interface followed by one peer. Unknown directives, duplicate entries and scripts are rejected.

| Section | Required values |
| --- | --- |
| `[Interface]` | `PrivateKey`, one IPv4 and one IPv6 prefix in `Address`, and IP addresses in `DNS` |
| `[Peer]` | `PublicKey`, `AllowedIPs = 0.0.0.0/0, ::/0`, `Endpoint` with port, and `PersistentKeepalive` |

FlowMerge stores the profile at `%LOCALAPPDATA%\FlowMerge\profile.bin` using Windows DPAPI for your account. It leaves your original configuration file in place. Keep that file private. Disconnect the VPN before replacing the profile. If a private key has been exposed, replace it with your provider.

The app stages a separate encrypted service copy under `%ProgramFiles%\FlowTunnelData`, restricted to administrators and SYSTEM. A normal VPN disconnect removes that copy and the FlowPersonal service. This tunnel uses manual startup.

### If the VPN stops responding

If the server does not respond within 25 seconds, the dashboard shows a warning. An unreachable server can leave the machine without internet access. Select **Disconnect VPN** and check the profile and endpoint.

If the dashboard closes unexpectedly, the tunnel service can remain active. Reopen FlowMerge and disconnect. If the dashboard cannot open, check for **WireGuard Tunnel: FlowPersonal** in Windows Services. Only if this is your FlowMerge tunnel, you can [remove its service](https://git.zx2c4.com/wireguard-windows/plain/docs/enterprise.md) from an elevated PowerShell prompt.

```powershell
& "$env:ProgramFiles\WireGuard\wireguard.exe" /uninstalltunnelservice FlowPersonal
```

## Updates

Open **Updates** to check the latest stable GitHub release. You can turn off the automatic daily check there. The update request does not include the contents of your WireGuard profile.

**Download and install** verifies the signed manifest and the executable. Your active session continues running. Quit and reopen FlowMerge to use the new version. The launcher verifies the saved update under `%ProgramFiles%\FlowMerge\Updates` again before starting it. If verification fails, the original launcher remains available.

Windows lists the version installed by the MSI. An in-app update can make the dashboard version newer. To update the Windows installation record, install the latest MSI.

## Repair or uninstall

Turn off active modes and quit from the tray. Run the MSI again to repair the installation, or select **FlowMerge** under **Settings → Apps** to uninstall. The MSI tries to remove the current user’s matching startup entry on uninstall. The uninstaller leaves WireGuard, net-merge, your personal profile and separately downloaded updates in place. Remove standalone copies separately if you no longer need them.

To discard your saved profile, delete only `%LOCALAPPDATA%\FlowMerge\profile.bin` after disconnecting. Keep a backup if you will need it later. Other cleanup is optional. Check that no FlowMerge copies use the worker or update folders before removing them.
