// Signed-in tab bar. Pure data and matching so it can be unit tested.

const BOTTOM_NAV_TABS = Object.freeze([
  // Short labels fit on one line; iconName / iconNameActive are Ionicons (line, then filled when active).
  { key: 'home', label: 'Home', href: '/home', icon: '🏠', iconName: 'home-outline', iconNameActive: 'home', tint: '#FFF4C7' },
  { key: 'nutrition', label: 'Nutrition', href: '/nutrition-assessment', icon: '🥗', iconName: 'nutrition-outline', iconNameActive: 'nutrition', tint: '#E5F3DC' },
  { key: 'assessment', label: 'Body scan', accessibilityLabel: 'AI Assessment', href: '/assessment', icon: '📸', iconName: 'scan-outline', iconNameActive: 'scan', tint: '#EEE7FA' },
  // 2026-12-15: Compare moved into Progress (Overview / Compare); Dietitians takes its place.
  { key: 'dietitians', label: 'Dietitians', href: '/dietitians', icon: '🩺', iconName: 'medkit-outline', iconNameActive: 'medkit', tint: '#FFECE1' },
  { key: 'profile', label: 'Profile', href: '/profile', icon: '👤', iconName: 'person-outline', iconNameActive: 'person', tint: '#E3F1FF' },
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
  iconName: 'chatbubble-ellipses',
  accessibilityLabel: 'Open the AI nutrition assistant',
});

function showAssistantShortcut(pathname) {
  return activeTabFor(pathname) !== null;
}

module.exports = { BOTTOM_NAV_TABS, ASSISTANT_SHORTCUT, activeTabFor, showAssistantShortcut };
