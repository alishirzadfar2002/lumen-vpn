<p align="center">
  <img src="LumenVPN-Logo.png" alt="Lumen VPN Logo" width="128" />
</p>

<h1 align="center">Lumen VPN</h1>

<p align="center">
  A lightweight, modern Windows VPN client powered by <strong>sing-box</strong> and <strong>Xray-core</strong>, featuring a native WebView2 Glass/Matte interface, system-level Kill Switch, Windows Tunnel mode, and app/domain split tunneling.
</p>

<p align="center">
  <a href="https://github.com/alishirzadfar2002/lumen-vpn/releases/tag/v0.6.0"><img src="https://img.shields.io/badge/version-0.6.0-2979c9?style=flat-square" alt="Version 0.6.0"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078d4?style=flat-square" alt="Windows 10/11 x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-16836d?style=flat-square" alt="License GPL-3.0"></a>
  <img src="https://img.shields.io/badge/engines-sing--box%20%2B%20Xray--core-8057ca?style=flat-square" alt="Engines: sing-box + Xray-core">
</p>

---

## Highlights

- **Dual Routing Modes** — Connect via **Windows System Proxy** (no administrator privileges required) or switch to **Windows Tunnel** mode for full-system routing of apps that ignore the system proxy.
- **System-Level Kill Switch** — Blocks outbound non-VPN and plaintext DNS traffic while connected or reconnecting, while keeping loopback, DHCP, local network, and bypassed apps reachable.
- **App, Service & Domain Bypass (Split Tunneling)** — Route selected Windows applications, services, and domains (including subdomains) directly without going through the VPN.
- **Broad Protocol Support** — Powered by unmodified `sing-box` and `Xray-core` engines:
  - **VLESS** (including TLS / REALITY and Xray post-quantum `mlkem768x25519plus` outbounds)
  - **VMess**
  - **Trojan**
  - **Shadowsocks**
  - **Hysteria2**
  - **TUIC**
- **Subscriptions & Config Management** — Import subscription URLs with automatic scheduled refresh, paste config URIs or JSON directly, favorite/rename profiles, search, and sort by real end-to-end **HTTPS 204** latency.
- **Modern Customizable UI** — Built with a crisp WebView2 interface supporting **Light / Dark / System** themes, **Glass** and **Matte** finishes, preset and custom accent colors, and system tray integration.
- **Security-First Design** — Local server vault and settings are encrypted with Windows **DPAPI** (`CurrentUser`), engine processes are supervised with Windows **Job Objects**, WebView2 enforces a strict Content Security Policy, and Windows proxy settings are safely recovered on exit or crash.

---

## Download (v0.6.0)

Download the latest Windows x64 build from the [**Releases page**](https://github.com/alishirzadfar2002/lumen-vpn/releases/tag/v0.6.0):

| Package | Description | SHA-256 |
| --- | --- | --- |
| **`LumenVPN-0.6.0-Setup-x64.exe`** | Standard per-user Windows installer (Start Menu & optional Desktop shortcut, no admin required) | `5ffa06cf609e257b2826db9fa37c2acfc8f4d78e8a33891e038dc505ecb98357` |
| **`LumenVPN-0.6.0-Portable-x64.zip`** | Portable archive — extract and run `LumenVPN.exe` directly without installing | `c8ca3fc6ccc8f212afdac77f8039665d659b6ab207aec292498139904b99d66f` |

### Requirements

- **OS:** Windows 10 or Windows 11 (64-bit / x64)
- **Runtime:** .NET Framework 4.8+ and Microsoft Edge WebView2 Runtime (pre-installed on Windows 11 and modern Windows 10)
- **Privileges:** Standard user for System Proxy mode; Administrator prompt (UAC) only when enabling **Windows Tunnel** or **Kill Switch**

---

## Quick Start

1. **Install or Extract:** Run `LumenVPN-0.6.0-Setup-x64.exe` (or extract `LumenVPN-0.6.0-Portable-x64.zip` and launch `LumenVPN.exe`).
2. **Add Servers:** Open **Configs → + Add** and choose **Add subscription** (HTTPS subscription link) or **Add config** (single URI, Base64 list, or JSON).
3. **Test Latency:** Click **Test servers** to measure real HTTPS 204 latency through each server and sort by **Latency ↑**.
4. **Connect:** Select a profile and click **Connect** on the **Home** screen.
5. **Optional Protection:** In **Settings**, enable **Kill switch**, **Windows tunnel**, or **Bypass apps & services** as needed.

> **Note:** Closing the window minimizes Lumen VPN to the system tray when tray mode is enabled. Use **Exit** from the tray icon menu to quit completely.

---

## Building from Source

Lumen VPN compiles directly using the Windows x64 .NET Framework C# compiler (`csc.exe`) and packages with NSIS — no Visual Studio installation is required.

### Prerequisites

- Windows x64 with .NET Framework 4.8 (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`)
- [NSIS](https://nsis.sourceforge.io/) (`makensis.exe`)
- Official pinned archives (verified by SHA-256 inside `Build.ps1`):
  - `Microsoft.Web.WebView2` NuGet package (`1.0.4314.35`)
  - `sing-box-1.15.0-alpha.16-windows-amd64.zip`
  - `Xray-windows-64.zip` (`26.11.9`)

### Build Command

```powershell
.\Build.ps1 `
  -MakeNsis "C:\Program Files (x86)\NSIS\makensis.exe" `
  -WebViewPackage "path\to\microsoft.web.webview2.1.0.4314.35.nupkg" `
  -CoreArchive "path\to\sing-box-1.15.0-alpha.16-windows-amd64.zip" `
  -XrayArchive "path\to\Xray-windows-64.zip"
```

### Running Tests

```powershell
.\tests\Run.ps1 `
  -Core "path\to\sing-box.exe" `
  -Certificate "path\to\local-test.pfx" `
  -Scratch "path\to\scratch-dir" `
  -WebViewSdk "path\to\webview2-sdk"
```

---

## Third-Party Engines & Notices

Lumen VPN bundles unmodified upstream binaries and follows their respective licenses (see [Engine-Notices.txt](Engine-Notices.txt)):

- **sing-box** (`v1.15.0-alpha.16`, including `libcronet.dll`) — GNU GPL v3.0 ([SagerNet/sing-box](https://github.com/SagerNet/sing-box))
- **Xray-core** (`v26.11.9`) — MPL-2.0 ([XTLS/Xray-core](https://github.com/XTLS/Xray-core))
- **Microsoft Edge WebView2 SDK** — Microsoft Software License Terms
- **Inter Variable Font** — SIL Open Font License 1.1 ([web/Inter-OFL.txt](web/Inter-OFL.txt))

---

## License

This project is licensed under the **GNU General Public License v3.0** — see the [LICENSE](LICENSE) file for details.
