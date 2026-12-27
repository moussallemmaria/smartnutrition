import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { getWeeklyReportLatest } from '../../api/weeklyReport';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, CalmRow, Footnote, SoftNote, StatGrid, StatTile, TopTitle, calmPageStyles as page } from '../../components/calmPage';
import { PillButton, Ring, TextLink, TextLinks, TONES } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import { PREMIUM_UPGRADE_ACTION } from '../../lib/premiumSubscriptionUi';
import { startTimer } from '../../lib/perf';
import {
  describeWeeklyReportState,
  formatKg,
  formatMl,
  formatPercent,
  isArabicText,
} from '../../lib/weeklyReportUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// What a finished week covers (the existing Premium description, shown as items, no values).
const WEEK_FEATURES = [
  { icon: 'restaurant-outline', tone: 'sand', label: 'What you ate' },
  { icon: 'checkmark-done-outline', tone: 'sage', label: 'Meals on plan' },
  { icon: 'water-outline', tone: 'mist', label: 'Water' },
  { icon: 'walk-outline', tone: 'lavender', label: 'Activity' },
  { icon: 'scale-outline', tone: 'blush', label: 'Weight' },
];

// Pastel banner with layered shapes; no photo. Used for both the Premium and the report views.
function WeekHero({ title, subtitle, premium = false }) {
  return (
    <View style={styles.hero}>
      <View style={[styles.blob, styles.blobSage]} />
      <View style={[styles.blob, styles.blobBlush]} />
      <View style={[styles.blob, styles.blobWhite]} />
      <View style={styles.heroMark}>
        <Ionicons name="calendar" size={28} color={TONES.lavender.ink} />
      </View>
      <View style={styles.heroText}>
        {premium ? (
          <View style={styles.heroChip}>
            <Ionicons name="sparkles" size={11} color={TONES.lavender.ink} />
            <Text style={styles.heroChipText}>Premium</Text>
          </View>
        ) : null}
        <Text style={styles.heroTitle}>{title}</Text>
        {subtitle ? <Text style={styles.heroSubtitle}>{subtitle}</Text> : null}
      </View>
    </View>
  );
}

function shortDate(iso) {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(iso ?? ''));
  if (!match) return null;
  return new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3])).toLocaleDateString('en-US', { month: 'short', day: 'numeric' });
}

function weekDay(iso) {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(iso ?? ''));
  if (!match) return iso;
  return new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3])).toLocaleDateString('en-US', { weekday: 'short', month: 'short', day: 'numeric' });
}

const num = (value) => (value == null ? null : Number(value).toLocaleString('en-US'));

export default function WeeklyNutritionReportScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [details, setDetails] = useState(false);
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ soft = false, force = false } = {}) => {
    const timer = startTimer('weekly-report.load');
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }

      if (!soft || !hasReadyRef.current) {
        setState({ status: 'loading' });
      }

      const result = await getWeeklyReportLatest(session.accessToken, { force });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (result.premiumRequired) {
        hasReadyRef.current = true;
        setState({ status: 'premium', message: result });
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }

      hasReadyRef.current = true;
      setState({ status: 'ready', report: result.report });
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'Weekly nutrition report could not be loaded.',
        },
      });
    } finally {
      timer.end();
    }
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load({ soft: hasReadyRef.current });
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const view = describeWeeklyReportState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    accessDenied: state.status === 'premium',
    report: state.report,
  });

  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Weekly report</TopTitle>} onBack={back}>
        <View style={page.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Weekly report</TopTitle>} onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <PillButton title="Try again" onPress={() => load({ soft: false, force: true })} />
      </ScreenShell>
    );
  }

  if (view === 'premium') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Weekly report</TopTitle>} onBack={back}>
        <WeekHero title="Your week, summed up" subtitle="Included with Premium" premium />
        <View style={styles.featureCard}>
          <View style={styles.featureHead}>
            <View style={styles.featureHeadIcon}>
              <Ionicons name="diamond-outline" size={16} color={TONES.lavender.ink} />
            </View>
            <Text style={styles.featureTitle}>A Premium feature</Text>
          </View>
          <Text style={styles.featureBody}>
            Each finished week: what you ate, meals on plan, water, activity and weight, from what you logged.
          </Text>
          <View style={styles.featureChips}>
            {WEEK_FEATURES.map((item) => (
              <View key={item.label} style={[styles.featureChip, { backgroundColor: TONES[item.tone].bg }]}>
                <Ionicons name={item.icon} size={13} color={TONES[item.tone].ink} />
                <Text style={[styles.featureChipText, { color: TONES[item.tone].ink }]}>{item.label}</Text>
              </View>
            ))}
          </View>
        </View>
        {/* FR-083: Free users go to the existing Premium screen. */}
        <View style={{ marginTop: 12 }}>
          <PillButton title={PREMIUM_UPGRADE_ACTION.title} onPress={() => router.push(PREMIUM_UPGRADE_ACTION.route)} />
        </View>
        <Pressable
          accessibilityRole="button"
          onPress={() => router.replace('/home')}
          style={({ pressed }) => [styles.homeButton, pressed && { opacity: 0.8 }]}
        >
          <Ionicons name="home-outline" size={16} color={ui.sageInk} />
          <Text style={styles.homeText}>Back to Home</Text>
        </Pressable>
      </ScreenShell>
    );
  }

  const report = state.report;
  const nutrition = report.nutrition;
  const adherence = report.mealAdherence;
  const start = shortDate(report.weekStartDate);
  const end = shortDate(report.weekEndDate);
  const range = start && end ? `${start} – ${end}` : null;
  const totalSlots = adherence.completedSlots + adherence.skippedSlots + adherence.plannedSlots;
  const avgWaterL = report.water.averageMlOnLoggedDays != null ? (report.water.averageMlOnLoggedDays / 1000).toFixed(1) : null;

  return (
    <ScreenShell variant="modern" topTitle={<TopTitle>Weekly report</TopTitle>} onBack={back}>
      <WeekHero title="Your week" subtitle={range ?? report.weekStartDate} />

      {view === 'empty' ? (
        <SoftNote iconName="leaf-outline" tone="sand">
          Nothing was logged this week. Days without logs don't count as zero.
        </SoftNote>
      ) : null}

      <View style={[page.card, page.cardRow]}>
        <Ring
          percent={adherence.completionRatePercent ?? 0}
          size={84}
          stroke={9}
          label={adherence.completionRatePercent != null ? formatPercent(adherence.completionRatePercent) : '—'}
        />
        <View style={styles.grow}>
          <Text style={page.cardTitle}>Meals on plan</Text>
          <Text style={page.muted}>
            {totalSlots ? `${adherence.completedSlots} of ${totalSlots} meals eaten` : 'No planned meals this week'}
            {adherence.skippedSlots ? ` · ${adherence.skippedSlots} skipped` : ''}
          </Text>
        </View>
      </View>

      <StatGrid>
        <StatTile tone="sand" iconName="flame-outline" label="Avg calories" value={num(nutrition.averageCaloriesOnLoggedDays)} unit="kcal" />
        <StatTile tone="sage" iconName="barbell-outline" label="Avg protein" value={nutrition.averageProteinGOnLoggedDays ?? null} unit="g" />
        <StatTile tone="mist" iconName="water-outline" label="Avg water" value={avgWaterL} unit="L" />
        <StatTile tone="lavender" iconName="footsteps-outline" label="Active days" value={report.activity.activityDayCount ?? null} unit="of 7" />
      </StatGrid>

      {report.summary ? (
        <SoftNote>
          <Text style={isArabicText(report.summary) ? styles.rtl : null}>{report.summary}</Text>
        </SoftNote>
      ) : null}

      <TextLinks>
        <TextLink title="See the full week" onPress={() => setDetails(true)} />
      </TextLinks>

      <BottomSheet visible={details} title={range ? `Week of ${range}` : 'Your week'} onClose={() => setDetails(false)}>
        <CalmRow
          iconName="restaurant-outline"
          tone="sand"
          title={`${num(nutrition.totalCalories) ?? '—'} kcal in total`}
          subtitle={`${nutrition.foodLogCount} logs on ${nutrition.daysWithFoodLogs} days · avg P ${nutrition.averageProteinGOnLoggedDays ?? '—'} g · C ${nutrition.averageCarbsGOnLoggedDays ?? '—'} g · F ${nutrition.averageFatGOnLoggedDays ?? '—'} g${nutrition.calorieTarget != null ? ` · target ${num(nutrition.calorieTarget)} kcal` : ''}`}
        />
        <CalmRow
          iconName="water-outline"
          tone="mist"
          title={`${formatMl(report.water.totalMl) || '0 ml'} of water`}
          subtitle={`Target ${formatMl(report.water.waterTargetMl) || 'not set'}`}
        />
        <CalmRow
          iconName="walk-outline"
          tone="lavender"
          title={`${num(report.activity.totalSteps) ?? 0} steps · ${report.activity.workoutCount} workouts`}
          subtitle={`${report.activity.activityDayCount} active days`}
        />
        <CalmRow
          iconName="trending-down-outline"
          tone="blush"
          title={
            report.progress.weightChangeKg != null
              ? `Weight ${formatKg(report.progress.weightChangeKg)}`
              : 'No weight change recorded'
          }
          subtitle={
            report.progress.interpretation ||
            `${formatKg(report.progress.startWeightKg) || '—'} → ${formatKg(report.progress.endWeightKg) || '—'}`
          }
        />
        {nutrition.hasIncompleteNutritionData ? (
          <Footnote>Some logged meals miss nutrition values; totals use what was recorded.</Footnote>
        ) : null}
        <Text style={[page.section, styles.dayTitle]}>Day by day</Text>
        {report.days.map((day) => (
          <View key={day.date} style={styles.day}>
            <Text style={styles.dayName}>{weekDay(day.date)}</Text>
            <Text style={styles.dayValue}>
              {day.hasFoodLogs ? `${num(day.calories) ?? '—'} kcal` : '—'}
              {day.hasWaterLogs ? ` · ${formatMl(day.waterMl)}` : ''}
              {` · ${day.completedSlots}/${day.completedSlots + day.skippedSlots + day.plannedSlots} meals`}
            </Text>
          </View>
        ))}
        {report.notes.map((note) => (
          <Footnote key={note}>{note}</Footnote>
        ))}
      </BottomSheet>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  hero: { minHeight: 150, borderRadius: 26, backgroundColor: ui.lavender, overflow: 'hidden', justifyContent: 'flex-end', padding: 16 },
  blob: { position: 'absolute', borderRadius: 999 },
  blobSage: { width: 180, height: 180, right: -56, top: -70, backgroundColor: ui.sage },
  blobBlush: { width: 110, height: 110, right: 80, bottom: -64, backgroundColor: ui.blush },
  blobWhite: { width: 70, height: 70, left: -22, top: -24, backgroundColor: ui.card, opacity: 0.5 },
  heroMark: {
    position: 'absolute',
    right: 28,
    top: 28,
    width: 62,
    height: 62,
    borderRadius: 31,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ui.card,
    shadowColor: ui.ink,
    shadowOpacity: 0.08,
    shadowRadius: 10,
    shadowOffset: { width: 0, height: 4 },
    elevation: 2,
  },
  heroText: { maxWidth: '68%', gap: 3 },
  heroChip: { alignSelf: 'flex-start', flexDirection: 'row', alignItems: 'center', gap: 4, paddingVertical: 3, paddingHorizontal: 8, borderRadius: 10, backgroundColor: ui.card },
  heroChipText: { fontFamily: font.semibold, fontSize: 11, color: TONES.lavender.ink },
  heroTitle: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  heroSubtitle: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  featureCard: {
    gap: 10,
    padding: 16,
    borderRadius: 24,
    backgroundColor: ui.card,
    borderWidth: 1,
    borderColor: ui.line,
    shadowColor: ui.ink,
    shadowOpacity: 0.05,
    shadowRadius: 10,
    shadowOffset: { width: 0, height: 3 },
    elevation: 1,
  },
  featureHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  featureHeadIcon: { width: 32, height: 32, borderRadius: 16, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.lavender },
  featureTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  featureBody: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.inkSoft },
  featureChips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  featureChip: { flexDirection: 'row', alignItems: 'center', gap: 5, paddingVertical: 5, paddingHorizontal: 10, borderRadius: 12 },
  featureChipText: { fontFamily: font.semibold, fontSize: 12 },
  homeButton: { minHeight: 46, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, borderRadius: 999, backgroundColor: ui.sage, marginTop: 4 },
  homeText: { fontFamily: font.semibold, fontSize: 15, color: ui.sageInk },
  grow: { flex: 1, gap: 2 },
  rtl: { textAlign: 'right', writingDirection: 'rtl' },
  dayTitle: { marginTop: 6 },
  day: { flexDirection: 'row', justifyContent: 'space-between', gap: 10, paddingVertical: 6, borderBottomWidth: 1, borderBottomColor: ui.line },
  dayName: { fontFamily: font.medium, fontSize: 13, color: ui.ink },
  dayValue: { flexShrink: 1, textAlign: 'right', fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
});
