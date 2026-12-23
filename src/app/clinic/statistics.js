import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { getClinicStatistics, listManagedClinics } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox } from '../../components/ui';
import {
  CLINIC_ADMIN_MESSAGES,
  appointmentStatusRows,
  chooseClinic,
  currencyCard,
  describeStatisticsState,
  dietitianStatisticsRow,
  monthTitle,
  shiftMonth,
  statisticsPeriodTitle,
  validateStatisticsRange,
} from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

const PERIODS = [
  { key: 'month', label: 'Month' },
  { key: 'range', label: 'Custom range' },
  { key: 'all', label: 'All time' },
];

// FR-074 clinic statistics and financial information (BR-064 to BR-076): read-only, one clinic at a time. Every
// count and amount comes from the server for the selected period; this screen never adds, converts or recomputes.
export default function ClinicStatisticsScreen() {
  const params = useLocalSearchParams();
  const requestedId = typeof params.clinicId === 'string' ? params.clinicId : null;
  const [clinicId, setClinicId] = useState(requestedId);
  // month: null asks the server for the current month in Asia/Beirut.
  const [selection, setSelection] = useState({ kind: 'month', month: null });
  const [rangeForm, setRangeForm] = useState({ from: '', to: '', error: null, open: false });
  const [currentMonth, setCurrentMonth] = useState(null);
  const [state, setState] = useState({ loading: true, statistics: null, error: null, noClinic: false });
  const generation = useRef(0);
  const clinicRef = useRef(requestedId);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    // Earlier figures are cleared, so a figure is never shown under another period or clinic.
    setState({ loading: true, statistics: null, error: null, noClinic: false });
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    let id = clinicRef.current;
    if (!id) {
      const list = await listManagedClinics(session.accessToken);
      if (run !== generation.current) return;
      if (list.unauthorized) {
        await expired();
        return;
      }
      if (!list.ok) {
        setState({ loading: false, statistics: null, error: list, noClinic: false });
        return;
      }
      id = chooseClinic(list.clinics, null)?.clinicId ?? null;
      if (!id) {
        setState({ loading: false, statistics: null, error: null, noClinic: true });
        return;
      }
      clinicRef.current = id;
      setClinicId(id);
    }
    const result = await getClinicStatistics(session.accessToken, id, selection);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (result.ok && selection.kind === 'month' && !selection.month) setCurrentMonth(result.statistics.period.month);
    setState({ loading: false, statistics: result.ok ? result.statistics : null, error: result.ok ? null : result, noClinic: false });
  }, [selection, expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const { loading, statistics, error, noClinic } = state;
  const view = describeStatisticsState({ loading, error, statistics, clinicId });
  const ready = view.kind === 'ready' ? statistics : null;
  const shownMonth = selection.kind === 'month' ? selection.month ?? currentMonth : null;
  const earlier = shownMonth ? shiftMonth(shownMonth, -1) : null;
  const later = shownMonth && currentMonth && shownMonth < currentMonth ? shiftMonth(shownMonth, 1) : null;
  const period = ready ? statisticsPeriodTitle(ready.period) : null;

  const choosePeriod = (kind) => {
    if (kind === 'range') {
      setRangeForm((form) => ({
        ...form,
        open: true,
        error: null,
        from: form.from || ready?.period.from || '',
        to: form.to || ready?.period.to || '',
      }));
      return;
    }
    setRangeForm((form) => ({ ...form, open: false, error: null }));
    setSelection(kind === 'all' ? { kind: 'all' } : { kind: 'month', month: null });
  };

  const applyRange = () => {
    const checked = validateStatisticsRange(rangeForm);
    if (!checked.ok) {
      setRangeForm((form) => ({ ...form, error: checked.error }));
      return;
    }
    setRangeForm((form) => ({ ...form, error: null, open: false }));
    setSelection({ kind: 'range', from: checked.from, to: checked.to });
  };

  const activeKey = rangeForm.open ? 'range' : selection.kind;

  return (
    <ScreenShell title="Clinic statistics" onBack={back}>
      <Text style={styles.lead}>
        Appointment statistics and deposit totals for {ready ? ready.clinicName : 'your clinic'}. Figures are calculated by the
        server for one clinic at a time and are read-only.
      </Text>

      <View style={styles.chips} accessibilityRole="tablist">
        {PERIODS.map((item) => {
          const selected = activeKey === item.key;
          return (
            <Pressable
              key={item.key}
              accessibilityRole="tab"
              accessibilityState={{ selected }}
              onPress={() => choosePeriod(item.key)}
              style={[styles.chip, selected ? styles.chipSelected : null]}
            >
              <Text style={[styles.chipText, selected ? styles.chipTextSelected : null]}>{item.label}</Text>
            </Pressable>
          );
        })}
      </View>

      {selection.kind === 'month' && !rangeForm.open ? (
        <View style={styles.monthRow}>
          <GhostButton
            title={earlier ? `‹ ${monthTitle(earlier)}` : '‹ Earlier'}
            onPress={() => earlier && setSelection({ kind: 'month', month: earlier })}
            disabled={!earlier || loading}
          />
          {later ? (
            <GhostButton
              title={later === currentMonth ? 'This month ›' : `${monthTitle(later)} ›`}
              onPress={() => setSelection({ kind: 'month', month: later === currentMonth ? null : later })}
              disabled={loading}
            />
          ) : null}
        </View>
      ) : null}

      {rangeForm.open ? (
        <View style={styles.card}>
          <Field
            label="Start date (YYYY-MM-DD)"
            value={rangeForm.from}
            onChangeText={(value) => setRangeForm((form) => ({ ...form, from: value, error: null }))}
            autoCapitalize="none"
            autoCorrect={false}
            keyboardType="numbers-and-punctuation"
            placeholder="2026-12-01"
          />
          <Field
            label="End date (YYYY-MM-DD)"
            value={rangeForm.to}
            onChangeText={(value) => setRangeForm((form) => ({ ...form, to: value, error: null }))}
            autoCapitalize="none"
            autoCorrect={false}
            keyboardType="numbers-and-punctuation"
            placeholder="2026-12-31"
            error={rangeForm.error}
            hint="Both days are included. Days follow the Beirut calendar."
          />
          <GhostButton title="Show this range" onPress={applyRange} />
        </View>
      ) : null}

      {period ? (
        <View style={styles.period} accessible accessibilityRole="header">
          <Text style={styles.periodTitle}>{period.title}</Text>
          <Text style={styles.detail}>{period.detail}</Text>
        </View>
      ) : null}

      {view.kind === 'loading' ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading clinic statistics" /> : null}
      {view.kind === 'error' ? (
        <>
          <MessageBox {...view.message} />
          <GhostButton title="Try again" onPress={() => load()} />
        </>
      ) : null}
      {noClinic ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}

      {ready ? (
        <>
          {ready.includesTestPayments ? (
            <View style={styles.testNotice} accessible accessibilityRole="alert">
              <Text style={styles.testNoticeText}>{ready.labels.testPayments}</Text>
            </View>
          ) : null}
          <View style={styles.notice} accessible accessibilityRole="text">
            <Text style={styles.noticeText}>{ready.labels.dateBasis}</Text>
            <Text style={styles.noticeText}>{CLINIC_ADMIN_MESSAGES.statisticsScope}</Text>
          </View>
          {view.empty ? <Text style={styles.empty}>{CLINIC_ADMIN_MESSAGES.statisticsEmpty}</Text> : null}

          <Text style={styles.section}>Appointments</Text>
          <View style={styles.tiles}>
            <View style={styles.tile} accessible accessibilityLabel={`Total appointments: ${ready.appointments.total}`}>
              <Text style={styles.tileValue}>{ready.appointments.total}</Text>
              <Text style={styles.detail}>Total appointments</Text>
            </View>
            <View style={styles.tile} accessible accessibilityLabel={`Distinct clients: ${ready.distinctClientCount}`}>
              <Text style={styles.tileValue}>{ready.distinctClientCount}</Text>
              <Text style={styles.detail}>Distinct clients</Text>
            </View>
          </View>
          <View style={styles.card}>
            {appointmentStatusRows(ready.appointments, ready.labels).map((row) => (
              <View key={row.key} style={styles.line} accessible accessibilityLabel={`${row.label}: ${row.value}`}>
                <Text style={styles.lineLabel}>{row.label}</Text>
                <Text style={styles.lineValue}>{row.value}</Text>
              </View>
            ))}
          </View>

          <Text style={styles.section}>Dietitians</Text>
          {ready.dietitians.length === 0 ? <Text style={styles.empty}>No dietitians to show for this period.</Text> : null}
          {ready.dietitians.map((item) => {
            const row = dietitianStatisticsRow(item, ready.labels);
            return (
              <View
                key={row.key}
                style={styles.card}
                accessible
                accessibilityLabel={[row.title, row.tag, row.summary, row.breakdown].filter(Boolean).join('. ')}
              >
                <View style={styles.nameRow}>
                  <Text style={styles.name}>{row.title}</Text>
                  {row.tag ? <Text style={styles.tag}>{row.tag}</Text> : null}
                </View>
                <Text style={styles.lineLabel}>{row.summary}</Text>
                <Text style={styles.detail}>{row.breakdown}</Text>
              </View>
            );
          })}

          <Text style={styles.section}>Deposits and consultation value</Text>
          {ready.currencies.length === 0 ? <Text style={styles.empty}>No amounts recorded for this period.</Text> : null}
          {ready.currencies.map((totals) => {
            const card = currencyCard(totals, ready.labels);
            return (
              <View key={card.key} style={styles.card}>
                <Text style={styles.currency}>{card.title}</Text>
                {card.unexpectedNote ? <Text style={styles.warning}>{card.unexpectedNote}</Text> : null}
                <View style={styles.consultation} accessible accessibilityLabel={`${card.consultation.label}: ${card.consultation.value}`}>
                  <Text style={styles.lineLabel}>{card.consultation.label}</Text>
                  <Text style={styles.lineValue}>{card.consultation.value}</Text>
                  <Text style={styles.detail}>{card.consultation.detail}</Text>
                </View>
                {card.rows.map((row) => (
                  <View key={row.key} style={styles.money} accessible accessibilityLabel={`${row.label}: ${row.value}. ${row.detail}`}>
                    <View style={styles.line}>
                      <Text style={styles.lineLabel}>{row.label}</Text>
                      <Text style={styles.lineValue}>{row.value}</Text>
                    </View>
                    <Text style={styles.detail}>{row.detail}</Text>
                  </View>
                ))}
                <Text style={styles.subhead}>Not received (counts only)</Text>
                {card.notReceived.map((row) => (
                  <View key={row.key} style={styles.line} accessible accessibilityLabel={`${row.label}: ${row.value}`}>
                    <Text style={styles.lineLabel}>{row.label}</Text>
                    <Text style={styles.lineValue}>{row.value}</Text>
                  </View>
                ))}
                {card.tests ? <Text style={styles.detail}>{card.tests}</Text> : null}
              </View>
            );
          })}

          <GhostButton title="Open payment records" onPress={() => router.push('/payments')} />
          <Text style={styles.detail}>Individual deposit records and receipts are in Payments.</Text>
        </>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 8 },
  chip: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    paddingHorizontal: 12,
    paddingVertical: 8,
    backgroundColor: colors.white,
  },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
  monthRow: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginBottom: 8 },
  period: { marginVertical: 8, gap: 2 },
  periodTitle: { fontSize: 18, fontWeight: '700', color: colors.text },
  notice: {
    borderRadius: radius.input,
    padding: 10,
    marginBottom: 8,
    gap: 4,
    backgroundColor: colors.background,
    borderWidth: 1,
    borderColor: colors.border,
  },
  noticeText: { fontSize: 13, lineHeight: 18, color: colors.text },
  testNotice: { borderRadius: radius.input, padding: 12, marginBottom: 8, backgroundColor: colors.yellow, borderWidth: 1, borderColor: colors.warning },
  testNoticeText: { fontSize: 15, fontWeight: '800', color: colors.warning, textAlign: 'center' },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  section: { fontSize: 16, fontWeight: '700', color: colors.text, marginTop: 16, marginBottom: 8 },
  tiles: { flexDirection: 'row', gap: 8, marginBottom: 8 },
  tile: {
    flex: 1,
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.input,
    padding: 12,
    backgroundColor: colors.white,
  },
  tileValue: { fontSize: 24, fontWeight: '700', color: colors.text },
  card: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.input,
    padding: 12,
    gap: 6,
    marginBottom: 8,
    backgroundColor: colors.white,
  },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 1, fontSize: 14, color: colors.text },
  lineValue: { fontSize: 14, fontWeight: '700', color: colors.text },
  detail: { fontSize: 13, lineHeight: 18, color: colors.muted },
  nameRow: { flexDirection: 'row', alignItems: 'center', gap: 8, flexWrap: 'wrap' },
  name: { fontSize: 16, fontWeight: '700', color: colors.text },
  tag: {
    fontSize: 12,
    fontWeight: '700',
    color: colors.text,
    backgroundColor: colors.lavender,
    borderRadius: radius.pill,
    paddingHorizontal: 8,
    paddingVertical: 2,
    overflow: 'hidden',
  },
  currency: { fontSize: 16, fontWeight: '800', color: colors.text },
  warning: { fontSize: 13, color: colors.warning },
  consultation: { borderRadius: radius.input, backgroundColor: colors.blue, padding: 10, gap: 2 },
  money: { gap: 2 },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
});
