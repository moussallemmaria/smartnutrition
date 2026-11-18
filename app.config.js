const fs = require('fs');
const path = require('path');

// Prefer EXPO_PUBLIC_API_URL from `.env`, then src/devApiUrl.js, so Constants.expoConfig.extra.apiUrl
// is always set for physical devices when Metro host LAN routing is blocked.
function readDevApiUrl() {
  const fromEnv = process.env.EXPO_PUBLIC_API_URL?.trim();
  if (fromEnv) return fromEnv.replace(/\/+$/, '');

  try {
    const envPath = path.join(__dirname, '.env');
    if (fs.existsSync(envPath)) {
      const match = fs.readFileSync(envPath, 'utf8').match(/^\s*EXPO_PUBLIC_API_URL\s*=\s*(.+)\s*$/m);
      if (match?.[1]) return match[1].trim().replace(/^["']|["']$/g, '').replace(/\/+$/, '');
    }
  } catch {
    // Fall through.
  }

  try {
    const file = fs.readFileSync(path.join(__dirname, 'src', 'devApiUrl.js'), 'utf8');
    const match = file.match(/DEV_API_URL\s*=\s*['"]([^'"]+)['"]/);
    if (match?.[1]) return match[1].replace(/\/+$/, '');
  } catch {
    // Fall through.
  }

  return null;
}

const appJson = require('./app.json');

module.exports = {
  expo: {
    ...appJson.expo,
    extra: {
      ...(appJson.expo.extra ?? {}),
      apiUrl: readDevApiUrl(),
    },
  },
};
