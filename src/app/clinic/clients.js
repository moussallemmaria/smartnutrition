import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { listClinicClients, listManagedClinics } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import Ionicons from '@expo/vector-icons/Ionicons';
import { GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
import { CLINIC_ADMIN_MESSAGES, chooseClinic, clientRow } from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const initialsOf = (name) =>
  String(name ?? '')
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((part) => part.charAt(0).toUpperCase())
    .join('');

// FR-071 clinic clients: read-only list of people with an appointment booked with this clinic (FR-073: the clinic
// recorded at booking) or an active assignment with one of its current dietitians, shown as a current relationship.
// Names and appointment counts only; contact and health data are never loaded here.
export default function ClinicClientsScreen() {
  const params = useLocalSearchParams();
  const requestedId = typeof params.clinicId === 'string' ? params.clinicId : null;
  const [state, setState] = useState({ loading: true, page: null, error: null, noClinic: false });
  const generation = useRef(0);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    const expired = async () => {
      await clearSession();
      router.replace('/sign-in?expired=1');
    };
    if (!session) {
      await expired();
      return;
    }
    let clinicId = requestedId;
    if (!clinicId) {
      const list = await listManagedClinics(session.accessToken);
      if (list.unauthorized) {
        await expired();
        return;
      }
      if (!list.ok) {
        setState({ loading: false, page: null, error: list, noClinic: false });
        return;
      }
      clinicId = chooseClinic(list.clinics, null)?.clinicId ?? null;
      if (!clinicId) {
        setState({ loading: false, page: null, error: null, noClinic: true });
        return;
      }
    }
    const result = await listClinicClients(session.accessToken, clinicId);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setState({ loading: false, page: result.ok ? result.page : null, error: result.ok ? null : result, noClinic: false });
  }, [requestedId]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const { loading, page, error, noClinic } = state;

  return (
    <ScreenShell title="Clinic clients" onBack={back}>

      {loading && !page ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading clinic clients" style={{ marginTop: 12 }} /> : null}
      {error ? (
        <>
          <MessageBox {...error} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {noClinic ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}
      {page && page.items.length === 0 ? (
        <View style={styles.emptyCard}>
          <Ionicons name="people-outline" size={22} color={TONES.lavender.ink} />
          <Text style={styles.emptyText}>{CLINIC_ADMIN_MESSAGES.noClients}</Text>
        </View>
      ) : null}
      {page?.items.map((client) => {
        const row = clientRow(client);
        const upcoming = client.upcomingBookedAppointmentCount > 0;
        const hasNext = Boolean(client.nextAppointmentAt) && row.when.startsWith('Next');
        return (
          <View
            key={row.key}
            style={styles.card}
            accessible
            accessibilityLabel={[row.title, row.summary, row.dietitians, row.relationship, row.when].filter(Boolean).join('. ')}
          >
            <View style={styles.cardHead}>
              <View style={styles.avatar}>
                <Text style={styles.avatarText}>{initialsOf(row.title) || '?'}</Text>
              </View>
              <View style={{ flex: 1, minWidth: 0, gap: 5 }}>
                <Text style={styles.name}>{row.title}</Text>
                <View style={styles.tags}>
                  <View style={[styles.tag, { backgroundColor: ui.lavender }]}>
                    <Ionicons name="calendar-outline" size={11} color={TONES.lavender.ink} />
                    <Text style={[styles.tagText, { color: TONES.lavender.ink }]}>
                      {client.appointmentCount === 1 ? '1 appointment' : `${client.appointmentCount} appointments`}
                    </Text>
                  </View>
                  {upcoming ? (
                    <View style={[styles.tag, { backgroundColor: ui.sand }]}>
                      <Ionicons name="arrow-forward-circle-outline" size={11} color={TONES.sand.ink} />
                      <Text style={[styles.tagText, { color: TONES.sand.ink }]}>{`${client.upcomingBookedAppointmentCount} upcoming`}</Text>
                    </View>
                  ) : null}
                </View>
              </View>
            </View>

            {row.dietitians ? (
              <View style={styles.infoRow}>
                <Ionicons name="medkit-outline" size={14} color={ui.muted} />
                <Text style={styles.infoText}>{row.dietitians}</Text>
              </View>
            ) : null}
            {row.relationship ? (
              <View style={styles.assigned}>
                <Ionicons name="link-outline" size={13} color={TONES.sage.ink} />
                <Text style={styles.assignedText}>{row.relationship}</Text>
              </View>
            ) : null}

            <View style={styles.foot}>
              <Ionicons name={hasNext ? 'time-outline' : 'checkmark-done-outline'} size={14} color={hasNext ? TONES.sage.ink : ui.muted} />
              <Text style={[styles.when, hasNext ? styles.whenNext : null]}>{row.when}</Text>
            </View>
          </View>
        );
      })}
      {page?.truncated ? <Text style={styles.footnote}>Showing the first 200 clients.</Text> : null}
      {page ? (
        <View style={styles.notice} accessible accessibilityRole="text">
          <Ionicons name="time-outline" size={12} color={TONES.sand.ink} style={{ marginTop: 1 }} />
          <Text style={styles.noticeText}>{CLINIC_ADMIN_MESSAGES.unresolvedNotice}</Text>
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  intro: { flexDirection: 'row', alignItems: 'flex-start', gap: 10, paddingVertical: 10, paddingHorizontal: 12, borderRadius: 16, backgroundColor: ui.mist },
  introText: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  notice: { flexDirection: 'row', alignItems: 'flex-start', gap: 6, paddingVertical: 6, paddingHorizontal: 10, borderRadius: 12, backgroundColor: ui.sand, marginTop: 2 },
  noticeText: { flex: 1, fontFamily: font.regular, fontSize: 11, lineHeight: 15, color: TONES.sand.ink },
  emptyCard: { alignItems: 'center', gap: 8, paddingVertical: 22, paddingHorizontal: 22, borderRadius: 22, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  emptyText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  footnote: { fontFamily: font.regular, fontSize: 12, color: ui.muted, textAlign: 'center' },
  card: { gap: 8, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  avatar: { width: 46, height: 46, borderRadius: 23, backgroundColor: ui.lavender, alignItems: 'center', justifyContent: 'center' },
  avatarText: { fontFamily: font.bold, fontSize: 15, color: TONES.lavender.ink },
  name: { fontFamily: font.bold, fontSize: 16, color: ui.ink, letterSpacing: -0.2 },
  tags: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  tag: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 8, paddingVertical: 2, borderRadius: 999 },
  tagText: { fontFamily: font.semibold, fontSize: 11 },
  infoRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  infoText: { flex: 1, fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.inkSoft },
  assigned: { flexDirection: 'row', alignItems: 'center', gap: 6, alignSelf: 'flex-start', paddingHorizontal: 10, paddingVertical: 4, borderRadius: 999, backgroundColor: ui.sage },
  assignedText: { fontFamily: font.semibold, fontSize: 12, color: TONES.sage.ink, flexShrink: 1 },
  foot: { flexDirection: 'row', alignItems: 'center', gap: 6, paddingTop: 9, borderTopWidth: 1, borderTopColor: ui.line },
  when: { flex: 1, fontFamily: font.medium, fontSize: 12, color: ui.muted },
  whenNext: { fontFamily: font.semibold, color: TONES.sage.ink },
});
