import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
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
import { colors, font, radius, ui } from '../theme';
import { TONES } from './modern';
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
// `modern` ({ iconName, tone, eyebrow }) and `renderBody(item)` are opt-in (Foods); without them the classic layout
// below is unchanged (Meals and recipes).
export function AdminCatalogScreen({ kindKey, title, lead, rows, formValues, notes, Form, modern = null, renderBody = null }) {
  const kind = KINDS[kindKey];
  const [draft, setDraft] = useState('');
  const [query, setQuery] = useState({ search: '', status: null, page: 1 });
  const [searchError, setSearchError] = useState(null);
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [options, setOptions] = useState({ loading: true, value: null, error: null });
  const [form, setForm] = useState(CLOSED_FORM);
  const [message, setMessage] = useState(null);
  const [busy, setBusy] = useState(false);
  // Opt-in two-step creation (modern.steps); editing keeps the single form.
  const [step, setStep] = useState(1);
  const wizard = Boolean(modern?.steps) && form.mode === ACTIONS.create;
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
    setStep(1);
    setForm({ mode: ACTIONS.create, item: null, values: formValues(null), errors: {} });
  };
  // When Done reports a problem, show the first step holding an invalid field (the entered values are kept).
  useEffect(() => {
    if (!wizard) return;
    const bad = Object.keys(form.errors || {}).filter((key) => form.errors[key]);
    const at = modern.steps.fields.findIndex((keys) => keys.some((key) => bad.includes(key)));
    if (at >= 0) setStep(at + 1);
  }, [form.errors, wizard, modern]);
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

  if (modern) {
    const hero = TONES[modern.tone] ?? TONES.sage;
    const modernForm = form.mode ? (
      <View style={[m.formPanel, form.mode === ACTIONS.create ? null : m.formInline]}>
        <View style={m.panelHead}>
          <View style={m.panelIcon}>
            <Ionicons name={form.mode === ACTIONS.create ? 'add' : 'create-outline'} size={18} color={TONES.sage.ink} />
          </View>
          <Text style={m.panelTitle}>{form.mode === ACTIONS.create ? `New ${kind.noun}` : `Edit ${form.item?.name || kind.noun}`}</Text>
        </View>
        {wizard ? <WizardSteps step={step} titles={modern.steps.titles} /> : null}
        <Form form={form} busy={busy} options={options} onChange={set} onRetryOptions={loadOptions} onExpired={expired} step={wizard ? step : null} />
        {wizard && step < modern.steps.titles.length ? (
          <View style={m.actionRow}>
            {step > 1 ? <Pill title="Back" iconName="arrow-back" onPress={() => setStep(step - 1)} disabled={busy} /> : null}
            <Pill title="Cancel" onPress={() => setForm(CLOSED_FORM)} disabled={busy} />
            <Pill title="Next" iconName="arrow-forward" iconAfter tone="sage" onPress={() => setStep(step + 1)} disabled={busy} />
          </View>
        ) : (
          <View style={m.actionRow}>
            {wizard ? <Pill title="Back" iconName="arrow-back" onPress={() => setStep(step - 1)} disabled={busy} /> : null}
            <Pill title="Cancel" onPress={() => setForm(CLOSED_FORM)} disabled={busy} />
            <Pill
              title={form.mode === ACTIONS.create ? `${wizard ? 'Done — ' : ''}Create ${kind.noun}` : 'Save changes'}
              iconName="checkmark"
              tone="sage"
              onPress={() => perform(form.mode, form.item, form.values)}
              loading={busy}
              disabled={busy || !canChange}
            />
          </View>
        )}
      </View>
    ) : null;
    return (
      <ScreenShell title={title} onBack={back}>
        <View style={[m.hero, { backgroundColor: hero.bg }]}>
          <View style={m.heroShape} />
          <View style={m.heroIcon}>
            <Ionicons name={modern.iconName} size={22} color={hero.ink} />
          </View>
          <View style={{ flex: 1, gap: 2 }}>
            <Text style={[m.heroEyebrow, { color: hero.ink }]}>{modern.eyebrow}</Text>
            <Text style={m.lead}>{lead}</Text>
          </View>
          {list ? (
            <View style={m.heroCount} accessible accessibilityLabel={`${list.totalCount} ${kind.plural}`}>
              <Text style={[m.heroCountValue, { color: hero.ink }]}>{Number(list.totalCount ?? 0).toLocaleString()}</Text>
              <Text style={m.heroCountLabel}>{query.search || query.status ? 'matching' : 'total'}</Text>
            </View>
          ) : null}
        </View>
        {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
        {options.error && !forbidden ? (
          <>
            <MessageBox kind="warning" title={options.error} />
            <GhostButton title="Load the lists again" onPress={loadOptions} />
          </>
        ) : null}

        {form.mode === ACTIONS.create ? modernForm : !forbidden && !form.mode && canChange ? (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={`Create ${kind.noun}`}
            onPress={openCreate}
            style={({ pressed }) => [m.createTile, pressed && { opacity: 0.85 }]}
          >
            <View style={m.panelIcon}>
              <Ionicons name="add" size={18} color={TONES.sage.ink} />
            </View>
            <View style={{ flex: 1 }}>
              <Text style={m.panelTitle}>{`Create ${kind.noun}`}</Text>
              <Text style={m.note}>{`Add a ${kind.noun} to the catalog.`}</Text>
            </View>
            <Ionicons name="chevron-forward" size={18} color={TONES.sage.ink} />
          </Pressable>
        ) : null}

        <View style={m.toolbar}>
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
          <View style={m.toolbarRow}>
            <ModernChips label="Catalog status filter" options={STATUS_FILTERS} selected={query.status} onSelect={(status) => setQuery((current) => ({ ...current, status, page: 1 }))} />
            <Pill title="Search" iconName="search-outline" tone="mist" onPress={search} disabled={data.loading} />
          </View>
        </View>

        {forbidden ? <MessageBox kind="warning" title={kind.messages.forbidden} /> : null}
        {data.loading && !list ? <ActivityIndicator color={ui.sageInk} accessibilityLabel={`Loading ${kind.plural}`} /> : null}
        {data.error && !forbidden ? (
          <>
            <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || kind.messages.listFailed} />
            <GhostButton title="Try again" onPress={load} />
          </>
        ) : null}
        {list ? <Text style={m.subhead}>{catalogPageLabel(kind, list)}</Text> : null}
        {list && list.items.length === 0 ? (
          <View style={m.emptyCard}>
            <Ionicons name={modern.iconName} size={20} color={hero.ink} />
            <Text style={m.empty}>{emptyCatalogMessage(kind, query)}</Text>
          </View>
        ) : null}

        {list?.items.map((item) => {
          const retired = catalogTone(item) === 'failed';
          const look = retired ? TONES.blush : TONES.sage;
          return (
            <View key={item[kind.idField]} style={m.card}>
              <View style={m.nameRow}>
                <View style={[m.cardIcon, { backgroundColor: retired ? ui.page : hero.bg }]}>
                  <Ionicons name={`${modern.iconName}-outline`} size={18} color={retired ? ui.muted : hero.ink} />
                </View>
                <Text style={[m.name, retired ? m.nameRetired : null]}>{item.name}</Text>
                <Text style={[m.tag, { backgroundColor: look.bg, color: look.ink }]} accessibilityLabel={`Status: ${item.catalogStatus}`}>
                  {item.catalogStatus}
                </Text>
              </View>
              {renderBody
                ? renderBody(item, rows(item))
                : rows(item).map(([label, value]) => (
                    <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
                      <Text style={styles.lineLabel}>{label}</Text>
                      <Text style={styles.lineValue}>{value}</Text>
                    </View>
                  ))}
              {notes ? notes(item).map((note) => <Text key={note} style={m.note}>{note}</Text>) : null}
              {form.mode === ACTIONS.update && form.item?.[kind.idField] === item[kind.idField] ? modernForm : (
                <View style={m.actions}>
                  {catalogActions(kind, item).map((action) => (
                    <Pill
                      key={action}
                      title={ACTION_LABELS[action]}
                      iconName={ACTION_LOOKS[action]?.iconName}
                      tone={ACTION_LOOKS[action]?.tone}
                      onPress={() => onAction(action, item)}
                      disabled={busy || data.loading || Boolean(form.mode) || (action === ACTIONS.update && !canChange)}
                    />
                  ))}
                </View>
              )}
            </View>
          );
        })}

        {list && (list.hasPrevious || list.hasNext) ? (
          <View style={m.pager}>
            <Pill title="Previous page" iconName="chevron-back" onPress={() => setQuery((current) => ({ ...current, page: list.page - 1 }))} disabled={!list.hasPrevious || data.loading} />
            <Text style={m.pageNumber}>Page {list.page}</Text>
            <Pill title="Next page" iconName="chevron-forward" iconAfter onPress={() => setQuery((current) => ({ ...current, page: list.page + 1 }))} disabled={!list.hasNext || data.loading} />
          </View>
        ) : null}
        <View style={{ height: 24 }} />
      </ScreenShell>
    );
  }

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

const ACTION_LOOKS = {
  update: { tone: 'white', iconName: 'create-outline' },
  retire: { tone: 'blush', iconName: 'archive-outline' },
  reactivate: { tone: 'sage', iconName: 'refresh-outline' },
};

// Modern layout only: a compact pastel pill button (sage = primary, white = secondary).
function Pill({ title, iconName, tone = 'white', onPress, disabled = false, loading = false, iconAfter = false }) {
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
      style={({ pressed }) => [m.pill, { backgroundColor: look.bg }, tone === 'white' ? m.pillOutline : null, off && m.pillOff, pressed && { opacity: 0.85 }]}
    >
      {loading ? <ActivityIndicator size="small" color={look.ink} /> : iconAfter ? null : icon}
      <Text style={[m.pillText, { color: look.ink }]}>{title}</Text>
      {!loading && iconAfter ? icon : null}
    </Pressable>
  );
}

// Wizard progress: "Step n of N" with the step title and one bar segment per step. Also used by the Dishes form.
export function WizardSteps({ step, titles }) {
  return (
    <View style={m.steps} accessible accessibilityLabel={`Step ${step} of ${titles.length}: ${titles[step - 1]}`}>
      <View style={m.stepsHead}>
        <Text style={m.stepsCount}>
          Step {step} of {titles.length}
        </Text>
        <Text style={m.stepsTitle}>{titles[step - 1]}</Text>
      </View>
      <View style={m.stepsBar}>
        {titles.map((title, index) => (
          <View key={title} style={[m.stepsSegment, index < step ? m.stepsSegmentOn : null]} />
        ))}
      </View>
    </View>
  );
}

// Modern layout only: the status filter as pastel chips.
function ModernChips({ label, options, selected, onSelect }) {
  return (
    <View style={m.chips} accessibilityRole="radiogroup" accessibilityLabel={label}>
      {options.map((option) => {
        const on = option.value === selected;
        return (
          <Pressable
            key={option.label}
            accessibilityRole="radio"
            accessibilityState={{ selected: on }}
            onPress={() => onSelect(option.value)}
            style={[m.chip, on ? m.chipSelected : null]}
          >
            {on ? <Ionicons name="checkmark" size={13} color={TONES.lavender.ink} /> : null}
            <Text style={[m.chipText, on ? m.chipTextSelected : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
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

// Styles for the opt-in modern layout (catalogStyles above is unchanged).
const m = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 16, borderRadius: 24, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -40, top: -50, width: 160, height: 160, borderRadius: 80, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroIcon: { width: 44, height: 44, borderRadius: 15, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  heroEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8 },
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  heroCount: { alignItems: 'center', minWidth: 60, paddingVertical: 8, paddingHorizontal: 10, borderRadius: 18, backgroundColor: ui.card },
  heroCountValue: { fontFamily: font.bold, fontSize: 22, letterSpacing: -0.5 },
  heroCountLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  createTile: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.sage, backgroundColor: '#F6FAF3' },
  formPanel: { gap: 10, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.sage, backgroundColor: '#F6FAF3' },
  formInline: { padding: 12, borderRadius: 16 },
  panelHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  panelIcon: { width: 34, height: 34, borderRadius: 12, backgroundColor: ui.sage, alignItems: 'center', justifyContent: 'center' },
  panelTitle: { flex: 1, fontFamily: font.bold, fontSize: 15, color: ui.ink },
  actionRow: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 8 },
  pill: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 38, paddingHorizontal: 14, borderRadius: 999 },
  pillOutline: { borderWidth: 1, borderColor: ui.lineStrong },
  pillOff: { opacity: 0.4 },
  pillText: { fontFamily: font.semibold, fontSize: 13 },
  toolbar: { gap: 8, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  toolbarRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 },
  note: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  subhead: { fontFamily: font.semibold, fontSize: 12, color: ui.muted, paddingHorizontal: 2 },
  emptyCard: { alignItems: 'center', gap: 8, padding: 20, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  card: { gap: 10, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  nameRow: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  cardIcon: { width: 38, height: 38, borderRadius: 13, alignItems: 'center', justifyContent: 'center' },
  name: { flex: 1, fontFamily: font.bold, fontSize: 15, color: ui.ink, letterSpacing: -0.2 },
  nameRetired: { color: ui.inkSoft },
  tag: { fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  actions: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, paddingTop: 10, borderTopWidth: 1, borderTopColor: ui.line },
  pager: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, marginTop: 4 },
  pageNumber: { fontFamily: font.semibold, fontSize: 13, color: ui.inkSoft },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, flexShrink: 1 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 12, paddingVertical: 7, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.page },
  chipSelected: { borderColor: TONES.lavender.ink, backgroundColor: ui.lavender },
  chipText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  chipTextSelected: { fontFamily: font.semibold, color: TONES.lavender.ink },
  steps: { gap: 8, paddingVertical: 10, paddingHorizontal: 12, borderRadius: 14, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  stepsHead: { flexDirection: 'row', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 },
  stepsCount: { fontFamily: font.bold, fontSize: 11, color: TONES.sage.ink, letterSpacing: 0.4, textTransform: 'uppercase' },
  stepsTitle: { flexShrink: 1, fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  stepsBar: { flexDirection: 'row', gap: 6 },
  stepsSegment: { flex: 1, height: 5, borderRadius: 3, backgroundColor: ui.line },
  stepsSegmentOn: { backgroundColor: TONES.sage.ink },
});
