import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import {
  addClinicDietitian,
  listClinicDietitians,
  listManagedClinics,
  removeClinicDietitian,
  searchDietitianCandidates,
} from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { IconBadge, PillButton, TONES } from '../../components/modern';
import {
  CLINIC_ADMIN_MESSAGES,
  chooseClinic,
  describeRemoval,
  dietitianRow,
  validateDietitianSearch,
} from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { colors, font, radius, ui } from '../../theme';

const initialsOf = (name) =>
  String(name ?? '')
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((part) => part.charAt(0).toUpperCase())
    .join('');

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
      {view === 'loading' ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading clinic dietitians" style={{ marginTop: 12 }} /> : null}
      {view === 'error' ? <GhostButton title="Try again" onPress={load} /> : null}
      {view === 'noClinic' ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}

      {view === 'ready' && roster ? (
        <>
          <View style={styles.summary}>
            <IconBadge iconName="medkit-outline" tone="white" size={40} />
            <View style={{ flex: 1 }}>
              <Text style={styles.summaryValue} accessibilityRole="header">
                {roster.items.length === 1 ? '1 dietitian' : `${roster.items.length} dietitians`}
              </Text>
              <Text style={styles.summaryLabel}>In your clinic</Text>
            </View>
          </View>
          {roster.items.length === 0 ? (
            <View style={styles.emptyCard}>
              <Ionicons name="people-outline" size={22} color={TONES.lavender.ink} />
              <Text style={styles.emptyText}>{CLINIC_ADMIN_MESSAGES.noDietitians}</Text>
            </View>
          ) : null}
          {roster.items.map((item) => {
            const row = dietitianRow(item);
            const open = confirmId === item.dietitianId;
            return (
              <View key={row.key} style={styles.card}>
                <View style={styles.cardHead}>
                  <View style={styles.avatar}>
                    <Text style={styles.avatarText}>{initialsOf(row.title) || '?'}</Text>
                  </View>
                  <View style={{ flex: 1, minWidth: 0, gap: 4 }}>
                    <Text style={styles.cardName}>{row.title}</Text>
                    {row.status ? (
                      <View style={[styles.badge, row.status === 'Verified' ? styles.badgeOk : styles.badgeWait]}>
                        <Ionicons
                          name={row.status === 'Verified' ? 'shield-checkmark' : 'hourglass-outline'}
                          size={11}
                          color={row.status === 'Verified' ? TONES.sage.ink : TONES.sand.ink}
                        />
                        <Text style={[styles.badgeText, { color: row.status === 'Verified' ? TONES.sage.ink : TONES.sand.ink }]}>{row.status}</Text>
                      </View>
                    ) : null}
                  </View>
                </View>

                {item.specialization ? (
                  <View style={styles.infoRow}>
                    <Ionicons name="ribbon-outline" size={14} color={ui.muted} />
                    <Text style={styles.infoText}>{item.specialization}</Text>
                  </View>
                ) : null}
                {item.languages?.length ? (
                  <View style={styles.infoRow}>
                    <Ionicons name="language-outline" size={14} color={ui.muted} />
                    <Text style={styles.infoText}>{item.languages.join(', ')}</Text>
                  </View>
                ) : null}
                {item.offersOnline || item.offersInPerson ? (
                  <View style={styles.tags}>
                    {item.offersOnline ? (
                      <View style={[styles.tag, { backgroundColor: ui.mist }]}>
                        <Ionicons name="videocam-outline" size={12} color={TONES.mist.ink} />
                        <Text style={[styles.tagText, { color: TONES.mist.ink }]}>Online</Text>
                      </View>
                    ) : null}
                    {item.offersInPerson ? (
                      <View style={[styles.tag, { backgroundColor: ui.sand }]}>
                        <Ionicons name="location-outline" size={12} color={TONES.sand.ink} />
                        <Text style={[styles.tagText, { color: TONES.sand.ink }]}>In person</Text>
                      </View>
                    ) : null}
                  </View>
                ) : null}

                <View style={styles.cardFoot}>
                  <View style={styles.upcomingPill}>
                    <Ionicons name="calendar-outline" size={13} color={TONES.lavender.ink} />
                    <Text style={styles.upcomingText}>{row.upcoming}</Text>
                  </View>
                  {!open ? (
                    <Pressable
                      accessibilityRole="button"
                      accessibilityLabel={`Remove ${item.name}`}
                      onPress={() => {
                        setMessage(null);
                        setConfirmId(item.dietitianId);
                      }}
                      disabled={Boolean(busyId)}
                      hitSlop={6}
                      style={({ pressed }) => [styles.removeLink, busyId && { opacity: 0.5 }, pressed && { opacity: 0.7 }]}
                    >
                      <Ionicons name="person-remove-outline" size={14} color={TONES.blush.ink} />
                      <Text style={styles.removeText}>Remove</Text>
                    </Pressable>
                  ) : null}
                </View>
                {open && removal ? (
                  <View style={[styles.confirm, removal.blocked ? styles.confirmBlocked : null]}>
                    <Text style={styles.confirmTitle}>{removal.title}</Text>
                    <Text style={styles.confirmBody}>{removal.body}</Text>
                    {removal.blocked ? null : (
                      <PillButton
                        title={busyId === item.dietitianId ? 'Removing…' : 'Yes, remove from clinic'}
                        onPress={() => remove(item)}
                        disabled={Boolean(busyId)}
                      />
                    )}
                    <PillButton title={removal.blocked ? 'Close' : 'Keep dietitian'} onPress={() => setConfirmId(null)} disabled={Boolean(busyId)} light />
                  </View>
                ) : null}
              </View>
            );
          })}

          {!adding ? (
            <Pressable
              accessibilityRole="button"
              onPress={openAdd}
              disabled={Boolean(busyId)}
              style={({ pressed }) => [styles.addButton, busyId && { opacity: 0.5 }, pressed && { opacity: 0.85 }]}
            >
              <Ionicons name="person-add-outline" size={17} color={TONES.lavender.ink} />
              <Text style={styles.addButtonText}>Add a dietitian</Text>
            </Pressable>
          ) : (
            <View style={styles.addCard}>
              <View style={styles.addHead}>
                <IconBadge iconName="person-add-outline" tone="lavender" size={36} />
                <View style={{ flex: 1 }}>
                  <Text style={styles.addTitle}>Add a dietitian</Text>
                  <Text style={styles.addLead}>
                    Verified dietitians who are not part of a clinic. Search by name to narrow the list.
                  </Text>
                </View>
              </View>

              <View style={{ gap: 6 }}>
                <Text style={styles.searchLabel}>Dietitian name</Text>
                <View style={[styles.searchBox, searchError ? styles.searchBoxError : null]}>
                  <Ionicons name="search-outline" size={17} color={ui.muted} />
                  <TextInput
                    accessibilityLabel="Dietitian name"
                    style={styles.searchInput}
                    value={search}
                    onChangeText={(value) => {
                      setSearch(value);
                      if (searchError) setSearchError(null);
                    }}
                    autoCapitalize="words"
                    maxLength={80}
                    returnKeyType="search"
                    onSubmitEditing={runSearch}
                    editable={!searching}
                  />
                </View>
                {searchError ? (
                  <Text style={styles.searchError} accessibilityLiveRegion="polite">
                    {searchError}
                  </Text>
                ) : null}
              </View>
              <Pressable
                accessibilityRole="button"
                onPress={runSearch}
                disabled={searching}
                style={({ pressed }) => [styles.searchButton, searching && { opacity: 0.6 }, pressed && { opacity: 0.85 }]}
              >
                <Ionicons name="search" size={15} color={TONES.mist.ink} />
                <Text style={styles.searchButtonText}>{searching ? 'Searching…' : 'Search'}</Text>
              </Pressable>

              {searching && !candidates ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Searching dietitians" /> : null}
              {candidates && candidates.items.length === 0 ? <Text style={styles.empty}>{CLINIC_ADMIN_MESSAGES.noCandidates}</Text> : null}
              {candidates?.items.map((candidate) => {
                const row = dietitianRow(candidate);
                const verified = row.status === 'Verified';
                return (
                  <View key={row.key} style={styles.candidate}>
                    <View style={styles.cardHead}>
                      <View style={[styles.avatarSmall, { backgroundColor: verified ? ui.sage : ui.sand }]}>
                        <Text style={[styles.avatarText, { color: verified ? TONES.sage.ink : TONES.sand.ink }]}>{initialsOf(row.title) || '?'}</Text>
                      </View>
                      <View style={{ flex: 1, minWidth: 0, gap: 4 }}>
                        <Text style={styles.cardName}>{row.title}</Text>
                        {row.status ? (
                          <View style={[styles.badge, verified ? styles.badgeOk : styles.badgeWait]}>
                            <Ionicons name={verified ? 'shield-checkmark' : 'hourglass-outline'} size={11} color={verified ? TONES.sage.ink : TONES.sand.ink} />
                            <Text style={[styles.badgeText, { color: verified ? TONES.sage.ink : TONES.sand.ink }]}>{row.status}</Text>
                          </View>
                        ) : null}
                      </View>
                    </View>
                    {candidate.specialization ? (
                      <View style={styles.infoRow}>
                        <Ionicons name="ribbon-outline" size={14} color={ui.muted} />
                        <Text style={styles.infoText}>{candidate.specialization}</Text>
                      </View>
                    ) : null}
                    {candidate.languages?.length ? (
                      <View style={styles.infoRow}>
                        <Ionicons name="language-outline" size={14} color={ui.muted} />
                        <Text style={styles.infoText}>{candidate.languages.join(', ')}</Text>
                      </View>
                    ) : null}
                    {candidate.offersOnline || candidate.offersInPerson ? (
                      <View style={styles.tags}>
                        {candidate.offersOnline ? (
                          <View style={[styles.tag, { backgroundColor: ui.mist }]}>
                            <Ionicons name="videocam-outline" size={12} color={TONES.mist.ink} />
                            <Text style={[styles.tagText, { color: TONES.mist.ink }]}>Online</Text>
                          </View>
                        ) : null}
                        {candidate.offersInPerson ? (
                          <View style={[styles.tag, { backgroundColor: ui.sand }]}>
                            <Ionicons name="location-outline" size={12} color={TONES.sand.ink} />
                            <Text style={[styles.tagText, { color: TONES.sand.ink }]}>In person</Text>
                          </View>
                        ) : null}
                      </View>
                    ) : null}
                    <Pressable
                      accessibilityRole="button"
                      accessibilityLabel={`Add ${candidate.name}`}
                      onPress={() => add(candidate)}
                      disabled={Boolean(busyId)}
                      style={({ pressed }) => [styles.candidateAdd, busyId && { opacity: 0.5 }, pressed && { opacity: 0.85 }]}
                    >
                      <Ionicons name="add-circle-outline" size={16} color={TONES.sage.ink} />
                      <Text style={styles.candidateAddText}>{busyId === candidate.dietitianId ? 'Adding…' : `Add ${candidate.name}`}</Text>
                    </Pressable>
                  </View>
                );
              })}
              {candidates?.hasMore ? <Text style={styles.empty}>More dietitians match. Search by name to narrow the list.</Text> : null}
              <Pressable
                accessibilityRole="button"
                onPress={() => setAdding(false)}
                disabled={Boolean(busyId)}
                style={({ pressed }) => [styles.cancelButton, busyId && { opacity: 0.5 }, pressed && { opacity: 0.7 }]}
              >
                <Text style={styles.cancelText}>Cancel</Text>
              </Pressable>
            </View>
          )}
        </>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted },
  summary: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 12, paddingHorizontal: 14, borderRadius: 20, backgroundColor: ui.lavender },
  summaryValue: { fontFamily: font.bold, fontSize: 18, color: ui.ink, letterSpacing: -0.3 },
  summaryLabel: { fontFamily: font.regular, fontSize: 12, color: TONES.lavender.ink },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, marginVertical: 4 },
  emptyCard: { alignItems: 'center', gap: 8, paddingVertical: 22, paddingHorizontal: 22, borderRadius: 22, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  emptyText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  card: { gap: 8, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 12, marginBottom: 2 },
  avatar: { width: 48, height: 48, borderRadius: 24, backgroundColor: ui.sage, alignItems: 'center', justifyContent: 'center' },
  avatarText: { fontFamily: font.bold, fontSize: 16, color: TONES.sage.ink },
  cardName: { fontFamily: font.bold, fontSize: 16, color: ui.ink, letterSpacing: -0.2 },
  badge: { flexDirection: 'row', alignItems: 'center', gap: 4, alignSelf: 'flex-start', paddingHorizontal: 8, paddingVertical: 2, borderRadius: 999 },
  badgeOk: { backgroundColor: ui.sage },
  badgeWait: { backgroundColor: ui.sand },
  badgeText: { fontFamily: font.semibold, fontSize: 11 },
  infoRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  infoText: { flex: 1, fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.inkSoft },
  tags: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  tag: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 8, paddingVertical: 3, borderRadius: 999 },
  tagText: { fontFamily: font.semibold, fontSize: 11 },
  cardFoot: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, marginTop: 4, paddingTop: 10, borderTopWidth: 1, borderTopColor: ui.line },
  upcomingPill: { flexDirection: 'row', alignItems: 'center', gap: 5, flexShrink: 1 },
  upcomingText: { fontFamily: font.medium, fontSize: 12, color: TONES.lavender.ink },
  removeLink: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 10, paddingVertical: 6, borderRadius: 999, backgroundColor: ui.blush },
  removeText: { fontFamily: font.semibold, fontSize: 12, color: TONES.blush.ink },
  confirm: { gap: 8, marginTop: 4, padding: 12, borderRadius: 16, backgroundColor: ui.blush },
  confirmBlocked: { backgroundColor: ui.sand },
  confirmTitle: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  confirmBody: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  detail: { fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.muted },
  name: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  addButton: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, minHeight: 52, borderRadius: 999, backgroundColor: ui.lavender, marginTop: 4 },
  addButtonText: { fontFamily: font.semibold, fontSize: 15, color: TONES.lavender.ink },
  addCard: { gap: 12, marginTop: 4, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  addHead: { flexDirection: 'row', alignItems: 'flex-start', gap: 12 },
  addTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink, letterSpacing: -0.2 },
  addLead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted, marginTop: 2 },
  searchLabel: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  searchBox: { flexDirection: 'row', alignItems: 'center', gap: 8, minHeight: 46, paddingHorizontal: 14, borderRadius: 14, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.page },
  searchBoxError: { borderColor: TONES.blush.ink },
  searchInput: { flex: 1, fontFamily: font.regular, fontSize: 15, color: ui.ink, paddingVertical: 10 },
  searchError: { fontFamily: font.medium, fontSize: 12, color: TONES.blush.ink },
  searchButton: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 44, borderRadius: 999, backgroundColor: ui.mist },
  searchButtonText: { fontFamily: font.semibold, fontSize: 14, color: TONES.mist.ink },
  candidate: { gap: 8, padding: 12, borderRadius: 18, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  avatarSmall: { width: 42, height: 42, borderRadius: 21, alignItems: 'center', justifyContent: 'center' },
  candidateAdd: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 42, marginTop: 2, borderRadius: 999, backgroundColor: ui.sage },
  candidateAddText: { fontFamily: font.semibold, fontSize: 13, color: TONES.sage.ink },
  cancelButton: { alignItems: 'center', justifyContent: 'center', minHeight: 44, borderRadius: 999, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.card },
  cancelText: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
});
