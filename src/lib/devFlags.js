// Developer-only text and tools (sample scenarios, API/proxy hints) stay hidden unless
// EXPO_PUBLIC_SHOW_DEV_TOOLS=1 is set, so normal runs look like the real app.
// Expo inlines EXPO_PUBLIC_* only for direct `process.env.NAME` reads, hence the explicit default.
function showDevTools(env = { EXPO_PUBLIC_SHOW_DEV_TOOLS: process.env.EXPO_PUBLIC_SHOW_DEV_TOOLS }) {
  return env?.EXPO_PUBLIC_SHOW_DEV_TOOLS === '1';
}

module.exports = { showDevTools };
