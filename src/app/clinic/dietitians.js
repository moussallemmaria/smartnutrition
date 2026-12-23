import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import {
  addClinicDietitian,
  listClinicDietitians,
  listManagedClinics,
  removeClinicDietitian,
  searchDietitianCandidates,
} from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  CLINIC_ADMIN_MESSAGES,
  chooseClinic,
  describeRemoval,
  dietitianRow,
  validateDietitianSearch,
} from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

// FR-072 Dietitian Management Within Clinic. The clinic administrator sees the clinic's dietitians, adds a verified
// dietitian who is in no clinic, and removes one after confirming. Only the dietitian's clinic link changes; the server
// checks the role, the clinic and the dietitian again on every call.
export default function ClinicDietitiansScreen() {
  const params = useLocalSearchParams();
  const requestedId = typeof params.clinicId === 'string' ? params.clinicId : null;
  const [token, setToken] = useState(null);
  const [clinicId, setClinicId] = useState(requestedId);
  const [view, setView] = useState('loading'); // loading | ready | error | noClinic
  const [roster, setRoster] = useState(null);
  const [message, setMessage] = useState(null);
  const [busyId, setBusyId] = useState(null);
  const [confirmId, setConfirmId] = useState(null);
  const [adding, setAdding] = useState(false);
  const [search, setSearch] = useState('');
  const [searchError, setSearchError] = useState(null);
  const [candidates, setCandidates] = useState(null);
  const [searching, setSearching] = useState(false);
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setView((current) => (current === 'ready' ? current : 'loading'));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setToken(session.accessToken);
    let id = requestedId;
    if (!id) {
      const list = await listManagedClinics(session.accessToken);
      if (list.unauthorized) {
        await expired();
        return;
      }
      if (!list.ok) {
        setMessage(list);
        setView('error');
        return;
      }
      id = chooseClinic(list.clinics, null)?.clinicId ?? null;
      if (!id) {
        setView('noClinic');
        return;
      }
    }
    setClinicId(id);
    const result = await listClinicDietitians(session.accessToken, id);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setMessage(result);
      setView('error');
      return;
    }
    setRoster(result.roster);
    setView('ready');
  }, [expired, requestedId]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const runSearch = useCallback(async () => {
    if (!token || !clinicId) return;
    const checked = validateDietitianSearch(search);
    setSearchError(checked.ok ? null : checked.error);
    if (!checked.ok) return;
    setSearching(true);
    try {
      const result = await searchDietitianCandidates(token, clinicId, checked.query);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setSearchError(result.title || CLINIC_ADMIN_MESSAGES.candidatesFailed);
        setCandidates(null);
        return;
      }
      setCandidates(result.candidates);
    } finally {
      setSearching(false);
    }
  }, [clinicId, expired, search, token]);

  const openAdd = () => {
    setAdding(true);
    setMessage(null);
    setCandidates(null);
    setSearch('');
    setSearchError(null);
    // Show the eligible dietitians straight away; the search narrows them by name.
    runSearchFor('');
  };

  const runSearchFor = async (query) => {
    if (!token || !clinicId) return;
    setSearching(true);
    try {
      const result = await searchDietitianCandidates(token, clinicId, query);
      if (result.unauthorized) {
        await expired();
        return;
      }
      setCandidates(result.ok ? result.candidates : null);
      setSearchError(result.ok ? null : result.title || CLINIC_ADMIN_MESSAGES.candidatesFailed);
    } finally {
      setSearching(false);
    }
  };

  const applyChange = (result, fallback) => {
    if (result.ok) {
      setRoster({ clinicId: result.change.clinicId, items: result.change.items });
      setMessage({ kind: 'success', title: result.change.message || fallback });
      return true;
    }
    setMessage(result);
    return false;
  };

  const add = async (candidate) => {
    if (!token || !clinicId || busyId) return;
    setBusyId(candidate.dietitianId);
    try {
      const result = await addClinicDietitian(token, clinicId, candidate.dietitianId);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (applyChange(result, 'Dietitian added to your clinic.')) {
        setAdding(false);
        setCandidates(null);
      } else {
        // The list may be out of date (another administrator, or the dietitian changed): refresh it.
        runSearchFor(validateDietitianSearch(search).query || '');
      }
    } finally {
      setBusyId(null);
    }
  };

  const remove = async (item) => {
    if (!token || !clinicId || busyId) return;
    setBusyId(item.dietitianId);
    try {
      const result = await removeClinicDietitian(token, clinicId, item.dietitianId);
      if (result.unauthorized) {
        await expired();
        return;
      }
      applyChange(result, 'Dietitian removed from your clinic.');
      setConfirmId(null);
      if (!result.ok) load();
    } finally {
      setBusyId(null);
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const confirming = roster?.items.find((item) => item.dietitianId === confirmId) ?? null;
  const removal = describeRemoval(confirming);

  return (
    <ScreenShell title="Clinic dietitians" onBack={back}>
      <Text style={styles.lead}>
        The dietitians who work in your clinic. Adding or removing a dietitian changes only their link to this clinic;
        their account and history are kept.
      </Text>

      {message ? <MessageBox kind={message.kind} title={message.title} errors={message.errors} /> : null}
      {view === 'loading' ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading clinic dietitians" /> : null}
      {view === 'error' ? <GhostButton title="Try again" onPress={load} /> : null}
      {view === 'noClinic' ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}

      {view === 'ready' && roster ? (
        <>
          <Text style={styles.count} accessibilityRole="header">
            {roster.items.length === 1 ? '1 dietitian' : `${roster.items.length} dietitians`}
          </Text>
          {roster.items.length === 0 ? <Text style={styles.empty}>{CLINIC_ADMIN_MESSAGES.noDietitians}</Text> : null}
          {roster.items.map((item) => {
            const row = dietitianRow(item);
            const open = confirmId === item.dietitianId;
            return (
              <View key={row.key} style={styles.row}>
                <Text style={styles.name}>{row.title}</Text>
                {row.details ? <Text style={styles.detail}>{row.details}</Text> : null}
                {row.status ? <Text style={styles.detail}>{row.status}</Text> : null}
                <Text style={styles.upcoming}>{row.upcoming}</Text>
                {!open ? (
                  <GhostButton
                    title={`Remove ${item.name}`}
                    onPress={() => {
                      setMessage(null);
                      setConfirmId(item.dietitianId);
                    }}
                    disabled={Boolean(busyId)}
                  />
                ) : null}
                {open && removal ? (
                  <View style={[styles.confirm, removal.blocked ? styles.confirmBlocked : null]}>
                    <Text style={styles.confirmTitle}>{removal.title}</Text>
                    <Text style={styles.detail}>{removal.body}</Text>
                    {removal.blocked ? null : (
                      <PrimaryButton
                        title={busyId === item.dietitianId ? 'Removing…' : 'Yes, remove from clinic'}
                        onPress={() => remove(item)}
                        showArrow={false}
                        disabled={Boolean(busyId)}
                      />
                    )}
                    <GhostButton title={removal.blocked ? 'Close' : 'Keep dietitian'} onPress={() => setConfirmId(null)} disabled={Boolean(busyId)} />
                  </View>
                ) : null}
              </View>
            );
          })}

          {!adding ? (
            <PrimaryButton title="Add a dietitian" onPress={openAdd} showArrow={false} disabled={Boolean(busyId)} />
          ) : (
            <View style={styles.addCard}>
              <Text style={styles.confirmTitle}>Add a dietitian</Text>
              <Text style={styles.detail}>
                Verified dietitians who are not part of a clinic. Search by name to narrow the list.
              </Text>
              <Field
                label="Dietitian name"
                value={search}
                onChangeText={(value) => {
                  setSearch(value);
                  if (searchError) setSearchError(null);
                }}
                autoCapitalize="words"
                maxLength={80}
                error={searchError}
                returnKeyType="search"
                onSubmitEditing={runSearch}
                editable={!searching}
              />
              <GhostButton title={searching ? 'Searching…' : 'Search'} onPress={runSearch} disabled={searching} />
              {searching && !candidates ? <ActivityIndicator color={colors.text} accessibilityLabel="Searching dietitians" /> : null}
              {candidates && candidates.items.length === 0 ? <Text style={styles.empty}>{CLINIC_ADMIN_MESSAGES.noCandidates}</Text> : null}
              {candidates?.items.map((candidate) => {
                const row = dietitianRow(candidate);
                return (
                  <View key={row.key} style={styles.candidate}>
                    <Text style={styles.name}>{row.title}</Text>
                    {row.details ? <Text style={styles.detail}>{row.details}</Text> : null}
                    <PrimaryButton
                      title={busyId === candidate.dietitianId ? 'Adding…' : `Add ${candidate.name}`}
                      onPress={() => add(candidate)}
                      showArrow={false}
                      disabled={Boolean(busyId)}
                    />
                  </View>
                );
              })}
              {candidates?.hasMore ? <Text style={styles.empty}>More dietitians match. Search by name to narrow the list.</Text> : null}
              <GhostButton title="Cancel" onPress={() => setAdding(false)} disabled={Boolean(busyId)} />
            </View>
          )}
        </>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
  count: { fontSize: 16, fontWeight: '700', color: colors.text, marginBottom: 8 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  row: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.input,
    padding: 12,
    gap: 4,
    marginBottom: 10,
    backgroundColor: colors.white,
  },
  name: { fontSize: 16, fontWeight: '700', color: colors.text },
  detail: { fontSize: 13, lineHeight: 18, color: colors.muted },
  upcoming: { fontSize: 13, color: colors.text },
  confirm: { gap: 6, marginTop: 6, padding: 10, borderRadius: radius.input, backgroundColor: colors.background },
  confirmBlocked: { borderWidth: 1, borderColor: colors.warning },
  confirmTitle: { fontSize: 15, fontWeight: '700', color: colors.text },
  addCard: { gap: 8, marginTop: 8, padding: 12, borderRadius: radius.input, borderWidth: 1, borderColor: colors.border },
  candidate: { gap: 4, paddingVertical: 8, borderTopWidth: 1, borderTopColor: colors.border },
});
