import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listClinicAvailability, listManagedClinics, removeClinicAvailability } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import Ionicons from '@expo/vector-icons/Ionicons';
import { GhostButton, MessageBox } from '../../components/ui';
import { PillButton, TONES } from '../../components/modern';
import { CLINIC_ADMIN_MESSAGES, availabilityRow, chooseClinic, expectedFromWindow } from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

function dayParts(iso) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return { day: '—', month: '', weekday: '' };
  return {
    day: String(date.getDate()),
    month: date.toLocaleDateString(undefined, { month: 'short' }),
    weekday: date.toLocaleDateString(undefined, { weekday: 'short' }),
  };
}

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
      {message ? <MessageBox kind={message.kind} title={message.title} errors={message.errors} /> : null}
      {loading && !page ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading clinic availability" style={{ marginTop: 12 }} /> : null}
      {error ? (
        <>
          <MessageBox {...error} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {noClinic ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}

      {page && !hasDietitians ? <EmptyCard text={CLINIC_ADMIN_MESSAGES.noAvailabilityDietitians} /> : null}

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
                  {option.dietitianId ? null : <Ionicons name="people-outline" size={13} color={selected ? ui.card : ui.ink} />}
                  <Text style={[styles.chipText, selected ? styles.chipTextSelected : null]}>{option.name}</Text>
                </Pressable>
              );
            })}
          </View>

          {items.length === 0 ? <EmptyCard text={CLINIC_ADMIN_MESSAGES.noAvailability} /> : null}
          {items.map((item) => {
            const row = availabilityRow(item);
            const open = confirmId === item.availabilityId;
            const parts = dayParts(item.startsAt);
            const isOpen = row.status === 'Open';
            const tone = row.note ? TONES.sand : isOpen ? TONES.sage : TONES.blush;
            return (
              <View key={row.key} style={styles.card}>
                <View style={styles.cardTop}>
                  <View style={[styles.date, { backgroundColor: tone.bg }]}>
                    <Text style={[styles.dateWeekday, { color: tone.ink }]}>{parts.weekday}</Text>
                    <Text style={[styles.dateDay, { color: tone.ink }]}>{parts.day}</Text>
                    <Text style={[styles.dateMonth, { color: tone.ink }]}>{parts.month}</Text>
                  </View>
                  <View style={styles.cardBody}>
                    <Text style={styles.when}>{row.title}</Text>
                    <Text style={styles.name}>{row.dietitian}</Text>
                    <View style={styles.tags}>
                      <View style={styles.tag}>
                        <Ionicons name={item.mode === 'InPerson' ? 'location-outline' : 'videocam-outline'} size={12} color={ui.ink} />
                        <Text style={styles.tagText}>{row.mode}</Text>
                      </View>
                      <View style={[styles.tag, { backgroundColor: isOpen ? TONES.sage.bg : TONES.blush.bg, borderColor: 'transparent' }]}>
                        <Text style={[styles.tagText, { color: isOpen ? TONES.sage.ink : TONES.blush.ink }]}>{row.status}</Text>
                      </View>
                    </View>
                  </View>
                </View>

                {row.note ? (
                  <View style={styles.locked} accessibilityRole="text">
                    <Ionicons name="lock-closed-outline" size={14} color={TONES.sand.ink} style={{ marginTop: 1 }} />
                    <Text style={styles.lockedText}>{row.note}</Text>
                  </View>
                ) : null}

                {row.canEdit && !open ? (
                  <View style={styles.actions}>
                    <Pressable
                      accessibilityRole="button"
                      onPress={() => openEditor(item.availabilityId)}
                      disabled={busy}
                      style={({ pressed }) => [styles.action, busy && { opacity: 0.5 }, pressed && { opacity: 0.7 }]}
                    >
                      <Ionicons name="create-outline" size={15} color={ui.ink} />
                      <Text style={styles.actionText}>Edit</Text>
                    </Pressable>
                    {row.canRemove ? (
                      <Pressable
                        accessibilityRole="button"
                        onPress={() => {
                          setMessage(null);
                          setConfirmId(item.availabilityId);
                        }}
                        disabled={busy}
                        style={({ pressed }) => [styles.action, styles.actionRemove, busy && { opacity: 0.5 }, pressed && { opacity: 0.7 }]}
                      >
                        <Ionicons name="trash-outline" size={15} color={TONES.blush.ink} />
                        <Text style={[styles.actionText, { color: TONES.blush.ink }]}>Remove</Text>
                      </Pressable>
                    ) : null}
                  </View>
                ) : null}
                {open ? (
                  <View style={styles.confirm}>
                    <Text style={styles.confirmTitle}>Remove this availability?</Text>
                    <Text style={styles.confirmText}>Clients can no longer book this time. Existing appointments are not affected.</Text>
                    <View style={styles.confirmButtons}>
                      <View style={{ flex: 1 }}>
                        <PillButton title="Keep it" onPress={() => setConfirmId(null)} disabled={busy} light />
                      </View>
                      <View style={{ flex: 1 }}>
                        <PillButton title={busy ? 'Removing…' : 'Yes, remove'} onPress={() => remove(item)} disabled={busy} />
                      </View>
                    </View>
                  </View>
                ) : null}
              </View>
            );
          })}
          {page.truncated ? <Text style={styles.footnote}>Showing the first 300 windows.</Text> : null}

          <Pressable
            accessibilityRole="button"
            onPress={() => openEditor(null)}
            disabled={busy}
            style={({ pressed }) => [styles.add, busy && { opacity: 0.5 }, pressed && { opacity: 0.85 }]}
          >
            <Ionicons name="add-circle-outline" size={18} color={TONES.sand.ink} />
            <Text style={styles.addText}>Add availability</Text>
          </Pressable>
        </>
      ) : null}
    </ScreenShell>
  );
}

function EmptyCard({ text }) {
  return (
    <View style={styles.empty}>
      <View style={styles.emptyIcon}>
        <Ionicons name="calendar-clear-outline" size={22} color={TONES.lavender.ink} />
      </View>
      <Text style={styles.emptyText}>{text}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  add: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, minHeight: 52, borderRadius: 999, backgroundColor: ui.sand, marginTop: 4 },
  addText: { fontFamily: font.semibold, fontSize: 15, color: TONES.sand.ink },
  intro: { flexDirection: 'row', alignItems: 'flex-start', gap: 10, paddingVertical: 10, paddingHorizontal: 12, borderRadius: 16, backgroundColor: ui.sage },
  introText: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 5, paddingHorizontal: 12, paddingVertical: 7, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  chipSelected: { backgroundColor: ui.ink, borderColor: ui.ink },
  chipText: { fontFamily: font.medium, fontSize: 12, color: ui.ink },
  chipTextSelected: { color: ui.card },
  empty: { alignItems: 'center', gap: 8, paddingVertical: 24, paddingHorizontal: 24, borderRadius: 22, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  emptyIcon: { width: 44, height: 44, borderRadius: 22, backgroundColor: ui.lavender, alignItems: 'center', justifyContent: 'center' },
  emptyText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  footnote: { fontFamily: font.regular, fontSize: 12, color: ui.muted, textAlign: 'center' },
  card: { padding: 12, gap: 10, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  cardTop: { flexDirection: 'row', gap: 12 },
  date: { width: 62, borderRadius: 16, paddingVertical: 8, alignItems: 'center', justifyContent: 'center' },
  dateWeekday: { fontFamily: font.medium, fontSize: 11 },
  dateDay: { fontFamily: font.bold, fontSize: 22, lineHeight: 26 },
  dateMonth: { fontFamily: font.medium, fontSize: 11 },
  cardBody: { flex: 1, gap: 3 },
  when: { fontFamily: font.semibold, fontSize: 12, color: ui.muted },
  name: { fontFamily: font.bold, fontSize: 16, color: ui.ink, letterSpacing: -0.2 },
  tags: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginTop: 4 },
  tag: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 8, paddingVertical: 3, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.page },
  tagText: { fontFamily: font.semibold, fontSize: 11, color: ui.ink },
  locked: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, paddingVertical: 8, paddingHorizontal: 10, borderRadius: 12, backgroundColor: ui.sand },
  lockedText: { flex: 1, fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: TONES.sand.ink },
  actions: { flexDirection: 'row', gap: 8 },
  action: { flex: 1, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 40, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  actionRemove: { backgroundColor: ui.blush, borderColor: ui.blush },
  actionText: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  confirm: { gap: 8, padding: 12, borderRadius: 16, backgroundColor: ui.blush },
  confirmTitle: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  confirmText: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  confirmButtons: { flexDirection: 'row', gap: 8, marginTop: 2 },
});
