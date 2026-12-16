import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { configurePlatformFee, getAdminPlatformFees, getPlatformFeeSchedule, waivePlatformFee } from '../../api/platformFees';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  DISPLAY_STATUSES,
  PLATFORM_FEE_MESSAGES,
  WAIVER_REASON_MAX,
  feeAmount,
  feeRows,
  monthChoices,
  nextScheduledPrice,
  statusTone,
  validatePriceForm,
  validateWaiverReason,
  waiveConfirmText,
} from '../../lib/platformFeeUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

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
      <Text style={styles.lead}>Monthly SmartNutrition platform fees for every clinic, in USD.</Text>
      <Chips
        label="Section"
        value={tab}
        onChange={(value) => { setTab(value); setMessage(null); }}
        options={[{ value: 'fees', label: 'Clinic fees' }, { value: 'price', label: 'Monthly price' }]}
      />
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {forbidden ? <MessageBox kind="warning" title={PLATFORM_FEE_MESSAGES.forbiddenAdmin} /> : null}

      {tab === 'fees' && !forbidden ? (
        <>
          {overview ? (
            <View style={styles.counts} accessibilityLabel="Fee counts">
              {DISPLAY_STATUSES.map((status) => (
                <View key={status} style={styles.count} accessible accessibilityLabel={`${status}: ${overview.counts[status]}`}>
                  <Text style={styles.countValue}>{overview.counts[status]}</Text>
                  <Text style={styles.detail}>{status}</Text>
                </View>
              ))}
            </View>
          ) : null}
          <Text style={styles.subhead}>Status</Text>
          <Chips
            label="Status filter"
            value={filters.status}
            onChange={(status) => setFilters((current) => ({ ...current, status }))}
            options={[{ value: null, label: 'All' }, ...DISPLAY_STATUSES.map((status) => ({ value: status, label: status }))]}
          />
          {overview?.clinics.length ? (
            <>
              <Text style={styles.subhead}>Clinic</Text>
              <Chips
                label="Clinic filter"
                value={filters.clinicId}
                onChange={(clinicId) => setFilters((current) => ({ ...current, clinicId }))}
                options={[{ value: null, label: 'All clinics' }, ...overview.clinics.map((clinic) => ({ value: clinic.clinicId, label: clinic.clinicName }))]}
              />
            </>
          ) : null}
          <Field
            label="Billing month (YYYY-MM, optional)"
            value={periodText}
            onChangeText={(value) => { setPeriodText(value); setPeriodError(null); }}
            autoCapitalize="none"
            autoCorrect={false}
            keyboardType="numbers-and-punctuation"
            placeholder="2026-12"
            error={periodError}
          />
          <GhostButton title="Apply month" onPress={applyPeriod} />

          {fees.loading && !overview ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading platform fees" /> : null}
          {fees.error && !fees.error.forbidden ? (
            <>
              <MessageBox kind={fees.error.kind || 'danger'} title={fees.error.title || PLATFORM_FEE_MESSAGES.loadFailed} />
              <GhostButton title="Try again" onPress={load} />
            </>
          ) : null}
          {overview && overview.fees.length === 0 ? <Text style={styles.empty}>No fees match these filters.</Text> : null}
          {overview?.fees.map((item) => (
            <View key={item.feeId} style={styles.card}>
              <View style={styles.nameRow}>
                <Text style={styles.name}>{item.clinicName || 'Clinic'} · {item.periodLabel}</Text>
                <Text style={[styles.tag, styles[`tag_${statusTone(item)}`]]}>{item.displayStatus}</Text>
              </View>
              {feeRows(item, { admin: true }).filter(([label]) => !['Clinic', 'Billing period', 'Status'].includes(label)).map(([label, value]) => (
                <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
                  <Text style={styles.lineLabel}>{label}</Text>
                  <Text style={styles.lineValue}>{value}</Text>
                </View>
              ))}
              {item.status === 'Due' && item.paymentInProgress ? (
                <Text style={styles.detail}>{PLATFORM_FEE_MESSAGES.waiveBlocked}</Text>
              ) : null}
              {item.canWaive && waiving.feeId !== item.feeId ? (
                <GhostButton title="Waive this fee" onPress={() => setWaiving({ feeId: item.feeId, reason: '', error: null, busy: false })} />
              ) : null}
              {item.canWaive && waiving.feeId === item.feeId ? (
                <>
                  <Field
                    label="Reason for the waiver"
                    value={waiving.reason}
                    onChangeText={(reason) => setWaiving((current) => ({ ...current, reason, error: null }))}
                    maxLength={WAIVER_REASON_MAX}
                    error={waiving.error}
                    hint="Kept with the fee record. Seen by System Administrators only."
                  />
                  <PrimaryButton title="Waive fee" onPress={() => waive(item)} loading={waiving.busy} disabled={waiving.busy} />
                  <GhostButton title="Keep the fee due" onPress={() => setWaiving({ feeId: null, reason: '', error: null, busy: false })} />
                </>
              ) : null}
            </View>
          ))}
        </>
      ) : null}

      {tab === 'price' && !forbidden ? (
        <>
          <Text style={styles.detail}>{PLATFORM_FEE_MESSAGES.scheduleIntro}</Text>
          {schedule.loading && !plan ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading the price" /> : null}
          {schedule.error && !schedule.error.forbidden ? (
            <>
              <MessageBox kind={schedule.error.kind || 'danger'} title={schedule.error.title || PLATFORM_FEE_MESSAGES.loadFailed} />
              <GhostButton title="Try again" onPress={load} />
            </>
          ) : null}
          {plan ? (
            <>
              <View style={[styles.card, styles.cardHighlighted]}>
                <Text style={styles.subhead}>In effect this month</Text>
                <Text style={styles.amount}>{plan.current ? feeAmount(plan.current.amount, plan.current.currency) : 'None yet'}</Text>
                {plan.current ? <Text style={styles.detail}>Since {plan.current.effectiveMonthLabel}</Text> : null}
                {!plan.current && nextScheduledPrice(plan) ? (
                  <Text style={styles.detail}>
                    {feeAmount(nextScheduledPrice(plan).amount, nextScheduledPrice(plan).currency)} starts in {nextScheduledPrice(plan).effectiveMonthLabel}
                  </Text>
                ) : null}
              </View>

              <Text style={styles.section}>Set a new price</Text>
              <View style={styles.card}>
                <Field
                  label="Monthly amount (USD)"
                  value={price.amount}
                  onChangeText={(amount) => setPrice((current) => ({ ...current, amount, errors: {} }))}
                  keyboardType="decimal-pad"
                  placeholder="25.00"
                  error={price.errors.amount}
                />
                <Text style={styles.subhead}>Starts in</Text>
                <Chips
                  label="Effective month"
                  value={price.month}
                  onChange={(month) => setPrice((current) => ({ ...current, month, errors: {} }))}
                  options={months}
                />
                {price.errors.effectiveMonth ? <Text style={styles.error}>{price.errors.effectiveMonth}</Text> : null}
                {price.errors.general ? <MessageBox kind="warning" title={price.errors.general} /> : null}
                <PrimaryButton title="Save price" onPress={savePrice} loading={price.busy} disabled={price.busy} />
              </View>

              <Text style={styles.section}>Price history</Text>
              {plan.history.length === 0 ? <Text style={styles.empty}>No price has been set yet.</Text> : null}
              {plan.history.map((item) => (
                <View key={item.scheduleId} style={styles.card} accessible>
                  <View style={styles.nameRow}>
                    <Text style={styles.name}>{feeAmount(item.amount, item.currency)} from {item.effectiveMonthLabel}</Text>
                    <Text style={[styles.tag, styles.tag_neutral]}>{item.state}</Text>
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
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  section: { fontSize: 16, fontWeight: '700', color: colors.text, marginTop: 16, marginBottom: 8 },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  error: { fontSize: 13, color: colors.warning },
  counts: { flexDirection: 'row', gap: 8, marginVertical: 8 },
  count: { flex: 1, borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 8, backgroundColor: colors.white, alignItems: 'center' },
  countValue: { fontSize: 20, fontWeight: '700', color: colors.text },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  cardHighlighted: { borderColor: colors.focus },
  nameRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' },
  name: { flexShrink: 1, fontSize: 15, fontWeight: '700', color: colors.text },
  amount: { fontSize: 24, fontWeight: '700', color: colors.text },
  tag: { fontSize: 12, fontWeight: '700', color: colors.text, borderRadius: radius.pill, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  tag_pending: { backgroundColor: colors.blue },
  tag_failed: { backgroundColor: colors.yellow, color: colors.warning },
  tag_success: { backgroundColor: colors.green },
  tag_neutral: { backgroundColor: colors.lavender },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 1, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  detail: { fontSize: 13, lineHeight: 18, color: colors.muted },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 6 },
  chip: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.card, paddingHorizontal: 12, paddingVertical: 8, backgroundColor: colors.white },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
});
