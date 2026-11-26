// Development fallback only. Prefer EXPO_PUBLIC_API_URL from `.env`, which
// Scripts/start-smartnutrition-dev.ps1 writes with the current LAN address.
// Do NOT hardcode a private LAN IP here — DHCP changes make it go stale.
export const DEV_API_URL = null;
