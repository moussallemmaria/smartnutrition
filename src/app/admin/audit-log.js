import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import DateTimePicker from '@react-native-community/datetimepicker';
import { ActivityIndicator, Platform, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { listAdminAuditLog } from '../../api/adminAuditLog';
import { TONES } from '../../components/modern';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import {
  AUDIT_LIMITS,
  AUDIT_MESSAGES,
  TYPE_FILTERS,
  auditPageLabel,
  entryRows,
  hasFilters,
  validateAuditFilters,
} from '../../lib/adminAuditLogUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// The From / To filters hold a "YYYY-MM-DD" day, exactly as typed before; the picker only fills it in. The chosen
// calendar day is sent unchanged and the server treats it as a UTC day (To inclusive), as before.
const pad = (n) => String(n).padStart(2, '0');
const dayString = (date) => `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
function dayDate(value) {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value || '');
  return match ? new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3])) : null;
}
const dayLabel = (value) => {
  const date = dayDate(value);
  return date ? date.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }) : 'Any day';
};
const ROW_ICONS = { When: 'time-outline', Administrator: 'person-outline', Item: 'cube-outline', 'Fields recorded': 'list-outline' };

// A compact pastel pill button (sage = primary, white = secondary).
function Pill({ title, iconName, tone = 'white', onPress, disabled = false, iconAfter = false }) {
  const look = TONES[tone] ?? TONES.white;
  const icon = iconName ? <Ionicons name={iconName} size={14} color={look.ink} /> : null;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled }}
      onPress={onPress}
      disabled={disabled}
      style={({ pressed }) => [styles.pill, { backgroundColor: look.bg }, tone === 'white' ? styles.pillOutline : null, disabled && styles.pillOff, pressed && { opacity: 0.85 }]}
    >
      {iconAfter ? null : icon}
      <Text style={[styles.pillText, { color: look.ink }]}>{title}</Text>
      {iconAfter ? icon : null}
    </Pressable>
  );
}

function Chips({ label, options, selected, onSelect, disabled }) {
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
            style={[styles.chip, on ? styles.chipOn : null]}
          >
            {on ? <Ionicons name="checkmark" size={13} color={TONES.sage.ink} /> : null}
            <Text style={[styles.chipText, on ? styles.chipTextOn : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

// A compact labelled text input (label, input, optional hint or error) for the Action and Item id filters.
function CompactField({ label, hint, value, onChangeText, maxLength, error }) {
  return (
    <View style={{ gap: 3 }}>
      <Text style={styles.fieldLabel}>{label}</Text>
      <TextInput
        accessibilityLabel={label}
        style={[styles.input, error ? styles.inputError : null]}
        value={value}
        onChangeText={onChangeText}
        autoCapitalize="none"
        autoCorrect={false}
        maxLength={maxLength}
        placeholder={hint}
        placeholderTextColor={ui.muted}
      />
      {error ? <Text style={styles.error}>{error}</Text> : null}
    </View>
  );
}

// A one-line summary of the applied filters, shown while the Filters card is collapsed.
function filterSummary(filters) {
  const parts = [];
  if (filters.resourceType) parts.push(TYPE_FILTERS.find((option) => option.value === filters.resourceType)?.label ?? filters.resourceType);
  if (filters.action) parts.push(filters.action);
  if (filters.resourceId) parts.push(`Item ${filters.resourceId}`);
  if (filters.actor) parts.push(filters.actor.name || 'One administrator');
  if (filters.from || filters.to) parts.push(`${filters.from ? dayLabel(filters.from) : 'Any day'} – ${filters.to ? dayLabel(filters.to) : 'Any day'}`);
  return parts;
}

// A calendar date picker for one optional UTC day ("YYYY-MM-DD"), with a clear button.
function DayPicker({ label, value, onChange, open, onToggle, error, minimumDate, maximumDate, disabled }) {
  return (
    <View style={{ flex: 1, minWidth: 0, gap: 3 }}>
      <Text style={styles.fieldLabel} numberOfLines={2}>
        {label}
      </Text>
      <View style={styles.dateRow}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={`${label}: ${value ? dayLabel(value) : 'any day'}`}
          accessibilityState={{ expanded: open, disabled }}
          onPress={onToggle}
          disabled={disabled}
          style={({ pressed }) => [styles.dateField, open ? styles.dateFieldOpen : null, error ? styles.dateFieldError : null, pressed && { opacity: 0.85 }]}
        >
          <Ionicons name="calendar-outline" size={16} color={value ? TONES.sage.ink : ui.muted} />
          <Text style={[styles.dateValue, value ? null : styles.datePlaceholder]} numberOfLines={1}>
            {dayLabel(value)}
          </Text>
        </Pressable>
        {value ? (
          <Pressable accessibilityRole="button" accessibilityLabel={`Clear ${label}`} onPress={() => onChange('')} disabled={disabled} hitSlop={6} style={styles.dateClear}>
            <Ionicons name="close" size={14} color={ui.muted} />
          </Pressable>
        ) : null}
      </View>
      {error ? <Text style={styles.error}>{error}</Text> : null}
    </View>
  );
}

const EMPTY_FORM = { action: '', resourceType: null, resourceId: '', actor: null, from: '', to: '' };
const EMPTY_FILTERS = { action: null, resourceType: null, resourceId: null, actor: null, from: null, to: null };

// FR-077 Part 13: read-only System Administrator audit log. Newest first, paged; filters for action, item type,
// item id, administrator and a UTC date range. No entry can be edited or deleted, and recorded values are not shown.
export default function AdminAuditLogScreen() {
  const [form, setForm] = useState(EMPTY_FORM);
  const [errors, setErrors] = useState({});
  const [query, setQuery] = useState({ filters: EMPTY_FILTERS, page: 1 });
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [dayPicker, setDayPicker] = useState(null);
  // The Filters card starts collapsed so the entries are reached quickly; values are kept while it is closed.
  const [filtersOpen, setFiltersOpen] = useState(false);
  const generation = useRef(0);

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
    const result = await listAdminAuditLog(session.accessToken, query.filters, query.page);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (result.errors) {
      setErrors(result.errors);
      setFiltersOpen(true);
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const apply = (next) => {
    const checked = validateAuditFilters(next);
    if (!checked.ok) {
      setErrors(checked.errors);
      setFiltersOpen(true);
      return;
    }
    setErrors({});
    setQuery({ filters: checked.filters, page: 1 });
  };
  const set = (key) => (value) => {
    setForm((current) => ({ ...current, [key]: value }));
    setErrors((current) => ({ ...current, [key]: undefined }));
  };
  const narrow = (change) => {
    const next = { ...form, ...change };
    setForm(next);
    apply(next);
  };
  const clear = () => {
    setForm(EMPTY_FORM);
    setErrors({});
    setQuery({ filters: EMPTY_FILTERS, page: 1 });
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const list = data.value;
  const forbidden = data.error?.forbidden;
  const filtered = hasFilters(query.filters);

  return (
    <ScreenShell title="Audit log" onBack={back}>
      <View style={styles.hero}>
        <View style={styles.heroShape} />
        <View style={styles.heroIcon}>
          <Ionicons name="shield-checkmark" size={22} color={TONES.mist.ink} />
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <Text style={styles.heroEyebrow}>AUDIT LOG</Text>
          <Text style={styles.lead}>Every administrative change, newest first. {AUDIT_MESSAGES.readOnly}</Text>
        </View>
        {list ? (
          <View style={styles.heroCount} accessible accessibilityLabel={`${list.totalCount} entries`}>
            <Text style={styles.heroCountValue}>{Number(list.totalCount ?? 0).toLocaleString()}</Text>
            <Text style={styles.heroCountLabel}>{filtered ? 'matching' : 'entries'}</Text>
          </View>
        ) : null}
      </View>
      {forbidden ? <MessageBox kind="warning" title={AUDIT_MESSAGES.forbidden} /> : (
        <View style={styles.panel}>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={filtersOpen ? 'Hide filters' : 'Show filters'}
            accessibilityState={{ expanded: filtersOpen }}
            onPress={() => {
              setFiltersOpen((open) => !open);
              setDayPicker(null);
            }}
            hitSlop={6}
            style={styles.panelHead}
          >
            <Ionicons name="funnel-outline" size={15} color={TONES.sage.ink} />
            <Text style={styles.panelTitle}>Filters</Text>
            {filtered ? <Text style={styles.activeCount}>{filterSummary(query.filters).length} active</Text> : null}
            <Ionicons name={filtersOpen ? 'chevron-up' : 'chevron-down'} size={17} color={ui.muted} style={{ marginLeft: 'auto' }} />
          </Pressable>
          {!filtersOpen ? (
            filtered ? (
              <View style={styles.summary}>
                {filterSummary(query.filters).map((part) => (
                  <Text key={part} style={styles.summaryChip} numberOfLines={1}>
                    {part}
                  </Text>
                ))}
              </View>
            ) : (
              <Text style={styles.summaryNone}>No filters. Showing every entry.</Text>
            )
          ) : null}
          {filtersOpen ? (
          <>
          <Chips label="Item type filter" options={TYPE_FILTERS} selected={form.resourceType} onSelect={(resourceType) => narrow({ resourceType })} disabled={data.loading} />
          <CompactField label="Action (exact, optional)" hint="For example catalog.food.retire" value={form.action} onChangeText={set('action')} maxLength={AUDIT_LIMITS.actionMax} error={errors.action} />
          <CompactField label="Item id (exact, optional)" value={form.resourceId} onChangeText={set('resourceId')} maxLength={AUDIT_LIMITS.resourceIdMax} error={errors.resourceId} />
          <View style={styles.dates}>
            <DayPicker
              label="From (UTC, optional)"
              value={form.from}
              onChange={set('from')}
              open={dayPicker === 'from'}
              onToggle={() => setDayPicker(dayPicker === 'from' ? null : 'from')}
              error={errors.from}
              disabled={data.loading}
            />
            <DayPicker
              label="To (UTC, inclusive, optional)"
              value={form.to}
              onChange={set('to')}
              open={dayPicker === 'to'}
              onToggle={() => setDayPicker(dayPicker === 'to' ? null : 'to')}
              error={errors.to}
              disabled={data.loading}
            />
          </View>
          {dayPicker ? (
            <View style={Platform.OS === 'ios' ? styles.pickerBox : null}>
              <DateTimePicker
                value={dayDate(form[dayPicker]) ?? dayDate(dayPicker === 'to' ? form.from : form.to) ?? new Date()}
                mode="date"
                display={Platform.OS === 'ios' ? 'inline' : 'default'}
                themeVariant="light"
                accentColor={TONES.sage.ink}
                minimumDate={dayPicker === 'to' ? dayDate(form.from) ?? undefined : undefined}
                maximumDate={dayPicker === 'from' ? dayDate(form.to) ?? undefined : undefined}
                onChange={(event, date) => {
                  const key = dayPicker;
                  if (Platform.OS !== 'ios') setDayPicker(null);
                  if (event?.type === 'dismissed' || !date) return;
                  set(key)(dayString(date));
                }}
              />
              {Platform.OS === 'ios' ? (
                <Pressable accessibilityRole="button" onPress={() => setDayPicker(null)} style={styles.pickerDone}>
                  <Text style={styles.pickerDoneText}>Done</Text>
                </Pressable>
              ) : null}
            </View>
          ) : null}
          {form.actor ? (
            <View style={styles.actorRow} accessible accessibilityLabel={`Administrator: ${form.actor.name}`}>
              <Ionicons name="person-outline" size={14} color={TONES.lavender.ink} />
              <Text style={styles.actorLabel}>Administrator</Text>
              <Text style={styles.actorValue}>{form.actor.name}</Text>
            </View>
          ) : null}
          {errors.actor || errors.page ? <Text style={styles.warning}>{errors.actor || errors.page}</Text> : null}
          <View style={styles.actionRow}>
            {form.actor ? <Pill title="Any administrator" onPress={() => narrow({ actor: null })} disabled={data.loading} /> : null}
            {filtered ? <Pill title="Clear filters" iconName="close" onPress={clear} disabled={data.loading} /> : null}
            <Pill title="Apply filters" iconName="checkmark" tone="sage" onPress={() => apply(form)} disabled={data.loading} />
          </View>
          </>
          ) : null}
        </View>
      )}

      {data.loading && !list ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading the audit log" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || AUDIT_MESSAGES.listFailed} />
          {data.error.invalid ? null : <GhostButton title="Try again" onPress={load} />}
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{auditPageLabel(list)}</Text> : null}
      {list && list.items.length === 0 ? (
        <View style={styles.emptyCard}>
          <Ionicons name="document-text-outline" size={20} color={TONES.mist.ink} />
          <Text style={styles.empty}>{filtered ? AUDIT_MESSAGES.noMatches : AUDIT_MESSAGES.empty}</Text>
        </View>
      ) : null}

      {list?.items.map((entry) => {
        const rows = entryRows(entry);
        const value = (label) => rows.find(([key]) => key === label)?.[1];
        return (
          <View key={entry.auditEntryId} style={styles.card}>
            <View style={styles.cardHead}>
              <View style={styles.cardIcon}>
                <Ionicons name="git-commit-outline" size={17} color={TONES.mist.ink} />
              </View>
              <View style={{ flex: 1, minWidth: 0, gap: 2 }}>
                <Text style={styles.action}>{entry.action}</Text>
                <View style={styles.whenRow} accessible accessibilityLabel={`When: ${value('When')}`}>
                  <Ionicons name={ROW_ICONS.When} size={12} color={ui.muted} />
                  <Text style={styles.when}>{value('When')}</Text>
                </View>
              </View>
            </View>
            <View style={styles.meta}>
              {rows
                .filter(([label]) => label !== 'When')
                .map(([label, rowValue], index) => (
                  <View key={label} style={[styles.line, index > 0 ? styles.lineDivider : null]} accessible accessibilityLabel={`${label}: ${rowValue}`}>
                    <Ionicons name={ROW_ICONS[label] ?? 'information-circle-outline'} size={14} color={ui.muted} style={{ marginTop: 1 }} />
                    <Text style={styles.lineLabel}>{label}</Text>
                    <Text style={styles.lineValue}>{rowValue}</Text>
                  </View>
                ))}
            </View>
            <View style={styles.actions}>
              <Pill title="Same action" iconName="flash-outline" tone="lavender" onPress={() => narrow({ action: entry.action })} disabled={data.loading} />
              <Pill title="This administrator" iconName="person-outline" tone="mist" onPress={() => narrow({ actor: { userId: entry.actorUserId, name: entry.actorName } })} disabled={data.loading} />
              {entry.resourceId ? (
                <Pill title="This item's history" iconName="time-outline" tone="sand" onPress={() => narrow({ resourceType: entry.resourceType, resourceId: entry.resourceId })} disabled={data.loading} />
              ) : null}
            </View>
          </View>
        );
      })}

      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <Pill title="Previous page" iconName="chevron-back" onPress={() => setQuery((current) => ({ ...current, page: list.page - 1 }))} disabled={!list.hasPrevious || data.loading} />
          <Text style={styles.pageNumber}>Page {list.page}</Text>
          <Pill title="Next page" iconName="chevron-forward" iconAfter onPress={() => setQuery((current) => ({ ...current, page: list.page + 1 }))} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
      <View style={{ height: 24 }} />
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 16, borderRadius: 24, backgroundColor: ui.mist, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -40, top: -50, width: 160, height: 160, borderRadius: 80, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroIcon: { width: 44, height: 44, borderRadius: 15, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  heroEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8, color: TONES.mist.ink },
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  heroCount: { alignItems: 'center', minWidth: 60, paddingVertical: 8, paddingHorizontal: 10, borderRadius: 18, backgroundColor: ui.card },
  heroCountValue: { fontFamily: font.bold, fontSize: 22, color: TONES.mist.ink, letterSpacing: -0.5 },
  heroCountLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  panel: { gap: 8, paddingVertical: 10, paddingHorizontal: 12, borderRadius: 18, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  panelHead: { flexDirection: 'row', alignItems: 'center', gap: 6, minHeight: 28 },
  panelTitle: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 5 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 3, paddingHorizontal: 10, paddingVertical: 5, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  chipOn: { backgroundColor: ui.sage, borderColor: TONES.sage.ink },
  chipText: { fontFamily: font.medium, fontSize: 11, color: ui.inkSoft },
  chipTextOn: { fontFamily: font.semibold, color: TONES.sage.ink },
  input: { minHeight: 38, paddingHorizontal: 10, paddingVertical: 6, borderRadius: 12, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.card, fontFamily: font.regular, fontSize: 13, color: ui.ink },
  inputError: { borderColor: TONES.blush.ink },
  activeCount: { fontFamily: font.semibold, fontSize: 10, color: TONES.sage.ink, backgroundColor: ui.sage, borderRadius: 999, paddingHorizontal: 7, paddingVertical: 2, overflow: 'hidden' },
  summary: { flexDirection: 'row', flexWrap: 'wrap', gap: 5 },
  summaryChip: { maxWidth: '100%', fontFamily: font.medium, fontSize: 11, color: TONES.sage.ink, backgroundColor: '#F6FAF3', borderWidth: 1, borderColor: ui.sage, borderRadius: 999, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  summaryNone: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  dates: { flexDirection: 'row', gap: 8 },
  fieldLabel: { fontFamily: font.semibold, fontSize: 11, lineHeight: 14, color: ui.inkSoft },
  dateRow: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  dateField: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 6, minHeight: 38, paddingHorizontal: 10, borderRadius: 12, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.card },
  dateFieldOpen: { borderColor: TONES.sage.ink, backgroundColor: '#F6FAF3' },
  dateFieldError: { borderColor: TONES.blush.ink },
  dateValue: { flex: 1, fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  datePlaceholder: { fontFamily: font.regular, color: ui.muted },
  dateClear: { width: 24, height: 24, borderRadius: 12, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.page },
  pickerBox: { padding: 6, borderRadius: 16, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  pickerDone: { alignSelf: 'flex-end', paddingVertical: 8, paddingHorizontal: 16, borderRadius: 999, backgroundColor: ui.sage, margin: 4 },
  pickerDoneText: { fontFamily: font.semibold, fontSize: 13, color: TONES.sage.ink },
  actorRow: { flexDirection: 'row', alignItems: 'center', gap: 6, paddingVertical: 7, paddingHorizontal: 10, borderRadius: 12, backgroundColor: ui.lavender },
  actorLabel: { fontFamily: font.regular, fontSize: 12, color: TONES.lavender.ink },
  actorValue: { flex: 1, fontFamily: font.semibold, fontSize: 13, color: TONES.lavender.ink, textAlign: 'right' },
  warning: { fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: TONES.sand.ink },
  error: { fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: TONES.blush.ink },
  actionRow: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 6 },
  pill: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 5, minHeight: 36, paddingHorizontal: 13, borderRadius: 999 },
  pillOutline: { borderWidth: 1, borderColor: ui.lineStrong },
  pillOff: { opacity: 0.4 },
  pillText: { fontFamily: font.semibold, fontSize: 12 },
  subhead: { fontFamily: font.semibold, fontSize: 12, color: ui.muted, paddingHorizontal: 2 },
  emptyCard: { alignItems: 'center', gap: 8, padding: 20, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  card: { gap: 10, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  cardIcon: { width: 36, height: 36, borderRadius: 12, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.mist },
  action: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  whenRow: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  when: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  meta: { paddingHorizontal: 12, borderRadius: 14, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  line: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, paddingVertical: 8 },
  lineDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  lineLabel: { width: 96, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  lineValue: { flex: 1, minWidth: 0, fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: ui.ink },
  actions: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  pager: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, marginTop: 4 },
  pageNumber: { fontFamily: font.semibold, fontSize: 13, color: ui.inkSoft },
});
