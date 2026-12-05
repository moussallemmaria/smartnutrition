// Signed-in tab bar. Pure data and matching so it can be unit tested.

const BOTTOM_NAV_TABS = Object.freeze([
  { key: 'home', label: 'Home', href: '/home', icon: '🏠', tint: '#FFF4C7' },
  { key: 'nutrition', label: 'Nutrition', href: '/nutrition-assessment', icon: '🥗', tint: '#E5F3DC' },
  { key: 'assessment', label: 'AI Assessment', href: '/assessment', icon: '📸', tint: '#EEE7FA' },
  { key: 'comparison', label: 'Comparison', href: '/comparison', icon: '📊', tint: '#FFECE1' },
  { key: 'profile', label: 'Profile', href: '/profile', icon: '👤', tint: '#E3F1FF' },
]);

// The bar shows only on the five tab screens themselves. Sign-in, sign-up,
// the welcome screen, and the profile editor (which has its own step buttons) stay full-screen.
function activeTabFor(pathname) {
  if (typeof pathname !== 'string') return null;
  const path = pathname.length > 1 ? pathname.replace(/\/+$/, '') : pathname;
  return BOTTOM_NAV_TABS.find((tab) => tab.href === path) ?? null;
}

// FR-058. The AI nutrition assistant is reachable from the navigation on every tab
// screen, as a shortcut above the bar so the five tabs stay as they are.
const ASSISTANT_SHORTCUT = Object.freeze({
  href: '/assistant',
  label: 'Ask AI',
  icon: '💬',
  accessibilityLabel: 'Open the AI nutrition assistant',
});

function showAssistantShortcut(pathname) {
  return activeTabFor(pathname) !== null;
}

module.exports = { BOTTOM_NAV_TABS, ASSISTANT_SHORTCUT, activeTabFor, showAssistantShortcut };
