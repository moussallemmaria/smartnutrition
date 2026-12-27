import Ionicons from '@expo/vector-icons/Ionicons';
import Svg, { Defs, LinearGradient, Rect, Stop } from 'react-native-svg';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listDietitianAppointments, listMyAppointments } from '../../api/appointments';
import { ScreenShell } from '../../components/ScreenShell';
import { SoftNote, TopTitle } from '../../components/calmPage';
import { PillButton, PillToggle, TONES } from '../../components/modern';
import { describeAppointmentsListState, holdListLabel } from '../../lib/appointmentBookingUi';
import { syncAppointmentReminders } from '../../lib/appointmentReminderScheduler';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';


const VIEW_OPTIONS = [
  { value: 'upcoming', label: 'Upcoming' },
  { value: 'past', label: 'Past' },
];

// Status colors: confirmed is green, waiting for a deposit is sand, closed ones are grey.
const STATUS_TONE = { Booked: 'sage', PendingDeposit: 'sand', Completed: 'mist', Cancelled: 'blush' };

function isUpcoming(item, now = Date.now()) {
  if (item.status === 'Cancelled' || item.status === 'Completed') return false;
  const end = new Date(item.endsAt || item.startsAt).getTime();
  return Number.isNaN(end) ? true : end >= now;
}

function dayParts(iso) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return { day: '—', month: '' };
  return { day: String(date.getDate()), month: date.toLocaleDateString(undefined, { month: 'short' }) };
}

function timeRange(item) {
  if (item.startTimeLabel && item.endTimeLabel) return `${item.startTimeLabel} – ${item.endTimeLabel}`;
  return item.windowLabel;
}

// FR-063 to FR-068. The user's (or the dietitian's) appointments: the next visit on top,
// then Upcoming and Past in one list. Calm layout, 2026-12-23.
export default function MyAppointmentsScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [view, setView] = useState('upcoming');

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      const mine = await listMyAppointments(session.accessToken, { force: true });
      if (mine.unauthorized) {
        await expired();
        return;
      }
      if (mine.ok) {
        setState({ status: 'ready', role: 'user', items: mine.items });
        // FR-066: reschedule this device's reminders from the list just loaded.
        syncAppointmentReminders({ token: session.accessToken, bookings: mine.items, role: 'user' });
        return;
      }
      if (mine.forbidden) {
        const dietitian = await listDietitianAppointments(session.accessToken, { force: true });
        if (dietitian.unauthorized) {
          await expired();
          return;
        }
        if (dietitian.ok) {
          setState({ status: 'ready', role: 'dietitian', items: dietitian.items });
          syncAppointmentReminders({
            token: session.accessToken,
            bookings: dietitian.items,
            role: 'dietitian',
          });
          return;
        }
        setState({ status: dietitian.forbidden ? 'forbidden' : 'error', message: dietitian });
        return;
      }
      setState({ status: 'error', message: mine });
    } catch (error) {
      setState({ status: 'error', message: { title: error?.message || 'Appointments could not be loaded.' } });
    }
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const isDietitian = state.role === 'dietitian';
  const list = describeAppointmentsListState({
    loading: state.status === 'loading',
    error: state.status === 'error' || state.status === 'forbidden' ? state.message : null,
    items: state.status === 'ready' ? state.items : [],
    role: state.role || 'user',
  });

  const all = list.kind === 'ready' ? list.items : [];
  const upcoming = all
    .filter((item) => isUpcoming(item))
    .sort((a, b) => new Date(a.startsAt) - new Date(b.startsAt));
  const past = all
    .filter((item) => !isUpcoming(item))
    .sort((a, b) => new Date(b.startsAt) - new Date(a.startsAt));
  const shown = view === 'upcoming' ? upcoming : past;
  const next = upcoming[0] ?? null;
  const nameOf = (item) => (isDietitian ? item.clientDisplayName || 'Client' : item.dietitianDisplayName || 'Dietitian');

  return (
    <ScreenShell
      variant="modern"
      topTitle={<TopTitle>My appointments</TopTitle>}
      onBack={isDietitian ? undefined : back}
      right={
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Appointment reminders"
          onPress={() => router.push('/appointment-reminders')}
          hitSlop={6}
          style={({ pressed }) => [styles.roundButton, pressed && styles.pressed]}
        >
          <Ionicons name="notifications-outline" size={18} color={ui.ink} />
        </Pressable>
      }
      footer={!isDietitian ? <PillButton title="Find a dietitian" onPress={() => router.push('/dietitians')} /> : null}
    >
      <View style={styles.apptHero}>
        <Svg style={StyleSheet.absoluteFill} viewBox="0 0 360 140" preserveAspectRatio="none">
          <Defs>
            <LinearGradient id="apptHeroBg" x1="0" y1="0" x2="1" y2="1">
              <Stop offset="0" stopColor="#E2EDD9" />
              <Stop offset="0.6" stopColor="#F3F2E9" />
              <Stop offset="1" stopColor="#ECE6F6" />
            </LinearGradient>
          </Defs>
          <Rect x="0" y="0" width="360" height="140" fill="url(#apptHeroBg)" />
        </Svg>
        <View style={styles.apptHeroTop}>
          <View style={styles.apptHeroText}>
            <Text style={styles.apptHeroTitle} accessibilityRole="header">
              Your care, at your pace
            </Text>
            <Text style={styles.apptHeroSubtitle}>Stay on top of your nutrition consultations.</Text>
          </View>
          <View style={styles.apptHeroBadge} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
            <Ionicons name="calendar" size={14} color="#6B5C8E" />
          </View>
        </View>
        <Pressable
          accessibilityRole={next ? 'button' : undefined}
          disabled={!next}
          onPress={() => next && router.push(`/appointments/${next.appointmentId}`)}
          style={({ pressed }) => [styles.apptNext, pressed && next ? { opacity: 0.85 } : null]}
        >
          <View style={styles.apptNextIcon}>
            <Ionicons name={next ? 'time-outline' : 'calendar-outline'} size={15} color={TONES.sage.ink} />
          </View>
          <View style={{ flex: 1, minWidth: 0 }}>
            <Text style={styles.kicker}>{next ? 'Next visit' : 'No visit booked'}</Text>
            <Text style={styles.heroTitle} numberOfLines={1}>
              {next ? [next.dateLabel, next.startTimeLabel].filter(Boolean).join(' · ') : isDietitian ? 'Nothing booked with you yet' : 'Book from a dietitian profile'}
            </Text>
            {next ? (
              <Text style={styles.meta} numberOfLines={1}>
                {nameOf(next)} · {next.modeLabel}
              </Text>
            ) : null}
          </View>
          {next ? <Ionicons name="chevron-forward" size={16} color={ui.muted} /> : null}
        </Pressable>
      </View>

      <PillToggle
        options={VIEW_OPTIONS.map((option) => ({
          ...option,
          label: `${option.label}${list.kind === 'ready' ? ` · ${(option.value === 'upcoming' ? upcoming : past).length}` : ''}`,
        }))}
        value={view}
        onChange={setView}
        green
      />

      {list.kind === 'loading' ? (
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      ) : null}
      {state.status === 'forbidden' ? (
        <SoftNote iconName="lock-closed-outline" tone="sand">
          {state.message?.title || 'Appointments are not available for this account.'}
        </SoftNote>
      ) : null}
      {list.kind === 'error' && state.status === 'error' ? (
        <>
          <SoftNote iconName="alert-circle-outline" tone="blush">{list.title}</SoftNote>
          <PillButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list.kind === 'empty' ? (
        <View style={styles.empty}>
          <Ionicons name="calendar-clear-outline" size={22} color={ui.muted} />
          <Text style={[styles.meta, styles.centerText]}>{list.title}</Text>
        </View>
      ) : null}
      {list.kind === 'ready' && shown.length === 0 ? (
        <View style={styles.empty}>
          <Ionicons name="calendar-clear-outline" size={22} color={ui.muted} />
          <Text style={styles.meta}>{view === 'upcoming' ? 'No upcoming visits.' : 'No past visits yet.'}</Text>
        </View>
      ) : null}

      {shown.length ? (
        <View style={styles.group}>
          {shown.map((item, index) => {
            const tone = TONES[STATUS_TONE[item.status] ?? 'mist'];
            const { day, month } = dayParts(item.startsAt);
            const hold = !isDietitian ? holdListLabel(item) : null;
            return (
              <View key={item.appointmentId}>
                {index ? <View style={styles.divider} /> : null}
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel={`Open appointment with ${nameOf(item)}`}
                  onPress={() => router.push(`/appointments/${item.appointmentId}`)}
                  style={({ pressed }) => [styles.row, pressed && styles.pressed]}
                >
                  <View style={[styles.date, { backgroundColor: tone.bg }]}>
                    <Text style={[styles.dateDay, { color: tone.ink }]}>{day}</Text>
                    <Text style={[styles.dateMonth, { color: tone.ink }]}>{month}</Text>
                  </View>
                  <View style={styles.grow}>
                    <Text style={styles.name} numberOfLines={1}>{nameOf(item)}</Text>
                    <Text style={styles.meta} numberOfLines={1}>
                      {[timeRange(item), item.modeLabel].filter(Boolean).join(' · ')}
                    </Text>
                    {hold ? (
                      <Text style={styles.hold} numberOfLines={2}>{hold}</Text>
                    ) : item.rescheduledToAppointmentId ? (
                      <Text style={styles.tiny} numberOfLines={1}>Moved to a new time</Text>
                    ) : item.rescheduledFromAppointmentId ? (
                      <Text style={styles.tiny} numberOfLines={1}>Rescheduled</Text>
                    ) : item.consultationDetail ? (
                      <Text style={styles.tiny} numberOfLines={1}>{item.consultationDetail}</Text>
                    ) : null}
                  </View>
                  <View style={styles.rowEnd}>
                    <Text style={[styles.status, { backgroundColor: tone.bg, color: tone.ink }]}>{item.statusLabel}</Text>
                    {!isDietitian && item.depositLabel ? <Text style={styles.tiny}>Deposit {item.depositLabel}</Text> : null}
                  </View>
                </Pressable>
              </View>
            );
          })}
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 40, alignItems: 'center' },
  centerText: { textAlign: 'center' },
  pressed: { opacity: 0.8 },
  grow: { flex: 1, gap: 2 },
  roundButton: { width: 40, height: 40, borderRadius: 20, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, alignItems: 'center', justifyContent: 'center' },
  apptHero: { gap: 10, paddingHorizontal: 14, paddingTop: 12, paddingBottom: 12, borderRadius: 20, overflow: 'hidden', borderWidth: 1, borderColor: 'rgba(94,127,82,0.12)' },
  apptHeroTop: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  apptHeroText: { flex: 1, minWidth: 0, gap: 2 },
  apptHeroTitle: { fontFamily: font.bold, fontSize: 17, lineHeight: 22, color: ui.ink, letterSpacing: -0.3 },
  apptHeroSubtitle: { fontFamily: font.regular, fontSize: 12, lineHeight: 16, color: ui.inkSoft },
  apptHeroBadge: { width: 26, height: 26, borderRadius: 9, alignItems: 'center', justifyContent: 'center', backgroundColor: '#ECE6F6' },
  apptNext: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingHorizontal: 10, paddingVertical: 8, borderRadius: 14, backgroundColor: 'rgba(255,255,255,0.88)' },
  apptNextIcon: { width: 32, height: 32, borderRadius: 11, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sage },
  kicker: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  heroTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  group: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 12 },
  divider: { height: 1, backgroundColor: ui.line },
  row: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 12 },
  date: { width: 46, height: 50, borderRadius: 14, alignItems: 'center', justifyContent: 'center' },
  dateDay: { fontFamily: font.bold, fontSize: 18, lineHeight: 21 },
  dateMonth: { fontFamily: font.medium, fontSize: 11 },
  rowEnd: { alignItems: 'flex-end', gap: 4, maxWidth: 120 },
  status: { fontFamily: font.semibold, fontSize: 11, borderRadius: 999, overflow: 'hidden', paddingVertical: 3, paddingHorizontal: 8 },
  name: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  meta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  tiny: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  hold: { fontFamily: font.medium, fontSize: 11, color: TONES.sand.ink },
  empty: { alignItems: 'center', gap: 6, paddingVertical: 28, paddingHorizontal: 12 },
});
