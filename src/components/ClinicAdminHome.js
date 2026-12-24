import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { getClinicDashboard, listClinicAppointments } from '../api/clinicAdmin';
import {
  CLINIC_SECTIONS,
  chooseClinic,
  describeHubState,
  overviewRows,
  plannedLabel,
} from '../lib/clinicAdminUi';
import { displayFirstName, formatToday } from '../lib/homeToday';
import { clearSession, signOutSession } from '../session';

// Pinned to the bottom of the Clinic Manager's drawer. Sign out is the same as the Profile's Sign out button.
const MENU_FOOTER = [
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
import { font, ui } from '../theme';
import { Chip, IconBadge, PillButton, PillToggle, Ring, Tile, TileLabel, TONES } from './modern';
import { ScreenShell } from './ScreenShell';
import { SideMenu } from './SideMenu';
import { MessageBox } from './ui';

// Quick actions: existing clinic sections (same routes and availability rules), shown as small pastel tiles.
const QUICK_KEYS = ['dietitians', 'clients', 'appointments', 'statistics'];
const QUICK_LABELS = Object.freeze({ dietitians: 'Dietitians', clients: 'Clients', appointments: 'Schedule', statistics: 'Statistics' });

function dayParts(iso) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return { day: '—', month: '' };
  return { day: String(date.getDate()), month: date.toLocaleDateString(undefined, { month: 'short' }) };
}

function whenText(iso) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  return `${date.toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' })} · ${date.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })}`;
}

const modeText = (mode) => (mode === 'InPerson' ? 'In person' : mode === 'Online' ? 'Online' : null);

// The clinic chosen on the dashboard, kept while the app runs so Home reopens on the same clinic.
let rememberedClinicId = null;

/**
 * FR-071 clinic administrator Home. Replaces the Regular User Today screen for this role. Shows the managed clinic,
 * overview counts computed by the server, and entry points; requirements not built yet are labelled, not faked.
 */
export function ClinicAdminHome({ session, clinics, onRetry }) {
  const [clinicId, setClinicId] = useState(() => chooseClinic(clinics, rememberedClinicId)?.clinicId ?? null);
  const [state, setState] = useState({ loading: true, dashboard: null, error: null });
  // Upcoming clinic appointments (first page of the existing list); null while loading or if it fails.
  const [upcoming, setUpcoming] = useState(null);
  const [menuOpen, setMenuOpen] = useState(false);
  const generation = useRef(0);
  const hub = describeHubState({ loading: false, error: null, clinics });

  const loadDashboard = useCallback(async () => {
    if (!clinicId) return;
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: !current.dashboard || current.dashboard.clinic.clinicId !== clinicId, error: null }));
    const [result, appointmentsResult] = await Promise.all([
      getClinicDashboard(session.accessToken, clinicId),
      listClinicAppointments(session.accessToken, clinicId, { scope: 'upcoming' }).catch(() => null),
    ]);
    if (run !== generation.current) return;
    setUpcoming(appointmentsResult?.ok ? appointmentsResult.page.items : null);
    if (result.unauthorized) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    setState({ loading: false, dashboard: result.ok ? result.dashboard : null, error: result.ok ? null : result });
  }, [clinicId, session.accessToken]);

  useFocusEffect(
    useCallback(() => {
      loadDashboard();
    }, [loadDashboard]),
  );

  const name = session?.user?.fullName || session?.user?.FullName || null;
  const firstName = displayFirstName(name);
  const header = (
    <View style={styles.topBar}>
      {/* Same as the Regular User Home: the menu button sits on the left, where the menu slides in from. */}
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
        <Text style={styles.helloSub}>Clinic administrator workspace.</Text>
      </View>
      {/* Decorative only: no action, hidden from screen readers. */}
      <View style={styles.badge} accessible={false} importantForAccessibility="no-hide-descendants" pointerEvents="none">
        <Ionicons name="business" size={20} color={TONES.sage.ink} />
      </View>
    </View>
  );

  if (hub.kind === 'noClinic') {
    return (
      <ScreenShell variant="modern">
        {header}
        <Tile tone="sand" style={styles.card}>
          <TileLabel tone="sand">{hub.title}</TileLabel>
          <Text style={styles.cardBody}>{hub.body}</Text>
          <PillButton title="Try again" onPress={onRetry} light />
        </Tile>
        <EntryTile section={CLINIC_SECTIONS.find((item) => item.key === 'payments')} wide />
        <ProfileTile />
        <SideMenu
          visible={menuOpen}
          onClose={() => setMenuOpen(false)}
          name={firstName}
          footer={MENU_FOOTER}
          sections={[
            {
              key: 'clinic',
              title: 'Your clinic',
              links: CLINIC_SECTIONS.filter((item) => item.key === 'payments' && item.available).map((item) => ({
                key: item.key,
                label: item.title,
                iconName: item.iconName,
                tone: item.tone,
                href: item.route,
              })),
            },
          ]}
        />
      </ScreenShell>
    );
  }

  const selectClinic = (value) => {
    rememberedClinicId = value;
    setClinicId(value);
  };
  const dashboard = state.dashboard?.clinic.clinicId === clinicId ? state.dashboard : null;

  const now = Date.now();
  const open = (upcoming ?? [])
    .filter((item) => !item.isPast && new Date(item.startsAt).getTime() >= now)
    .sort((a, b) => new Date(a.startsAt) - new Date(b.startsAt));
  const next = open[0] ?? null;
  const later = open.slice(1, 3);
  const sectionLink = (key, label) => {
    const section = CLINIC_SECTIONS.find((item) => item.key === key && item.available);
    if (!section) return null;
    const href = clinicId && section.route !== '/payments' ? { pathname: section.route, params: { clinicId } } : section.route;
    return { key, label: label ?? section.title, iconName: section.iconName, tone: section.tone, href };
  };
  const menuSections = [
    {
      key: 'clinic',
      title: 'Your clinic',
      links: [sectionLink('information', 'Clinic information'), sectionLink('payments'), sectionLink('fee')].filter(Boolean),
    },
  ].filter((group) => group.links.length > 0);
  const openAppointments = () => router.push({ pathname: '/clinic/appointments', params: { clinicId } });

  function renderHero(data) {
    return (
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={next ? `Next clinic visit, ${whenText(next.startsAt)}` : 'No upcoming clinic visits. Open appointments'}
        onPress={openAppointments}
        style={({ pressed }) => [styles.hero, pressed && { opacity: 0.92 }]}
      >
        <View style={styles.heroShape} />
        <View style={styles.heroText}>
          <TileLabel tone="lavender">{next ? 'NEXT CLINIC VISIT' : (data.clinic.name || 'YOUR CLINIC').toUpperCase()}</TileLabel>
          <Text style={styles.heroTitle}>{next ? next.clientName || 'Client' : 'No upcoming visits'}</Text>
          <Text style={styles.heroMeta}>
            {next
              ? [whenText(next.startsAt), next.dietitianName ? `with ${next.dietitianName}` : null, modeText(next.mode)].filter(Boolean).join(' · ')
              : 'Booked appointments at your clinic will appear here.'}
          </Text>
          <View style={styles.heroButton}>
            <Text style={styles.heroButtonText}>{next ? 'View appointments' : 'Open schedule'}</Text>
            <Ionicons name="arrow-forward" size={15} color={ui.card} />
          </View>
        </View>
        {next ? (
          <View style={styles.heroDate}>
            <Text style={styles.heroDay}>{dayParts(next.startsAt).day}</Text>
            <Text style={styles.heroMonth}>{dayParts(next.startsAt).month}</Text>
          </View>
        ) : (
          <View style={styles.heroDate}>
            <Ionicons name="calendar-outline" size={34} color={TONES.lavender.ink} />
          </View>
        )}
      </Pressable>
    );
  }

  function renderOverview(data) {
    const total = data.overview?.dietitianCount ?? 0;
    const verified = data.overview?.verifiedDietitianCount ?? 0;
    const booked = data.overview?.upcomingBookedAppointmentCount ?? 0;
    const share = total > 0 ? verified / total : 0;
    return (
      <>
        <Text style={styles.section} accessibilityRole="header">{data.clinic.name}</Text>
        <View style={styles.progressCard} accessibilityLabel="Clinic overview">
          <View style={styles.ringWrap}>
            <Ring percent={Math.round(share * 100)} size={104} stroke={10} color={TONES.sage.ink} track="rgba(255,255,255,0.7)" />
            <View style={styles.ringCenter}>
              <Text style={styles.ringValue}>{`${verified}/${total}`}</Text>
              <Text style={styles.ringUnit}>verified</Text>
            </View>
          </View>
          <View style={styles.statList}>
            {overviewRows(data.overview).map((row) => (
              <View key={row.key} style={styles.stat}>
                <View style={styles.statIcon}>
                  <Ionicons name={row.key === 'dietitians' ? 'medkit-outline' : 'calendar-outline'} size={15} color={ui.ink} />
                </View>
                <View style={{ flex: 1 }}>
                  <Text style={styles.statValueBig}>{row.value}</Text>
                  <Text style={styles.statLabel}>{row.label}</Text>
                  <Text style={styles.statDetail}>{row.detail}</Text>
                </View>
              </View>
            ))}
          </View>
        </View>
      </>
    );
  }

  function renderUpcoming() {
    if (!later.length) return null;
    return (
      <>
        <View style={styles.sectionRow}>
          <Text style={styles.section} accessibilityRole="header">After that</Text>
          <Pressable accessibilityRole="button" onPress={openAppointments} hitSlop={6} style={styles.sectionLink}>
            <Text style={styles.sectionLinkText}>See all</Text>
            <Ionicons name="chevron-forward" size={14} color={ui.muted} />
          </Pressable>
        </View>
        {later.map((item) => {
          const parts = dayParts(item.startsAt);
          const booked = item.status === 'Booked';
          return (
            <Pressable
              key={item.appointmentId}
              accessibilityRole="button"
              accessibilityLabel={`${item.clientName || 'Client'}, ${whenText(item.startsAt)}`}
              onPress={openAppointments}
              style={({ pressed }) => [styles.visitCard, pressed && { opacity: 0.85 }]}
            >
              <View style={styles.visitDate}>
                <Text style={styles.visitDay}>{parts.day}</Text>
                <Text style={styles.visitMonth}>{parts.month}</Text>
              </View>
              <View style={styles.visitText}>
                <Text style={styles.visitName}>{item.clientName || 'Client'}</Text>
                <Text style={styles.visitMeta}>
                  {[whenText(item.startsAt), item.dietitianName, modeText(item.mode)].filter(Boolean).join(' · ')}
                </Text>
                {item.status ? (
                  <Text style={[styles.statusChip, booked ? styles.statusBooked : styles.statusWaiting]}>
                    {booked ? 'Confirmed' : item.status === 'PendingDeposit' ? 'Waiting for deposit' : item.status}
                  </Text>
                ) : null}
              </View>
            </Pressable>
          );
        })}
      </>
    );
  }

  return (
    <ScreenShell variant="modern">
      {header}
      {clinics.length > 1 ? (
        <View style={styles.switcher}>
          <Text style={styles.switcherLabel}>Your clinics</Text>
          <PillToggle
            options={clinics.map((clinic) => ({ value: clinic.clinicId, label: clinic.name }))}
            value={clinicId}
            onChange={selectClinic}
          />
        </View>
      ) : null}

      {state.loading && !dashboard ? (
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} accessibilityLabel="Loading your clinic" />
        </View>
      ) : null}

      {state.error && !dashboard ? (
        <>
          <MessageBox {...state.error} />
          <PillButton title="Try again" onPress={loadDashboard} />
        </>
      ) : null}

      {dashboard ? (
        <>
          {renderHero(dashboard)}
          {renderOverview(dashboard)}

          <Text style={styles.section} accessibilityRole="header">Quick actions</Text>
          <View style={styles.quickRow}>
            {QUICK_KEYS.map((key) => CLINIC_SECTIONS.find((item) => item.key === key)).filter(Boolean).map((section) => (
              <QuickTile key={section.key} section={section} clinicId={clinicId} />
            ))}
          </View>

          {renderUpcoming()}

        </>
      ) : null}
      <SideMenu visible={menuOpen} onClose={() => setMenuOpen(false)} name={firstName} sections={menuSections} footer={MENU_FOOTER} />
    </ScreenShell>
  );
}

function sectionOpener(section, clinicId) {
  return () => router.push(clinicId && section.route !== '/payments' ? { pathname: section.route, params: { clinicId } } : section.route);
}

function QuickTile({ section, clinicId }) {
  const open = sectionOpener(section, clinicId);
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={section.available ? `Open ${section.title}` : `${section.title}, not available yet`}
      disabled={!section.available}
      onPress={section.available ? open : undefined}
      style={({ pressed }) => [styles.quick, { backgroundColor: TONES[section.tone]?.bg ?? ui.card }, !section.available && { opacity: 0.6 }, pressed && { opacity: 0.8 }]}
    >
      <IconBadge iconName={section.iconName} tone="white" size={36} />
      <Text style={styles.quickLabel}>{QUICK_LABELS[section.key] ?? section.title}</Text>
    </Pressable>
  );
}

function MoreRow({ iconName, tone, title, body, onPress, divider = true, trailing = null }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={`Open ${title}`}
      disabled={!onPress}
      onPress={onPress}
      style={({ pressed }) => [styles.moreRow, divider && styles.moreDivider, pressed && { opacity: 0.7 }]}
    >
      <IconBadge iconName={iconName} tone={tone} size={34} />
      <View style={styles.entryText}>
        <Text style={styles.moreTitle}>{title}</Text>
        {body ? <Text style={styles.moreBody}>{body}</Text> : null}
      </View>
      {trailing ?? (onPress ? <Ionicons name="chevron-forward" size={16} color={ui.muted} /> : null)}
    </Pressable>
  );
}

function EntryTile({ section, clinicId, wide = false, row = false }) {
  if (!section) return null;
  const planned = plannedLabel(section);
  const open = sectionOpener(section, clinicId);
  if (row) {
    return (
      <MoreRow
        iconName={section.iconName}
        tone={section.tone}
        title={section.title}
        body={section.body}
        onPress={section.available ? open : undefined}
        trailing={planned ? <Chip label={planned} tone="sand" /> : null}
      />
    );
  }
  return (
    <Tile
      tone={section.available ? section.tone : 'white'}
      style={[styles.entryWide, !section.available && styles.entryPlanned]}
      onPress={section.available ? open : undefined}
      accessibilityLabel={section.available ? `Open ${section.title}` : undefined}
    >
      <View style={styles.entryRow}>
        <IconBadge iconName={section.iconName} tone={section.available ? 'white' : 'sand'} size={36} />
        <View style={styles.entryText}>
          <Text style={styles.moreTitle}>{section.title}</Text>
          <Text style={styles.moreBody}>{section.body}</Text>
          {planned ? (
            <View style={styles.plannedChip}>
              <Chip label={planned} tone="sand" />
            </View>
          ) : null}
        </View>
      </View>
    </Tile>
  );
}

function ProfileTile() {
  return (
    <Tile tone="white" style={styles.profileRow} onPress={() => router.push('/profile')} accessibilityLabel="Open Profile">
      <View style={styles.entryRow}>
        <IconBadge iconName="person-outline" tone="mist" />
        <View style={styles.entryText}>
          <Text style={styles.entryTitle}>Profile</Text>
          <Text style={styles.cardBody}>Account details and sign-in methods.</Text>
        </View>
        <Ionicons name="chevron-forward" size={18} color={ui.muted} />
      </View>
    </Tile>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 60, alignItems: 'center' },
  topBar: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 12, paddingTop: 4 },
  greeting: { flex: 1, gap: 2 },
  date: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  hello: { fontFamily: font.bold, fontSize: 24, color: ui.ink, letterSpacing: -0.5 },
  helloSub: { fontFamily: font.regular, fontSize: 13, color: ui.muted },
  menuButton: { width: 44, height: 44, borderRadius: 14, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, alignItems: 'center', justifyContent: 'center' },
  badge: { width: 44, height: 44, borderRadius: 22, backgroundColor: ui.sage, alignItems: 'center', justifyContent: 'center' },
  profileButton: { width: 40, height: 40, borderRadius: 20, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, alignItems: 'center', justifyContent: 'center' },
  switcher: { gap: 6, marginTop: 4 },
  switcherLabel: { fontFamily: font.bold, fontSize: 12, color: ui.muted, textTransform: 'uppercase', letterSpacing: 0.6 },
  card: { gap: 8, paddingVertical: 14, paddingHorizontal: 14, marginTop: 10 },
  cardBody: { fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.inkSoft, flexShrink: 1 },
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, backgroundColor: ui.lavender, borderRadius: 26, paddingVertical: 18, paddingLeft: 20, paddingRight: 16, overflow: 'hidden', minHeight: 150 },
  heroShape: { position: 'absolute', right: -60, top: -40, width: 240, height: 260, borderRadius: 130, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroText: { flex: 1, gap: 4 },
  heroTitle: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.5 },
  heroMeta: { fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.inkSoft },
  heroButton: { marginTop: 10, alignSelf: 'flex-start', flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: ui.ink, borderRadius: 999, paddingHorizontal: 16, paddingVertical: 10 },
  heroButtonText: { fontFamily: font.semibold, fontSize: 13, color: ui.card },
  heroDate: { width: 88, height: 88, borderRadius: 44, borderWidth: 4, borderColor: ui.card, backgroundColor: 'rgba(255,255,255,0.7)', alignItems: 'center', justifyContent: 'center' },
  heroDay: { fontFamily: font.bold, fontSize: 28, lineHeight: 32, color: TONES.lavender.ink },
  heroMonth: { fontFamily: font.medium, fontSize: 12, color: TONES.lavender.ink },
  section: { fontFamily: font.bold, fontSize: 17, color: ui.ink, letterSpacing: -0.3, marginTop: 6 },
  sectionRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 6 },
  sectionLink: { flexDirection: 'row', alignItems: 'center', gap: 2 },
  sectionLinkText: { fontFamily: font.medium, fontSize: 13, color: ui.muted },
  progressCard: { flexDirection: 'row', alignItems: 'center', gap: 16, backgroundColor: ui.sage, borderRadius: 24, padding: 16 },
  ringWrap: { alignItems: 'center', justifyContent: 'center' },
  ringCenter: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, alignItems: 'center', justifyContent: 'center' },
  ringValue: { fontFamily: font.bold, fontSize: 20, color: ui.ink, letterSpacing: -0.5 },
  ringUnit: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  statList: { flex: 1, gap: 14, borderLeftWidth: 1, borderLeftColor: ui.sageTrack, paddingLeft: 14 },
  stat: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  statIcon: { width: 30, height: 30, borderRadius: 15, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  statValueBig: { fontFamily: font.bold, fontSize: 20, color: ui.ink, letterSpacing: -0.4 },
  statLabel: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  statDetail: { fontFamily: font.regular, fontSize: 11, color: ui.inkSoft },
  quickRow: { flexDirection: 'row', gap: 10 },
  quick: { flex: 1, alignItems: 'center', gap: 8, borderRadius: 18, paddingVertical: 14, paddingHorizontal: 4 },
  quickLabel: { fontFamily: font.medium, fontSize: 11, color: ui.ink, textAlign: 'center' },
  visitCard: { flexDirection: 'row', alignItems: 'center', gap: 14, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, borderRadius: 22, padding: 12 },
  visitDate: { width: 64, height: 64, borderRadius: 16, backgroundColor: ui.lavender, alignItems: 'center', justifyContent: 'center' },
  visitDay: { fontFamily: font.bold, fontSize: 22, lineHeight: 26, color: TONES.lavender.ink },
  visitMonth: { fontFamily: font.medium, fontSize: 12, color: TONES.lavender.ink },
  visitText: { flex: 1, gap: 3 },
  visitName: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  visitMeta: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  statusChip: { alignSelf: 'flex-start', marginTop: 2, fontFamily: font.semibold, fontSize: 11, borderRadius: 999, overflow: 'hidden', paddingVertical: 2, paddingHorizontal: 8 },
  statusBooked: { backgroundColor: ui.sage, color: TONES.sage.ink },
  statusWaiting: { backgroundColor: ui.sand, color: TONES.sand.ink },
  moreList: { backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14 },
  moreRow: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 12 },
  moreDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  moreTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  moreBody: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  entryWide: { marginTop: 10, paddingVertical: 12, paddingHorizontal: 12 },
  profileRow: { paddingVertical: 12, paddingHorizontal: 12, marginTop: 12 },
  entryTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  entryPlanned: { opacity: 0.85 },
  entryRow: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  entryText: { flex: 1, gap: 2 },
  plannedChip: { flexDirection: 'row', marginTop: 4 },
});
