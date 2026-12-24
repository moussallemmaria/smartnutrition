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

// 2026-12-23: a dietitian account gets its own five tabs. Nutrition, Body scan, Dietitians
// and Ask AI are Regular User features, so they are not shown to dietitians.
const DIETITIAN_NAV_TABS = Object.freeze([
  BOTTOM_NAV_TABS[0],
  { key: 'clients', label: 'Clients', href: '/clients', icon: '👥', iconName: 'people-outline', iconNameActive: 'people', tint: '#FFECE1' },
  { key: 'appointments', label: 'Appointments', href: '/appointments', icon: '📅', iconName: 'calendar-outline', iconNameActive: 'calendar', tint: '#EEE7FA' },
  { key: 'availability', label: 'Availability', href: '/availability', icon: '🕒', iconName: 'time-outline', iconNameActive: 'time', tint: '#E5F3DC' },
  BOTTOM_NAV_TABS[4],
]);

// Which kind of account is signed in. The app has no role in the saved session: Home finds
// out from the server and calls setAccountKind. Remembered per user id, so the next account
// signed in on this device starts with the Regular User tabs until Home knows.
let accountKind = { userId: null, kind: 'user' };
const listeners = new Set();

function setAccountKind(kind, userId = null) {
  const next = kind === 'dietitian' ? 'dietitian' : 'user';
  if (accountKind.kind === next && accountKind.userId === userId) return;
  accountKind = { userId, kind: next };
  listeners.forEach((listener) => listener());
}

// Called when Home starts loading: a different user than the remembered one goes back to the default.
function forgetAccountKindUnless(userId) {
  if (accountKind.userId !== userId) setAccountKind('user', userId);
}

function getAccountKind() {
  return accountKind.kind;
}

function subscribeAccountKind(listener) {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

function navTabsFor(kind = getAccountKind()) {
  return kind === 'dietitian' ? DIETITIAN_NAV_TABS : BOTTOM_NAV_TABS;
}

// The bar shows only on the five tab screens themselves. Sign-in, sign-up,
// the welcome screen, and the profile editor (which has its own step buttons) stay full-screen.
function activeTabFor(pathname, kind = getAccountKind()) {
  if (typeof pathname !== 'string') return null;
  const path = pathname.length > 1 ? pathname.replace(/\/+$/, '') : pathname;
  return navTabsFor(kind).find((tab) => tab.href === path) ?? null;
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

function showAssistantShortcut(pathname, kind = getAccountKind()) {
  return kind !== 'dietitian' && activeTabFor(pathname, kind) !== null;
}

module.exports = {
  BOTTOM_NAV_TABS,
  DIETITIAN_NAV_TABS,
  ASSISTANT_SHORTCUT,
  activeTabFor,
  showAssistantShortcut,
  navTabsFor,
  setAccountKind,
  forgetAccountKindUnless,
  getAccountKind,
  subscribeAccountKind,
};
