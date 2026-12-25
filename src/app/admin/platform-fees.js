import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { configurePlatformFee, getAdminPlatformFees, getPlatformFeeSchedule, waivePlatformFee } from '../../api/platformFees';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
import {
  DISPLAY_STATUSES,
  PLATFORM_FEE_MESSAGES,
  WAIVER_REASON_MAX,
  feeAmount,
  feeRows,
  monthChoices,
  nextScheduledPrice,
  validatePriceForm,
  validateWaiverReason,
  waiveConfirmText,
} from '../../lib/platformFeeUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// Display colours for the fee statuses (display only; the statuses come from the server).
const STATUS_LOOKS = { Due: 'mist', Overdue: 'blush', Paid: 'sage', Waived: 'sand' };
const STATUS_ICONS = { Due: 'time-outline', Overdue: 'alert-circle-outline', Paid: 'checkmark-circle-outline', Waived: 'gift-outline' };
const lookFor = (status) => TONES[STATUS_LOOKS[status] ?? 'white'];
const MONTH_NAMES = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const monthLabel = (value) => {
  const match = /^(\d{4})-(\d{2})$/.exec(value || '');
  return match ? `${MONTH_NAMES[Number(match[2]) - 1]} ${match[1]}` : 'Every month';
};

// A compact pastel pill button (sage = primary, white = secondary).
function Pill({ title, iconName, tone = 'white', onPress, disabled = false, loading = false }) {
  const look = TONES[tone] ?? TONES.white;
  const off = disabled || loading;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled: off, busy: loading }}
      onPress={onPress}
      disabled={off}
      style={({ pressed }) => [styles.pill, { backgroundColor: look.bg }, tone === 'white' ? styles.pillOutline : null, off && styles.pillOff, pressed && { opacity: 0.85 }]}
    >
      {loading ? <ActivityIndicator size="small" color={look.ink} /> : iconName ? <Ionicons name={iconName} size={14} color={look.ink} /> : null}
      <Text style={[styles.pillText, { color: look.ink }]}>{title}</Text>
    </Pressable>
  );
}

// A calendar-style month picker: a year switcher and a 3 x 4 grid of months. Picks one "YYYY-MM" (or none).
function MonthPicker({ value, onPick }) {
  const initial = /^(\d{4})-/.exec(value || '');
  const [year, setYear] = useState(initial ? Number(initial[1]) : new Date().getFullYear());
  return (
    <View style={styles.monthPicker}>
      <View style={styles.yearRow}>
        <Pressable accessibilityRole="button" accessibilityLabel="Previous year" onPress={() => setYear(year - 1)} hitSlop={8} style={styles.yearButton}>
          <Ionicons name="chevron-back" size={16} color={TONES.sage.ink} />
        </Pressable>
        <Text style={styles.yearText}>{year}</Text>
        <Pressable accessibilityRole="button" accessibilityLabel="Next year" onPress={() => setYear(year + 1)} hitSlop={8} style={styles.yearButton}>
          <Ionicons name="chevron-forward" size={16} color={TONES.sage.ink} />
        </Pressable>
      </View>
      <View style={styles.monthGrid} accessibilityRole="radiogroup" accessibilityLabel={`Months of ${year}`}>
        {MONTH_NAMES.map((name, index) => {
          const key = `${year}-${String(index + 1).padStart(2, '0')}`;
          const on = key === value;
          return (
            <Pressable
              key={key}
              accessibilityRole="radio"
              accessibilityLabel={`${name} ${year}`}
              accessibilityState={{ selected: on }}
              onPress={() => onPick(key)}
              style={[styles.monthCell, on ? styles.monthCellOn : null]}
            >
              <Text style={[styles.monthText, on ? styles.monthTextOn : null]}>{name}</Text>
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}

/** Asks before a change; resolves true only when confirmed. */
function confirmAction(title, body, action) {
  if (Platform.OS === 'web') {
    return Promise.resolve(typeof window !== 'undefined' && window.confirm(body));
  }
  return new Promise((resolve) => {
    Alert.alert(title, body, [
      { text: 'Go back', style: 'cancel', onPress: () => resolve(false) },
      { text: action, style: 'destructive', onPress: () => resolve(true) },
    ], { cancelable: true, onDismiss: () => resolve(false) });
  });
}

function Chips({ options, value, onChange, label }) {
  return (
    <View style={styles.chips} accessibilityRole="radiogroup" accessibilityLabel={label}>
      {options.map((option) => {
        const on = option.value === value;
        return (
          <Pressable
            key={option.value ?? 'all'}
            accessibilityRole="radio"
            accessibilityState={{ selected: on }}
            onPress={() => onChange(option.value)}
            style={[styles.chip, on ? styles.chipSelected : null]}
          >
            {on ? <Ionicons name="checkmark" size={12} color={TONES.sage.ink} /> : null}
            <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

// FR-075 minimal System Administrator platform fee screen (not the full FR-077): fees across clinics with filters and
// waivers, and the monthly price with its history. The server accepts only the stored Admin role and re-checks every
// rule; this screen never changes an existing fee amount.
export default function AdminPlatformFeesScreen() {
  const [tab, setTab] = useState('fees');
  const [filters, setFilters] = useState({ clinicId: null, period: null, status: null });
  const [periodText, setPeriodText] = useState('');
  const [periodError, setPeriodError] = useState(null);
  const [monthOpen, setMonthOpen] = useState(false);
  const [fees, setFees] = useState({ loading: true, value: null, error: null });
  const [schedule, setSchedule] = useState({ loading: true, value: null, error: null });
  const [message, setMessage] = useState(null);
  const [waiving, setWaiving] = useState({ feeId: null, reason: '', error: null, busy: false });
  const [price, setPrice] = useState({ amount: '', month: null, errors: {}, busy: false });
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const token = useCallback(async () => {
    const session = await loadSession();
    if (!session) await expired();
    return session?.accessToken ?? null;
  }, [expired]);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setFees((current) => ({ ...current, loading: true, error: null }));
    setSchedule((current) => ({ ...current, loading: true, error: null }));
    const access = await token();
    if (!access) return;
    const [feeResult, scheduleResult] = await Promise.all([getAdminPlatformFees(access, filters), getPlatformFeeSchedule(access)]);
    if (run !== generation.current) return;
    if (feeResult.unauthorized || scheduleResult.unauthorized) {
      await expired();
      return;
    }
    setFees({ loading: false, value: feeResult.ok ? feeResult.value : null, error: feeResult.ok ? null : feeResult });
    setSchedule({ loading: false, value: scheduleResult.ok ? scheduleResult.value : null, error: scheduleResult.ok ? null : scheduleResult });
  }, [filters, token, expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));

  const applyPeriod = () => {
    const value = periodText.trim();
    if (value && !/^\d{4}-(0[1-9]|1[0-2])$/.test(value)) {
      setPeriodError('Enter a month as YYYY-MM, for example 2026-12, or leave it empty for every month.');
      return;
    }
    setPeriodError(null);
    setFilters((current) => ({ ...current, period: value || null }));
  };

  const waive = async (item) => {
    const checked = validateWaiverReason(waiving.reason);
    if (!checked.ok) {
      setWaiving((current) => ({ ...current, error: checked.error }));
      return;
    }
    if (!(await confirmAction('Waive fee?', waiveConfirmText(item), 'Waive fee'))) return;
    setWaiving((current) => ({ ...current, busy: true, error: null }));
    const access = await token();
    if (!access) return;
    const result = await waivePlatformFee(access, item.feeId, checked.reason);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setWaiving((current) => ({ ...current, busy: false, error: result.fieldErrors?.reason || result.title }));
      if (result.conflict) await load();
      return;
    }
    setWaiving({ feeId: null, reason: '', error: null, busy: false });
    setMessage({ kind: 'success', title: `The ${result.value.periodLabel} fee for ${result.value.clinicName || 'the clinic'} was waived.` });
    await load();
  };

  const savePrice = async () => {
    const checked = validatePriceForm(price, schedule.value);
    if (!checked.ok) {
      setPrice((current) => ({ ...current, errors: checked.errors }));
      return;
    }
    if (!(await confirmAction('Set platform fee?', checked.confirm, 'Set price'))) return;
    setPrice((current) => ({ ...current, busy: true, errors: {} }));
    const access = await token();
    if (!access) return;
    const result = await configurePlatformFee(access, checked.payload);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setPrice((current) => ({ ...current, busy: false, errors: { ...(result.fieldErrors || {}), general: result.title } }));
      return;
    }
    setPrice({ amount: '', month: null, errors: {}, busy: false });
    setSchedule({ loading: false, value: result.value, error: null });
    setMessage({ kind: 'success', title: 'The new price was saved. Fees already recorded keep their amount.' });
  };

  const overview = fees.value;
  const plan = schedule.value;
  const months = plan ? monthChoices(plan.earliestEffectiveMonth, plan.latestEffectiveMonth, 12) : [];
  const forbidden = fees.error?.forbidden || schedule.error?.forbidden;

  return (
    <ScreenShell title="Platform fees" onBack={back}>
      <View style={styles.hero}>
        <View style={styles.heroShape} />
        <View style={styles.heroIcon}>
          <Ionicons name="receipt" size={22} color={TONES.sand.ink} />
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <Text style={styles.heroEyebrow}>PLATFORM FEES</Text>
          <Text style={styles.lead}>Monthly SmartNutrition platform fees for every clinic, in USD.</Text>
        </View>
      </View>
      <View style={styles.tabs} accessibilityRole="radiogroup" accessibilityLabel="Section">
        {[{ value: 'fees', label: 'Clinic fees', iconName: 'business-outline' }, { value: 'price', label: 'Monthly price', iconName: 'pricetag-outline' }].map((option) => {
          const on = tab === option.value;
          return (
            <Pressable
              key={option.value}
              accessibilityRole="radio"
              accessibilityState={{ selected: on }}
              onPress={() => { setTab(option.value); setMessage(null); }}
              style={[styles.tab, on ? styles.tabOn : null]}
            >
              <Ionicons name={option.iconName} size={15} color={on ? TONES.sage.ink : ui.muted} />
              <Text style={[styles.tabText, on ? styles.tabTextOn : null]}>{option.label}</Text>
            </Pressable>
          );
        })}
      </View>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {forbidden ? <MessageBox kind="warning" title={PLATFORM_FEE_MESSAGES.forbiddenAdmin} /> : null}

      {tab === 'fees' && !forbidden ? (
        <>
          {overview ? (
            <View style={styles.counts} accessibilityLabel="Fee counts">
              {DISPLAY_STATUSES.map((status) => {
                const look = lookFor(status);
                return (
                  <View key={status} style={[styles.count, { backgroundColor: look.bg }]} accessible accessibilityLabel={`${status}: ${overview.counts[status]}`}>
                    <Ionicons name={STATUS_ICONS[status] ?? 'ellipse-outline'} size={14} color={look.ink} />
                    <Text style={[styles.countValue, { color: look.ink }]}>{overview.counts[status]}</Text>
                    <Text style={[styles.countLabel, { color: look.ink }]}>{status}</Text>
                  </View>
                );
              })}
            </View>
          ) : null}
          <View style={styles.filters}>
            <Text style={styles.filterLabel}>Status</Text>
            <Chips
              label="Status filter"
              value={filters.status}
              onChange={(status) => setFilters((current) => ({ ...current, status }))}
              options={[{ value: null, label: 'All' }, ...DISPLAY_STATUSES.map((status) => ({ value: status, label: status }))]}
            />
            {overview?.clinics.length ? (
              <>
                <Text style={styles.filterLabel}>Clinic</Text>
                <Chips
                  label="Clinic filter"
                  value={filters.clinicId}
                  onChange={(clinicId) => setFilters((current) => ({ ...current, clinicId }))}
                  options={[{ value: null, label: 'All clinics' }, ...overview.clinics.map((clinic) => ({ value: clinic.clinicId, label: clinic.clinicName }))]}
                />
              </>
            ) : null}
            <Text style={styles.filterLabel}>Billing month (optional)</Text>
            <View style={styles.monthRow}>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`Billing month: ${monthLabel(periodText)}`}
                accessibilityState={{ expanded: monthOpen }}
                onPress={() => setMonthOpen(!monthOpen)}
                style={({ pressed }) => [styles.monthField, monthOpen ? styles.monthFieldOpen : null, periodError ? styles.monthFieldError : null, pressed && { opacity: 0.85 }]}
              >
                <Ionicons name="calendar-outline" size={16} color={periodText ? TONES.sage.ink : ui.muted} />
                <Text style={[styles.monthValue, periodText ? null : styles.monthPlaceholder]}>{monthLabel(periodText)}</Text>
                <Ionicons name={monthOpen ? 'chevron-up' : 'chevron-down'} size={15} color={ui.muted} />
              </Pressable>
              {periodText ? (
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel="Clear billing month"
                  onPress={() => { setPeriodText(''); setPeriodError(null); }}
                  hitSlop={6}
                  style={styles.monthClear}
                >
                  <Ionicons name="close" size={14} color={ui.muted} />
                </Pressable>
              ) : null}
              <Pill title="Apply month" iconName="checkmark" tone="sage" onPress={() => { setMonthOpen(false); applyPeriod(); }} />
            </View>
            {monthOpen ? (
              <MonthPicker
                value={periodText}
                onPick={(value) => { setPeriodText(value); setPeriodError(null); setMonthOpen(false); }}
              />
            ) : null}
            {periodError ? <Text style={styles.error}>{periodError}</Text> : null}
          </View>

          {fees.loading && !overview ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading platform fees" /> : null}
          {fees.error && !fees.error.forbidden ? (
            <>
              <MessageBox kind={fees.error.kind || 'danger'} title={fees.error.title || PLATFORM_FEE_MESSAGES.loadFailed} />
              <GhostButton title="Try again" onPress={load} />
            </>
          ) : null}
          {overview && overview.fees.length === 0 ? (
            <View style={styles.emptyCard}>
              <Ionicons name="receipt-outline" size={20} color={TONES.sand.ink} />
              <Text style={styles.empty}>No fees match these filters.</Text>
            </View>
          ) : null}
          {overview?.fees.map((item) => {
            const look = lookFor(item.displayStatus);
            const overdue = item.displayStatus === 'Overdue';
            const amount = feeRows(item, { admin: true }).find(([label]) => label === 'Amount')?.[1];
            return (
              <View key={item.feeId} style={[styles.card, overdue ? styles.cardOverdue : null]}>
                <View style={[styles.accent, { backgroundColor: look.bg }]} />
                <View style={styles.nameRow}>
                  <View style={{ flex: 1, minWidth: 0, gap: 2 }}>
                    <Text style={styles.name}>{item.clinicName || 'Clinic'}</Text>
                    <View style={styles.periodRow}>
                      <Ionicons name="calendar-outline" size={12} color={ui.muted} />
                      <Text style={styles.period}>{item.periodLabel}</Text>
                    </View>
                  </View>
                  <View style={{ alignItems: 'flex-end', gap: 4 }}>
                    <Text style={[styles.tag, { backgroundColor: look.bg, color: look.ink }]}>{item.displayStatus}</Text>
                    {amount ? (
                      <Text style={[styles.cardAmount, overdue ? { color: TONES.blush.ink } : null]} accessibilityLabel={`Amount: ${amount}`}>
                        {amount}
                      </Text>
                    ) : null}
                  </View>
                </View>
                {feeRows(item, { admin: true }).filter(([label]) => !['Clinic', 'Billing period', 'Status', 'Amount'].includes(label)).length ? (
                  <View style={styles.meta}>
                    {feeRows(item, { admin: true }).filter(([label]) => !['Clinic', 'Billing period', 'Status', 'Amount'].includes(label)).map(([label, value], index) => (
                      <View key={label} style={[styles.line, index > 0 ? styles.lineDivider : null]} accessible accessibilityLabel={`${label}: ${value}`}>
                        <Text style={styles.lineLabel}>{label}</Text>
                        <Text style={styles.lineValue}>{value}</Text>
                      </View>
                    ))}
                  </View>
                ) : null}
                {item.status === 'Due' && item.paymentInProgress ? (
                  <Text style={styles.detail}>{PLATFORM_FEE_MESSAGES.waiveBlocked}</Text>
                ) : null}
                {item.canWaive && waiving.feeId !== item.feeId ? (
                  <View style={styles.actionRow}>
                    <Pill title="Waive this fee" iconName="gift-outline" tone="sand" onPress={() => setWaiving({ feeId: item.feeId, reason: '', error: null, busy: false })} />
                  </View>
                ) : null}
                {item.canWaive && waiving.feeId === item.feeId ? (
                  <View style={styles.waivePanel}>
                    <Field
                      label="Reason for the waiver"
                      value={waiving.reason}
                      onChangeText={(reason) => setWaiving((current) => ({ ...current, reason, error: null }))}
                      maxLength={WAIVER_REASON_MAX}
                      error={waiving.error}
                      hint="Kept with the fee record. Seen by System Administrators only."
                    />
                    <View style={styles.actionRow}>
                      <Pill title="Keep the fee due" onPress={() => setWaiving({ feeId: null, reason: '', error: null, busy: false })} />
                      <Pill title="Waive fee" iconName="checkmark" tone="sage" onPress={() => waive(item)} loading={waiving.busy} disabled={waiving.busy} />
                    </View>
                  </View>
                ) : null}
              </View>
            );
          })}
        </>
      ) : null}

      {tab === 'price' && !forbidden ? (
        <>
          <Text style={styles.detail}>{PLATFORM_FEE_MESSAGES.scheduleIntro}</Text>
          {schedule.loading && !plan ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading the price" /> : null}
          {schedule.error && !schedule.error.forbidden ? (
            <>
              <MessageBox kind={schedule.error.kind || 'danger'} title={schedule.error.title || PLATFORM_FEE_MESSAGES.loadFailed} />
              <GhostButton title="Try again" onPress={load} />
            </>
          ) : null}
          {plan ? (
            <>
              <View style={styles.currentCard}>
                <View style={styles.currentShape} />
                <Text style={styles.currentEyebrow}>IN EFFECT THIS MONTH</Text>
                <Text style={styles.amount}>{plan.current ? feeAmount(plan.current.amount, plan.current.currency) : 'None yet'}</Text>
                {plan.current ? <Text style={styles.detail}>Since {plan.current.effectiveMonthLabel}</Text> : null}
                {!plan.current && nextScheduledPrice(plan) ? (
                  <Text style={styles.detail}>
                    {feeAmount(nextScheduledPrice(plan).amount, nextScheduledPrice(plan).currency)} starts in {nextScheduledPrice(plan).effectiveMonthLabel}
                  </Text>
                ) : null}
              </View>

              <Text style={styles.section}>Set a new price</Text>
              <View style={styles.panel}>
                <Field
                  label="Monthly amount (USD)"
                  value={price.amount}
                  onChangeText={(amount) => setPrice((current) => ({ ...current, amount, errors: {} }))}
                  keyboardType="decimal-pad"
                  placeholder="25.00"
                  error={price.errors.amount}
                />
                <Text style={styles.filterLabel}>Starts in</Text>
                <Chips
                  label="Effective month"
                  value={price.month}
                  onChange={(month) => setPrice((current) => ({ ...current, month, errors: {} }))}
                  options={months}
                />
                {price.errors.effectiveMonth ? <Text style={styles.error}>{price.errors.effectiveMonth}</Text> : null}
                {price.errors.general ? <MessageBox kind="warning" title={price.errors.general} /> : null}
                <View style={styles.actionRow}>
                  <Pill title="Save price" iconName="checkmark" tone="sage" onPress={savePrice} loading={price.busy} disabled={price.busy} />
                </View>
              </View>

              <Text style={styles.section}>Price history</Text>
              {plan.history.length === 0 ? <Text style={styles.empty}>No price has been set yet.</Text> : null}
              {plan.history.map((item) => (
                <View key={item.scheduleId} style={styles.historyCard} accessible>
                  <View style={styles.nameRow}>
                    <Ionicons name="pricetag-outline" size={15} color={TONES.lavender.ink} />
                    <Text style={styles.name}>{feeAmount(item.amount, item.currency)} from {item.effectiveMonthLabel}</Text>
                    <Text style={[styles.tag, { backgroundColor: ui.lavender, color: TONES.lavender.ink }]}>{item.state}</Text>
                  </View>
                  <Text style={styles.detail}>
                    Set by {item.createdByName || 'a former administrator'}
                    {item.createdAt ? ` on ${new Date(item.createdAt).toLocaleDateString()}` : ''}
                  </Text>
                </View>
              ))}
            </>
          ) : null}
        </>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 16, borderRadius: 24, backgroundColor: ui.sand, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -40, top: -50, width: 160, height: 160, borderRadius: 80, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroIcon: { width: 44, height: 44, borderRadius: 15, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  heroEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8, color: TONES.sand.ink },
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  tabs: { flexDirection: 'row', gap: 4, padding: 4, borderRadius: 999, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  tab: { flex: 1, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 38, borderRadius: 999 },
  tabOn: { backgroundColor: ui.sage },
  tabText: { fontFamily: font.medium, fontSize: 13, color: ui.muted },
  tabTextOn: { fontFamily: font.semibold, color: TONES.sage.ink },
  section: { fontFamily: font.bold, fontSize: 15, color: ui.ink, marginTop: 6 },
  subhead: { fontFamily: font.semibold, fontSize: 12, color: ui.muted },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  emptyCard: { alignItems: 'center', gap: 8, padding: 20, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  error: { fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: TONES.blush.ink },
  counts: { flexDirection: 'row', gap: 6 },
  count: { flex: 1, alignItems: 'center', gap: 1, paddingVertical: 10, paddingHorizontal: 4, borderRadius: 16 },
  countValue: { fontFamily: font.bold, fontSize: 20, letterSpacing: -0.4 },
  countLabel: { fontFamily: font.semibold, fontSize: 10 },
  filters: { gap: 6, paddingVertical: 10, paddingHorizontal: 12, borderRadius: 18, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  filterLabel: { fontFamily: font.semibold, fontSize: 10, color: ui.muted, letterSpacing: 0.5, textTransform: 'uppercase', marginTop: 2 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 5 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 3, paddingHorizontal: 10, paddingVertical: 5, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  chipSelected: { borderColor: TONES.sage.ink, backgroundColor: ui.sage },
  chipText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  chipTextSelected: { fontFamily: font.semibold, color: TONES.sage.ink },
  monthRow: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  monthField: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 6, minHeight: 38, paddingHorizontal: 10, borderRadius: 12, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.card },
  monthFieldOpen: { borderColor: TONES.sage.ink, backgroundColor: '#F6FAF3' },
  monthFieldError: { borderColor: TONES.blush.ink },
  monthValue: { flex: 1, fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  monthPlaceholder: { fontFamily: font.regular, color: ui.muted },
  monthClear: { width: 26, height: 26, borderRadius: 13, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.page },
  monthPicker: { gap: 8, padding: 10, borderRadius: 14, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.page },
  yearRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  yearButton: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
  yearText: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  monthGrid: { flexDirection: 'row', flexWrap: 'wrap', rowGap: 6, justifyContent: 'space-between' },
  monthCell: { width: '23.5%', alignItems: 'center', paddingVertical: 8, borderRadius: 10, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  monthCellOn: { backgroundColor: ui.sage, borderColor: TONES.sage.ink },
  monthText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  monthTextOn: { fontFamily: font.bold, color: TONES.sage.ink },
  card: { gap: 10, paddingVertical: 14, paddingRight: 14, paddingLeft: 18, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, overflow: 'hidden' },
  cardOverdue: { borderColor: ui.blush, backgroundColor: '#FFFAFA' },
  accent: { position: 'absolute', left: 0, top: 0, bottom: 0, width: 5 },
  nameRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  name: { flex: 1, fontFamily: font.bold, fontSize: 15, color: ui.ink, letterSpacing: -0.2 },
  periodRow: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  period: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  cardAmount: { fontFamily: font.bold, fontSize: 17, color: ui.ink, letterSpacing: -0.3 },
  tag: { fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  meta: { paddingHorizontal: 12, borderRadius: 14, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12, paddingVertical: 7 },
  lineDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  lineLabel: { flexShrink: 1, fontFamily: font.regular, fontSize: 12, color: ui.muted },
  lineValue: { flexShrink: 1, fontFamily: font.semibold, fontSize: 13, color: ui.ink, textAlign: 'right' },
  detail: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  actionRow: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 8 },
  waivePanel: { gap: 8, padding: 12, borderRadius: 16, backgroundColor: '#FFFBF0', borderWidth: 1, borderColor: ui.sand },
  pill: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 5, minHeight: 38, paddingHorizontal: 13, borderRadius: 999 },
  pillOutline: { borderWidth: 1, borderColor: ui.lineStrong },
  pillOff: { opacity: 0.4 },
  pillText: { fontFamily: font.semibold, fontSize: 13 },
  currentCard: { gap: 4, padding: 16, borderRadius: 22, backgroundColor: ui.sage, overflow: 'hidden' },
  currentShape: { position: 'absolute', right: -40, top: -50, width: 150, height: 150, borderRadius: 75, backgroundColor: 'rgba(255,255,255,0.4)' },
  currentEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8, color: TONES.sage.ink },
  amount: { fontFamily: font.bold, fontSize: 28, color: ui.ink, letterSpacing: -0.6 },
  panel: { gap: 8, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  historyCard: { gap: 4, paddingVertical: 12, paddingHorizontal: 14, borderRadius: 18, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
});
