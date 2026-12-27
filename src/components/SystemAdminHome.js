import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { getAdminOverview } from '../api/admin';
import { formatDate } from '../lib/adminUi';
import { loadSession, signOutSession } from '../session';
import Svg, { Circle } from 'react-native-svg';
import { SideMenu } from './SideMenu';
import { displayFirstName, formatToday } from '../lib/homeToday';
import { font, ui } from '../theme';
import { IconBadge, TileLabel, TONES } from './modern';
import { ScreenShell } from './ScreenShell';

/**
 * FR-075 System Administrator Home. Shown only after the server has accepted the stored Admin role. It offers the
 * FR-077 platform overview, user directory and clinics, the platform fee screens, the FR-076 dietitian
 * application review and Profile.
 */
export function SystemAdminHome({ session }) {
  const name = session?.user?.fullName || session?.user?.FullName || null;
  const firstName = displayFirstName(name);

  // Real platform counts from the existing FR-077 overview endpoint. Nothing is shown when it cannot be read.
  const [stats, setStats] = useState({ loading: true, value: null });
  const generation = useRef(0);
  useFocusEffect(
    useCallback(() => {
      const run = ++generation.current;
      (async () => {
        const current = await loadSession();
        if (!current) {
          if (run === generation.current) setStats({ loading: false, value: null });
          return;
        }
        const result = await getAdminOverview(current.accessToken);
        if (run !== generation.current) return;
        setStats({ loading: false, value: result.ok ? result.value : null });
      })();
    }, []),
  );
  const overview = stats.value;
  const [menuOpen, setMenuOpen] = useState(false);
  return (
    <ScreenShell variant="modern">
      <View style={styles.topBar}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Open menu"
          onPress={() => setMenuOpen(true)}
          hitSlop={8}
          style={({ pressed }) => [styles.menuButton, pressed && { opacity: 0.7 }]}
        >
          <Ionicons name="menu" size={22} color={ui.ink} />
        </Pressable>
        <View style={styles.greeting}>
          <Text style={styles.date}>{formatToday()}</Text>
          <Text style={styles.hello} accessibilityRole="header">
            {firstName ? `Hi ${firstName}` : 'Welcome back'}
          </Text>
          <Text style={styles.helloSub}>System administrator workspace.</Text>
        </View>
        <View style={styles.badge} pointerEvents="none" accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
          <Ionicons name="shield-half-outline" size={22} color={TONES.lavender.ink} />
        </View>
      </View>

      <Pressable
        accessibilityRole="button"
        accessibilityLabel="Open Platform overview"
        onPress={() => router.push('/admin/overview')}
        style={({ pressed }) => [styles.hero, pressed && { opacity: 0.9 }]}
      >
        <View style={styles.heroShape} />
        <View style={styles.heroText}>
          <TileLabel tone="lavender">PLATFORM OVERVIEW</TileLabel>
          <Text style={styles.heroTitle}>Platform overview</Text>
          <Text style={styles.heroMeta}>Counts of users, dietitians, clinics, appointments, payments, fees and notifications.</Text>
          <View style={styles.heroButton}>
            <Text style={styles.heroButtonText}>Open overview</Text>
            <Ionicons name="arrow-forward" size={14} color={ui.card} />
          </View>
        </View>
        <View style={styles.heroIcon}>
          <Ionicons name="stats-chart" size={34} color={TONES.lavender.ink} />
        </View>
      </Pressable>

      <View style={styles.sectionRow}>
        <SectionTitle title="Key statistics" />
        {overview?.generatedAt ? <Text style={styles.updated}>Updated {formatDate(overview.generatedAt)}</Text> : null}
      </View>
      {stats.loading && !overview ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading platform statistics" /> : null}
      {!stats.loading && !overview ? (
        <View style={styles.unavailable}>
          <Ionicons name="cloud-offline-outline" size={16} color={ui.muted} />
          <Text style={styles.unavailableText}>Statistics are unavailable right now. Open Platform overview to try again.</Text>
        </View>
      ) : null}
      {overview ? (
        <>
          <View style={styles.kpiStrip}>
            <Kpi iconName="people" tone="sage" label="Users" value={overview.users.total} />
            <Kpi iconName="medkit" tone="lavender" label="Dietitians" value={overview.dietitians.total} />
            <Kpi iconName="business" tone="sand" label="Clinics" value={overview.clinics} />
            <Kpi iconName="calendar" tone="mist" label="Appointments" value={overview.appointments.total} />
          </View>
          <DonutCard
            title="Accounts by role"
            total={overview.users.total}
            rows={overview.users.byStatus.map((item) => ({ ...item, label: ROLE_LABELS[item.key] ?? item.key }))}
          />
          {overview.appointments.total > 0 ? (
            <ColumnCard title="Appointments by status" total={overview.appointments.total} rows={overview.appointments.byStatus} />
          ) : null}
        </>
      ) : null}

      <SideMenu visible={menuOpen} onClose={() => setMenuOpen(false)} name={firstName} sections={ADMIN_MENU_SECTIONS} footer={ADMIN_MENU_FOOTER} />
    </ScreenShell>
  );
}

const ROLE_LABELS = { User: 'Users', Dietitian: 'Dietitians', ClinicAdmin: 'Clinic administrators', Admin: 'System administrators' };
const CHART_TONES = ['sage', 'lavender', 'sand', 'blush', 'mist'];

// The Admin drawer: catalog, operations and dietitian screens (same routes as before). Users, Clinics and
// Restaurants are bottom-navigation tabs.
const ADMIN_MENU_SECTIONS = [
  {
    key: 'management',
    title: 'Platform management',
    links: [
      { key: 'dishes', label: 'Dishes', href: '/admin/dishes', iconName: 'fast-food-outline', tone: 'blush' },
      { key: 'foods', label: 'Foods', href: '/admin/foods', iconName: 'nutrition-outline', tone: 'mist' },
      { key: 'meals', label: 'Meals and recipes', href: '/admin/meals', iconName: 'book-outline', tone: 'sage' },
    ],
  },
  {
    key: 'operations',
    title: 'Platform operations',
    links: [
      { key: 'ai', label: 'AI settings', href: '/admin/ai-settings', iconName: 'sparkles-outline', tone: 'lavender' },
      { key: 'audit', label: 'Audit log', href: '/admin/audit-log', iconName: 'document-text-outline', tone: 'mist' },
      { key: 'fees', label: 'Platform fees', href: '/admin/platform-fees', iconName: 'card-outline', tone: 'sand' },
    ],
  },
  {
    key: 'dietitians',
    title: 'Dietitian management',
    links: [
      { key: 'applications', label: 'Dietitian applications', href: '/admin/dietitian-applications', iconName: 'medkit-outline', tone: 'sage' },
      { key: 'verification', label: 'Dietitian verification', href: '/admin/dietitian-verification', iconName: 'shield-checkmark-outline', tone: 'blush' },
    ],
  },
];

// Pinned to the bottom of the drawer, as for the Clinic Manager. Sign out is the same as the Profile's Sign out.
const ADMIN_MENU_FOOTER = [
  { key: 'profile', label: 'Profile', iconName: 'person-circle-outline', tone: 'mist', href: '/profile' },
  {
    key: 'signout',
    label: 'Sign out',
    iconName: 'log-out-outline',
    tone: 'blush',
    onPress: async () => {
      await signOutSession();
      router.replace('/welcome');
    },
  },
];

function Kpi({ iconName, tone, label, value }) {
  const look = TONES[tone] ?? TONES.white;
  return (
    <View style={styles.kpi} accessible accessibilityLabel={`${label}: ${value}`}>
      <View style={[styles.kpiIcon, { backgroundColor: look.bg }]}>
        <Ionicons name={iconName} size={15} color={look.ink} />
      </View>
      <Text style={styles.kpiValue} numberOfLines={1} adjustsFontSizeToFit>
        {Number(value).toLocaleString()}
      </Text>
      <Text style={styles.kpiLabel} numberOfLines={1}>
        {label}
      </Text>
    </View>
  );
}

// Donut of the server's account counts per role; each arc is that role's share of the total.
function DonutCard({ title, total, rows }) {
  const shown = rows.filter((row) => row.count > 0);
  if (!total || shown.length === 0) return null;
  const size = 132;
  const stroke = 18;
  const r = (size - stroke) / 2;
  const c = 2 * Math.PI * r;
  const gap = shown.length > 1 ? 3 : 0;
  let offset = 0;
  return (
    <View style={styles.chartCard}>
      <Text style={styles.chartTitle}>{title}</Text>
      <View style={styles.donutRow}>
        <View style={{ width: size, height: size }} accessible accessibilityLabel={`${title}: ${total} accounts`}>
          <Svg width={size} height={size}>
            <Circle cx={size / 2} cy={size / 2} r={r} stroke={ui.line} strokeWidth={stroke} fill="none" />
            {shown.map((row, index) => {
              const length = (row.count / total) * c;
              const arc = (
                <Circle
                  key={row.key}
                  cx={size / 2}
                  cy={size / 2}
                  r={r}
                  stroke={TONES[CHART_TONES[index % CHART_TONES.length]].bg}
                  strokeWidth={stroke}
                  fill="none"
                  strokeDasharray={`${Math.max(0, length - gap)} ${c}`}
                  strokeDashoffset={-offset}
                  transform={`rotate(-90 ${size / 2} ${size / 2})`}
                />
              );
              offset += length;
              return arc;
            })}
          </Svg>
          <View style={styles.donutCenter} pointerEvents="none">
            <Text style={styles.donutValue}>{Number(total).toLocaleString()}</Text>
            <Text style={styles.donutLabel}>accounts</Text>
          </View>
        </View>
        <View style={styles.legend}>
          {shown.map((row, index) => (
            <View key={row.key} style={styles.legendRow} accessible accessibilityLabel={`${row.label}: ${row.count}`}>
              <View style={[styles.legendDot, { backgroundColor: TONES[CHART_TONES[index % CHART_TONES.length]].bg, borderColor: TONES[CHART_TONES[index % CHART_TONES.length]].ink }]} />
              <View style={{ flex: 1 }}>
                <Text style={styles.legendLabel} numberOfLines={1}>
                  {row.label}
                </Text>
                <Text style={styles.legendValue}>
                  {row.count.toLocaleString()} · {Math.round((row.count / total) * 100)}%
                </Text>
              </View>
            </View>
          ))}
        </View>
      </View>
    </View>
  );
}

// Vertical bars of the server's appointment counts per status (every status it returned, zeros included).
function ColumnCard({ title, total, rows }) {
  if (!total || rows.length === 0) return null;
  const max = Math.max(1, ...rows.map((row) => row.count));
  const height = 120;
  return (
    <View style={styles.chartCard}>
      <View style={styles.chartHead}>
        <Text style={styles.chartTitle}>{title}</Text>
        <Text style={styles.chartTotal}>{Number(total).toLocaleString()} total</Text>
      </View>
      <View style={styles.columns}>
        {rows.map((row, index) => {
          const look = TONES[CHART_TONES[index % CHART_TONES.length]];
          return (
            <View key={row.key} style={styles.column} accessible accessibilityLabel={`${row.key}: ${row.count}`}>
              <Text style={styles.columnValue}>{row.count.toLocaleString()}</Text>
              <View style={[styles.columnTrack, { height }]}>
                <View style={[styles.columnFill, { height: row.count > 0 ? Math.max(6, (row.count / max) * height) : 0, backgroundColor: look.bg, borderColor: look.ink }]} />
              </View>
              <Text style={styles.columnLabel} numberOfLines={2}>
                {row.key.replace(/([a-z])([A-Z])/g, '$1 $2')}
              </Text>
            </View>
          );
        })}
      </View>
    </View>
  );
}

function SectionTitle({ title }) {
  return (
    <Text style={styles.section} accessibilityRole="header">
      {title}
    </Text>
  );
}

const styles = StyleSheet.create({
  topBar: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 12, paddingTop: 4 },
  greeting: { flex: 1, gap: 2 },
  date: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  hello: { fontFamily: font.bold, fontSize: 24, color: ui.ink, letterSpacing: -0.5 },
  helloSub: { fontFamily: font.regular, fontSize: 13, color: ui.muted },
  badge: { width: 44, height: 44, borderRadius: 22, backgroundColor: ui.lavender, alignItems: 'center', justifyContent: 'center' },
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, backgroundColor: ui.lavender, borderRadius: 26, paddingVertical: 18, paddingLeft: 20, paddingRight: 16, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -60, top: -40, width: 220, height: 240, borderRadius: 120, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroText: { flex: 1, gap: 4 },
  heroTitle: { fontFamily: font.bold, fontSize: 21, color: ui.ink, letterSpacing: -0.5 },
  heroMeta: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  heroButton: { marginTop: 8, alignSelf: 'flex-start', flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: ui.ink, borderRadius: 999, paddingHorizontal: 14, paddingVertical: 8 },
  heroButtonText: { fontFamily: font.semibold, fontSize: 12, color: ui.card },
  heroIcon: { width: 76, height: 76, borderRadius: 38, borderWidth: 4, borderColor: ui.card, backgroundColor: 'rgba(255,255,255,0.7)', alignItems: 'center', justifyContent: 'center' },
  sectionRow: { flexDirection: 'row', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 },
  updated: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  unavailable: { flexDirection: 'row', alignItems: 'center', gap: 8, padding: 12, borderRadius: 16, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  unavailableText: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  menuButton: { width: 44, height: 44, borderRadius: 14, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, alignItems: 'center', justifyContent: 'center' },
  kpiStrip: { flexDirection: 'row', gap: 8 },
  kpi: { flex: 1, alignItems: 'center', gap: 3, paddingVertical: 12, paddingHorizontal: 4, borderRadius: 18, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  kpiIcon: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  kpiValue: { fontFamily: font.bold, fontSize: 18, color: ui.ink, letterSpacing: -0.4 },
  kpiLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  donutRow: { flexDirection: 'row', alignItems: 'center', gap: 16 },
  donutCenter: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, alignItems: 'center', justifyContent: 'center' },
  donutValue: { fontFamily: font.bold, fontSize: 24, color: ui.ink, letterSpacing: -0.5 },
  donutLabel: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  legend: { flex: 1, gap: 10 },
  legendRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  legendDot: { width: 12, height: 12, borderRadius: 6, borderWidth: 1.5 },
  legendLabel: { fontFamily: font.medium, fontSize: 12, color: ui.ink },
  legendValue: { fontFamily: font.semibold, fontSize: 11, color: ui.inkSoft },
  columns: { flexDirection: 'row', alignItems: 'flex-end', justifyContent: 'space-around', gap: 8 },
  column: { flex: 1, alignItems: 'center', gap: 6, maxWidth: 72 },
  columnValue: { fontFamily: font.bold, fontSize: 13, color: ui.ink },
  columnTrack: { width: 28, borderRadius: 10, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line, justifyContent: 'flex-end', overflow: 'hidden' },
  columnFill: { width: '100%', borderRadius: 9, borderWidth: 1.5 },
  columnLabel: { fontFamily: font.medium, fontSize: 11, color: ui.inkSoft, textAlign: 'center' },
  chartCard: { gap: 12, padding: 16, borderRadius: 22, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  chartHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  chartTitle: { flex: 1, fontFamily: font.bold, fontSize: 15, color: ui.ink },
  chartTotal: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  section: { fontFamily: font.bold, fontSize: 17, color: ui.ink, letterSpacing: -0.3, marginTop: 6 },
});
