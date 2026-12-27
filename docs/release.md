## FlowMerge 1.3.0 for Windows x64

**[Download the Windows installer](https://github.com/feds1337/FlowMerge/releases/download/v1.3.0/FlowMerge-Setup-x64.msi)** · [User guide](https://github.com/feds1337/FlowMerge/blob/v1.3.0/docs/guide.md)

### Startup and tray controls

Open **Settings** from the dashboard, the tray menu or with **Ctrl+,**. Start with Windows is off by default. If enabled, FlowMerge opens in read-only mode at sign-in. It can start in the tray without opening a window. Select **Enable controls** to request administrator access before changing network settings.

- Close the window to the tray without interrupting active connections. Choose **Quit** from the tray menu to exit.
- Control address masking, daily update checks and update notifications independently.
- Keep the selected chart interval across launches. The outer window now has rounded corners, including when a dialog is open.

### Verify the download

The MSI, dashboard and network worker have timestamped, self-signed Authenticode signatures. Windows may still warn about an unknown publisher. Check the download against **SHA256SUMS.txt**. The [verification guide](https://github.com/feds1337/FlowMerge/blob/v1.3.0/docs/guide.md#verify-the-signature) includes the certificate fingerprint.

Close FlowMerge before installing the MSI. In-app updates still use the signed manifest and standalone EXE. Neither installation nor sign-in activates a VPN or load balancing.
