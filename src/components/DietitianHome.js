import Ionicons from '@expo/vector-icons/Ionicons';
import { router } from 'expo-router';
import { useEffect, useState } from 'react';
import { Pressable, StyleSheet, Text, useWindowDimensions, View } from 'react-native';
import Svg, { Circle, Defs, LinearGradient, Path, Rect, Stop } from 'react-native-svg';
import { listDietitianAppointments } from '../api/appointments';
import { displayFirstName, greetingFor } from '../lib/homeToday';
import { ScreenShell } from './ScreenShell';
import { Ring, TONES } from './modern';
import { font, ui } from '../theme';

const ACCENT = ui.ink;

// Same four-square shortcut row as the Regular User Home, with dietitian tools.
const QUICK_ACTIONS = [
  { key: 'addTime', iconName: 'add-circle-outline', label: 'Add time', href: '/availability/edit', tone: 'blush' },
  { key: 'reminders', iconName: 'notifications-outline', label: 'Reminders', href: '/appointment-reminders', tone: 'mist' },
  { key: 'price', iconName: 'pricetag-outline', label: 'Price', href: '/consultation-price', tone: 'sage' },
  { key: 'profile', iconName: 'id-card-outline', label: 'My profile', href: '/dietitian-profile', tone: 'lavender' },
];

function isOpenFuture(item, now) {
  if (item.status !== 'Booked' && item.status !== 'PendingDeposit') return false;
  const start = new Date(item.startsAt).getTime();
  return !Number.isNaN(start) && start >= now;
}

function dayParts(iso) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return { day: '—', month: '' };
  return { day: String(date.getDate()), month: date.toLocaleDateString(undefined, { month: 'short' }) };
}

// FR-061 to FR-064. Home for a dietitian account, laid out like the Regular User Home:
// greeting, the next visit as the hero card, this week's visits as the ring card,
// four shortcuts, then the visit after the next one.
export function DietitianHome({ session, clientCount }) {
  const { height, fontScale } = useWindowDimensions();
  // NFR-010. With larger phone text the page no longer fits one screen, so it must scroll.
  const fitsOneScreen = fontScale <= 1;
  const compact = height < 760;
  const [appointments, setAppointments] = useState(null);

  useEffect(() => {
    let active = true;
    (async () => {
      if (!session?.accessToken) return;
      const result = await listDietitianAppointments(session.accessToken);
      if (active) setAppointments(result.ok ? result.items : []);
    })();
    return () => {
      active = false;
    };
  }, [session?.accessToken]);

  const name = session?.user?.fullName || session?.user?.FullName || null;
  const firstName = displayFirstName(name);
  const now = Date.now();
  const upcoming = (appointments ?? [])
    .filter((item) => isOpenFuture(item, now))
    .sort((a, b) => new Date(a.startsAt) - new Date(b.startsAt));
  const next = upcoming[0] ?? null;
  const after = upcoming[1] ?? null;
  const weekEnd = now + 7 * 24 * 60 * 60 * 1000;
  const week = upcoming.filter((item) => new Date(item.startsAt).getTime() <= weekEnd);
  const confirmed = week.filter((item) => item.status === 'Booked').length;
  const waiting = week.filter((item) => item.status === 'PendingDeposit').length;
  const online = week.filter((item) => item.mode === 'Online').length;
  const ringSize = compact ? 80 : 116;
  const openAppointments = () => router.push('/appointments');

  return (
    <ScreenShell variant="modern" disableContentScroll={fitsOneScreen}>
      <View style={styles.topBar}>
        <View style={styles.greeting}>
          <Text style={styles.hello} accessibilityRole="header" numberOfLines={1} adjustsFontSizeToFit minimumFontScale={0.8}>
            {greetingFor()}
            {firstName ? `, ${firstName}` : ''} 👋
          </Text>
          {compact ? null : <Text style={styles.helloSub}>
              {typeof clientCount === 'number' ? `${clientCount} active ${clientCount === 1 ? 'client' : 'clients'} · ` : ''}Here is your week.
            </Text>}
        </View>
      </View>

      <Pressable
        accessibilityRole="button"
        accessibilityLabel={next ? `Next visit, ${next.dateLabel} ${next.startTimeLabel}. View appointment` : 'Set your open times'}
        onPress={() => (next ? router.push(`/appointments/${next.appointmentId}`) : router.push('/availability'))}
        style={({ pressed }) => [styles.hero, compact && styles.heroCompact, pressed && { opacity: 0.92 }]}
      >
        <View style={styles.heroShape} />
        <View style={styles.heroText}>
          <Text style={[styles.heroTitle, compact && styles.heroTitleSmall]} numberOfLines={2}>
            {next ? 'Next visit' : 'No visits yet'}
          </Text>
          <Text style={[styles.heroMeta, compact && styles.heroMetaCompact]} numberOfLines={2}>
            {next
              ? [next.dateLabel, next.startTimeLabel, next.clientDisplayName || 'Client'].filter(Boolean).join(' · ')
              : appointments
                ? 'Add open times so clients can book you.'
                : '—'}
          </Text>
          <View style={[styles.heroButton, compact && styles.heroButtonCompact]}>
            <Text style={styles.heroButtonText}>{next ? 'View appointment' : 'Set open times'}</Text>
            <Ionicons name="arrow-forward" size={15} color={ui.card} />
          </View>
        </View>
        <View style={[styles.heroPhoto, compact && styles.heroPhotoCompact, { overflow: 'hidden' }]} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
          {/* Illustration: a consultation card with a leaf and a checked visit, on a sage-to-lavender ground. */}
          <Svg width="100%" height="100%" viewBox="0 0 112 112">
            <Defs>
              <LinearGradient id="visitBg" x1="0" y1="0" x2="1" y2="1">
                <Stop offset="0" stopColor="#DCEBD3" />
                <Stop offset="1" stopColor="#E3DAF3" />
              </LinearGradient>
              <LinearGradient id="visitLeaf" x1="0" y1="0" x2="1" y2="1">
                <Stop offset="0" stopColor="#A8C69A" />
                <Stop offset="1" stopColor="#6F9A62" />
              </LinearGradient>
            </Defs>
            <Rect x="0" y="0" width="112" height="112" fill="url(#visitBg)" />
            <Circle cx="88" cy="22" r="20" fill="#FFFFFF" fillOpacity="0.35" />
            <Circle cx="18" cy="94" r="16" fill="#F6EAD7" fillOpacity="0.7" />
            <Rect x="30" y="30" width="52" height="54" rx="12" fill="#FFFFFF" />
            <Rect x="30" y="30" width="52" height="14" rx="12" fill="#C9BCE6" />
            <Rect x="30" y="38" width="52" height="6" fill="#C9BCE6" />
            <Circle cx="42" cy="30" r="3" fill="#6B5C8E" />
            <Circle cx="70" cy="30" r="3" fill="#6B5C8E" />
            <Rect x="38" y="52" width="22" height="4" rx="2" fill="#E6E1EE" />
            <Rect x="38" y="61" width="30" height="4" rx="2" fill="#E6E1EE" />
            <Path d="M58 80 C 58 66 68 58 82 58 C 82 72 72 80 58 80 Z" fill="url(#visitLeaf)" />
            <Path d="M61 77 C 66 71 72 66 78 62" stroke="#FFFFFF" strokeWidth="1.6" strokeLinecap="round" fill="none" />
            <Circle cx="40" cy="75" r="7" fill="#F2B8B5" />
            <Path d="M36.8 75.2 L 39.2 77.4 L 43.4 72.8" stroke="#FFFFFF" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" fill="none" />
          </Svg>
        </View>
      </Pressable>

      {compact ? null : (
        <Text style={styles.section} accessibilityRole="header">
          Your next 7 days
        </Text>
      )}
      <Pressable
        accessibilityRole="button"
        accessibilityLabel="Open My appointments"
        onPress={openAppointments}
        style={({ pressed }) => [styles.progressCard, compact && styles.cardCompact, pressed && { opacity: 0.92 }]}
      >
        <View style={[styles.ringWrap, { width: ringSize, height: ringSize }]}>
          <Ring percent={week.length ? Math.round((confirmed / week.length) * 100) : 0} size={ringSize} stroke={compact ? 9 : 11} color={ui.sageInk} track={ui.sageTrack} />
          <View style={styles.ringCenter} pointerEvents="none">
            <Text style={[styles.ringValue, compact && styles.ringValueCompact]}>{appointments ? week.length : '—'}</Text>
            <Text style={styles.ringUnit}>{week.length === 1 ? 'visit' : 'visits'}</Text>
          </View>
        </View>
        <View style={[styles.statList, compact && styles.statListCompact]}>
          <StatBar tone="sage" iconName="checkmark-circle-outline" label="Confirmed" value={`${confirmed} / ${week.length}`} part={confirmed} whole={week.length} />
          <StatBar tone="sand" iconName="hourglass-outline" label="Deposit due" value={`${waiting} / ${week.length}`} part={waiting} whole={week.length} />
          <StatBar tone="mist" iconName="videocam-outline" label="Online" value={`${online} / ${week.length}`} part={online} whole={week.length} />
        </View>
      </Pressable>

      <View style={styles.quickRow}>
        {QUICK_ACTIONS.map((action) => (
          <Pressable
            key={action.key}
            accessibilityRole="button"
            accessibilityLabel={action.label}
            onPress={() => router.push(action.href)}
            style={({ pressed }) => [styles.quick, { backgroundColor: TONES[action.tone].bg }, compact && styles.quickCompact, pressed && { opacity: 0.75 }]}
          >
            <Ionicons name={action.iconName} size={compact ? 20 : 24} color={TONES[action.tone].ink} />
            <Text style={[styles.quickLabel, compact && styles.quickLabelCompact]} numberOfLines={2}>
              {action.label}
            </Text>
          </Pressable>
        ))}
      </View>

      {compact ? null : (
        <View style={styles.sectionRow}>
          <Text style={styles.section} accessibilityRole="header">
            After that
          </Text>
          <Pressable accessibilityRole="button" accessibilityLabel="Open My appointments" onPress={openAppointments} hitSlop={8} style={styles.sectionLink}>
            <Text style={styles.sectionLinkText}>All</Text>
            <Ionicons name="chevron-forward" size={15} color={ui.muted} />
          </Pressable>
        </View>
      )}
      <Pressable
        accessibilityRole="button"
        onPress={() => (after ? router.push(`/appointments/${after.appointmentId}`) : openAppointments())}
        style={({ pressed }) => [styles.mealCard, compact && styles.cardCompact, pressed && { opacity: 0.85 }]}
      >
        <View style={[styles.datePhoto, compact && styles.datePhotoCompact]}>
          {after ? (
            <>
              <Text style={styles.dateDay}>{dayParts(after.startsAt).day}</Text>
              <Text style={styles.dateMonth}>{dayParts(after.startsAt).month}</Text>
            </>
          ) : (
            <Ionicons name="calendar-clear-outline" size={26} color={TONES.lavender.ink} />
          )}
        </View>
        <View style={styles.mealText}>
          <Text style={styles.mealName} numberOfLines={1}>
            {after ? after.clientDisplayName || 'Client' : 'Nothing else booked'}
          </Text>
          <Text style={styles.mealMeta} numberOfLines={1}>
            {after ? [after.startTimeLabel, after.modeLabel].filter(Boolean).join(' · ') : 'Open My appointments for past visits'}
          </Text>
          {after ? (
            <Text style={[styles.statusChip, after.status === 'Booked' ? styles.statusBooked : styles.statusWaiting]}>
              {after.statusLabel}
            </Text>
          ) : null}
        </View>
      </Pressable>
    </ScreenShell>
  );
}

function StatBar({ tone = 'sage', iconName, label, value, part, whole }) {
  const percent = whole ? Math.min(100, Math.round((part / whole) * 100)) : 0;
  const colors = TONES[tone] ?? TONES.sage;
  return (
    <View style={styles.stat}>
      <View style={styles.statIcon}>
        <Ionicons name={iconName} size={15} color={colors.ink} />
      </View>
      <View style={styles.statBody}>
        <View style={styles.statHead}>
          <Text style={styles.statLabel}>{label}</Text>
          <Text style={styles.statValue}>{value}</Text>
        </View>
        <View style={styles.bar}>
          <View style={[styles.barFill, { width: `${percent}%`, backgroundColor: colors.ink }]} />
        </View>
      </View>
    </View>
  );
}

// Same values as the Regular User Home (src/app/home.js) so both homes look alike.
const styles = StyleSheet.create({
  topBar: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 12 },
  greeting: { flex: 1, gap: 2 },
  hello: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  helloSub: { fontFamily: font.regular, fontSize: 13, color: ui.muted },
  hero: { flexDirection: 'row', alignItems: 'center', backgroundColor: ui.lavender, borderRadius: 26, paddingVertical: 18, paddingLeft: 20, paddingRight: 14, overflow: 'hidden', minHeight: 140 },
  heroCompact: { minHeight: 0, paddingVertical: 12 },
  heroShape: { position: 'absolute', right: -60, top: -40, width: 240, height: 260, borderRadius: 130, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroText: { flex: 1, gap: 4 },
  heroTitle: { fontFamily: font.bold, fontSize: 24, color: ui.ink, letterSpacing: -0.5 },
  heroTitleSmall: { fontSize: 18, letterSpacing: -0.3 },
  heroMeta: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  heroMetaCompact: { fontSize: 12, lineHeight: 16 },
  heroButton: { marginTop: 10, alignSelf: 'flex-start', flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: ACCENT, borderRadius: 999, paddingHorizontal: 16, paddingVertical: 10 },
  heroButtonCompact: { marginTop: 8, paddingVertical: 8 },
  heroButtonText: { fontFamily: font.semibold, fontSize: 13, color: ui.card },
  heroPhoto: { width: 112, height: 112, borderRadius: 56, borderWidth: 4, borderColor: ui.card },
  heroPhotoCompact: { width: 80, height: 80, borderRadius: 40 },
  section: { fontFamily: font.bold, fontSize: 17, color: ui.ink, letterSpacing: -0.3, marginBottom: -6 },
  sectionRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: -6 },
  sectionLink: { flexDirection: 'row', alignItems: 'center', gap: 2 },
  sectionLinkText: { fontFamily: font.medium, fontSize: 13, color: ui.muted },
  progressCard: { flexDirection: 'row', alignItems: 'center', gap: 16, backgroundColor: ui.sage, borderRadius: 24, padding: 16 },
  cardCompact: { padding: 10 },
  ringWrap: { alignItems: 'center', justifyContent: 'center' },
  ringCenter: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, alignItems: 'center', justifyContent: 'center' },
  ringValue: { fontFamily: font.bold, fontSize: 24, color: ui.ink, letterSpacing: -0.6 },
  ringValueCompact: { fontSize: 17 },
  ringUnit: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  statList: { flex: 1, gap: 14, borderLeftWidth: 1, borderLeftColor: ui.sageTrack, paddingLeft: 14 },
  statListCompact: { gap: 7 },
  stat: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  statIcon: { width: 28, height: 28, borderRadius: 14, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  statBody: { flex: 1, gap: 6 },
  statHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 6 },
  statLabel: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  statValue: { fontFamily: font.medium, fontSize: 11, color: ui.inkSoft },
  bar: { height: 6, borderRadius: 3, backgroundColor: 'rgba(255,255,255,0.75)', overflow: 'hidden' },
  barFill: { height: 6, borderRadius: 3 },
  quickRow: { flexDirection: 'row', gap: 10 },
  quick: { flex: 1, alignItems: 'center', gap: 8, borderRadius: 18, paddingVertical: 14, paddingHorizontal: 4 },
  quickCompact: { paddingVertical: 8, gap: 3, borderRadius: 14 },
  quickLabel: { fontFamily: font.medium, fontSize: 11, color: ui.ink, textAlign: 'center' },
  quickLabelCompact: { fontSize: 10 },
  mealCard: { flexDirection: 'row', alignItems: 'center', gap: 14, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, borderRadius: 22, padding: 12 },
  mealText: { flex: 1, gap: 3 },
  mealName: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  mealMeta: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  datePhoto: { width: 72, height: 72, borderRadius: 16, backgroundColor: ui.lavender, alignItems: 'center', justifyContent: 'center' },
  datePhotoCompact: { width: 52, height: 52, borderRadius: 12 },
  dateDay: { fontFamily: font.bold, fontSize: 24, lineHeight: 28, color: TONES.lavender.ink },
  dateMonth: { fontFamily: font.medium, fontSize: 12, color: TONES.lavender.ink },
  statusChip: { alignSelf: 'flex-start', marginTop: 2, fontFamily: font.semibold, fontSize: 11, borderRadius: 999, overflow: 'hidden', paddingVertical: 2, paddingHorizontal: 8 },
  statusBooked: { backgroundColor: ui.sage, color: TONES.sage.ink },
  statusWaiting: { backgroundColor: ui.sand, color: TONES.sand.ink },
});
