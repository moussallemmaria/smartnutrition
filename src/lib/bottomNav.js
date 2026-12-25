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

// 2026-12-24: a clinic administrator gets Home, the clinic's Appointments, Dietitians and Profile.
// Nutrition and Body scan need a Regular User profile (the body-assessment API returns AccountMissing
// without one), so they are not shown. /clinic/appointments picks the first managed clinic itself.
const CLINIC_ADMIN_NAV_TABS = Object.freeze([
  BOTTOM_NAV_TABS[0],
  { key: 'clinicAppointments', label: 'Appointments', href: '/clinic/appointments', icon: '📅', iconName: 'calendar-outline', iconNameActive: 'calendar', tint: '#E5F3DC' },
  // The clinic's own dietitian management page, not the Regular User directory.
  { ...BOTTOM_NAV_TABS[3], key: 'clinicDietitians', href: '/clinic/dietitians' },
  BOTTOM_NAV_TABS[4],
]);

// 2026-12-25: a System Administrator gets Home, Users, Clinics, Restaurants and Profile. The other
// catalog, operations and dietitian screens are in the Admin side menu.
const SYSTEM_ADMIN_NAV_TABS = Object.freeze([
  BOTTOM_NAV_TABS[0],
  { key: 'adminUsers', label: 'Users', href: '/admin/users', icon: '👥', iconName: 'people-outline', iconNameActive: 'people', tint: '#E5F3DC' },
  { key: 'adminClinics', label: 'Clinics', href: '/admin/clinics', icon: '🏥', iconName: 'business-outline', iconNameActive: 'business', tint: '#EEE7FA' },
  { key: 'adminRestaurants', label: 'Restaurants', href: '/admin/restaurants', icon: '🍽️', iconName: 'restaurant-outline', iconNameActive: 'restaurant', tint: '#FFF4C7' },
  BOTTOM_NAV_TABS[4],
]);

// Which kind of account is signed in. The app has no role in the saved session: Home finds
// out from the server and calls setAccountKind. Remembered per user id, so the next account
// signed in on this device starts with the Regular User tabs until Home knows.
let accountKind = { userId: null, kind: 'user' };
const listeners = new Set();

function setAccountKind(kind, userId = null) {
  // 'clinicAdmin' keeps the Regular User tabs but never shows the AI assistant shortcut.
  const next = kind === 'dietitian' || kind === 'clinicAdmin' || kind === 'systemAdmin' ? kind : 'user';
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
  if (kind === 'dietitian') return DIETITIAN_NAV_TABS;
  if (kind === 'clinicAdmin') return CLINIC_ADMIN_NAV_TABS;
  if (kind === 'systemAdmin') return SYSTEM_ADMIN_NAV_TABS;
  return BOTTOM_NAV_TABS;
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
  // FR-058: the assistant is for Regular User accounts only (not dietitians, clinic or system administrators).
  // 2026-12-25: the floating shortcut shows on Home only, so it never covers other pages' bottom actions.
  return kind === 'user' && activeTabFor(pathname, kind)?.key === 'home';
}

module.exports = {
  BOTTOM_NAV_TABS,
  DIETITIAN_NAV_TABS,
  CLINIC_ADMIN_NAV_TABS,
  SYSTEM_ADMIN_NAV_TABS,
  ASSISTANT_SHORTCUT,
  activeTabFor,
  showAssistantShortcut,
  navTabsFor,
  setAccountKind,
  forgetAccountKindUnless,
  getAccountKind,
  subscribeAccountKind,
};
