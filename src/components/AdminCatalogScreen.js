import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { changeAdminCatalog, listAdminCatalog } from '../api/adminCatalog';
import { getProfileOptions } from '../api/profile';
import {
  ACTIONS,
  ACTION_LABELS,
  COMMON,
  KINDS,
  STATUS_FILTERS,
  catalogActions,
  catalogPageLabel,
  catalogTone,
  createCatalogRunner,
  emptyCatalogMessage,
  optionChoices,
} from '../lib/adminCatalogUi';
import { LIMITS, validateSearch } from '../lib/adminUi';
import { clearSession, loadSession } from '../session';
import { colors, radius } from '../theme';
import { ScreenShell } from './ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from './ui';

/** Asks before retiring or reactivating; resolves true only when confirmed (as on the Dishes screen). */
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

const CLOSED_FORM = { mode: null, item: null, values: null, errors: {} };

// FR-077 Part 10: shared System Administrator catalog directory for foods and meals (search by name, Active/Retired
// filter, paged), Create, Edit an active item, Retire / Reactivate after a confirmation. Same flow as the Part 9E Dishes
// screen. The server accepts only the stored Admin role and audits every change. Form: the kind's form component.
export function AdminCatalogScreen({ kindKey, title, lead, rows, formValues, notes, Form }) {
  const kind = KINDS[kindKey];
  const [draft, setDraft] = useState('');
  const [query, setQuery] = useState({ search: '', status: null, page: 1 });
  const [searchError, setSearchError] = useState(null);
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [options, setOptions] = useState({ loading: true, value: null, error: null });
  const [form, setForm] = useState(CLOSED_FORM);
  const [message, setMessage] = useState(null);
  const [busy, setBusy] = useState(false);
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
    const result = await listAdminCatalog(session.accessToken, kindKey, { ...query, pageSize: LIMITS.pageSize });
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, kindKey, expired]);

  const loadOptions = useCallback(async () => {
    setOptions({ loading: true, value: null, error: null });
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await getProfileOptions(session.accessToken);
    if (result.unauthorized || result.status === 401) {
      await expired();
      return;
    }
    setOptions(result.ok
      ? {
        loading: false,
        error: null,
        value: {
          allergens: optionChoices(result.options, 'allergens'),
          dietaryPreferences: optionChoices(result.options, 'dietaryPreferences'),
          cuisines: optionChoices(result.options, 'cuisines'),
        },
      }
      : { loading: false, value: null, error: COMMON.optionsFailed });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );
  useEffect(() => {
    loadRef.current = load;
  }, [load]);
  useEffect(() => {
    loadOptions();
  }, [loadOptions]);

  const runner = useRef(null);
  if (!runner.current) {
    runner.current = createCatalogRunner(kind, {
      confirm: confirmAction,
      submit: async (action, item, body) => {
        const session = await loadSession();
        if (!session) return { status: 401, body: null, networkError: null };
        return changeAdminCatalog(session.accessToken, kindKey, action, item?.[kind.idField], body);
      },
      refresh: () => loadRef.current?.(),
      onBusyChange: setBusy,
    });
  }

  const perform = async (action, item, values) => {
    setMessage(null);
    const result = await runner.current.run(action, item, values);
    if (result.status === 'invalid') {
      setForm((current) => ({ ...current, errors: result.errors || {} }));
      return;
    }
    if (result.status !== 'done') return;
    const { outcome } = result;
    if (outcome.unauthorized) {
      await expired();
      return;
    }
    setMessage({ kind: outcome.kind, title: outcome.title });
    if (outcome.ok || outcome.notFound || outcome.conflict) setForm(CLOSED_FORM);
    else if (outcome.errors) setForm((current) => ({ ...current, errors: outcome.errors }));
  };

  const openCreate = () => {
    setMessage(null);
    setForm({ mode: ACTIONS.create, item: null, values: formValues(null), errors: {} });
  };
  const openEdit = (item) => {
    setMessage(null);
    setForm({ mode: ACTIONS.update, item, values: formValues(item), errors: {} });
  };
  const onAction = (action, item) => (action === ACTIONS.update ? openEdit(item) : perform(action, item));

  const search = () => {
    const checked = validateSearch(draft);
    if (!checked.ok) {
      setSearchError(checked.error);
      return;
    }
    setSearchError(null);
    setQuery((current) => ({ ...current, search: checked.value, page: 1 }));
  };

  const set = (key) => (value) => setForm((current) => ({ ...current, values: { ...current.values, [key]: value }, errors: { ...current.errors, [key]: undefined } }));
  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const list = data.value;
  const forbidden = data.error?.forbidden;
  const canChange = Boolean(options.value);

  const formCard = form.mode ? (
    <View style={styles.card}>
      <Text style={styles.name}>{form.mode === ACTIONS.create ? `New ${kind.noun}` : `Edit ${form.item?.name || kind.noun}`}</Text>
      <Form form={form} busy={busy} options={options} onChange={set} onRetryOptions={loadOptions} onExpired={expired} />
      <PrimaryButton
        title={form.mode === ACTIONS.create ? `Create ${kind.noun}` : 'Save changes'}
        onPress={() => perform(form.mode, form.item, form.values)}
        loading={busy}
        disabled={busy || !canChange}
        showArrow={false}
      />
      <GhostButton title="Cancel" onPress={() => setForm(CLOSED_FORM)} disabled={busy} />
    </View>
  ) : null;

  return (
    <ScreenShell title={title} onBack={back}>
      <Text style={styles.lead}>{lead}</Text>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {options.error && !forbidden ? (
        <>
          <MessageBox kind="warning" title={options.error} />
          <GhostButton title="Load the lists again" onPress={loadOptions} />
        </>
      ) : null}

      {form.mode === ACTIONS.create ? formCard : !forbidden && !form.mode && canChange ? <GhostButton title={`Create ${kind.noun}`} onPress={openCreate} /> : null}

      <Field
        label={`Search by ${kind.noun} name`}
        value={draft}
        onChangeText={(value) => { setDraft(value); setSearchError(null); }}
        onSubmitEditing={search}
        returnKeyType="search"
        autoCorrect={false}
        maxLength={LIMITS.searchMax}
        error={searchError}
      />
      <GhostButton title="Search" onPress={search} disabled={data.loading} />
      <Chips label="Catalog status filter" options={STATUS_FILTERS} selected={query.status} onSelect={(status) => setQuery((current) => ({ ...current, status, page: 1 }))} />

      {forbidden ? <MessageBox kind="warning" title={kind.messages.forbidden} /> : null}
      {data.loading && !list ? <ActivityIndicator color={colors.text} accessibilityLabel={`Loading ${kind.plural}`} /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || kind.messages.listFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{catalogPageLabel(kind, list)}</Text> : null}
      {list && list.items.length === 0 ? <Text style={styles.empty}>{emptyCatalogMessage(kind, query)}</Text> : null}

      {list?.items.map((item) => (
        <View key={item[kind.idField]} style={styles.card}>
          <View style={styles.nameRow}>
            <Text style={styles.name}>{item.name}</Text>
            <Text style={[styles.tag, styles[`tag_${catalogTone(item)}`]]}>{item.catalogStatus}</Text>
          </View>
          {rows(item).map(([label, value]) => (
            <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
              <Text style={styles.lineLabel}>{label}</Text>
              <Text style={styles.lineValue}>{value}</Text>
            </View>
          ))}
          {notes ? notes(item).map((note) => <Text key={note} style={styles.note}>{note}</Text>) : null}
          {form.mode === ACTIONS.update && form.item?.[kind.idField] === item[kind.idField] ? formCard : (
            <View style={styles.actions}>
              {catalogActions(kind, item).map((action) => (
                <GhostButton
                  key={action}
                  title={ACTION_LABELS[action]}
                  onPress={() => onAction(action, item)}
                  disabled={busy || data.loading || Boolean(form.mode) || (action === ACTIONS.update && !canChange)}
                />
              ))}
            </View>
          )}
        </View>
      ))}

      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <GhostButton title="Previous page" onPress={() => setQuery((current) => ({ ...current, page: list.page - 1 }))} disabled={!list.hasPrevious || data.loading} />
          <GhostButton title="Next page" onPress={() => setQuery((current) => ({ ...current, page: list.page + 1 }))} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
    </ScreenShell>
  );
}

export function Chips({ label, options, selected, onSelect, disabled }) {
  return (
    <View style={styles.chips} accessibilityRole="radiogroup" accessibilityLabel={label}>
      {options.map((option) => {
        const on = option.value === selected;
        return (
          <Pressable
            key={option.label}
            accessibilityRole="radio"
            accessibilityState={{ selected: on, disabled }}
            onPress={() => onSelect(option.value)}
            disabled={disabled}
            style={[styles.chip, on ? styles.chipSelected : null]}
          >
            <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

export const catalogStyles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  note: { fontSize: 13, lineHeight: 18, color: colors.muted },
  warning: { fontSize: 13, lineHeight: 18, color: colors.warning },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  nameRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' },
  name: { flexShrink: 1, fontSize: 15, fontWeight: '700', color: colors.text },
  tag: { fontSize: 12, fontWeight: '700', color: colors.text, borderRadius: radius.pill, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  tag_success: { backgroundColor: colors.green },
  tag_failed: { backgroundColor: colors.yellow, color: colors.warning },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 0, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  actions: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  pager: { flexDirection: 'row', justifyContent: 'space-between', gap: 8, marginTop: 8 },
  picker: { borderTopWidth: 1, borderTopColor: colors.border, paddingTop: 8, gap: 6, marginTop: 4 },
  choice: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 10, backgroundColor: colors.white },
  choiceName: { fontSize: 14, fontWeight: '700', color: colors.text },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 6 },
  chip: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.card, paddingHorizontal: 12, paddingVertical: 8, backgroundColor: colors.white },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
});
const styles = catalogStyles;
