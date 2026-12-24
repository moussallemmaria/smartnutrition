import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { getClinicStatistics, listManagedClinics } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import Ionicons from '@expo/vector-icons/Ionicons';
import DateTimePicker from '@react-native-community/datetimepicker';
import { GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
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
import { colors, font, ui } from '../../theme';

// The picker only chooses a calendar day; it is kept as YYYY-MM-DD, exactly what the typed field produced,
// so validation and the Beirut-calendar request are unchanged.
const pad2 = (n) => String(n).padStart(2, '0');
const dayString = (date) => `${date.getFullYear()}-${pad2(date.getMonth() + 1)}-${pad2(date.getDate())}`;
function dayDate(value) {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value ?? '');
  if (!match) return null;
  const date = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]), 12);
  return Number.isNaN(date.getTime()) ? null : date;
}
function dayLabel(value) {
  const date = dayDate(value);
  return date ? date.toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' }) : 'Choose a date';
}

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
  const [rangePicker, setRangePicker] = useState(null);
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

      <View style={styles.segment} accessibilityRole="tablist">
        {PERIODS.map((item) => {
          const selected = activeKey === item.key;
          return (
            <Pressable
              key={item.key}
              accessibilityRole="tab"
              accessibilityState={{ selected }}
              onPress={() => choosePeriod(item.key)}
              style={[styles.segmentItem, selected ? styles.segmentItemOn : null]}
            >
              <Text style={[styles.segmentText, selected ? styles.segmentTextOn : null]}>{item.label}</Text>
            </Pressable>
          );
        })}
      </View>

      {rangeForm.open ? (
        <View style={styles.card}>
          {[
            { key: 'from', label: 'Start date' },
            { key: 'to', label: 'End date' },
          ].map((field) => {
            const value = rangeForm[field.key];
            const openNow = rangePicker === field.key;
            const other = field.key === 'from' ? dayDate(rangeForm.to) : dayDate(rangeForm.from);
            return (
              <View key={field.key} style={{ gap: 6 }}>
                <Text style={styles.dateLabel}>{field.label}</Text>
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel={`${field.label}: ${value ? dayLabel(value) : 'not chosen'}`}
                  onPress={() => setRangePicker(openNow ? null : field.key)}
                  style={({ pressed }) => [styles.dateField, openNow ? styles.dateFieldOpen : null, pressed && { opacity: 0.85 }]}
                >
                  <Ionicons name="calendar-outline" size={17} color={value ? TONES.sage.ink : ui.muted} />
                  <Text style={[styles.dateValue, value ? null : styles.datePlaceholder]}>{dayLabel(value)}</Text>
                  <Ionicons name={openNow ? 'chevron-up' : 'chevron-down'} size={16} color={ui.muted} />
                </Pressable>
                {openNow ? (
                  <View style={Platform.OS === 'ios' ? styles.pickerBox : null}>
                    <DateTimePicker
                      value={dayDate(value) ?? other ?? new Date()}
                      mode="date"
                      display={Platform.OS === 'ios' ? 'inline' : 'default'}
                      themeVariant="light"
                      accentColor={TONES.sage.ink}
                      minimumDate={field.key === 'to' ? other ?? undefined : undefined}
                      maximumDate={field.key === 'from' ? other ?? undefined : undefined}
                      onChange={(event, date) => {
                        if (Platform.OS !== 'ios') setRangePicker(null);
                        if (event?.type === 'dismissed' || !date) return;
                        setRangeForm((form) => ({ ...form, [field.key]: dayString(date), error: null }));
                      }}
                    />
                    {Platform.OS === 'ios' ? (
                      <Pressable accessibilityRole="button" onPress={() => setRangePicker(null)} style={styles.pickerDone}>
                        <Text style={styles.pickerDoneText}>Done</Text>
                      </Pressable>
                    ) : null}
                  </View>
                ) : null}
              </View>
            );
          })}
          {rangeForm.error ? (
            <Text style={styles.dateError} accessibilityLiveRegion="polite">
              {rangeForm.error}
            </Text>
          ) : null}
          <Text style={styles.detail}>Both days are included. Days follow the Beirut calendar.</Text>
          <Pressable
            accessibilityRole="button"
            onPress={applyRange}
            style={({ pressed }) => [styles.rangeButton, pressed && { opacity: 0.85 }]}
          >
            <Ionicons name="calendar-outline" size={15} color={TONES.sage.ink} />
            <Text style={styles.rangeButtonText}>Show this range</Text>
          </Pressable>
        </View>
      ) : null}

      {period ? (
        <View style={styles.periodCard}>
          {selection.kind === 'month' && !rangeForm.open ? (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={earlier ? `Show ${monthTitle(earlier)}` : 'Earlier'}
              onPress={() => earlier && setSelection({ kind: 'month', month: earlier })}
              disabled={!earlier || loading}
              hitSlop={6}
              style={({ pressed }) => [styles.arrow, (!earlier || loading) && { opacity: 0.35 }, pressed && { opacity: 0.7 }]}
            >
              <Ionicons name="chevron-back" size={18} color={ui.ink} />
            </Pressable>
          ) : null}
          <View style={styles.period} accessible accessibilityRole="header">
            <Text style={styles.periodTitle}>{period.title}</Text>
            <Text style={styles.periodDetail}>{period.detail}</Text>
          </View>
          {selection.kind === 'month' && !rangeForm.open ? (
            later ? (
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={later === currentMonth ? 'This month' : `Show ${monthTitle(later)}`}
                onPress={() => setSelection({ kind: 'month', month: later === currentMonth ? null : later })}
                disabled={loading}
                hitSlop={6}
                style={({ pressed }) => [styles.arrow, loading && { opacity: 0.35 }, pressed && { opacity: 0.7 }]}
              >
                <Ionicons name="chevron-forward" size={18} color={ui.ink} />
              </Pressable>
            ) : (
              <View style={[styles.arrow, { opacity: 0.25 }]}>
                <Ionicons name="chevron-forward" size={18} color={ui.ink} />
              </View>
            )
          ) : null}
        </View>
      ) : null}

      {view.kind === 'loading' ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading clinic statistics" style={{ marginTop: 12 }} /> : null}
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
              <Ionicons name="flask-outline" size={18} color={TONES.blush.ink} />
              <Text style={styles.testNoticeText}>{ready.labels.testPayments}</Text>
            </View>
          ) : null}
          <View style={styles.notice} accessible accessibilityRole="text">
            <Ionicons name="information-circle-outline" size={15} color={TONES.mist.ink} style={{ marginTop: 1 }} />
            <View style={{ flex: 1, gap: 4 }}>
              <Text style={styles.noticeText}>{ready.labels.dateBasis}</Text>
              <Text style={styles.noticeText}>{CLINIC_ADMIN_MESSAGES.statisticsScope}</Text>
            </View>
          </View>
          {view.empty ? (
            <View style={styles.emptyCard}>
              <Ionicons name="bar-chart-outline" size={22} color={TONES.lavender.ink} />
              <Text style={styles.emptyText}>{CLINIC_ADMIN_MESSAGES.statisticsEmpty}</Text>
            </View>
          ) : null}

          <SectionTitle icon="calendar-outline" title="Appointments" />
          <View style={styles.tiles}>
            <View style={[styles.tile, { backgroundColor: ui.sage }]} accessible accessibilityLabel={`Total appointments: ${ready.appointments.total}`}>
              <Ionicons name="calendar" size={16} color={TONES.sage.ink} />
              <Text style={[styles.tileValue, { color: TONES.sage.ink }]}>{ready.appointments.total}</Text>
              <Text style={[styles.tileLabel, { color: TONES.sage.ink }]}>Total appointments</Text>
            </View>
            <View style={[styles.tile, { backgroundColor: ui.lavender }]} accessible accessibilityLabel={`Distinct clients: ${ready.distinctClientCount}`}>
              <Ionicons name="people" size={16} color={TONES.lavender.ink} />
              <Text style={[styles.tileValue, { color: TONES.lavender.ink }]}>{ready.distinctClientCount}</Text>
              <Text style={[styles.tileLabel, { color: TONES.lavender.ink }]}>Distinct clients</Text>
            </View>
          </View>
          <View style={styles.card}>
            {appointmentStatusRows(ready.appointments, ready.labels).map((row, index) => (
              <View key={row.key} style={[styles.line, index > 0 ? styles.lineDivided : null]} accessible accessibilityLabel={`${row.label}: ${row.value}`}>
                <Text style={styles.lineLabel}>{row.label}</Text>
                <Text style={styles.lineValue}>{row.value}</Text>
              </View>
            ))}
          </View>

          <SectionTitle icon="medkit-outline" title="Dietitians" />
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
                  <View style={styles.dot}>
                    <Ionicons name="person" size={13} color={TONES.sage.ink} />
                  </View>
                  <Text style={styles.name}>{row.title}</Text>
                  {row.tag ? <Text style={styles.tag}>{row.tag}</Text> : null}
                </View>
                <Text style={styles.summary}>{row.summary}</Text>
                <Text style={styles.detail}>{row.breakdown}</Text>
              </View>
            );
          })}

          <SectionTitle icon="wallet-outline" title="Deposits and consultation value" />
          {ready.currencies.length === 0 ? <Text style={styles.empty}>No amounts recorded for this period.</Text> : null}
          {ready.currencies.map((totals) => {
            const card = currencyCard(totals, ready.labels);
            return (
              <View key={card.key} style={styles.card}>
                <Text style={styles.currency}>{card.title}</Text>
                {card.unexpectedNote ? <Text style={styles.warning}>{card.unexpectedNote}</Text> : null}
                <View style={styles.consultation} accessible accessibilityLabel={`${card.consultation.label}: ${card.consultation.value}`}>
                  <Text style={styles.consultationLabel}>{card.consultation.label}</Text>
                  <Text style={styles.consultationValue}>{card.consultation.value}</Text>
                  <Text style={styles.consultationDetail}>{card.consultation.detail}</Text>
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

          <Pressable
            accessibilityRole="button"
            onPress={() => router.push('/payments')}
            style={({ pressed }) => [styles.payments, pressed && { opacity: 0.85 }]}
          >
            <Ionicons name="receipt-outline" size={17} color={TONES.mist.ink} />
            <Text style={styles.paymentsText}>Open payment records</Text>
          </Pressable>
          <Text style={styles.footnote}>Individual deposit records and receipts are in Payments.</Text>
        </>
      ) : null}
    </ScreenShell>
  );
}

function SectionTitle({ icon, title }) {
  return (
    <View style={styles.sectionRow}>
      <Ionicons name={icon} size={15} color={ui.inkSoft} />
      <Text style={styles.section} accessibilityRole="header">
        {title}
      </Text>
    </View>
  );
}

const styles = StyleSheet.create({
  lead: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted },
  segment: { flexDirection: 'row', padding: 4, gap: 4, borderRadius: 999, backgroundColor: ui.sand },
  segmentItem: { flex: 1, alignItems: 'center', justifyContent: 'center', minHeight: 36, paddingHorizontal: 6, borderRadius: 999 },
  segmentItemOn: { backgroundColor: ui.card, shadowColor: '#000', shadowOpacity: 0.08, shadowRadius: 6, shadowOffset: { width: 0, height: 2 }, elevation: 2 },
  segmentText: { fontFamily: font.medium, fontSize: 13, color: TONES.sand.ink },
  segmentTextOn: { fontFamily: font.semibold, color: ui.ink },
  dateLabel: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  dateField: { flexDirection: 'row', alignItems: 'center', gap: 10, minHeight: 46, paddingHorizontal: 14, borderRadius: 14, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.page },
  dateFieldOpen: { borderColor: TONES.sage.ink },
  dateValue: { flex: 1, fontFamily: font.medium, fontSize: 14, color: ui.ink },
  datePlaceholder: { color: ui.muted, fontFamily: font.regular },
  dateError: { fontFamily: font.medium, fontSize: 12, color: TONES.blush.ink },
  pickerBox: { borderRadius: 16, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, paddingHorizontal: 6, paddingBottom: 6 },
  pickerDone: { alignSelf: 'flex-end', paddingHorizontal: 14, paddingVertical: 8, borderRadius: 999, backgroundColor: ui.sage },
  pickerDoneText: { fontFamily: font.semibold, fontSize: 13, color: TONES.sage.ink },
  rangeButton: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 44, borderRadius: 999, backgroundColor: ui.sage },
  rangeButtonText: { fontFamily: font.semibold, fontSize: 14, color: TONES.sage.ink },
  periodCard: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 10, paddingHorizontal: 10, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  arrow: { width: 36, height: 36, borderRadius: 18, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  period: { flex: 1, alignItems: 'center', gap: 2 },
  periodTitle: { fontFamily: font.bold, fontSize: 17, color: ui.ink, letterSpacing: -0.2, textAlign: 'center' },
  periodDetail: { fontFamily: font.regular, fontSize: 12, color: ui.muted, textAlign: 'center' },
  testNotice: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, paddingVertical: 12, paddingHorizontal: 14, borderRadius: 16, backgroundColor: ui.blush, borderWidth: 1, borderColor: TONES.blush.ink },
  testNoticeText: { flexShrink: 1, fontFamily: font.bold, fontSize: 14, letterSpacing: 0.4, color: TONES.blush.ink, textAlign: 'center' },
  notice: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, paddingVertical: 10, paddingHorizontal: 12, borderRadius: 16, backgroundColor: ui.mist },
  noticeText: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  emptyCard: { alignItems: 'center', gap: 8, paddingVertical: 20, paddingHorizontal: 22, borderRadius: 22, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  emptyText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted },
  sectionRow: { flexDirection: 'row', alignItems: 'center', gap: 6, marginTop: 6 },
  section: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  tiles: { flexDirection: 'row', gap: 10 },
  tile: { flex: 1, gap: 2, padding: 14, borderRadius: 20 },
  tileValue: { fontFamily: font.bold, fontSize: 28, lineHeight: 34, marginTop: 4, letterSpacing: -0.5 },
  tileLabel: { fontFamily: font.medium, fontSize: 12 },
  card: { gap: 8, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineDivided: { paddingTop: 8, borderTopWidth: 1, borderTopColor: ui.line },
  lineLabel: { flexShrink: 1, fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  lineValue: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  detail: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  footnote: { fontFamily: font.regular, fontSize: 12, color: ui.muted, textAlign: 'center' },
  nameRow: { flexDirection: 'row', alignItems: 'center', gap: 8, flexWrap: 'wrap' },
  dot: { width: 26, height: 26, borderRadius: 13, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sage },
  name: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  summary: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  tag: { fontFamily: font.semibold, fontSize: 11, color: TONES.lavender.ink, backgroundColor: ui.lavender, borderRadius: 999, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  currency: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  warning: { fontFamily: font.medium, fontSize: 12, color: colors.warning },
  consultation: { borderRadius: 16, backgroundColor: ui.sand, padding: 12, gap: 2 },
  consultationLabel: { fontFamily: font.medium, fontSize: 12, color: TONES.sand.ink },
  consultationValue: { fontFamily: font.bold, fontSize: 24, lineHeight: 30, color: TONES.sand.ink, letterSpacing: -0.4 },
  consultationDetail: { fontFamily: font.regular, fontSize: 11, lineHeight: 15, color: TONES.sand.ink },
  money: { gap: 2, paddingTop: 8, borderTopWidth: 1, borderTopColor: ui.line },
  subhead: { fontFamily: font.semibold, fontSize: 12, color: ui.muted, marginTop: 4 },
  payments: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, minHeight: 50, marginTop: 4, borderRadius: 999, backgroundColor: ui.mist },
  paymentsText: { fontFamily: font.semibold, fontSize: 15, color: TONES.mist.ink },
});
