'use strict';

/**
 * LAN-facing development proxy for physical devices.
 * Listens on 0.0.0.0:5228 and forwards to the local ASP.NET Core API (127.0.0.1:5227).
 * Upstream is configurable; never hardcodes a changing LAN IP.
 */

const http = require('http');
const { URL } = require('url');
const { DEFAULTS, trimUrl } = require('./api-env');

const LISTEN_HOST = process.env.SMARTNUTRITION_PROXY_HOST || '0.0.0.0';
const LISTEN_PORT = Number(process.env.SMARTNUTRITION_PROXY_PORT || DEFAULTS.proxyPort);
const UPSTREAM = trimUrl(process.env.SMARTNUTRITION_API_UPSTREAM) || DEFAULTS.localApiUrl;

function parseUpstream(urlText) {
  const url = new URL(urlText);
  if (url.protocol !== 'http:' && url.protocol !== 'https:') {
    throw new Error(`Unsupported upstream protocol: ${url.protocol}`);
  }
  return {
    protocol: url.protocol,
    hostname: url.hostname,
    port: url.port ? Number(url.port) : url.protocol === 'https:' ? 443 : 80,
    basePath: url.pathname === '/' ? '' : url.pathname.replace(/\/+$/, ''),
  };
}

const upstream = parseUpstream(UPSTREAM);
const transport = upstream.protocol === 'https:' ? require('https') : http;

function allowedOrigin(origin) {
  if (!origin) return null;
  try {
    const url = new URL(origin);
    const localHost = url.hostname === 'localhost' || url.hostname === '127.0.0.1';
    const lan = /^(10\.|172\.(1[6-9]|2\d|3[0-1])\.|192\.168\.)/.test(url.hostname);
    const expoPort = Number(url.port) >= 8081 && Number(url.port) <= 8090;
    return (localHost || lan) && expoPort ? origin : null;
  } catch {
    return null;
  }
}

function corsHeaders(origin, request) {
  return {
    'Access-Control-Allow-Origin': origin,
    'Access-Control-Allow-Methods': 'GET, POST, PUT, PATCH, DELETE, OPTIONS',
    'Access-Control-Allow-Headers':
      request.headers['access-control-request-headers'] || 'authorization, content-type, accept',
    Vary: 'Origin',
  };
}

function stripCors(headers) {
  const cleaned = { ...headers };
  for (const key of Object.keys(cleaned)) {
    if (key.toLowerCase().startsWith('access-control-') || key.toLowerCase() === 'vary') {
      delete cleaned[key];
    }
  }
  return cleaned;
}

function logRequest(request, extra = '') {
  const path = (request.url || '/').split('?')[0];
  console.log(`[proxy] ${request.method} ${path}${extra}`);
}

function probeUpstream(timeoutMs = 2500) {
  return new Promise((resolve) => {
    const req = transport.request(
      {
        hostname: upstream.hostname,
        port: upstream.port,
        path: `${upstream.basePath}/health`,
        method: 'GET',
        timeout: timeoutMs,
        headers: { Accept: 'application/json' },
      },
      (res) => {
        res.resume();
        resolve({
          ok: res.statusCode >= 200 && res.statusCode < 500,
          statusCode: res.statusCode || 0,
        });
      },
    );
    req.on('timeout', () => {
      req.destroy();
      resolve({ ok: false, statusCode: 0, error: 'timeout' });
    });
    req.on('error', (error) => {
      resolve({ ok: false, statusCode: 0, error: error.code || 'unreachable' });
    });
    req.end();
  });
}

async function writeHealth(response) {
  const upstreamHealth = await probeUpstream();
  const payload = {
    ok: true,
    service: 'smartnutrition-dev-proxy',
    listen: `${LISTEN_HOST}:${LISTEN_PORT}`,
    upstreamConfigured: `${upstream.hostname}:${upstream.port}`,
    upstreamReachable: upstreamHealth.ok === true,
    upstreamStatusCode: upstreamHealth.statusCode || null,
    upstreamError: upstreamHealth.error || null,
    // Never include secrets, tokens, or connection strings.
  };
  const status = upstreamHealth.ok ? 200 : 503;
  response.writeHead(status, {
    'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store',
  });
  response.end(JSON.stringify(payload));
}

const server = http.createServer((request, response) => {
  const pathOnly = (request.url || '/').split('?')[0];

  if (request.method === 'GET' && (pathOnly === '/__health' || pathOnly === '/health')) {
    writeHealth(response).catch(() => {
      response.writeHead(500, { 'Content-Type': 'text/plain' });
      response.end('Proxy health check failed.');
    });
    return;
  }

  logRequest(request);

  const origin = allowedOrigin(request.headers.origin);
  if (request.method === 'OPTIONS') {
    response.writeHead(origin ? 204 : 403, origin ? corsHeaders(origin, request) : {});
    response.end();
    return;
  }

  const forwarded = transport.request(
    {
      hostname: upstream.hostname,
      port: upstream.port,
      path: `${upstream.basePath}${request.url || '/'}`,
      method: request.method,
      headers: { ...request.headers, host: `${upstream.hostname}:${upstream.port}` },
    },
    (upstreamResponse) => {
      logRequest(request, ` -> ${upstreamResponse.statusCode || 502}`);
      const headers = stripCors(upstreamResponse.headers);
      if (origin) Object.assign(headers, corsHeaders(origin, request));
      response.writeHead(upstreamResponse.statusCode || 502, headers);
      upstreamResponse.pipe(response);
    },
  );

  forwarded.on('error', () => {
    logRequest(request, ' -> 502 (api down)');
    response.writeHead(502, { 'Content-Type': 'application/json; charset=utf-8' });
    response.end(
      JSON.stringify({
        title: `API proxy could not reach upstream ${upstream.hostname}:${upstream.port}.`,
        detail: 'Start the ASP.NET Core API (port 5227) or run Scripts/start-smartnutrition-dev.ps1.',
      }),
    );
  });

  request.pipe(forwarded);
});

function shutdown(signal) {
  console.log(`[proxy] shutting down (${signal})`);
  server.close(() => process.exit(0));
  setTimeout(() => process.exit(0), 2000).unref();
}

process.on('SIGINT', () => shutdown('SIGINT'));
process.on('SIGTERM', () => shutdown('SIGTERM'));

server.on('error', (error) => {
  if (error.code === 'EADDRINUSE') {
    console.error(`[proxy] Port ${LISTEN_PORT} is already in use. Another proxy may already be running.`);
  } else {
    console.error(`[proxy] Failed to listen: ${error.message}`);
  }
  process.exit(1);
});

server.listen(LISTEN_PORT, LISTEN_HOST, () => {
  console.log(`[proxy] listening on http://${LISTEN_HOST}:${LISTEN_PORT}`);
  console.log(`[proxy] upstream ${UPSTREAM}`);
  console.log('[proxy] health: GET /__health or GET /health');
});
