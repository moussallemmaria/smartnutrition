'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const http = require('http');
const { spawn } = require('child_process');
const path = require('path');

function listen(server) {
  return new Promise((resolve, reject) => {
    server.listen(0, '127.0.0.1', () => resolve(server.address().port));
    server.on('error', reject);
  });
}

function getJson(url) {
  return new Promise((resolve, reject) => {
    http
      .get(url, (res) => {
        let raw = '';
        res.setEncoding('utf8');
        res.on('data', (chunk) => {
          raw += chunk;
        });
        res.on('end', () => {
          let body = raw;
          try {
            body = JSON.parse(raw);
          } catch {
            // keep text
          }
          resolve({ status: res.statusCode, body });
        });
      })
      .on('error', reject);
  });
}

test('proxy health reports upstream reachable and unavailable', async () => {
  const upstream = http.createServer((req, res) => {
    if (req.url === '/health') {
      res.writeHead(200, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ status: 'ok' }));
      return;
    }
    res.writeHead(200, { 'Content-Type': 'text/plain' });
    res.end('upstream-ok');
  });
  const upstreamPort = await listen(upstream);

  const proxyPort = 18528;
  const child = spawn(
    process.execPath,
    [path.join(__dirname, 'dev-api-proxy.js')],
    {
      env: {
        ...process.env,
        SMARTNUTRITION_PROXY_HOST: '127.0.0.1',
        SMARTNUTRITION_PROXY_PORT: String(proxyPort),
        SMARTNUTRITION_API_UPSTREAM: `http://127.0.0.1:${upstreamPort}`,
      },
      stdio: ['ignore', 'pipe', 'pipe'],
    },
  );

  try {
    let ready = false;
    for (let i = 0; i < 40; i++) {
      try {
        const health = await getJson(`http://127.0.0.1:${proxyPort}/__health`);
        if (health.status === 200 && health.body.upstreamReachable === true) {
          ready = true;
          assert.equal(health.body.service, 'smartnutrition-dev-proxy');
          assert.match(health.body.upstreamConfigured, new RegExp(String(upstreamPort)));
          break;
        }
      } catch {
        // retry
      }
      await new Promise((resolve) => setTimeout(resolve, 100));
    }
    assert.equal(ready, true);

    const proxied = await getJson(`http://127.0.0.1:${proxyPort}/hello`);
    assert.equal(proxied.status, 200);
    assert.equal(proxied.body, 'upstream-ok');
  } finally {
    child.kill('SIGTERM');
    await new Promise((resolve) => child.on('exit', resolve));
    await new Promise((resolve) => upstream.close(resolve));
  }

  // Upstream down → health 503
  const downPort = 18529;
  const downChild = spawn(process.execPath, [path.join(__dirname, 'dev-api-proxy.js')], {
    env: {
      ...process.env,
      SMARTNUTRITION_PROXY_HOST: '127.0.0.1',
      SMARTNUTRITION_PROXY_PORT: String(downPort),
      SMARTNUTRITION_API_UPSTREAM: 'http://127.0.0.1:1',
    },
    stdio: ['ignore', 'pipe', 'pipe'],
  });
  try {
    let sawUnavailable = false;
    for (let i = 0; i < 40; i++) {
      try {
        const health = await getJson(`http://127.0.0.1:${downPort}/__health`);
        if (health.status === 503 && health.body.upstreamReachable === false) {
          sawUnavailable = true;
          break;
        }
      } catch {
        // retry
      }
      await new Promise((resolve) => setTimeout(resolve, 100));
    }
    assert.equal(sawUnavailable, true);
  } finally {
    downChild.kill('SIGTERM');
    await new Promise((resolve) => downChild.on('exit', resolve));
  }
});
