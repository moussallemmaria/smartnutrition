import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  createClientAssignment,
  listAssignableClients,
  listDietitianClients,
} from '../../api/dietitianClients';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, SoftNote } from '../../components/calmPage';
import { Avatar, Group, Row, RoundIcon, SearchField, dietitianStyles as ds, readable } from '../../components/dietitianCalm';
import { PillButton, TONES } from '../../components/modern';
import { describeClientListState } from '../../lib/dietitianClientUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// FR-061. A dietitian's Active clients, and clients with Booked or Completed care who can be added.
// Calm layout 2026-12-23: a bottom-bar tab, so no back arrow.
export default function DietitianClientsScreen() {
  const [query, setQuery] = useState('');
  const [draft, setDraft] = useState('');
  const [state, setState] = useState({ status: 'loading' });
  const [assignable, setAssignable] = useState([]);
  const [notice, setNotice] = useState(null);
  const [busyId, setBusyId] = useState(null);
  const [filter, setFilter] = useState('all');
  const [pickOpen, setPickOpen] = useState(false);
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ soft = false, force = false, nextQuery = query } = {}) => {
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      if (!soft || !hasReadyRef.current) {
        setState({ status: 'loading' });
      }
      const [result, assignableResult] = await Promise.all([
        listDietitianClients(session.accessToken, { q: nextQuery, force }),
        listAssignableClients(session.accessToken, { force }),
      ]);
      if (result.unauthorized || assignableResult.unauthorized) {
        await expired();
        return;
      }
      if (result.forbidden) {
        setState({ status: 'forbidden', message: result });
        setAssignable([]);
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }
      hasReadyRef.current = true;
      setAssignable(assignableResult.ok ? assignableResult.items : []);
      setState({ status: 'ready', items: result.items, token: session.accessToken });
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'Clients could not be loaded.',
        },
      });
    }
  }, [expired, query]);

  useFocusEffect(
    useCallback(() => {
      load({ soft: hasReadyRef.current });
    }, [load]),
  );

  const applySearch = () => {
    setQuery(draft);
    load({ force: true, nextQuery: draft });
  };

  const clearSearch = () => {
    setDraft('');
    setQuery('');
    load({ force: true, nextQuery: '' });
  };

  const onAssign = async (clientId) => {
    if (!state.token || busyId) return;
    setBusyId(clientId);
    setNotice(null);
    try {
      const result = await createClientAssignment(state.token, clientId);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setNotice({ kind: 'error', title: result.title || 'Assignment could not be created.' });
        return;
      }
      // No success pop-up: the client simply moves into the list below.
      setPickOpen(false);
      await load({ force: true });
    } finally {
      setBusyId(null);
    }
  };

  const view = describeClientListState({
    loading: state.status === 'loading',
    forbidden: state.status === 'forbidden' ? state.message : null,
    error: state.status === 'error' ? state.message : null,
    items: state.items,
    query,
  });

  const active = view.kind === 'ready' ? view.items : [];
  const activeCount = state.status === 'ready' ? (state.items ?? []).length : null;
  const ready = state.status === 'ready' ? assignable : [];
  const addOne = () => (ready.length === 1 ? onAssign(ready[0].clientId) : setPickOpen(true));

  return (
    <ScreenShell variant="modern">
      <View style={styles.header}>
        <Text style={styles.title} accessibilityRole="header">My clients</Text>
        <RoundIcon iconName="settings-outline" accessibilityLabel="Open Profile" onPress={() => router.push('/profile')} />
      </View>

      <View style={styles.card}>
        <View style={[styles.cardIcon, { backgroundColor: TONES.lavender.bg }]}>
          <Ionicons name="people-outline" size={24} color={TONES.lavender.ink} />
        </View>
        <View style={styles.cardDivider} />
        <View style={styles.grow}>
          <Text style={styles.cardTitle}>
            {activeCount == null ? '—' : activeCount} active {activeCount === 1 ? 'client' : 'clients'}
          </Text>
          <Text style={styles.cardSub} numberOfLines={1} adjustsFontSizeToFit minimumFontScale={0.85}>Manage and track your clients</Text>
        </View>
        <View style={styles.cardDivider} />
        <View style={[styles.cardIcon, { backgroundColor: TONES.sage.bg }]}>
          <Ionicons name="stats-chart" size={22} color={TONES.sage.ink} />
        </View>
      </View>

      <SearchField
        value={draft}
        onChangeText={setDraft}
        onSubmit={applySearch}
        onClear={clearSearch}
        placeholder="Search by name or goal"
      />

      <View style={styles.filters}>
        {FILTERS.map((option) => {
          const on = filter === option.value;
          // Only Active assignments come from the server; ended ones are not listed, so no count.
          const count = option.value === 'archived' ? '—' : activeCount ?? '—';
          return (
            <Pressable
              key={option.value}
              accessibilityRole="button"
              accessibilityState={{ selected: on }}
              onPress={() => setFilter(option.value)}
              style={({ pressed }) => [styles.filter, on && styles.filterOn, pressed && ds.pressed]}
            >
              {option.iconName ? <Ionicons name={option.iconName} size={16} color={on ? ui.card : ui.ink} /> : null}
              <Text style={[styles.filterText, on && styles.filterTextOn]} numberOfLines={1}>
                {option.label} ({count})
              </Text>
            </Pressable>
          );
        })}
      </View>

      {notice ? <SoftNote iconName="alert-circle-outline" tone="blush">{notice.title}</SoftNote> : null}

      {ready.length && filter !== 'archived' ? (
        <View style={styles.card}>
          <View style={[styles.cardIcon, { backgroundColor: TONES.blush.bg }]}>
            <Ionicons name="add-circle-outline" size={24} color={TONES.blush.ink} />
          </View>
          <View style={styles.cardDivider} />
          <View style={styles.grow}>
            <Text style={styles.readyTitle} numberOfLines={1} adjustsFontSizeToFit minimumFontScale={0.85}>
              {ready.length === 1 ? 'Ready to add a client' : `${ready.length} clients ready to add`}
            </Text>
            <Text style={styles.cardSub} numberOfLines={2}>
              {ready.length === 1 ? `${ready[0].displayName} booked but not added yet` : 'Booked but not added yet'}
            </Text>
          </View>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={ready.length === 1 ? `Add to my clients: ${ready[0].displayName}` : 'Choose clients to add'}
            disabled={busyId != null}
            onPress={addOne}
            style={({ pressed }) => [styles.addButton, (pressed || busyId != null) && ds.pressed]}
          >
            <Text style={styles.addText}>{busyId ? 'Adding…' : 'Add'}</Text>
            <Ionicons name="arrow-forward" size={15} color={ui.card} />
          </Pressable>
        </View>
      ) : null}

      {view.kind === 'loading' ? (
        <View style={ds.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      ) : null}

      {view.kind === 'forbidden' ? (
        <SoftNote iconName="lock-closed-outline" tone="sand">{view.title}</SoftNote>
      ) : null}

      {view.kind === 'error' ? (
        <View style={ds.empty}>
          <Text style={ds.emptyTitle}>{view.title}</Text>
          <PillButton title="Try again" onPress={() => load({ force: true })} />
        </View>
      ) : null}

      {filter === 'archived' && state.status === 'ready' ? (
        <View style={ds.empty}>
          <Ionicons name="archive-outline" size={28} color={ui.muted} />
          <Text style={[ds.muted, styles.centerText]}>Ended assignments are not listed here yet.</Text>
        </View>
      ) : null}

      {filter !== 'archived' && view.kind === 'empty' ? (
        <View style={ds.empty}>
          <Text style={ds.emptyTitle}>{view.title}</Text>
          {view.hint ? <Text style={[ds.muted, styles.centerText]}>{view.hint}</Text> : null}
        </View>
      ) : null}

      {filter !== 'archived' && view.kind === 'ready' ? (
        <>
          <Text style={styles.section} accessibilityRole="header">
            {query ? 'Results' : 'Active clients'} · {active.length}
          </Text>
          {active.map((item, index) => (
            <Pressable
              key={item.clientId}
              accessibilityRole="button"
              accessibilityLabel={`Open ${item.displayName}`}
              onPress={() => router.push(`/clients/${item.clientId}`)}
              style={({ pressed }) => [styles.card, pressed && ds.pressed]}
            >
              <Avatar name={item.displayName} index={index} size={48} />
              <View style={styles.cardDivider} />
              <View style={[styles.grow, styles.clientText]}>
                <Text style={styles.clientName} numberOfLines={1}>{item.displayName}</Text>
                {item.goal ? <GoalTag goal={item.goal} index={index} /> : <Text style={styles.cardSub}>—</Text>}
              </View>
              <Ionicons name="chevron-forward" size={20} color={ui.inkSoft} />
            </Pressable>
          ))}
        </>
      ) : null}

      <BottomSheet visible={pickOpen} title="Ready to add" onClose={() => setPickOpen(false)}>
        <Group>
          {ready.map((item, index) => (
            <Row
              key={item.clientId}
              left={<Avatar name={item.displayName} index={index + 3} size={38} />}
              title={item.displayName}
              subtitle={[item.latestCareStatus, item.latestCareAtLabel].filter(Boolean).join(' · ')}
              right={
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel={`Add to my clients: ${item.displayName}`}
                  disabled={busyId != null}
                  onPress={() => onAssign(item.clientId)}
                  style={({ pressed }) => [ds.smallPill, (pressed || busyId != null) && ds.pressed]}
                >
                  <Text style={ds.smallPillText}>{busyId === item.clientId ? 'Adding…' : 'Add'}</Text>
                </Pressable>
              }
            />
          ))}
        </Group>
        <Text style={[ds.tiny, styles.centerText]}>Clients with a Booked or Completed appointment can be added.</Text>
      </BottomSheet>
    </ScreenShell>
  );
}

const GOAL_TONES = ['sage', 'mist', 'lavender', 'sand'];

function GoalTag({ goal, index }) {
  const tone = TONES[GOAL_TONES[index % GOAL_TONES.length]];
  return (
    <View style={[styles.goal, { backgroundColor: tone.bg }]}>
      <Ionicons name="locate-outline" size={14} color={tone.ink} />
      <Text style={[styles.goalText, { color: tone.ink }]} numberOfLines={1}>{readable(goal)}</Text>
    </View>
  );
}

const FILTERS = [
  { value: 'all', label: 'All' },
  { value: 'active', label: 'Active', iconName: 'pulse-outline' },
  { value: 'archived', label: 'Archived', iconName: 'archive-outline' },
];

const styles = StyleSheet.create({
  header: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', paddingTop: 4 },
  title: { fontFamily: font.heavy, fontSize: 30, color: ui.ink, letterSpacing: -0.8 },
  card: { flexDirection: 'row', alignItems: 'center', gap: 10, backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, paddingVertical: 12, paddingHorizontal: 12 },
  cardIcon: { width: 40, height: 40, borderRadius: 13, alignItems: 'center', justifyContent: 'center' },
  cardDivider: { width: 1, alignSelf: 'stretch', marginVertical: 4, backgroundColor: ui.line },
  grow: { flex: 1, gap: 2 },
  cardTitle: { fontFamily: font.bold, fontSize: 17, color: ui.ink, letterSpacing: -0.3 },
  cardSub: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  readyTitle: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  filters: { flexDirection: 'row', gap: 8 },
  filter: { flexGrow: 1, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 5, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, paddingVertical: 10, paddingHorizontal: 10 },
  filterOn: { backgroundColor: TONES.sage.ink, borderColor: TONES.sage.ink },
  filterText: { fontFamily: font.medium, fontSize: 12, color: ui.ink },
  filterTextOn: { color: ui.card, fontFamily: font.semibold },
  addButton: { flexDirection: 'row', alignItems: 'center', gap: 6, backgroundColor: ui.ink, borderRadius: 999, paddingVertical: 9, paddingHorizontal: 14 },
  addText: { fontFamily: font.semibold, fontSize: 13, color: ui.card },
  section: { fontFamily: font.bold, fontSize: 19, color: ui.ink, letterSpacing: -0.4 },
  clientText: { gap: 5 },
  clientName: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  goal: { flexDirection: 'row', alignItems: 'center', gap: 5, alignSelf: 'flex-start', borderRadius: 999, paddingVertical: 3, paddingHorizontal: 10 },
  goalText: { fontFamily: font.medium, fontSize: 12 },
  centerText: { textAlign: 'center' },
});
