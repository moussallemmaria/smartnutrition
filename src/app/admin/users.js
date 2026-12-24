import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { changeAccountStatus, listAdminUsers } from '../../api/admin';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { availableAction, createAccountActionRunner } from '../../lib/adminAccountActions';
import { canManageSubscription } from '../../lib/adminSubscriptionUi';
import {
  ADMIN_MESSAGES,
  LIMITS,
  ROLE_FILTERS,
  STATUS_FILTERS,
  STATUS_LABELS,
  emptyListMessage,
  pageLabel,
  statusTone,
  userRows,
  validateSearch,
} from '../../lib/adminUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

/** Asks before an action; resolves true only when confirmed (as on the dietitian applications screen). */
function confirmAction({ title, body, confirm }) {
  if (Platform.OS === 'web') {
    return Promise.resolve(typeof window !== 'undefined' && window.confirm(body));
  }
  return new Promise((resolve) => {
    Alert.alert(title, body, [
      { text: 'Go back', style: 'cancel', onPress: () => resolve(false) },
      { text: confirm, style: 'destructive', onPress: () => resolve(true) },
    ], { cancelable: true, onDismiss: () => resolve(false) });
  });
}

// FR-077 Part 7A/7B: the System Administrator user directory: search by name or e-mail, filter by role and account
// status (Active, Suspended, Deletion requested), and page through the results. Part 7B adds Suspend (Active accounts
// other than your own) and Reactivate (Suspended accounts), each after a confirmation, only while the frontend gate
// in lib/adminAccountActions.js is on. The server accepts only the stored Admin role and enforces every rule.
export default function AdminUsersScreen() {
  const [draft, setDraft] = useState('');
  const [query, setQuery] = useState({ search: '', role: null, status: null, page: 1 });
  const [searchError, setSearchError] = useState(null);
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [currentUserId, setCurrentUserId] = useState(null);
  const [message, setMessage] = useState(null);
  const [busyId, setBusyId] = useState(null);
  const generation = useRef(0);
  const loadRef = useRef(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setData((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setCurrentUserId(session.user?.id ?? null);
    const result = await listAdminUsers(session.accessToken, { ...query, pageSize: LIMITS.pageSize });
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );
  useEffect(() => {
    loadRef.current = load;
  }, [load]);

  // One action at a time; the list is always reloaded from the server afterwards (never patched locally).
  const runner = useRef(null);
  if (!runner.current) {
    runner.current = createAccountActionRunner({
      confirm: confirmAction,
      submit: async (userId, action) => {
        const session = await loadSession();
        if (!session) return { status: 401, body: null, networkError: null };
        return changeAccountStatus(session.accessToken, userId, action);
      },
      refresh: () => loadRef.current?.(),
      onBusyChange: setBusyId,
    });
  }

  const act = async (action, user) => {
    setMessage(null);
    const result = await runner.current.run(action, user, currentUserId);
    if (result.status !== 'done') return;
    if (result.outcome.unauthorized) {
      await expired();
      return;
    }
    setMessage({ kind: result.outcome.kind, title: result.outcome.title });
  };

  const search = () => {
    const checked = validateSearch(draft);
    if (!checked.ok) {
      setSearchError(checked.error);
      return;
    }
    setSearchError(null);
    setQuery((current) => ({ ...current, search: checked.value, page: 1 }));
  };

  const choose = (key, value) => setQuery((current) => ({ ...current, [key]: value, page: 1 }));
  const goToPage = (page) => setQuery((current) => ({ ...current, page }));
  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const list = data.value;
  const forbidden = data.error?.forbidden;

  return (
    <ScreenShell title="Users" onBack={back}>
      <Text style={styles.lead}>Every account on the platform. Search by name or e-mail.</Text>
      <Field
        label="Search"
        value={draft}
        onChangeText={(value) => { setDraft(value); setSearchError(null); }}
        onSubmitEditing={search}
        returnKeyType="search"
        autoCapitalize="none"
        autoCorrect={false}
        maxLength={LIMITS.searchMax}
        error={searchError}
      />
      <GhostButton title="Search" onPress={search} disabled={data.loading} />
      <Chips label="Role filter" options={ROLE_FILTERS} selected={query.role} onSelect={(value) => choose('role', value)} />
      <Chips label="Account status filter" options={STATUS_FILTERS} selected={query.status} onSelect={(value) => choose('status', value)} />

      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {forbidden ? <MessageBox kind="warning" title={ADMIN_MESSAGES.forbidden} /> : null}
      {data.loading && !list ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading users" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || ADMIN_MESSAGES.usersFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{pageLabel(list)}</Text> : null}
      {list && list.items.length === 0 ? <Text style={styles.empty}>{emptyListMessage(query)}</Text> : null}

      {list?.items.map((user) => (
        <View key={user.userId} style={styles.card}>
          <View style={styles.nameRow}>
            <Text style={styles.name}>{user.displayName}</Text>
            <Text style={[styles.tag, styles[`tag_${statusTone(user.accountStatus)}`]]}>{STATUS_LABELS[user.accountStatus] || user.accountStatus}</Text>
          </View>
          {userRows(user).map(([label, value]) => (
            <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
              <Text style={styles.lineLabel}>{label}</Text>
              <Text style={styles.lineValue}>{value}</Text>
            </View>
          ))}
          <AccountAction
            action={availableAction(user, currentUserId)}
            onPress={(action) => act(action, user)}
            loading={busyId === user.userId}
            disabled={Boolean(busyId) || data.loading}
          />
          {canManageSubscription(user, currentUserId) ? (
            <GhostButton
              title="Subscription"
              onPress={() =>
                router.push({
                  pathname: '/admin/user-subscription',
                  params: { userId: user.userId, name: user.displayName },
                })
              }
              disabled={Boolean(busyId) || data.loading}
            />
          ) : null}
        </View>
      ))}

      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <GhostButton title="Previous page" onPress={() => goToPage(list.page - 1)} disabled={!list.hasPrevious || data.loading} />
          <GhostButton title="Next page" onPress={() => goToPage(list.page + 1)} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
    </ScreenShell>
  );
}

function AccountAction({ action, onPress, loading, disabled }) {
  if (action === 'suspend') return <GhostButton title="Suspend" onPress={() => onPress('suspend')} disabled={disabled} />;
  if (action === 'reactivate') return <PrimaryButton title="Reactivate" onPress={() => onPress('reactivate')} loading={loading} disabled={disabled} showArrow={false} />;
  return null;
}

function Chips({ label, options, selected, onSelect }) {
  return (
    <View style={styles.chips} accessibilityRole="radiogroup" accessibilityLabel={label}>
      {options.map((option) => {
        const on = option.value === selected;
        return (
          <Pressable
            key={option.label}
            accessibilityRole="radio"
            accessibilityState={{ selected: on }}
            onPress={() => onSelect(option.value)}
            style={[styles.chip, on ? styles.chipSelected : null]}
          >
            <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  nameRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' },
  name: { flexShrink: 1, fontSize: 15, fontWeight: '700', color: colors.text },
  tag: { fontSize: 12, fontWeight: '700', color: colors.text, borderRadius: radius.pill, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  tag_pending: { backgroundColor: colors.blue },
  tag_failed: { backgroundColor: colors.yellow, color: colors.warning },
  tag_success: { backgroundColor: colors.green },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 0, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 6 },
  chip: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.card, paddingHorizontal: 12, paddingVertical: 8, backgroundColor: colors.white },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
  pager: { flexDirection: 'row', justifyContent: 'space-between', gap: 8, marginTop: 8 },
});
