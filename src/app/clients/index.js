import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import {
  createClientAssignment,
  listAssignableClients,
  listDietitianClients,
} from '../../api/dietitianClients';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { describeClientListState, sectionEmptyLabel } from '../../lib/dietitianClientUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function DietitianClientsScreen() {
  const [query, setQuery] = useState('');
  const [draft, setDraft] = useState('');
  const [state, setState] = useState({ status: 'loading' });
  const [assignable, setAssignable] = useState([]);
  const [notice, setNotice] = useState(null);
  const [busyId, setBusyId] = useState(null);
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
      setNotice({
        kind: 'success',
        title: `${result.assignment?.displayName || 'Client'} is now assigned to you.`,
      });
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

  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));

  return (
    <ScreenShell title="My clients" onBack={back}>
      <Text style={styles.lead}>
        View clients assigned to your dietitian account. Only Active assignments are listed. New
        assignments require an existing Booked or Completed appointment with that client.
      </Text>

      <View style={styles.searchRow}>
        <TextInput
          value={draft}
          onChangeText={setDraft}
          placeholder="Search by name or goal"
          placeholderTextColor={colors.muted}
          style={styles.input}
          returnKeyType="search"
          onSubmitEditing={applySearch}
        />
        <PrimaryButton title="Search" onPress={applySearch} showArrow={false} />
        {query ? <GhostButton title="Clear" onPress={clearSearch} /> : null}
      </View>

      {notice ? <MessageBox kind={notice.kind} title={notice.title} /> : null}

      {view.kind === 'loading' ? (
        <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} />
      ) : null}

      {view.kind === 'forbidden' ? (
        <View style={styles.block}>
          <MessageBox kind="warning" title={view.title} />
          <Text style={styles.muted}>
            Signed-in regular users manage their own nutrition from Home and Profile. Client lists are
            only for Dietitian accounts.
          </Text>
        </View>
      ) : null}

      {view.kind === 'error' ? (
        <View style={styles.block}>
          <MessageBox kind="error" title={view.title} />
          <PrimaryButton title="Retry" onPress={() => load({ force: true })} showArrow={false} />
        </View>
      ) : null}

      {view.kind === 'empty' ? (
        <View style={styles.empty}>
          <Text style={styles.emptyTitle}>{view.title}</Text>
          {view.hint ? <Text style={styles.muted}>{view.hint}</Text> : null}
        </View>
      ) : null}

      {view.kind === 'ready'
        ? view.items.map((item) => (
            <Pressable
              key={item.clientId}
              accessibilityRole="button"
              accessibilityLabel={`Open ${item.displayName}`}
              onPress={() => router.push(`/clients/${item.clientId}`)}
              style={styles.card}
            >
              <Text style={styles.cardTitle}>{item.displayName}</Text>
              {item.goal ? <Text style={styles.meta}>Goal: {item.goal}</Text> : null}
              {item.activityLevel ? <Text style={styles.meta}>Activity: {item.activityLevel}</Text> : null}
              <Text style={styles.meta}>Assignment: {item.assignmentStatus}</Text>
              {item.assignedAtLabel ? <Text style={styles.meta}>Assigned {item.assignedAtLabel}</Text> : null}
            </Pressable>
          ))
        : null}

      {state.status === 'ready' ? (
        <View style={styles.assignable}>
          <Text style={styles.sectionTitle}>Ready to assign</Text>
          <Text style={styles.muted}>
            Clients with Booked or Completed appointments who are not yet on your Active list.
          </Text>
          {assignable.length === 0 ? (
            <Text style={styles.emptyLine}>{sectionEmptyLabel('assignable')}</Text>
          ) : (
            assignable.map((item) => (
              <View key={item.clientId} style={styles.card}>
                <Text style={styles.cardTitle}>{item.displayName}</Text>
                <Text style={styles.meta}>
                  Latest care: {item.latestCareStatus}
                  {item.latestCareAtLabel ? ` · ${item.latestCareAtLabel}` : ''}
                </Text>
                <PrimaryButton
                  title={busyId === item.clientId ? 'Assigning…' : 'Add to my clients'}
                  onPress={() => onAssign(item.clientId)}
                  showArrow={false}
                  disabled={busyId != null}
                />
              </View>
            ))
          )}
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
    marginBottom: 12,
  },
  searchRow: {
    gap: 10,
    marginBottom: 16,
  },
  input: {
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    borderRadius: radius.card,
    paddingHorizontal: 14,
    paddingVertical: 12,
    fontSize: 15,
    color: colors.text,
  },
  block: {
    gap: 12,
    marginTop: 12,
  },
  empty: {
    marginTop: 24,
    gap: 8,
    padding: 16,
    borderRadius: radius.card,
    backgroundColor: colors.green,
  },
  emptyTitle: {
    fontSize: 16,
    fontWeight: '600',
    color: colors.text,
  },
  muted: {
    fontSize: 13,
    lineHeight: 18,
    color: colors.muted,
  },
  emptyLine: {
    marginTop: 8,
    fontSize: 14,
    color: colors.muted,
    lineHeight: 20,
  },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 14,
    marginBottom: 10,
    gap: 4,
  },
  cardTitle: {
    fontSize: 16,
    fontWeight: '600',
    color: colors.text,
  },
  meta: {
    fontSize: 13,
    color: colors.muted,
  },
  assignable: {
    marginTop: 20,
    gap: 8,
  },
  sectionTitle: {
    fontSize: 17,
    fontWeight: '600',
    color: colors.text,
  },
});
