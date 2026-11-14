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

module.exports = { BOTTOM_NAV_TABS, activeTabFor };
