const path = require('path');
const http = require('http');
const { getDefaultConfig } = require('expo/metro-config');

const config = getDefaultConfig(__dirname);

// The Expo app shares its root with the ASP.NET Core project; keep Metro out of
// the .NET build output and server-only folders.
const ignoredDirs = ['bin', 'obj', '.vs', 'wwwroot', 'Migrations', 'SmartNutrition.Tests'].map(
  (dir) => new RegExp(`^${path.resolve(__dirname, dir).replace(/[\\^$.*+?()[\]{}|/]/g, '\\$&')}[\\\\/].*`)
);

config.resolver.blockList = [].concat(config.resolver.blockList ?? [], ignoredDirs);

// Phone can already reach Metro on 8081. Windows Firewall often blocks the
// separate 5228 Node proxy from LAN clients, so forward /api (and /__health)
// through Metro to the ASP.NET listener on 5227.
const API_TARGET_PORT = 5227;

function shouldProxyToApi(url) {
  const pathOnly = (url || '/').split('?')[0];
  return pathOnly === '/__health' || pathOnly.startsWith('/api');
}

function proxyToApi(req, res) {
  const pathOnly = (req.url || '/').split('?')[0];
  if (req.method === 'GET' && pathOnly === '/__health') {
    res.writeHead(200, {
      'Content-Type': 'text/plain; charset=utf-8',
      'Cache-Control': 'no-store',
    });
    res.end('OK');
    return;
  }

  const forwarded = http.request(
    {
      hostname: '127.0.0.1',
      port: API_TARGET_PORT,
      path: req.url,
      method: req.method,
      headers: { ...req.headers, host: `127.0.0.1:${API_TARGET_PORT}` },
    },
    (upstream) => {
      res.writeHead(upstream.statusCode || 502, upstream.headers);
      upstream.pipe(res);
    },
  );

  forwarded.on('error', () => {
    res.writeHead(502, { 'Content-Type': 'text/plain' });
    res.end('Metro API proxy could not reach port 5227.');
  });

  req.pipe(forwarded);
}

config.server = {
  ...config.server,
  enhanceMiddleware: (metroMiddleware) => {
    return (req, res, next) => {
      if (shouldProxyToApi(req.url)) {
        proxyToApi(req, res);
        return;
      }
      return metroMiddleware(req, res, next);
    };
  },
};

module.exports = config;
