import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import Svg, { Circle } from 'react-native-svg';
import { getAdminOverview } from '../../api/admin';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
import { ADMIN_MESSAGES, formatDate, overviewSections } from '../../lib/adminUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// FR-077 Part 7A: the System Administrator platform overview (counts only, read only). The server accepts only the
// stored Admin role.
export default function AdminOverviewScreen() {
  const [data, setData] = useState({ loading: true, value: null, error: null });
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
    const result = await getAdminOverview(session.accessToken);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const overview = data.value;
  const forbidden = data.error?.forbidden;

  // Labels and grouped counts come from the existing overviewSections helper (server values only).
  const sections = overviewSections(overview);
  const part = (title) => sections.find((section) => section.title === title);
  const users = part('Users');
  const dietitians = part('Dietitians');
  const waiting = overview?.pendingDietitianApplications ?? 0;

  return (
    <ScreenShell title="Platform overview" onBack={back}>
      <Text style={styles.lead}>Counts across the platform. No personal or health information is shown here.</Text>
      {overview?.generatedAt ? <Text style={styles.subhead}>Updated {formatDate(overview.generatedAt)}</Text> : null}
      {forbidden ? <MessageBox kind="warning" title={ADMIN_MESSAGES.forbidden} /> : null}
      {data.loading && !overview ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading the overview" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || ADMIN_MESSAGES.overviewFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}

      {overview ? (
        <>
          <View style={styles.kpiStrip}>
            <Kpi iconName="people" tone="sage" label="Users" value={overview.users.total} />
            <Kpi iconName="medkit" tone="lavender" label="Dietitians" value={overview.dietitians.total} />
            <Kpi iconName="business" tone="sand" label="Clinics" value={overview.clinics} />
            <Kpi iconName="calendar" tone="mist" label="Appointments" value={overview.appointments.total} />
          </View>

          <DonutCard title="Accounts by role" unit="accounts" total={users.total} rows={users.rows} />

          <DonutCard
            title="Dietitian verification"
            unit="dietitians"
            total={dietitians.total}
            rows={dietitians.rows.filter(([label]) => label !== 'Applications waiting for review')}
            footer={
              <View style={[styles.callout, waiting > 0 ? styles.calloutOn : null]} accessible accessibilityLabel={`Applications waiting for review: ${waiting}`}>
                <Ionicons name="hourglass-outline" size={15} color={TONES.sand.ink} />
                <Text style={styles.calloutText}>Applications waiting for review</Text>
                <Text style={styles.calloutValue}>{waiting.toLocaleString()}</Text>
              </View>
            }
          />

          <ColumnCard title="Appointments by status" total={overview.appointments.total} rows={part('Appointments').rows} />

          <DonutCard title="Payments by status" unit="payments" total={overview.payments.total} rows={part('Payments').rows} size={140} />

          <IndicatorCard title="Clinic platform fees" total={overview.clinicPlatformFees.total} rows={part('Clinic platform fees').rows} />

          <IndicatorCard title="Notifications" total={overview.notifications.total} rows={part('Notifications').rows} />

          <Pressable
            accessibilityRole="button"
            onPress={() => router.push('/admin/users')}
            style={({ pressed }) => [styles.directory, pressed && { opacity: 0.85 }]}
          >
            <Text style={styles.directoryText}>Open the user directory</Text>
          </Pressable>
        </>
      ) : null}
    </ScreenShell>
  );
}

const CHART_TONES = ['sage', 'lavender', 'sand', 'blush', 'mist'];
const toneAt = (index) => TONES[CHART_TONES[index % CHART_TONES.length]];
// Chart-only short labels so five columns fit on one line each; the full name stays in the accessibility label.
const SHORT_LABELS = { Completed: 'Complete', Rescheduled: 'Resched.' };
const percent = (value, total) => (total > 0 ? Math.round((value / total) * 100) : 0);

function Kpi({ iconName, tone, label, value }) {
  const look = TONES[tone];
  return (
    <View style={styles.kpi} accessible accessibilityLabel={`${label}: ${value}`}>
      <View style={[styles.kpiIcon, { backgroundColor: look.bg }]}>
        <Ionicons name={iconName} size={15} color={look.ink} />
      </View>
      <Text style={styles.kpiValue} numberOfLines={1} adjustsFontSizeToFit>
        {Number(value).toLocaleString()}
      </Text>
      <Text style={styles.kpiLabel} numberOfLines={1}>
        {label}
      </Text>
    </View>
  );
}

function CardHead({ title, total }) {
  return (
    <View style={styles.cardHead}>
      <Text style={styles.cardTitle}>{title}</Text>
      {typeof total === 'number' ? <Text style={styles.cardTotal}>{total.toLocaleString()} total</Text> : null}
    </View>
  );
}

// rows: [label, count] from the server. Arcs are drawn for non-zero counts; the legend lists every row, zeros included.
function DonutCard({ title, unit, total, rows, footer = null, size = 124 }) {
  const stroke = size >= 140 ? 18 : 16;
  const compact = rows.length > 4;
  const r = (size - stroke) / 2;
  const c = 2 * Math.PI * r;
  const drawn = rows.filter(([, n]) => n > 0).length;
  const gap = drawn > 1 ? 3 : 0;
  let offset = 0;
  return (
    <View style={styles.card}>
      <CardHead title={title} />
      <View style={styles.donutRow}>
        <View style={{ width: size, height: size }} accessible accessibilityLabel={`${title}: ${total} ${unit}`}>
          <Svg width={size} height={size}>
            <Circle cx={size / 2} cy={size / 2} r={r} stroke={ui.line} strokeWidth={stroke} fill="none" />
            {total > 0
              ? rows.map(([label, n], index) => {
                  if (n <= 0) return null;
                  const length = (n / total) * c;
                  const arc = (
                    <Circle
                      key={label}
                      cx={size / 2}
                      cy={size / 2}
                      r={r}
                      stroke={toneAt(index).bg}
                      strokeWidth={stroke}
                      fill="none"
                      strokeDasharray={`${Math.max(0, length - gap)} ${c}`}
                      strokeDashoffset={-offset}
                      transform={`rotate(-90 ${size / 2} ${size / 2})`}
                    />
                  );
                  offset += length;
                  return arc;
                })
              : null}
          </Svg>
          <View style={styles.donutCenter} pointerEvents="none">
            <Text style={styles.donutValue}>{Number(total).toLocaleString()}</Text>
            <Text style={styles.donutUnit}>{unit}</Text>
          </View>
        </View>
        <View style={[styles.legend, compact ? styles.legendCompact : null]}>
          {rows.map(([label, n], index) => (
            <View key={label} style={styles.legendRow} accessible accessibilityLabel={`${label}: ${n}`}>
              <View style={[styles.legendDot, { backgroundColor: toneAt(index).bg, borderColor: toneAt(index).ink }]} />
              <View style={{ flex: 1 }}>
                <Text style={styles.legendLabel} numberOfLines={1}>
                  {label}
                </Text>
                <Text style={styles.legendValue}>
                  {n.toLocaleString()} · {percent(n, total)}%
                </Text>
              </View>
            </View>
          ))}
          {rows.length === 0 ? <Text style={styles.legendValue}>No records yet.</Text> : null}
        </View>
      </View>
      {footer}
    </View>
  );
}

function ColumnCard({ title, total, rows }) {
  const max = Math.max(1, ...rows.map(([, n]) => n));
  const height = 110;
  return (
    <View style={styles.card}>
      <CardHead title={title} total={total} />
      {rows.length === 0 ? <Text style={styles.legendValue}>No records yet.</Text> : null}
      <View style={styles.columns}>
        {rows.map(([label, n], index) => {
          const look = toneAt(index);
          return (
            <View key={label} style={styles.column} accessible accessibilityLabel={`${label}: ${n}`}>
              <Text style={styles.columnValue}>{n.toLocaleString()}</Text>
              <View style={[styles.columnTrack, { height }]}>
                {n > 0 ? <View style={[styles.columnFill, { height: Math.max(6, (n / max) * height), backgroundColor: look.bg, borderColor: look.ink }]} /> : null}
              </View>
              <Text style={styles.columnLabel} numberOfLines={1} adjustsFontSizeToFit minimumFontScale={0.85}>
                {SHORT_LABELS[label] ?? label}
              </Text>
            </View>
          );
        })}
      </View>
    </View>
  );
}

function IndicatorCard({ title, total, rows }) {
  return (
    <View style={styles.card}>
      <CardHead title={title} total={total} />
      <View style={styles.indicators}>
        {rows.map(([label, n], index) => {
          const look = toneAt(index);
          return (
            <View key={label} style={[styles.indicator, { backgroundColor: look.bg }]} accessible accessibilityLabel={`${label}: ${n}`}>
              <Text style={[styles.indicatorValue, { color: look.ink }]}>{n.toLocaleString()}</Text>
              <Text style={[styles.indicatorLabel, { color: look.ink }]} numberOfLines={1}>
                {label}
              </Text>
              <Text style={[styles.indicatorShare, { color: look.ink }]}>{percent(n, total)}%</Text>
            </View>
          );
        })}
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  lead: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted },
  subhead: { fontFamily: font.medium, fontSize: 12, color: ui.muted, marginTop: -6 },
  kpiStrip: { flexDirection: 'row', gap: 8 },
  kpi: { flex: 1, alignItems: 'center', gap: 3, paddingVertical: 12, paddingHorizontal: 4, borderRadius: 18, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  kpiIcon: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  kpiValue: { fontFamily: font.bold, fontSize: 18, color: ui.ink, letterSpacing: -0.4 },
  kpiLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  card: { gap: 12, padding: 16, borderRadius: 22, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  cardHead: { flexDirection: 'row', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 },
  cardTitle: { flex: 1, fontFamily: font.bold, fontSize: 15, color: ui.ink },
  cardTotal: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  donutRow: { flexDirection: 'row', alignItems: 'center', gap: 14 },
  donutCenter: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, alignItems: 'center', justifyContent: 'center' },
  donutValue: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.5 },
  donutUnit: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  legend: { flex: 1, gap: 9, justifyContent: 'center' },
  legendCompact: { gap: 6 },
  legendRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  legendDot: { width: 12, height: 12, borderRadius: 6, borderWidth: 1.5 },
  legendLabel: { fontFamily: font.medium, fontSize: 12, color: ui.ink },
  legendValue: { fontFamily: font.semibold, fontSize: 11, color: ui.inkSoft },
  callout: { flexDirection: 'row', alignItems: 'center', gap: 8, paddingVertical: 9, paddingHorizontal: 12, borderRadius: 14, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  calloutOn: { backgroundColor: ui.sand, borderColor: ui.sand },
  calloutText: { flex: 1, fontFamily: font.medium, fontSize: 12, color: TONES.sand.ink },
  calloutValue: { fontFamily: font.bold, fontSize: 16, color: TONES.sand.ink },
  columns: { flexDirection: 'row', alignItems: 'flex-end', justifyContent: 'space-between', gap: 4 },
  column: { flex: 1, alignItems: 'center', gap: 6, minWidth: 0 },
  columnValue: { fontFamily: font.bold, fontSize: 13, color: ui.ink },
  columnTrack: { width: 26, borderRadius: 10, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line, justifyContent: 'flex-end', overflow: 'hidden' },
  columnFill: { width: '100%', borderRadius: 9, borderWidth: 1.5 },
  columnLabel: { alignSelf: 'stretch', fontFamily: font.medium, fontSize: 10, color: ui.inkSoft, textAlign: 'center' },
  // Same size and shape as PillButton, in soft sage.
  directory: { minHeight: 52, borderRadius: 999, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 22, backgroundColor: ui.sage },
  directoryText: { fontFamily: font.semibold, fontSize: 15, color: TONES.sage.ink },
  indicators: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  indicator: { flexGrow: 1, flexBasis: '22%', alignItems: 'center', gap: 1, paddingVertical: 10, paddingHorizontal: 6, borderRadius: 16 },
  indicatorValue: { fontFamily: font.bold, fontSize: 18, letterSpacing: -0.3 },
  indicatorLabel: { fontFamily: font.semibold, fontSize: 11 },
  indicatorShare: { fontFamily: font.regular, fontSize: 10, opacity: 0.8 },
});
