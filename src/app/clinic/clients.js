import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { listClinicClients, listManagedClinics } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import { CLINIC_ADMIN_MESSAGES, chooseClinic, clientRow } from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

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
      <View style={styles.notice}>
        <Text style={styles.noticeText}>{CLINIC_ADMIN_MESSAGES.unresolvedNotice}</Text>
      </View>
      <Text style={styles.lead}>
        People who booked with your clinic, or are currently assigned to one of its dietitians. Contact details and health
        data are not shown here.
      </Text>
      {loading && !page ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading clinic clients" /> : null}
      {error ? (
        <>
          <MessageBox {...error} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {noClinic ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}
      {page && page.items.length === 0 ? <Text style={styles.empty}>{CLINIC_ADMIN_MESSAGES.noClients}</Text> : null}
      {page?.items.map((client) => {
        const row = clientRow(client);
        return (
          <View key={row.key} style={styles.row} accessible accessibilityLabel={[row.title, row.summary, row.dietitians, row.relationship, row.when].filter(Boolean).join('. ')}>
            <Text style={styles.name}>{row.title}</Text>
            <Text style={styles.detail}>{row.summary}</Text>
            {row.dietitians ? <Text style={styles.detail}>{row.dietitians}</Text> : null}
            {row.relationship ? <Text style={styles.detail}>{row.relationship}</Text> : null}
            <Text style={styles.when}>{row.when}</Text>
          </View>
        );
      })}
      {page?.truncated ? <Text style={styles.empty}>Showing the first 200 clients.</Text> : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
  notice: {
    borderRadius: radius.input,
    padding: 10,
    marginBottom: 8,
    backgroundColor: colors.background,
    borderWidth: 1,
    borderColor: colors.border,
  },
  noticeText: { fontSize: 13, lineHeight: 18, color: colors.text },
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
  name: { fontSize: 16, fontWeight: '700', color: colors.text },
  detail: { fontSize: 13, color: colors.muted },
  when: { fontSize: 13, color: colors.text, marginTop: 2 },
});
