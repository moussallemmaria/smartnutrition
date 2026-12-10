'use strict';

/**
 * Shared SmartNutrition API environment helpers (Node).
 * Used by the dev proxy, startup scripts, and unit tests.
 * Never stores secrets.
 */

const DEFAULTS = Object.freeze({
  apiPort: 5227,
  proxyPort: 5228,
  localApiUrl: 'http://127.0.0.1:5227',
  requestTimeoutMs: 12000,
  connectRetryDelayMs: 400,
});

const EXCLUDED_INTERFACE_PATTERN =
  /vmware|virtualbox|hyper-v|vethernet|loopback|tailscale|docker|wsl|bluetooth|local area connection\*|hamachi|zerotier|radmin|npcap/i;

const PREFERRED_INTERFACE_PATTERN = /wi-?fi|wlan|wireless|ethernet|lan/i;

function trimUrl(value) {
  if (value == null) return null;
  const text = String(value).trim().replace(/\/+$/, '');
  return text || null;
}

function isLoopbackHost(hostname) {
  return hostname === 'localhost' || hostname === '127.0.0.1' || hostname === '::1';
}

function isPrivateLanIpv4(ip) {
  if (!/^\d{1,3}(\.\d{1,3}){3}$/.test(ip)) return false;
  const parts = ip.split('.').map(Number);
  if (parts.some((part) => part > 255)) return false;
  if (parts[0] === 10) return true;
  if (parts[0] === 172 && parts[1] >= 16 && parts[1] <= 31) return true;
  if (parts[0] === 192 && parts[1] === 168) return true;
  return false;
}

function isApipa(ip) {
  return ip.startsWith('169.254.');
}

/**
 * @param {Array<{ ip: string, interfaceAlias?: string, preferred?: boolean }>} candidates
 * @returns {{ ok: true, ip: string, interfaceAlias?: string } | { ok: false, reason: string, candidates: object[] }}
 */
function pickLanIpv4(candidates) {
  const usable = (candidates || [])
    .filter((row) => row && row.ip && !isLoopbackHost(row.ip) && !isApipa(row.ip) && isPrivateLanIpv4(row.ip))
    .filter((row) => !EXCLUDED_INTERFACE_PATTERN.test(row.interfaceAlias || ''));

  if (usable.length === 0) {
    return {
      ok: false,
      reason: 'No eligible private LAN IPv4 address was found (Wi-Fi/Ethernet).',
      candidates: candidates || [],
    };
  }

  const preferred = usable.filter((row) => PREFERRED_INTERFACE_PATTERN.test(row.interfaceAlias || ''));
  const pool = preferred.length > 0 ? preferred : usable;
  const wifi = pool.filter((row) => /wi-?fi|wlan|wireless/i.test(row.interfaceAlias || ''));
  const finalPool = wifi.length > 0 ? wifi : pool;

  const uniqueIps = [...new Set(finalPool.map((row) => row.ip))];
  if (uniqueIps.length > 1) {
    return {
      ok: false,
      reason:
        'Multiple eligible LAN addresses were found. Pass -LanIp <address> to the startup script instead of guessing.',
      candidates: finalPool,
    };
  }

  const chosen = finalPool[0];
  return { ok: true, ip: chosen.ip, interfaceAlias: chosen.interfaceAlias };
}

function deviceProxyUrl(lanIp, proxyPort = DEFAULTS.proxyPort) {
  if (!lanIp || !isPrivateLanIpv4(lanIp)) {
    throw new Error('deviceProxyUrl requires a private LAN IPv4 address.');
  }
  return `http://${lanIp}:${proxyPort}`;
}

/**
 * Resolve the API base URL for a given environment.
 * presentation never falls back to LAN/local development addresses.
 */
function resolveApiBaseUrl(input = {}) {
  const envName = String(input.envName || input.EXPO_PUBLIC_API_ENV || 'development').toLowerCase();
  const fromEnv = trimUrl(input.EXPO_PUBLIC_API_URL || input.explicitUrl);
  const fromExtra = trimUrl(input.extraApiUrl);
  const configured = fromEnv || fromExtra;

  if (envName === 'presentation' || envName === 'production') {
    if (!configured) {
      return {
        ok: false,
        url: null,
        envName,
        reason: 'Presentation/production requires EXPO_PUBLIC_API_URL to be set to an HTTPS endpoint.',
      };
    }
    let parsed;
    try {
      parsed = new URL(configured);
    } catch {
      return { ok: false, url: null, envName, reason: 'Presentation API URL is not a valid absolute URL.' };
    }
    if (parsed.protocol !== 'https:') {
      return {
        ok: false,
        url: null,
        envName,
        reason: 'Presentation/production API URL must use HTTPS.',
      };
    }
    if (isLoopbackHost(parsed.hostname) || isPrivateLanIpv4(parsed.hostname)) {
      return {
        ok: false,
        url: null,
        envName,
        reason: 'Presentation/production must not use localhost or a private LAN address.',
      };
    }
    return { ok: true, url: configured, envName, source: fromEnv ? 'EXPO_PUBLIC_API_URL' : 'extra.apiUrl' };
  }

  // Development / device
  if (configured) {
    return {
      ok: true,
      url: configured,
      envName: envName || 'development',
      source: fromEnv ? 'EXPO_PUBLIC_API_URL' : 'extra.apiUrl',
    };
  }

  if (input.platform === 'web') {
    return {
      ok: true,
      url: `http://localhost:${input.apiPort || DEFAULTS.apiPort}`,
      envName: 'development',
      source: 'localhost-web',
    };
  }

  if (input.lanIp) {
    return {
      ok: true,
      url: deviceProxyUrl(input.lanIp, input.proxyPort || DEFAULTS.proxyPort),
      envName: 'development',
      source: 'lan-proxy',
    };
  }

  const hostUri = input.metroHostUri;
  if (hostUri) {
    const host = String(hostUri).split(':')[0];
    if (host && !host.includes('exp.direct') && !host.includes('expo.dev') && !isLoopbackHost(host)) {
      // Last-resort: Metro already reachable on 8081 (metro.config.js proxies /api).
      return {
        ok: true,
        url: `http://${host}:8081`,
        envName: 'development',
        source: 'metro-host',
      };
    }
  }

  return {
    ok: false,
    url: null,
    envName: 'development',
    reason:
      'No API URL configured. Run Scripts/start-smartnutrition-dev.ps1 so EXPO_PUBLIC_API_URL is written before Expo starts.',
  };
}

function readEnvValue(text, key) {
  if (!text) return null;
  const match = String(text).match(new RegExp(`^\\s*${key}\\s*=\\s*(.*)\\s*$`, 'm'));
  if (!match) return null;
  const value = match[1].trim().replace(/^["']|["']$/g, '');
  return value || null;
}

function buildEnvFileContents({
  apiUrl,
  envName = 'development',
  supabaseUrl = null,
  supabaseAuthIssuer = null,
  existingEnvText = null,
} = {}) {
  const url = trimUrl(apiUrl);
  if (!url) throw new Error('buildEnvFileContents requires apiUrl.');

  // Preserve Supabase public URLs when the start script rewrites .env for LAN API access.
  // Without these, Google OAuth buttons stay hidden even if the API certifies GoogleEnabled.
  const projectUrl =
    trimUrl(supabaseUrl) || trimUrl(readEnvValue(existingEnvText, 'EXPO_PUBLIC_SUPABASE_URL'));
  const issuer =
    trimUrl(supabaseAuthIssuer) ||
    trimUrl(readEnvValue(existingEnvText, 'EXPO_PUBLIC_SUPABASE_AUTH_ISSUER')) ||
    (projectUrl ? `${projectUrl.replace(/\/+$/, '')}/auth/v1` : null);

  const lines = [
    '# Generated by Scripts/start-smartnutrition-dev.ps1 — do not commit.',
    '# Only EXPO_PUBLIC_* values are visible to the Expo app bundle.',
    `EXPO_PUBLIC_API_ENV=${envName}`,
    `EXPO_PUBLIC_API_URL=${url}`,
  ];
  if (projectUrl) {
    lines.push(`EXPO_PUBLIC_SUPABASE_URL=${projectUrl}`);
  }
  if (issuer) {
    lines.push(`EXPO_PUBLIC_SUPABASE_AUTH_ISSUER=${issuer}`);
  }
  lines.push('');
  return lines.join('\n');
}

function hasStaleHardcodedLanFallback(sourceText) {
  if (!sourceText) return false;
  // Detect literal private LAN IPs baked into committed source (the old failure mode).
  return /DEV_API_URL\s*=\s*['"]https?:\/\/192\.168\.\d+\.\d+/i.test(sourceText)
    || /DEV_API_URL\s*=\s*['"]https?:\/\/10\.\d+\.\d+\.\d+/i.test(sourceText);
}

/** Isolated FR-060 Auth/DB project ref — never the shared production project. */
const ISOLATED_SUPABASE_PROJECT_REF = 'oyfkgluxjnflnppkijyb';
const SHARED_SUPABASE_PROJECT_REF = 'punnhqbwgvprdjrvtwpf';

/**
 * Choose ASP.NET environment for local phone/dev startup.
 * Default is Development (shared Auth via User Secrets) so long-lived personal
 * test accounts keep working. Pass explicit Fr060Isolated for the isolated lab.
 * The presence of appsettings.Fr060Isolated.json alone must not silently switch Auth.
 */
function resolveDevAspNetEnvironment({
  explicit = null,
  hasFr060IsolatedAppsettings = false,
} = {}) {
  const named = String(explicit || '').trim();
  if (named) return named;
  void hasFr060IsolatedAppsettings;
  return 'Development';
}

function sharedSupabasePublicUrl() {
  return `https://${SHARED_SUPABASE_PROJECT_REF}.supabase.co`;
}

function isolatedSupabasePublicUrl() {
  return `https://${ISOLATED_SUPABASE_PROJECT_REF}.supabase.co`;
}

function projectRefFromUrl(url) {
  const text = trimUrl(url);
  if (!text) return null;
  try {
    const host = new URL(text).hostname.toLowerCase();
    const match = /^([a-z0-9]+)\.supabase\.co$/i.exec(host);
    return match ? match[1] : null;
  } catch {
    return null;
  }
}

/**
 * Pick Supabase public URL/issuer for generated .env.
 * Expo and the API must share the same project for the selected AspNet environment.
 * Development → shared; Fr060Isolated → isolated (.env.fr060), never the other way around.
 */
function resolveSupabasePublicEnvForStartup({
  aspNetEnvironment,
  existingEnvText = null,
  fr060EnvText = null,
  oauthlabEnvText = null,
} = {}) {
  const from = (text) => ({
    url: trimUrl(readEnvValue(text, 'EXPO_PUBLIC_SUPABASE_URL')),
    issuer: trimUrl(readEnvValue(text, 'EXPO_PUBLIC_SUPABASE_AUTH_ISSUER')),
  });

  const existing = from(existingEnvText);
  const fr060 = from(fr060EnvText);
  const oauthLab = from(oauthlabEnvText);
  const envName = String(aspNetEnvironment || '').trim();
  const preferIsolated = envName === 'Fr060Isolated';
  const preferShared = !preferIsolated;

  let url = existing.url;
  let issuer = existing.issuer;
  if (preferIsolated) {
    const existingRef = projectRefFromUrl(url);
    if (!url || existingRef === SHARED_SUPABASE_PROJECT_REF || existingRef !== ISOLATED_SUPABASE_PROJECT_REF) {
      url = fr060.url || oauthLab.url || isolatedSupabasePublicUrl();
      issuer = fr060.issuer || oauthLab.issuer || issuer;
    }
  } else if (preferShared) {
    const existingRef = projectRefFromUrl(url);
    if (!url || existingRef === ISOLATED_SUPABASE_PROJECT_REF || existingRef !== SHARED_SUPABASE_PROJECT_REF) {
      // Shared project URL is public (not a secret). Keep Expo aligned with Development Auth.
      url = sharedSupabasePublicUrl();
      issuer = `${sharedSupabasePublicUrl()}/auth/v1`;
    }
  } else if (!url) {
    url = fr060.url || oauthLab.url || null;
    issuer = fr060.issuer || oauthLab.issuer || issuer;
  }

  if (url && !issuer) {
    issuer = `${url.replace(/\/+$/, '')}/auth/v1`;
  }
  return { supabaseUrl: url, supabaseAuthIssuer: issuer, projectRef: projectRefFromUrl(url) };
}

function isSharedSupabaseProjectUrl(url) {
  return projectRefFromUrl(url) === SHARED_SUPABASE_PROJECT_REF;
}

function isIsolatedSupabaseProjectUrl(url) {
  return projectRefFromUrl(url) === ISOLATED_SUPABASE_PROJECT_REF;
}

module.exports = {
  DEFAULTS,
  EXCLUDED_INTERFACE_PATTERN,
  PREFERRED_INTERFACE_PATTERN,
  ISOLATED_SUPABASE_PROJECT_REF,
  SHARED_SUPABASE_PROJECT_REF,
  trimUrl,
  isLoopbackHost,
  isPrivateLanIpv4,
  isApipa,
  pickLanIpv4,
  deviceProxyUrl,
  resolveApiBaseUrl,
  buildEnvFileContents,
  hasStaleHardcodedLanFallback,
  resolveDevAspNetEnvironment,
  resolveSupabasePublicEnvForStartup,
  projectRefFromUrl,
  isSharedSupabaseProjectUrl,
  isIsolatedSupabaseProjectUrl,
  sharedSupabasePublicUrl,
  isolatedSupabasePublicUrl,
};
