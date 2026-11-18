const http = require('http');

const PORT = 5228;
const TARGET = 5227;

function allowedOrigin(origin) {
  if (!origin) return null;
  try {
    const url = new URL(origin);
    const localHost = url.hostname === 'localhost' || url.hostname === '127.0.0.1';
    const lan = /^192\.168\.\d+\.\d+$/.test(url.hostname);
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
    'Access-Control-Allow-Headers': request.headers['access-control-request-headers'] || 'authorization, content-type, accept',
    Vary: 'Origin',
  };
}

// Browsers reject a response that lists Access-Control-Allow-Origin twice.
// The API already adds CORS, so strip those headers before the proxy adds its own.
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
  // Method + path only. Never log headers, tokens, or bodies.
  const path = (request.url || '/').split('?')[0];
  const line = `[proxy] ${request.method} ${path}${extra}`;
  console.log(line);
  try {
    require('fs').appendFileSync(
      require('path').join(require('os').tmpdir(), 'smartnutrition-proxy.log'),
      `${new Date().toISOString()} ${line}\n`,
    );
  } catch {
    // Diagnostics only; never fail the request because of logging.
  }
}

const server = http.createServer((request, response) => {
  logRequest(request);

  const pathOnly = (request.url || '/').split('?')[0];
  if (request.method === 'GET' && pathOnly === '/__health') {
    response.writeHead(200, {
      'Content-Type': 'text/plain; charset=utf-8',
      'Cache-Control': 'no-store',
    });
    response.end('OK');
    return;
  }

  const origin = allowedOrigin(request.headers.origin);
  if (request.method === 'OPTIONS') {
    response.writeHead(origin ? 204 : 403, origin ? corsHeaders(origin, request) : {});
    response.end();
    return;
  }

  const forwarded = http.request(
    {
      hostname: '127.0.0.1',
      port: TARGET,
      path: request.url,
      method: request.method,
      headers: { ...request.headers, host: `127.0.0.1:${TARGET}` },
    },
    (upstream) => {
      logRequest(request, ` -> ${upstream.statusCode || 502}`);
      const headers = stripCors(upstream.headers);
      if (origin) Object.assign(headers, corsHeaders(origin, request));
      response.writeHead(upstream.statusCode || 502, headers);
      upstream.pipe(response);
    },
  );
  forwarded.on('error', () => {
    logRequest(request, ' -> 502 (api down)');
    response.writeHead(502, { 'Content-Type': 'text/plain' });
    response.end('API proxy could not reach port 5227.');
  });
  request.pipe(forwarded);
});

server.listen(PORT, '0.0.0.0', () => {
  console.log(`Dev API proxy listening on ${PORT} and forwarding to ${TARGET}`);
  console.log('Temporary diagnostic: GET /__health -> plain text OK');
});
