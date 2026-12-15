import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listClinicAppointments, listManagedClinics } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import {
  CLINIC_ADMIN_MESSAGES,
  appointmentRow,
  chooseClinic,
  dietitianFilterOptions,
  emptyAppointmentsMessage,
  mergeAppointmentPages,
} from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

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
      <Text style={styles.lead}>
        Appointments booked with your clinic. This view is read-only: contact details, prices and payments are not
        shown, and appointments cannot be changed here.
      </Text>
      <View style={styles.notice} accessible accessibilityRole="text">
        <Text style={styles.noticeText}>{CLINIC_ADMIN_MESSAGES.unresolvedNotice}</Text>
      </View>

      {clinicId ? (
        <GhostButton title="Manage availability" onPress={() => router.push({ pathname: '/clinic/availability', params: { clinicId } })} />
      ) : null}

      <View style={styles.chips} accessibilityRole="tablist">
        {SCOPES.map((item) => {
          const selected = scope === item.key;
          return (
            <Pressable
              key={item.key}
              accessibilityRole="tab"
              accessibilityState={{ selected }}
              onPress={() => setScope(item.key)}
              style={[styles.chip, selected ? styles.chipSelected : null]}
            >
              <Text style={[styles.chipText, selected ? styles.chipTextSelected : null]}>{item.label}</Text>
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
                <Text style={[styles.chipText, selected ? styles.chipTextSelected : null]}>{option.label}</Text>
              </Pressable>
            );
          })}
        </View>
      ) : null}

      {loading ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading clinic appointments" /> : null}
      {error ? (
        <>
          <MessageBox {...error} />
          <GhostButton title="Try again" onPress={() => load({ more: Boolean(page) })} />
        </>
      ) : null}
      {noClinic ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}
      {!loading && page && page.items.length === 0 ? <Text style={styles.empty}>{emptyAppointmentsMessage(scope)}</Text> : null}

      {!loading &&
        page?.items.map((item) => {
          const row = appointmentRow(item);
          return (
            <View
              key={row.key}
              style={styles.row}
              accessible
              accessibilityLabel={[row.title, row.client, row.dietitian, row.mode, row.status].filter(Boolean).join('. ')}
            >
              <Text style={styles.when}>{row.title}</Text>
              <Text style={styles.name}>{row.client}</Text>
              <Text style={[styles.detail, row.former ? styles.former : null]}>{row.dietitian}</Text>
              <Text style={styles.detail}>
                {row.mode} · {row.status}
              </Text>
            </View>
          );
        })}

      {!loading && page?.nextCursor ? (
        <GhostButton title={loadingMore ? 'Loading…' : 'Show more'} onPress={() => load({ more: true })} disabled={loadingMore} />
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  notice: {
    borderRadius: radius.input,
    padding: 10,
    marginBottom: 8,
    backgroundColor: colors.background,
    borderWidth: 1,
    borderColor: colors.border,
  },
  noticeText: { fontSize: 13, lineHeight: 18, color: colors.text },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 8 },
  chip: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    paddingHorizontal: 12,
    paddingVertical: 8,
    backgroundColor: colors.white,
  },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginTop: 8 },
  row: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.input,
    padding: 12,
    gap: 2,
    marginBottom: 8,
    backgroundColor: colors.white,
  },
  when: { fontSize: 13, fontWeight: '600', color: colors.text },
  name: { fontSize: 16, fontWeight: '700', color: colors.text },
  detail: { fontSize: 13, color: colors.muted },
  former: { fontStyle: 'italic' },
});
