# API connectivity and January presentation setup

## 1. Architecture

| Layer | Role | Port / URL |
|---|---|---|
| ASP.NET Core API | Auth, planning, FR features | `http://0.0.0.0:5227` (local) |
| Node LAN proxy (`Scripts/dev-api-proxy.js`) | Phone-reachable forwarder → API | `0.0.0.0:5228` → `127.0.0.1:5227` |
| Expo app | Mobile UI | Uses `EXPO_PUBLIC_API_URL` |
| Metro (optional last resort) | Proxies `/api` and `/__health` to `:5227` | `:8081` |

Central helpers:

- `Scripts/api-env.js` — LAN pick, env file contents, presentation HTTPS rules
- `src/lib/apiConfig.js` — client URL resolution + connection vs auth messaging
- `src/config.js` — single `API_BASE_URL` export for all API clients
- `Scripts/start-smartnutrition-dev.ps1` — one-command Windows startup

## 2. Root cause of the recurring iPhone failure

Verified from this machine and the repository:

1. **Hardcoded stale LAN URL** — `src/devApiUrl.js` previously contained `http://192.168.10.45:5228`. That value was imported by `src/config.js` and also scraped into `app.config.js` `extra.apiUrl`, so Expo Go kept calling it even after DHCP changed.
2. **No reliable startup** — API `:5227` and proxy `:5228` were often not running. Diagnostics on 2026-11-26 showed Wi‑Fi still at `192.168.10.45`, but **neither port was listening**, so the screenshot error was expected.
3. **Long client timeout** — `src/api/http.js` waited 45s before surfacing the failure, which felt like the app was stuck.
4. **Scattered docs / examples** — `.env.example` pointed at `:5227` while the phone path is the `:5228` proxy.

The screenshot address `192.168.10.45:5228` came from the committed `DEV_API_URL` fallback (and/or a previously generated Expo extra), not from live discovery.

## 3. Centralized API configuration

| Environment | How URL is chosen |
|---|---|
| Local web | `http://localhost:5227` |
| Physical iPhone (dev) | `http://<current-lan-ip>:5228` written to `.env` as `EXPO_PUBLIC_API_URL` **before** Expo starts |
| Presentation | `EXPO_PUBLIC_API_ENV=presentation` + HTTPS `EXPO_PUBLIC_API_URL` only — **no LAN fallback** |

`DEV_API_URL` is now `null`. Hardcoded private LAN IPs in that file are rejected by tests.

## 4–5. Local and iPhone development

**One command (recommended):**

```powershell
cd C:\Users\DELL\Desktop\fyp\smartnutrition-1
powershell -ExecutionPolicy Bypass -File .\Scripts\start-smartnutrition-dev.ps1
```

Optional:

```powershell
# Force a specific Wi-Fi IP when multiple adapters are ambiguous
powershell -ExecutionPolicy Bypass -File .\Scripts\start-smartnutrition-dev.ps1 -LanIp 192.168.10.45

# Start API + proxy only (no Expo)
powershell -ExecutionPolicy Bypass -File .\Scripts\start-smartnutrition-dev.ps1 -SkipExpo
```

**Stop processes this script started:**

```powershell
powershell -ExecutionPolicy Bypass -File .\Scripts\stop-smartnutrition-dev.ps1
```

What the startup script does:

1. Picks an eligible private LAN IPv4 (prefers Wi‑Fi; excludes VMware/Tailscale/APIPA/etc.; refuses to guess when ambiguous)
2. Writes `.env` with `EXPO_PUBLIC_API_URL=http://<lan>:5228`
3. Builds the API, then starts it with `--no-build --no-launch-profile` on `0.0.0.0:5227` if free (avoids `launchBrowser` hangs); waits for `GET /health`
4. Starts Node proxy if `:5228` is free; waits for `GET /__health`
5. Prints phone Safari health URL
6. Starts Expo in a **new visible Windows console** via `cmd.exe` + `npx.cmd expo start --clear --lan` (avoids `Start-Process npx` Win32 shim failures). Skips launch if Metro `:8081` is already listening. Stop script kills only processes **owned** by this run (process tree for Expo).

## 6–7. Proxy and health checks

Proxy env (optional overrides):

- `SMARTNUTRITION_API_UPSTREAM` (default `http://127.0.0.1:5227`)
- `SMARTNUTRITION_PROXY_PORT` (default `5228`)
- `SMARTNUTRITION_PROXY_HOST` (default `0.0.0.0`)

Health:

| URL | Meaning |
|---|---|
| `http://127.0.0.1:5227/health` | API process alive |
| `http://127.0.0.1:5228/__health` | Proxy alive + upstream probe |
| `http://<lan-ip>:5228/__health` | Same, via LAN bind (computer) |
| Safari on iPhone → `http://<lan-ip>:5228/__health` | **Required** proof the phone can reach the PC |

A successful computer-side check alone does **not** prove iPhone connectivity (client isolation / different subnet).

## 8. Windows Firewall

```powershell
# Elevated PowerShell recommended
powershell -ExecutionPolicy Bypass -File .\Scripts\Setup-DevFirewall.ps1
```

Creates a **Private**-profile inbound allow for TCP **5228** only (optional `-IncludeApiPort` for 5227). Does not disable the firewall or open Public.

Also verify:

- Phone and PC on the same Wi‑Fi SSID
- Router **AP/client isolation** disabled
- Windows network profile is **Private**

## 9. Common troubleshooting

| Symptom | Check |
|---|---|
| Could not reach `http://192.168.x.x:5228` | Run the start script; confirm ports listen; open `/__health` on the phone |
| Health OK on PC, fails on phone | Firewall Private rule; AP isolation; wrong LAN IP (`-LanIp`) |
| Multiple LAN addresses | Script refuses to guess — pass `-LanIp` |
| Sign-in looks like bad password | Connection failures now use `failureKind: connection` and mention the URL; auth errors remain 401 |
| Presentation build hits LAN | Ensure `EXPO_PUBLIC_API_ENV=presentation` and HTTPS URL |

## 10–12. January presentation (HTTPS)

Presentation must **not** depend on discovering a laptop IP or starting the Node proxy.

Prepared (not provisioned):

- `.env.presentation.example`
- Client rules that require HTTPS and reject localhost/LAN when `presentation`
- This document’s deployment checklist

**Recommended deployment approaches for the existing ASP.NET Core API** (choose one after team approval — do not invent a live URL here):

1. **Azure App Service** (Windows/.NET 9) + App Settings for User Secrets equivalents  
2. **A university/lab HTTPS host** already approved for the FYP  
3. Temporary HTTPS tunnel only as a fallback demo aid (still needs a stable hostname)

**Remaining before claiming presentation-ready:**

1. Provision an approved HTTPS host  
2. Configure the same Supabase JWT / connection settings via host secrets (never commit)  
3. Set `EXPO_PUBLIC_API_ENV=presentation` and `EXPO_PUBLIC_API_URL=https://…`  
4. Verify `GET https://…/health` from the PC and Safari on the iPhone  
5. Sign in on the iPhone against that host  

Until those steps succeed, development continues to use the LAN proxy path.

## Exact start / stop commands

```powershell
# Start everything
powershell -ExecutionPolicy Bypass -File .\Scripts\start-smartnutrition-dev.ps1

# Stop tracked API/proxy/Expo
powershell -ExecutionPolicy Bypass -File .\Scripts\stop-smartnutrition-dev.ps1

# Firewall (once, elevated)
powershell -ExecutionPolicy Bypass -File .\Scripts\Setup-DevFirewall.ps1
```
