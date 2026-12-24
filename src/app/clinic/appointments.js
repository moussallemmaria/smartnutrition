import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listClinicAppointments, listManagedClinics } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import Ionicons from '@expo/vector-icons/Ionicons';
import { GhostButton, MessageBox } from '../../components/ui';
import { PillButton, TONES } from '../../components/modern';
import {
  CLINIC_ADMIN_MESSAGES,
  appointmentRow,
  chooseClinic,
  dietitianFilterOptions,
  emptyAppointmentsMessage,
  mergeAppointmentPages,
} from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// Display only: a soft accent per status (confirmed sage, finished blue, anything else lavender).
const statusTone = (status) => (status === 'Booked' ? 'sage' : status === 'Completed' ? 'mist' : 'lavender');

function dayParts(iso) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return { day: '—', month: '', weekday: '' };
  return {
    day: String(date.getDate()),
    month: date.toLocaleDateString(undefined, { month: 'short' }),
    weekday: date.toLocaleDateString(undefined, { weekday: 'short' }),
  };
}

const SCOPES = [
  { key: 'upcoming', label: 'Upcoming' },
  { key: 'past', label: 'Past' },
];

// FR-073 clinic appointments: read-only. Lists the appointments booked with this clinic (the clinic recorded when
// each was booked), upcoming or past, optionally for one dietitian. No contact, price, deposit or payment data, and
// no cancel or reschedule actions.
export default function ClinicAppointmentsScreen() {
  const params = useLocalSearchParams();
  const requestedId = typeof params.clinicId === 'string' ? params.clinicId : null;
  const [clinicId, setClinicId] = useState(requestedId);
  const [scope, setScope] = useState('upcoming');
  const [dietitianId, setDietitianId] = useState(null);
  const [state, setState] = useState({ loading: true, page: null, error: null, noClinic: false, loadingMore: false });
  const generation = useRef(0);
  // Read inside load without making it reload: the managed clinic once found, and the next-page cursor.
  const clinicRef = useRef(requestedId);
  const cursorRef = useRef(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(
    async ({ more = false } = {}) => {
      const run = ++generation.current;
      setState((current) => ({ ...current, loading: !more, loadingMore: more, error: null }));
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      let id = clinicRef.current;
      if (!id) {
        const list = await listManagedClinics(session.accessToken);
        if (run !== generation.current) return;
        if (list.unauthorized) {
          await expired();
          return;
        }
        if (!list.ok) {
          setState({ loading: false, loadingMore: false, page: null, error: list, noClinic: false });
          return;
        }
        id = chooseClinic(list.clinics, null)?.clinicId ?? null;
        if (!id) {
          setState({ loading: false, loadingMore: false, page: null, error: null, noClinic: true });
          return;
        }
        clinicRef.current = id;
        setClinicId(id);
      }
      const cursor = more ? cursorRef.current : null;
      const result = await listClinicAppointments(session.accessToken, id, { scope, dietitianId, cursor });
      if (run !== generation.current) return;
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (result.ok) cursorRef.current = result.page.nextCursor;
      setState((current) => ({
        loading: false,
        loadingMore: false,
        noClinic: false,
        error: result.ok ? null : result,
        page: result.ok ? (more ? mergeAppointmentPages(current.page, result.page) : result.page) : more ? current.page : null,
      }));
    },
    [scope, dietitianId, expired],
  );

  // Reloads from the first page when the screen gains focus or the scope or dietitian filter changes.
  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const { loading, loadingMore, page, error, noClinic } = state;
  const filters = dietitianFilterOptions(page?.dietitians);

  return (
    <ScreenShell title="Clinic appointments" onBack={back}>
      <View style={styles.segment} accessibilityRole="tablist">
        {SCOPES.map((item) => {
          const selected = scope === item.key;
          return (
            <Pressable
              key={item.key}
              accessibilityRole="tab"
              accessibilityState={{ selected }}
              onPress={() => setScope(item.key)}
              style={[styles.segmentItem, selected ? styles.segmentSelected : null]}
            >
              <Text style={[styles.segmentText, selected ? styles.segmentTextSelected : null]}>{item.label}</Text>
            </Pressable>
          );
        })}
      </View>

      {filters.length > 1 ? (
        <View style={styles.chips}>
          {filters.map((option) => {
            const selected = dietitianId === option.dietitianId;
            return (
              <Pressable
                key={option.key}
                accessibilityRole="button"
                accessibilityState={{ selected }}
                accessibilityLabel={`Show ${option.label}`}
                onPress={() => setDietitianId(option.dietitianId)}
                style={[styles.chip, selected ? styles.chipSelected : null]}
              >
                {option.dietitianId ? null : <Ionicons name="people-outline" size={13} color={selected ? ui.card : ui.ink} />}
                <Text style={[styles.chipText, selected ? styles.chipTextSelected : null]}>{option.label}</Text>
              </Pressable>
            );
          })}
        </View>
      ) : null}

      {loading ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading clinic appointments" style={{ marginTop: 12 }} /> : null}
      {error ? (
        <>
          <MessageBox {...error} />
          <GhostButton title="Try again" onPress={() => load({ more: Boolean(page) })} />
        </>
      ) : null}
      {noClinic ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}
      {!loading && page && page.items.length === 0 ? (
        <View style={styles.empty}>
          <View style={styles.emptyIcon}>
            <Ionicons name="calendar-clear-outline" size={22} color={TONES.lavender.ink} />
          </View>
          <Text style={styles.emptyText}>{emptyAppointmentsMessage(scope)}</Text>
        </View>
      ) : null}

      {!loading &&
        page?.items.map((item) => {
          const row = appointmentRow(item);
          const parts = dayParts(item.startsAt);
          const tone = TONES[statusTone(item.status)];
          return (
            <View
              key={row.key}
              style={styles.card}
              accessible
              accessibilityLabel={[row.title, row.client, row.dietitian, row.mode, row.status].filter(Boolean).join('. ')}
            >
              <View style={[styles.date, { backgroundColor: tone.bg }]}>
                <Text style={[styles.dateWeekday, { color: tone.ink }]}>{parts.weekday}</Text>
                <Text style={[styles.dateDay, { color: tone.ink }]}>{parts.day}</Text>
                <Text style={[styles.dateMonth, { color: tone.ink }]}>{parts.month}</Text>
              </View>
              <View style={styles.cardBody}>
                <Text style={styles.when}>{row.title}</Text>
                <Text style={styles.name}>{row.client}</Text>
                <View style={styles.metaRow}>
                  <Ionicons name="medkit-outline" size={13} color={ui.muted} />
                  <Text style={[styles.meta, row.former ? styles.former : null]}>{row.dietitian}</Text>
                </View>
                <View style={styles.tags}>
                  <View style={styles.tag}>
                    <Ionicons name={item.mode === 'InPerson' ? 'location-outline' : 'videocam-outline'} size={12} color={ui.ink} />
                    <Text style={styles.tagText}>{row.mode}</Text>
                  </View>
                  <View style={[styles.tag, { backgroundColor: tone.bg, borderColor: tone.bg }]}>
                    <Text style={[styles.tagText, { color: tone.ink }]}>{row.status}</Text>
                  </View>
                </View>
              </View>
            </View>
          );
        })}

      {!loading && page?.nextCursor ? (
        <View style={{ marginTop: 4 }}>
          <PillButton title={loadingMore ? 'Loading…' : 'Show more'} onPress={() => load({ more: true })} disabled={loadingMore} light />
        </View>
      ) : null}
      {/* FR-073: older appointments are not listed. */}
      <View style={styles.unresolved} accessible accessibilityRole="text">
        <Ionicons name="time-outline" size={14} color={TONES.sand.ink} style={{ marginTop: 1 }} />
        <Text style={styles.unresolvedText}>{CLINIC_ADMIN_MESSAGES.unresolvedNotice}</Text>
      </View>
      {clinicId ? (
        <Pressable
          accessibilityRole="button"
          onPress={() => router.push({ pathname: '/clinic/availability', params: { clinicId } })}
          style={({ pressed }) => [styles.manage, pressed && { opacity: 0.85 }]}
        >
          <Ionicons name="time-outline" size={17} color={TONES.sage.ink} />
          <Text style={styles.manageText}>Manage availability</Text>
        </Pressable>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  unresolved: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, paddingVertical: 8, paddingHorizontal: 12, borderRadius: 14, backgroundColor: ui.sand },
  unresolvedText: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: TONES.sand.ink },
  manage: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, minHeight: 52, borderRadius: 999, backgroundColor: ui.sage, marginTop: 4 },
  manageText: { fontFamily: font.semibold, fontSize: 15, color: TONES.sage.ink },
  notes: { gap: 8 },
  note: { flexDirection: 'row', alignItems: 'flex-start', gap: 10, paddingVertical: 10, paddingHorizontal: 12, borderRadius: 16 },
  noteIcon: { marginTop: 1 },
  noteText: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  segment: { flexDirection: 'row', padding: 4, borderRadius: 999, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  segmentItem: { flex: 1, alignItems: 'center', paddingVertical: 9, borderRadius: 999 },
  segmentSelected: { backgroundColor: ui.sage },
  segmentText: { fontFamily: font.medium, fontSize: 13, color: ui.muted },
  segmentTextSelected: { fontFamily: font.semibold, color: TONES.sage.ink },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  chip: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 5,
    paddingHorizontal: 12,
    paddingVertical: 7,
    borderRadius: 999,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
  },
  chipSelected: { backgroundColor: ui.ink, borderColor: ui.ink },
  chipText: { fontFamily: font.medium, fontSize: 12, color: ui.ink },
  chipTextSelected: { color: ui.card },
  empty: { alignItems: 'center', gap: 8, paddingVertical: 24, paddingHorizontal: 24, borderRadius: 22, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  emptyIcon: { width: 44, height: 44, borderRadius: 22, backgroundColor: ui.lavender, alignItems: 'center', justifyContent: 'center' },
  emptyText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  card: { flexDirection: 'row', gap: 12, padding: 12, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  date: { width: 62, borderRadius: 16, paddingVertical: 8, alignItems: 'center', justifyContent: 'center' },
  dateWeekday: { fontFamily: font.medium, fontSize: 11 },
  dateDay: { fontFamily: font.bold, fontSize: 22, lineHeight: 26 },
  dateMonth: { fontFamily: font.medium, fontSize: 11 },
  cardBody: { flex: 1, gap: 3 },
  when: { fontFamily: font.semibold, fontSize: 12, color: ui.muted },
  name: { fontFamily: font.bold, fontSize: 16, color: ui.ink, letterSpacing: -0.2 },
  metaRow: { flexDirection: 'row', alignItems: 'center', gap: 5 },
  meta: { flexShrink: 1, fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  former: { fontStyle: 'italic' },
  tags: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginTop: 4 },
  tag: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 8, paddingVertical: 3, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.page },
  tagText: { fontFamily: font.semibold, fontSize: 11, color: ui.ink },
});
