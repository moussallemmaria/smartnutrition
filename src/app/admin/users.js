import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Alert, Platform, Pressable, ScrollView, StyleSheet, Text, TextInput, View } from 'react-native';
import { changeAccountStatus, listAdminUsers } from '../../api/admin';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
import { availableAction, createAccountActionRunner } from '../../lib/adminAccountActions';
import { canManageSubscription } from '../../lib/adminSubscriptionUi';
import {
  ADMIN_MESSAGES,
  LIMITS,
  ROLE_FILTERS,
  ROLE_LABELS,
  STATUS_FILTERS,
  STATUS_LABELS,
  emptyListMessage,
  pageLabel,
  statusTone,
  userRows,
  validateSearch,
} from '../../lib/adminUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const STATUS_TONES = { success: 'sage', failed: 'blush', pending: 'mist' };
const initialsOf = (name) =>
  String(name ?? '')
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((part) => part.charAt(0).toUpperCase())
    .join('');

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
  const [statusOpen, setStatusOpen] = useState(false);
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
      <View style={styles.hero}>
        <View style={styles.heroShape} />
        <View style={styles.heroIcon}>
          <Ionicons name="people" size={24} color={TONES.sage.ink} />
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <Text style={styles.heroEyebrow}>COMMUNITY DIRECTORY</Text>
          <Text style={styles.lead}>Every account on the platform. Search by name or e-mail.</Text>
        </View>
        <View style={styles.heroCount} accessible accessibilityLabel={list ? `${list.totalCount} accounts` : 'Loading accounts'}>
          <Text style={styles.heroCountValue}>{list ? list.totalCount.toLocaleString() : '…'}</Text>
          <Text style={styles.heroCountLabel}>{query.search || query.role || query.status ? 'matching' : 'accounts'}</Text>
        </View>
      </View>

      <View style={styles.searchRow}>
        <View style={[styles.searchBox, searchError ? styles.searchBoxError : null]}>
          <Ionicons name="search-outline" size={17} color={ui.muted} />
          <TextInput
            accessibilityLabel="Search"
            style={styles.searchInput}
            value={draft}
            onChangeText={(value) => { setDraft(value); setSearchError(null); }}
            onSubmitEditing={search}
            returnKeyType="search"
            autoCapitalize="none"
            autoCorrect={false}
            maxLength={LIMITS.searchMax}
            placeholder="Name or e-mail"
            placeholderTextColor={ui.muted}
          />
          <Pressable
            accessibilityRole="button"
            accessibilityLabel="Search"
            accessibilityState={{ disabled: data.loading }}
            onPress={search}
            disabled={data.loading}
            hitSlop={6}
            style={({ pressed }) => [styles.searchGo, data.loading && { opacity: 0.5 }, pressed && { opacity: 0.8 }]}
          >
            <Ionicons name="arrow-forward" size={16} color={TONES.sage.ink} />
          </Pressable>
        </View>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={`Account status filter: ${STATUS_FILTERS.find((item) => item.value === query.status)?.label ?? 'All statuses'}`}
          accessibilityState={{ expanded: statusOpen }}
          onPress={() => setStatusOpen((open) => !open)}
          style={({ pressed }) => [styles.filterButton, query.status ? styles.filterButtonOn : null, pressed && { opacity: 0.85 }]}
        >
          <Ionicons name="options-outline" size={18} color={query.status ? TONES.blush.ink : ui.ink} />
          {query.status ? <View style={styles.filterDot} /> : null}
        </Pressable>
      </View>
      {searchError ? (
        <Text style={styles.searchError} accessibilityLiveRegion="polite">
          {searchError}
        </Text>
      ) : null}

      {statusOpen ? (
        <View style={styles.statusPanel}>
          <Text style={styles.filterLabel}>Account status</Text>
          <Chips label="Account status filter" options={STATUS_FILTERS} selected={query.status} onSelect={(value) => choose('status', value)} tone="blush" />
        </View>
      ) : null}

      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.roleScroll} style={styles.roleStrip}>
        <Chips label="Role filter" options={ROLE_FILTERS} selected={query.role} onSelect={(value) => choose('role', value)} tone="lavender" inline />
      </ScrollView>

      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {forbidden ? <MessageBox kind="warning" title={ADMIN_MESSAGES.forbidden} /> : null}
      {data.loading && !list ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading users" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || ADMIN_MESSAGES.usersFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list ? (
        <View style={styles.resultBar}>
          <Text style={styles.subhead}>{pageLabel(list)}</Text>
          {query.status ? (
            <Text style={styles.activeFilter}>{STATUS_FILTERS.find((item) => item.value === query.status)?.label}</Text>
          ) : null}
        </View>
      ) : null}
      {list && list.items.length === 0 ? (
        <View style={styles.emptyCard}>
          <Ionicons name="search-outline" size={20} color={TONES.lavender.ink} />
          <Text style={styles.empty}>{emptyListMessage(query)}</Text>
        </View>
      ) : null}

      {list?.items.map((user) => (
        <View key={user.userId} style={styles.card}>
          {(() => {
            const roleLook = TONES[ROLE_TONES[user.role] ?? 'white'];
            const statusLook = TONES[STATUS_TONES[statusTone(user.accountStatus)] ?? 'sand'];
            const [email, , registered] = userRows(user);
            return (
              <>
                <View style={[styles.accent, { backgroundColor: roleLook.bg }]} />
                <View style={styles.cardTop}>
                  <View style={[styles.avatar, { backgroundColor: roleLook.bg }]}>
                    <Text style={[styles.avatarText, { color: roleLook.ink }]}>{initialsOf(user.displayName) || '?'}</Text>
                  </View>
                  <View style={{ flex: 1, minWidth: 0, gap: 3 }}>
                    <Text style={styles.name}>{user.displayName}</Text>
                    <View style={styles.roleLine}>
                      <Ionicons name={ROLE_ICONS[user.role] ?? 'person-outline'} size={12} color={roleLook.ink} />
                      <Text style={[styles.roleText, { color: roleLook.ink }]}>{ROLE_LABELS[user.role] || user.role}</Text>
                    </View>
                  </View>
                  <Text style={[styles.tag, { backgroundColor: statusLook.bg, color: statusLook.ink }]}>
                    {STATUS_LABELS[user.accountStatus] || user.accountStatus}
                  </Text>
                </View>
                <View style={styles.meta}>
                  <View style={styles.metaRow} accessible accessibilityLabel={`${email[0]}: ${email[1]}`}>
                    <Ionicons name="mail-outline" size={14} color={ui.muted} style={{ marginTop: 2 }} />
                    <Text style={styles.metaValue}>{email[1]}</Text>
                  </View>
                  <View style={styles.metaRow} accessible accessibilityLabel={`${registered[0]}: ${registered[1]}`}>
                    <Ionicons name="calendar-outline" size={14} color={ui.muted} style={{ marginTop: 2 }} />
                    <Text style={styles.metaMuted}>Joined {registered[1]}</Text>
                  </View>
                </View>
              </>
            );
          })()}
          <View style={styles.actions}>
          <AccountAction
            action={availableAction(user, currentUserId)}
            onPress={(action) => act(action, user)}
            loading={busyId === user.userId}
            disabled={Boolean(busyId) || data.loading}
          />
          {canManageSubscription(user, currentUserId) ? (
            <SmallPill
              title="Subscription"
              iconName="diamond-outline"
              tone="lavender"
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
        </View>
      ))}

      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <SmallPill title="Previous page" iconName="chevron-back" tone="white" onPress={() => goToPage(list.page - 1)} disabled={!list.hasPrevious || data.loading} />
          <Text style={styles.pageNumber}>Page {list.page}</Text>
          <SmallPill title="Next page" iconName="chevron-forward" iconAfter tone="white" onPress={() => goToPage(list.page + 1)} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
    </ScreenShell>
  );
}

const ROLE_TONES = { User: 'sage', Dietitian: 'lavender', ClinicAdmin: 'sand', Admin: 'mist' };
const ROLE_ICONS = { User: 'person-outline', Dietitian: 'medkit-outline', ClinicAdmin: 'business-outline', Admin: 'shield-checkmark-outline' };

function AccountAction({ action, onPress, loading, disabled }) {
  if (action === 'suspend') return <SmallPill title="Suspend" iconName="pause-circle-outline" tone="blush" onPress={() => onPress('suspend')} disabled={disabled} />;
  if (action === 'reactivate') return <SmallPill title="Reactivate" iconName="play-circle-outline" tone="sage" onPress={() => onPress('reactivate')} loading={loading} disabled={disabled} />;
  return null;
}

function SmallPill({ title, iconName, iconAfter = false, tone, onPress, disabled, loading = false }) {
  const look = TONES[tone] ?? TONES.white;
  const off = disabled || loading;
  const icon = iconName ? <Ionicons name={iconName} size={15} color={look.ink} /> : null;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled: off, busy: loading }}
      onPress={onPress}
      disabled={off}
      style={({ pressed }) => [
        styles.smallPill,
        { backgroundColor: look.bg },
        tone === 'white' ? styles.smallPillOutline : null,
        off && { opacity: 0.45 },
        pressed && { opacity: 0.8 },
      ]}
    >
      {loading ? <ActivityIndicator size="small" color={look.ink} /> : iconAfter ? null : icon}
      <Text style={[styles.smallPillText, { color: look.ink }]}>{title}</Text>
      {!loading && iconAfter ? icon : null}
    </Pressable>
  );
}

function Chips({ label, options, selected, onSelect, tone = 'sage', inline = false }) {
  const look = TONES[tone];
  return (
    <View style={[styles.chips, inline ? styles.chipsInline : null]} accessibilityRole="radiogroup" accessibilityLabel={label}>
      {options.map((option) => {
        const on = option.value === selected;
        return (
          <Pressable
            key={option.label}
            accessibilityRole="radio"
            accessibilityState={{ selected: on }}
            onPress={() => onSelect(option.value)}
            style={[styles.chip, on ? { backgroundColor: look.bg, borderColor: look.ink } : null]}
          >
            {on ? <Ionicons name="checkmark" size={13} color={look.ink} /> : null}
            <Text style={[styles.chipText, on ? { color: look.ink, fontFamily: font.semibold } : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 16, borderRadius: 24, backgroundColor: ui.sage, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -40, top: -50, width: 160, height: 160, borderRadius: 80, backgroundColor: 'rgba(255,255,255,0.4)' },
  heroIcon: { width: 46, height: 46, borderRadius: 16, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  heroEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8, color: TONES.sage.ink },
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  heroCount: { alignItems: 'center', minWidth: 64, paddingVertical: 8, paddingHorizontal: 10, borderRadius: 18, backgroundColor: ui.card },
  heroCountValue: { fontFamily: font.bold, fontSize: 22, color: TONES.sage.ink, letterSpacing: -0.5 },
  heroCountLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  searchRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  searchBox: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 8, minHeight: 48, paddingLeft: 14, paddingRight: 6, borderRadius: 16, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.card },
  searchBoxError: { borderColor: TONES.blush.ink },
  searchInput: { flex: 1, fontFamily: font.regular, fontSize: 15, color: ui.ink, paddingVertical: 10 },
  searchGo: { width: 36, height: 36, borderRadius: 12, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sage },
  searchError: { fontFamily: font.medium, fontSize: 12, color: TONES.blush.ink, marginTop: -6 },
  filterButton: { width: 48, height: 48, borderRadius: 16, alignItems: 'center', justifyContent: 'center', borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.card },
  filterButtonOn: { backgroundColor: ui.blush, borderColor: ui.blush },
  filterDot: { position: 'absolute', top: 9, right: 9, width: 8, height: 8, borderRadius: 4, backgroundColor: TONES.blush.ink },
  statusPanel: { gap: 8, padding: 12, borderRadius: 18, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  filterLabel: { fontFamily: font.semibold, fontSize: 11, color: ui.muted, letterSpacing: 0.5, textTransform: 'uppercase' },
  roleStrip: { marginHorizontal: -16, flexGrow: 0 },
  roleScroll: { paddingHorizontal: 16 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  chipsInline: { flexWrap: 'nowrap' },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 13, paddingVertical: 8, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  chipText: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  resultBar: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, paddingHorizontal: 2 },
  subhead: { flex: 1, fontFamily: font.semibold, fontSize: 12, color: ui.muted },
  activeFilter: { fontFamily: font.semibold, fontSize: 11, color: TONES.blush.ink, backgroundColor: ui.blush, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  emptyCard: { alignItems: 'center', gap: 8, paddingVertical: 20, paddingHorizontal: 20, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  card: { gap: 10, paddingVertical: 14, paddingRight: 14, paddingLeft: 18, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, overflow: 'hidden' },
  accent: { position: 'absolute', left: 0, top: 0, bottom: 0, width: 5 },
  cardTop: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  avatar: { width: 46, height: 46, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  avatarText: { fontFamily: font.bold, fontSize: 15 },
  name: { fontFamily: font.bold, fontSize: 15, color: ui.ink, letterSpacing: -0.2 },
  roleLine: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  roleText: { fontFamily: font.semibold, fontSize: 12 },
  tag: { alignSelf: 'flex-start', fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  meta: { gap: 5, paddingVertical: 10, paddingHorizontal: 12, borderRadius: 14, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  metaRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  metaValue: { flex: 1, minWidth: 0, fontFamily: font.medium, fontSize: 13, lineHeight: 18, color: ui.ink },
  metaMuted: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 18, color: ui.muted },
  actions: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  smallPill: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 38, paddingHorizontal: 14, borderRadius: 999 },
  smallPillOutline: { borderWidth: 1, borderColor: ui.line },
  smallPillText: { fontFamily: font.semibold, fontSize: 13 },
  pager: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, marginTop: 4 },
  pageNumber: { fontFamily: font.semibold, fontSize: 13, color: ui.inkSoft },
});
