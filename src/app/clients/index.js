import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  createClientAssignment,
  listAssignableClients,
  listDietitianClients,
} from '../../api/dietitianClients';
import { ScreenShell } from '../../components/ScreenShell';
import { SoftNote } from '../../components/calmPage';
import { Avatar, Group, Row, SearchField, dietitianStyles as ds, readable } from '../../components/dietitianCalm';
import { PillButton } from '../../components/modern';
import { describeClientListState, sectionEmptyLabel } from '../../lib/dietitianClientUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

function sinceLabel(value) {
  const date = value ? new Date(value) : null;
  if (!date || Number.isNaN(date.getTime())) return null;
  return `Since ${date.toLocaleDateString(undefined, { month: 'short', day: 'numeric' })}`;
}

// FR-061. A dietitian's Active clients, and clients with Booked or Completed care who can be added.
// Calm layout 2026-12-23: a bottom-bar tab, so no back arrow.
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
      // No success pop-up: the client simply moves into the list below.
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

  return (
    <ScreenShell variant="modern" title="My clients">
      <SearchField
        value={draft}
        onChangeText={setDraft}
        onSubmit={applySearch}
        onClear={clearSearch}
        placeholder="Search by name or goal"
      />

      {notice ? <SoftNote iconName="alert-circle-outline" tone="blush">{notice.title}</SoftNote> : null}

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

      {state.status === 'ready' && assignable.length ? (
        <>
          <Text style={ds.section} accessibilityRole="header">Ready to add · {assignable.length}</Text>
          <Group>
            {assignable.map((item, index) => (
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
        </>
      ) : null}

      {view.kind === 'empty' ? (
        <View style={ds.empty}>
          <Text style={ds.emptyTitle}>{view.title}</Text>
          {view.hint ? <Text style={[ds.muted, styles.centerText]}>{view.hint}</Text> : null}
        </View>
      ) : null}

      {view.kind === 'ready' ? (
        <>
          <Text style={ds.section} accessibilityRole="header">
            {query ? 'Results' : 'Active'} · {view.items.length}
          </Text>
          <Group>
            {view.items.map((item, index) => (
              <Row
                key={item.clientId}
                accessibilityLabel={`Open ${item.displayName}`}
                onPress={() => router.push(`/clients/${item.clientId}`)}
                left={<Avatar name={item.displayName} index={index} />}
                title={item.displayName}
                subtitle={[readable(item.goal), sinceLabel(item.assignedAt)].filter(Boolean).join(' · ') || '—'}
              />
            ))}
          </Group>
        </>
      ) : null}

      {state.status === 'ready' && !assignable.length && !query ? (
        <Text style={[ds.tiny, styles.centerText]}>{sectionEmptyLabel('assignable')}</Text>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  centerText: { textAlign: 'center', fontFamily: font.regular },
});
