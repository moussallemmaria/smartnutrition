// Centralized Expo/API URL resolution. Pure helpers — no secrets, no I/O.

function trimUrl(value) {
  if (value == null) return null;
  const text = String(value).trim().replace(/\/+$/, '');
  return text || null;
}

function isLoopbackHost(hostname) {
  return hostname === 'localhost' || hostname === '127.0.0.1' || hostname === '::1';
}

function isPrivateLanIpv4(hostname) {
  return /^(10\.|172\.(1[6-9]|2\d|3[0-1])\.|192\.168\.)\d/.test(hostname);
}

/**
 * Resolve which API the mobile/web client should call.
 * Presentation never silently falls back to a development LAN address.
 */
function resolveClientApiBaseUrl({
  envName = 'development',
  expoPublicApiUrl,
  extraApiUrl,
  platform,
  isDev = true,
  metroHostUri = null,
  apiPort = 5227,
} = {}) {
  const name = String(envName || 'development').toLowerCase();
  const configured = trimUrl(expoPublicApiUrl) || trimUrl(extraApiUrl);

  if (name === 'presentation' || name === 'production') {
    if (!configured) {
      return {
        ok: false,
        url: null,
        envName: name,
        reason: 'Presentation requires EXPO_PUBLIC_API_URL (HTTPS).',
        isConnectionConfigError: true,
      };
    }
    let parsed;
    try {
      parsed = new URL(configured);
    } catch {
      return {
        ok: false,
        url: null,
        envName: name,
        reason: 'Presentation API URL is invalid.',
        isConnectionConfigError: true,
      };
    }
    if (parsed.protocol !== 'https:') {
      return {
        ok: false,
        url: null,
        envName: name,
        reason: 'Presentation API URL must use HTTPS.',
        isConnectionConfigError: true,
      };
    }
    if (isLoopbackHost(parsed.hostname) || isPrivateLanIpv4(parsed.hostname)) {
      return {
        ok: false,
        url: null,
        envName: name,
        reason: 'Presentation must not use localhost or a private LAN IP.',
        isConnectionConfigError: true,
      };
    }
    return { ok: true, url: configured, envName: name, source: 'configured' };
  }

  if (configured) {
    return { ok: true, url: configured, envName: name || 'development', source: 'configured' };
  }

  if (platform === 'web') {
    return {
      ok: true,
      url: `http://localhost:${apiPort}`,
      envName: 'development',
      source: 'localhost-web',
    };
  }

  if (isDev && metroHostUri) {
    const host = String(metroHostUri).split(':')[0];
    if (host && !host.includes('exp.direct') && !host.includes('expo.dev') && !isLoopbackHost(host)) {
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
    envName: name || 'development',
    reason:
      'API address is not configured. Start SmartNutrition with Scripts/start-smartnutrition-dev.ps1 so .env is generated.',
    isConnectionConfigError: true,
  };
}

/**
 * NFR-008. Plain message for people using a public HTTPS server; null for a local development address, where the
 * technical hints below are useful.
 */
function publicConnectionMessage(apiBaseUrl, { timedOut = false } = {}) {
  let parsed;
  try {
    parsed = new URL(apiBaseUrl);
  } catch {
    return null;
  }
  if (parsed.protocol !== 'https:' || isLoopbackHost(parsed.hostname) || isPrivateLanIpv4(parsed.hostname)) return null;
  return {
    title: timedOut ? 'SmartNutrition is taking too long to answer.' : 'SmartNutrition could not be reached.',
    hint: 'Check your internet connection and try again.',
  };
}

function describeConnectionFailure(apiBaseUrl, { timedOut = false } = {}) {
  const plain = publicConnectionMessage(apiBaseUrl, { timedOut });
  if (plain) return { kind: 'connection', ...plain };
  const target = apiBaseUrl || '(not configured)';
  if (timedOut) {
    return {
      kind: 'connection',
      title: `Timed out reaching ${target}.`,
      hint: 'Confirm the API and proxy are running (Scripts/start-smartnutrition-dev.ps1) and that your phone is on the same Wi‑Fi without client isolation.',
    };
  }
  return {
    kind: 'connection',
    title: `Could not reach the server at ${target}.`,
    hint: 'Run Scripts/start-smartnutrition-dev.ps1 on the computer, open the printed proxy health URL on your phone’s browser, and check Windows Firewall for port 5228.',
  };
}

function isAuthenticationFailureStatus(status) {
  return status === 401 || status === 403;
}

function isConnectionFailureResult(result) {
  return Boolean(result?.networkError) || result?.status === 0;
}

module.exports = {
  trimUrl,
  isLoopbackHost,
  isPrivateLanIpv4,
  resolveClientApiBaseUrl,
  publicConnectionMessage,
  describeConnectionFailure,
  isAuthenticationFailureStatus,
  isConnectionFailureResult,
};
