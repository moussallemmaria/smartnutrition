import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listClinicAvailability, listManagedClinics, removeClinicAvailability } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { CLINIC_ADMIN_MESSAGES, availabilityRow, chooseClinic, expectedFromWindow } from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

// FR-073 clinic availability: the one-off availability windows of the dietitians currently in the clinic. The clinic
// administrator adds, edits and removes windows under the same rules as a dietitian (FR-062). A window with a pending
// or booked appointment cannot be changed. Independent dietitians and other clinics' dietitians are never listed.
export default function ClinicAvailabilityScreen() {
  const params = useLocalSearchParams();
  const requestedId = typeof params.clinicId === 'string' ? params.clinicId : null;
  const [state, setState] = useState({ loading: true, page: null, error: null, noClinic: false });
  const [clinicId, setClinicId] = useState(requestedId);
  const [dietitianId, setDietitianId] = useState(null);
  const [confirmId, setConfirmId] = useState(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState(null);
  const [token, setToken] = useState(null);
  const generation = useRef(0);
  const clinicRef = useRef(requestedId);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setToken(session.accessToken);
    let id = clinicRef.current;
    if (!id) {
      const list = await listManagedClinics(session.accessToken);
      if (run !== generation.current) return;
      if (list.unauthorized) {
        await expired();
        return;
      }
      if (!list.ok) {
        setState({ loading: false, page: null, error: list, noClinic: false });
        return;
      }
      id = chooseClinic(list.clinics, null)?.clinicId ?? null;
      if (!id) {
        setState({ loading: false, page: null, error: null, noClinic: true });
        return;
      }
      clinicRef.current = id;
      setClinicId(id);
    }
    const result = await listClinicAvailability(session.accessToken, id);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setState({ loading: false, page: result.ok ? result.page : null, error: result.ok ? null : result, noClinic: false });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const remove = async (item) => {
    if (!token || !clinicId || busy) return;
    setBusy(true);
    setMessage(null);
    try {
      const result = await removeClinicAvailability(token, clinicId, item.availabilityId, expectedFromWindow(item));
      if (result.unauthorized) {
        await expired();
        return;
      }
      setConfirmId(null);
      setMessage(result.ok ? { kind: 'success', title: result.message || 'Availability removed.' } : result);
      // Reload after success and after a conflict, so the list shows the window as it is now.
      await load();
    } finally {
      setBusy(false);
    }
  };

  const openEditor = (availabilityId) =>
    router.push({
      pathname: '/clinic/availability-edit',
      params: { clinicId, ...(availabilityId ? { availabilityId } : {}), ...(dietitianId ? { dietitianId } : {}) },
    });

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const { loading, page, error, noClinic } = state;
  const items = (page?.items ?? []).filter((item) => !dietitianId || item.dietitianId === dietitianId);
  const hasDietitians = Boolean(page?.dietitians.length);

  return (
    <ScreenShell title="Clinic availability" onBack={back}>
      <Text style={styles.lead}>
        Open times your clinic&apos;s dietitians can be booked for. Clients see open windows on the dietitian&apos;s profile.
        Times use this phone&apos;s time zone.
      </Text>

      {message ? <MessageBox kind={message.kind} title={message.title} errors={message.errors} /> : null}
      {loading && !page ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading clinic availability" /> : null}
      {error ? (
        <>
          <MessageBox {...error} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {noClinic ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}

      {page && !hasDietitians ? <Text style={styles.empty}>{CLINIC_ADMIN_MESSAGES.noAvailabilityDietitians}</Text> : null}

      {page && hasDietitians ? (
        <>
          <View style={styles.chips}>
            {[{ dietitianId: null, name: 'All dietitians' }, ...page.dietitians].map((option) => {
              const selected = dietitianId === option.dietitianId;
              return (
                <Pressable
                  key={option.dietitianId ?? 'all'}
                  accessibilityRole="button"
                  accessibilityState={{ selected }}
                  accessibilityLabel={`Show ${option.name}`}
                  onPress={() => setDietitianId(option.dietitianId)}
                  style={[styles.chip, selected ? styles.chipSelected : null]}
                >
                  <Text style={[styles.chipText, selected ? styles.chipTextSelected : null]}>{option.name}</Text>
                </Pressable>
              );
            })}
          </View>

          <PrimaryButton title="Add availability" onPress={() => openEditor(null)} showArrow={false} disabled={busy} />

          {items.length === 0 ? <Text style={styles.empty}>{CLINIC_ADMIN_MESSAGES.noAvailability}</Text> : null}
          {items.map((item) => {
            const row = availabilityRow(item);
            const open = confirmId === item.availabilityId;
            return (
              <View key={row.key} style={styles.row}>
                <Text style={styles.when}>{row.title}</Text>
                <Text style={styles.name}>{row.dietitian}</Text>
                <Text style={styles.detail}>
                  {row.mode} · {row.status}
                </Text>
                {row.note ? <Text style={styles.note}>{row.note}</Text> : null}
                {row.canEdit && !open ? (
                  <View style={styles.actions}>
                    <GhostButton title="Edit" onPress={() => openEditor(item.availabilityId)} disabled={busy} />
                    {row.canRemove ? (
                      <GhostButton
                        title="Remove"
                        onPress={() => {
                          setMessage(null);
                          setConfirmId(item.availabilityId);
                        }}
                        disabled={busy}
                      />
                    ) : null}
                  </View>
                ) : null}
                {open ? (
                  <View style={styles.confirm}>
                    <Text style={styles.confirmTitle}>Remove this availability?</Text>
                    <Text style={styles.detail}>Clients can no longer book this time. Existing appointments are not affected.</Text>
                    <PrimaryButton title={busy ? 'Removing…' : 'Yes, remove'} onPress={() => remove(item)} showArrow={false} disabled={busy} />
                    <GhostButton title="Keep it" onPress={() => setConfirmId(null)} disabled={busy} />
                  </View>
                ) : null}
              </View>
            );
          })}
          {page.truncated ? <Text style={styles.empty}>Showing the first 300 windows.</Text> : null}
        </>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginTop: 8 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginBottom: 8 },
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
  row: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.input,
    padding: 12,
    gap: 2,
    marginTop: 8,
    backgroundColor: colors.white,
  },
  when: { fontSize: 13, fontWeight: '600', color: colors.text },
  name: { fontSize: 16, fontWeight: '700', color: colors.text },
  detail: { fontSize: 13, color: colors.muted },
  note: { fontSize: 13, color: colors.text, marginTop: 4 },
  actions: { flexDirection: 'row', gap: 8, marginTop: 6 },
  confirm: { gap: 6, marginTop: 6, padding: 10, borderRadius: radius.input, backgroundColor: colors.background },
  confirmTitle: { fontSize: 15, fontWeight: '700', color: colors.text },
});
