import Ionicons from '@expo/vector-icons/Ionicons';
import Svg, { Defs, LinearGradient, Rect, Stop } from 'react-native-svg';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Modal, Pressable, ScrollView, StyleSheet, Text, useWindowDimensions, View } from 'react-native';
import {
  calculateNutritionAssessment,
  getNutritionAssessmentReadiness,
} from '../../api/nutritionAssessment';
import { ScreenShell } from '../../components/ScreenShell';
import { StatGrid, StatTile, TopTitle } from '../../components/calmPage';
import { InfoNote, PillButton, Ring, TextLink, TextLinks, TONES } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import {
  NUTRITION_ASSESSMENT_STATES,
  buildPlanChecklist,
  describeOutdatedNotice,
  formatAssessmentWhen,
  formatNumber,
  resolveNutritionAssessmentState,
} from '../../lib/nutritionAssessmentUi';
import { checklistProgress, firstSentence, profileChips } from '../../lib/nutritionPageUi';
import { PROFILE_SECTIONS, profileSectionHref, sectionForMissingFields } from '../../lib/profileSections';
import { syncPlanNotificationsForSession } from '../../lib/planNotificationScheduler';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// Protein, carbs and fat: grams and the calories each gives (4, 4 and 9 kcal per gram).
const MACROS = [
  { key: 'proteinTargetG', short: 'P', label: 'Protein', perGram: 4, tone: 'sage' },
  { key: 'carbTargetG', short: 'C', label: 'Carbs', perGram: 4, tone: 'sand' },
  { key: 'fatTargetG', short: 'F', label: 'Fat', perGram: 9, tone: 'blush' },
];


const SHEET_TITLES = {
  direction: 'Your direction',
  profile: 'From your profile',
  plan: 'Before your personal plan',
  edit: 'What would you like to change?',
};

// Edit profile opens one section, not the whole step-by-step form (2026-12-15).
const EDIT_SECTIONS = [
  { key: 'you', icon: 'person-outline', tone: 'sage' },
  { key: 'activity', icon: 'walk-outline', tone: 'mist' },
  { key: 'food', icon: 'restaurant-outline', tone: 'sand' },
  { key: 'planning', icon: 'calendar-outline', tone: 'lavender' },
  { key: 'health', icon: 'medkit-outline', tone: 'blush' },
];
const RETURN_HERE = { returnTo: 'nutrition-assessment' };

function Card({ title, children, style }) {
  return (
    <View style={[styles.card, style]}>
      {title ? <Text style={styles.cardTitle}>{title}</Text> : null}
      {children}
    </View>
  );
}

function BodyTile({ label, value, unit, hint, icon, tone, compact }) {
  return (
    <View style={[styles.tile, compact && styles.tileCompact]} accessible accessibilityLabel={`${label}: ${value} ${unit || ''}`}>
      <View style={styles.tileHead}>
        <View style={[styles.smallIcon, { backgroundColor: TONES[tone].bg }]}>
          <Ionicons name={icon} size={13} color={TONES[tone].ink} />
        </View>
        <Text style={styles.kicker} numberOfLines={1}>{label}</Text>
      </View>
      <Text style={[styles.tileValue, compact && styles.tileValueCompact]}>
        {value}
        {unit ? <Text style={styles.unitSmall}> {unit}</Text> : null}
      </Text>
      {hint && !compact ? <Text style={styles.tiny} numberOfLines={1}>{hint}</Text> : null}
    </View>
  );
}

function SheetRow({ icon, tone, title, meta, onPress }) {
  return (
    <Pressable accessibilityRole="button" onPress={onPress} style={({ pressed }) => [styles.linkRow, pressed && { opacity: 0.7 }]}>
      <View style={[styles.rowIcon, { backgroundColor: TONES[tone].bg }]}>
        <Ionicons name={icon} size={16} color={TONES[tone].ink} />
      </View>
      <Text style={styles.rowTitle}>{title}</Text>
      {meta ? <Text style={styles.tiny}>{meta}</Text> : null}
      <Ionicons name="chevron-forward" size={16} color={ui.muted} />
    </Pressable>
  );
}

function Checklist({ readiness, steps }) {
  return (
    <>
      <Text style={styles.tiny}>
        {readiness?.canGeneratePlan
          ? 'Everything is ready. Your personal plan will use this assessment.'
          : 'These steps must be complete before a plan can be created.'}
      </Text>
      {steps.map((step) => (
        <View key={step.code} style={styles.checkRow}>
          <View style={[styles.check, step.done ? styles.checkDone : styles.checkOpen]}>
            <Ionicons name={step.done ? 'checkmark' : 'ellipse-outline'} size={13} color={step.done ? TONES.sage.ink : TONES.blush.ink} />
          </View>
          <View style={styles.rowText}>
            <Text style={styles.rowTitle}>{step.label}</Text>
            {step.message ? <Text style={styles.tiny}>{step.message}</Text> : null}
          </View>
        </View>
      ))}
    </>
  );
}

export default function NutritionAssessmentScreen() {
  const [loading, setLoading] = useState(true);
  const [calculating, setCalculating] = useState(false);
  const [recalculating, setRecalculating] = useState(false);
  // Display only: the Body & Nutrition Stats section starts collapsed.
  const [statsOpen, setStatsOpen] = useState(false);
  // FR-082. Set only by a successful recalculation that expired the previous plan.
  const [expiredPlan, setExpiredPlan] = useState(null);
  const [readiness, setReadiness] = useState(null);
  const [assessment, setAssessment] = useState(null);
  const [errorTitle, setErrorTitle] = useState(null);
  const [sheet, setSheet] = useState(null);

  const refresh = useCallback(async () => {
    setLoading(true);
    setErrorTitle(null);
    const session = await loadSession();
    if (!session?.accessToken) {
      router.replace('/sign-in');
      return;
    }

    const result = await getNutritionAssessmentReadiness(session.accessToken);
    if (result.unauthorized) {
      await clearSession();
      router.replace('/sign-in');
      return;
    }
    if (!result.ok) {
      setReadiness(null);
      setAssessment(null);
      setErrorTitle(result.title || 'Nutrition assessment is unavailable.');
      setLoading(false);
      return;
    }

    setReadiness(result.readiness);
    setAssessment(result.readiness.latestAssessment);
    setLoading(false);
  }, []);

  useFocusEffect(
    useCallback(() => {
      refresh();
    }, [refresh]),
  );

  const runCalculation = async ({ isRecalculation }) => {
    setErrorTitle(null);
    setExpiredPlan(null);
    if (isRecalculation) setRecalculating(true);
    else setCalculating(true);

    const session = await loadSession();
    if (!session?.accessToken) {
      router.replace('/sign-in');
      return;
    }

    const result = await calculateNutritionAssessment(session.accessToken);
    setCalculating(false);
    setRecalculating(false);

    if (result.unauthorized) {
      await clearSession();
      router.replace('/sign-in');
      return;
    }

    if (!result.ok) {
      if (result.missingFields?.length) {
        setReadiness({
          isReady: false,
          missingFields: result.missingFields.map((item) => ({
            field: item.field ?? item.Field ?? '',
            label: item.label ?? item.Label ?? '',
            message: item.message ?? item.Message ?? '',
          })),
          latestAssessment: assessment,
          requiresDietitianConsultationBeforeMealPlanning:
            readiness?.requiresDietitianConsultationBeforeMealPlanning ?? false,
          disclaimer: readiness?.disclaimer ?? '',
        });
        setErrorTitle(null);
        return;
      }
      setErrorTitle(result.title || 'The nutrition assessment could not be calculated.');
      return;
    }

    setAssessment(result.assessment);
    setExpiredPlan(result.expiredPlan ?? null);
    if (result.expiredPlan) {
      // The old plan's meal and drink reminders stop; the new plan's arrive after it is generated.
      syncPlanNotificationsForSession(session).catch(() => {});
    }
    setReadiness((current) =>
      current
        ? {
            ...current,
            isReady: true,
            missingFields: [],
            latestAssessment: result.assessment,
            requiresDietitianConsultationBeforeMealPlanning:
              result.assessment.requiresDietitianConsultationBeforeMealPlanning,
          }
        : current,
    );
  };

  const state = resolveNutritionAssessmentState({
    loading,
    calculating,
    recalculating,
    readiness,
    assessment,
    errorTitle,
  });

  // The dietitian-consultation banner is not shown here (2026-12-18); the plan checklist still
  // lists the pending dietitian review, and automatic planning stays paused (BR-004).
  const outdatedNotice = describeOutdatedNotice(assessment);
  const expiredNotice = expiredPlan || readiness?.expiredPlan || null;
  const planChecklist = readiness && !readiness.missingFields?.length ? buildPlanChecklist(readiness) : null;
  // FR-009: editing from the review returns here after saving.
  const editProfile = () => setSheet('edit');
  const editSection = (section) => {
    setSheet(null);
    router.push(profileSectionHref(section, RETURN_HERE));
  };
  // Missing details open only the section that holds them; spread over several, the full editor.
  const completeProfile = () => {
    const section = sectionForMissingFields(readiness?.missingFields);
    router.push(section ? profileSectionHref(section, RETURN_HERE) : '/profile/edit?returnTo=nutrition-assessment');
  };
  const recalculate = () => runCalculation({ isRecalculation: true });

  const { height } = useWindowDimensions();
  // Phone-sized screens (most phones are under 900 points tall) use the tighter tiles.
  const compact = height < 900;
  const macroGrams = MACROS.map((macro) => ({ ...macro, grams: Number(assessment?.[macro.key]) || 0 }));
  const macroKcal = macroGrams.map((macro) => macro.grams * macro.perGram);
  const chips = profileChips(assessment);
  const progress = checklistProgress(planChecklist);
  const shortDirection = firstSentence(assessment?.nutritionalDirection);
  const showingResult = state === NUTRITION_ASSESSMENT_STATES.SHOWING_RESULT && assessment;
  const estimateNote = assessment?.disclaimer
    || 'These values are estimates for general wellness planning, not medical or laboratory measurements.';

  return (
    <ScreenShell
      variant="modern"
      topTitle={<TopTitle>Nutrition</TopTitle>}
      disableContentScroll
      right={
        showingResult ? (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel="Edit profile"
            onPress={editProfile}
            hitSlop={6}
            style={({ pressed }) => [styles.editButton, pressed && { opacity: 0.8 }]}
          >
            <Ionicons name="pencil" size={16} color={ui.card} />
          </Pressable>
        ) : null
      }
    >
      {showingResult ? (
        // Results fit one screen; the longer parts open in a sheet.
        <ScrollView contentContainerStyle={styles.pageScroll} showsVerticalScrollIndicator={false}>
        <View style={[styles.page, compact && styles.pageCompact]}>
          <View style={styles.nutHero}>
            <Svg style={StyleSheet.absoluteFill} viewBox="0 0 360 120" preserveAspectRatio="none">
              <Defs>
                <LinearGradient id="nutHeroBg" x1="0" y1="0" x2="1" y2="1">
                  <Stop offset="0" stopColor="#E2EDD9" />
                  <Stop offset="0.6" stopColor="#F3F2E9" />
                  <Stop offset="1" stopColor="#F3ECDD" />
                </LinearGradient>
              </Defs>
              <Rect x="0" y="0" width="360" height="120" fill="url(#nutHeroBg)" />
            </Svg>
            <View style={styles.nutHeroTop}>
              <View style={styles.nutHeroText}>
                <Text style={styles.nutHeroTitle} accessibilityRole="header">
                  Your nutrition overview
                </Text>
                <Text style={styles.nutHeroSubtitle}>Small steps towards your daily goals.</Text>
              </View>
              <View style={styles.nutHeroIcons} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
                <View style={[styles.nutHeroBadge, { backgroundColor: 'rgba(255,255,255,0.85)' }]}>
                  <Ionicons name="leaf" size={12} color="#5E7F52" />
                </View>
                <View style={[styles.nutHeroBadge, { backgroundColor: '#ECE6F6' }]}>
                  <Ionicons name="water" size={12} color="#6B5C8E" />
                </View>
              </View>
            </View>
            <View style={styles.targetCard} accessible accessibilityLabel={`Your daily target: ${formatNumber(assessment.calorieTarget, 0)} kcal`}>
              <View style={styles.targetIcon}>
                <Ionicons name="flame" size={14} color={TONES.sand.ink} />
              </View>
              <Text style={styles.targetKicker}>Your daily target</Text>
              <Text style={[styles.big, compact && styles.bigCompact, styles.targetValue]}>
                {formatNumber(assessment.calorieTarget, 0)} <Text style={styles.unit}>kcal</Text>
              </Text>
            </View>
          </View>

          <View style={styles.macros} accessibilityLabel="Daily protein, carbs and fat">
            {macroGrams.map((macro) => (
              <View key={macro.key} style={[styles.macro, compact && styles.macroCompact, { backgroundColor: TONES[macro.tone].bg }]}>
                <Text style={styles.macroValue}>{formatNumber(macro.grams, 0)} g</Text>
                <Text style={[styles.macroLabel, { color: TONES[macro.tone].ink }]}>{macro.label}</Text>
              </View>
            ))}
          </View>

          <View style={styles.reminder} accessible accessibilityLabel="A little reminder. Consistency matters more than perfection. Small daily choices add up.">
            <View style={styles.reminderIcon}>
              <Ionicons name="leaf" size={14} color={TONES.sage.ink} />
            </View>
            <View style={{ flex: 1 }}>
              <Text style={styles.reminderTitle}>A little reminder</Text>
              <Text style={styles.reminderText}>Consistency matters more than perfection. Small daily choices add up.</Text>
            </View>
          </View>

          {expiredNotice ? (
            <View style={styles.outdated} accessibilityRole="alert">
              <Ionicons name="calendar-outline" size={18} color={TONES.sand.ink} />
              <View style={styles.rowText}>
                <Text style={styles.rowTitle}>Your previous meal plan has expired</Text>
                <Text style={styles.tiny}>{expiredNotice.message}</Text>
                <PillButton title="Generate new plan" onPress={() => router.push('/plan')} />
              </View>
            </View>
          ) : null}

          {outdatedNotice ? (
            <Pressable accessibilityRole="button" onPress={() => setSheet('plan')} style={styles.outdated}>
              <Ionicons name="alert-circle-outline" size={18} color={TONES.sand.ink} />
              <View style={styles.rowText}>
                <Text style={styles.rowTitle}>{outdatedNotice.title}</Text>
                <Text style={styles.tiny} numberOfLines={2}>{outdatedNotice.body}</Text>
              </View>
            </Pressable>
          ) : null}

          <View style={styles.statsBox}>
            <Pressable
              accessibilityRole="button"
              accessibilityState={{ expanded: statsOpen }}
              accessibilityLabel="Body & Nutrition Stats"
              onPress={() => setStatsOpen((open) => !open)}
              style={({ pressed }) => [styles.statsHead, pressed && { opacity: 0.7 }]}
            >
              <View style={[styles.navIcon, { backgroundColor: TONES.lavender.bg }]}>
                <Ionicons name="stats-chart-outline" size={15} color={TONES.lavender.ink} />
              </View>
              <View style={styles.rowText}>
                <Text style={styles.navTitle}>Body & Nutrition Stats</Text>
                {statsOpen ? null : <Text style={styles.navSub} numberOfLines={1}>BMI, water, resting and daily energy</Text>}
              </View>
              <Ionicons name={statsOpen ? 'chevron-up' : 'chevron-down'} size={18} color={ui.muted} />
            </Pressable>
            {statsOpen ? (
              <View style={styles.statsBody}>
                <StatGrid>
                  <StatTile compact={compact}
                    tone="lavender"
                    iconName="body-outline"
                    label={assessment.bmiCategory ? `BMI · ${assessment.bmiCategory}` : 'BMI'}
                    value={formatNumber(assessment.estimatedBmi, 1)}
                  />
                  <StatTile compact={compact}
                    tone="mist"
                    iconName="water-outline"
                    label="Water"
                    value={assessment.waterTargetMl != null ? formatNumber(assessment.waterTargetMl / 1000, 1) : null}
                    unit="L"
                  />
                  <StatTile compact={compact} tone="sand" iconName="bed-outline" label="Resting (BMR)" value={formatNumber(assessment.estimatedBmr, 0)} unit="kcal" />
                  <StatTile compact={compact} tone="sage" iconName="flash-outline" label="Daily (TDEE)" value={formatNumber(assessment.estimatedTdee, 0)} unit="kcal" />
                </StatGrid>
              </View>
            ) : null}
          </View>

          <View style={styles.rows}>
            {shortDirection ? (
              <NavRow
                iconName="sparkles-outline"
                tone="sage"
                title="Your direction"
                subtitle={shortDirection}
                onPress={() => setSheet('direction')}
              />
            ) : null}
            {planChecklist ? (
              <NavRow
                divider={Boolean(shortDirection)}
                iconName={readiness?.canGeneratePlan ? 'checkmark' : 'list-outline'}
                tone={readiness?.canGeneratePlan ? 'sage' : 'sand'}
                title={readiness?.canGeneratePlan ? 'Ready for your plan' : 'Before your plan'}
                subtitle={`${progress.done} of ${progress.total} done${chips.length ? ` · from your profile: ${chips.length} item${chips.length === 1 ? '' : 's'}` : ''}`}
                onPress={() => setSheet('plan')}
              />
            ) : (
              <NavRow
                divider={Boolean(shortDirection)}
                iconName="person-outline"
                tone="blush"
                title="From your profile"
                subtitle={chips.length ? `${chips.length} item${chips.length === 1 ? '' : 's'}` : 'None saved'}
                onPress={() => setSheet('profile')}
              />
            )}
          </View>

          {/* Any room the photo can't use goes here, so Recalculate sits just above the bottom bar. */}
          <View style={styles.pushDown} />
          {/* Room on the right for the floating assistant button. */}
          <View style={styles.recalc}>
            <SagePillButton title="Recalculate" loading={recalculating} disabled={recalculating} onPress={recalculate} />
          </View>
        </View>
        </ScrollView>
      ) : (
        // The other states (loading, missing details, ready, errors) can scroll.
        <ScrollView contentContainerStyle={styles.scrollContent}>

          {state === NUTRITION_ASSESSMENT_STATES.LOADING ? (
            <View style={styles.center}>
              <ActivityIndicator color={ui.ink} />
              <Text style={styles.muted}>Checking your profile…</Text>
            </View>
          ) : null}

          {state === NUTRITION_ASSESSMENT_STATES.ERROR ? <MessageBox kind="danger" title={errorTitle} /> : null}

          {state === NUTRITION_ASSESSMENT_STATES.MISSING_PROFILE ? (
            <Card title="A few details first">
              <Text style={styles.body}>
                Complete these fields before your targets can be calculated. No made-up values are used.
              </Text>
              {(readiness?.missingFields ?? []).map((field) => (
                <View key={field.field} style={styles.checkRow}>
                  <Ionicons name="alert-circle-outline" size={18} color={TONES.blush.ink} />
                  <View style={styles.rowText}>
                    <Text style={styles.rowTitle}>{field.label || field.field}</Text>
                    {field.message ? <Text style={styles.tiny}>{field.message}</Text> : null}
                  </View>
                </View>
              ))}
              <PillButton title="Complete profile" onPress={completeProfile} />
              <TextLinks>
                <TextLink title="Refresh" icon="refresh" onPress={refresh} />
              </TextLinks>
            </Card>
          ) : null}

          {state === NUTRITION_ASSESSMENT_STATES.READY_TO_CALCULATE ? (
            <>
              <View style={styles.hero}>
                <View style={styles.heroText}>
                  <Text style={styles.kicker}>Profile ready</Text>
                  <Text style={styles.heroTitle}>Get your daily targets</Text>
                  <Text style={styles.meta}>Calories, protein, carbs, fat and water from your saved profile.</Text>
                  <View style={styles.heroButton}>
                    <PillButton title="Generate assessment" loading={calculating} onPress={() => runCalculation({ isRecalculation: false })} />
                  </View>
                </View>
              </View>
              {planChecklist ? (
                <Card title="Before your personal plan">
                  <Checklist readiness={readiness} steps={planChecklist} />
                </Card>
              ) : null}
            </>
          ) : null}

          {(state === NUTRITION_ASSESSMENT_STATES.CALCULATING
            || state === NUTRITION_ASSESSMENT_STATES.RECALCULATING) ? (
            <View style={styles.center}>
              <ActivityIndicator color={ui.ink} />
              <Text style={styles.muted}>
                {state === NUTRITION_ASSESSMENT_STATES.RECALCULATING
                  ? 'Recalculating from your latest profile…'
                  : 'Calculating your nutrition assessment…'}
              </Text>
            </View>
          ) : null}

          {state === NUTRITION_ASSESSMENT_STATES.UNAVAILABLE ? (
            <MessageBox
              kind="warning"
              title="Nutrition assessment unavailable"
              errors={['Try refreshing after your profile is saved, or sign in again.']}
            />
          ) : null}

          <InfoNote title="How these are calculated" details={[HOW_CALCULATED, estimateNote]} />
        </ScrollView>
      )}

      <Modal visible={Boolean(sheet)} transparent statusBarTranslucent animationType="slide" onRequestClose={() => setSheet(null)}>
        <View style={styles.sheetWrap}>
          <Pressable style={styles.sheetBackdrop} onPress={() => setSheet(null)} accessibilityRole="button" accessibilityLabel="Close" />
          <View style={styles.sheet} accessibilityViewIsModal onAccessibilityEscape={() => setSheet(null)}>
            <View style={styles.sheetHandle} />
            <Text style={styles.sheetTitle}>{SHEET_TITLES[sheet] ?? ''}</Text>
            <ScrollView style={styles.sheetScroll} contentContainerStyle={styles.sheetContent} showsVerticalScrollIndicator={false}>
              {sheet === 'edit' ? (
                <View style={styles.group}>
                  {EDIT_SECTIONS.map((item, index) => (
                    <View key={item.key}>
                      {index ? <View style={styles.divider} /> : null}
                      <Pressable
                        accessibilityRole="button"
                        onPress={() => editSection(item.key)}
                        style={({ pressed }) => [styles.editRow, pressed && { opacity: 0.7 }]}
                      >
                        <View style={[styles.rowIcon, { backgroundColor: TONES[item.tone].bg }]}>
                          <Ionicons name={item.icon} size={16} color={TONES[item.tone].ink} />
                        </View>
                        <View style={styles.rowText}>
                          <Text style={styles.rowTitle}>{PROFILE_SECTIONS[item.key].title}</Text>
                          <Text style={styles.tiny} numberOfLines={2}>{PROFILE_SECTIONS[item.key].description}</Text>
                        </View>
                        <Ionicons name="chevron-forward" size={16} color={ui.muted} />
                      </Pressable>
                    </View>
                  ))}
                </View>
              ) : null}
              {sheet === 'direction' ? (
                <Text style={styles.bodyLarge}>{assessment?.nutritionalDirection}</Text>
              ) : null}
              {sheet === 'profile' ? (
                chips.length ? (
                  <>
                    <Text style={styles.tiny}>Shown as saved now. These are respected when your plan is created.</Text>
                    <View style={styles.chips}>
                      {chips.map((chip) => (
                        <View key={chip} style={styles.chip}>
                          <Text style={styles.chipText}>{chip}</Text>
                        </View>
                      ))}
                    </View>
                  </>
                ) : (
                  <Text style={styles.body}>No allergies, preferences, dislikes or medical conditions are saved on your profile.</Text>
                )
              ) : null}
              {sheet === 'plan' ? (
                <>
                  {outdatedNotice ? (
                    <Card style={styles.outdatedCard} title={outdatedNotice.title}>
                      <Text style={styles.body}>{outdatedNotice.body}</Text>
                      {outdatedNotice.lines.map((line) => (
                        <Text key={line} style={styles.changeLine}>• {line}</Text>
                      ))}
                    </Card>
                  ) : null}
                  {planChecklist ? <Checklist readiness={readiness} steps={planChecklist} /> : null}
                  {formatAssessmentWhen(assessment?.assessedAt) ? (
                    <Text style={styles.tiny}>Assessment calculated {formatAssessmentWhen(assessment.assessedAt)}</Text>
                  ) : null}
                  <InfoNote title="How these are calculated" details={[HOW_CALCULATED, estimateNote]} />
                </>
              ) : null}
            </ScrollView>
            {sheet === 'profile' ? <PillButton title="Edit food preferences" onPress={() => editSection('food')} /> : null}
          </View>
        </View>
      </Modal>
    </ScreenShell>
  );
}

const HOW_CALCULATED =
  'SmartNutrition estimates BMI, BMR, TDEE, calorie and macronutrient targets, and water needs from the adult profile information you already saved. Values are planning estimates, not medical measurements.';

// Same size, shape, text and states as the shared PillButton, in deep sage for this screen.
function SagePillButton({ title, onPress, loading = false, disabled = false }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: disabled || loading, busy: loading }}
      onPress={onPress}
      disabled={disabled || loading}
      style={({ pressed }) => [styles.sagePill, (disabled || loading) && { opacity: 0.5 }, pressed && { opacity: 0.85 }]}
    >
      {loading ? <ActivityIndicator color={ui.blushInk} /> : <Text style={styles.sagePillText}>{title}</Text>}
    </Pressable>
  );
}

// Compact navigation row for the results page: small tinted icon, one-line subtitle, chevron.
function NavRow({ iconName, tone, title, subtitle, onPress, divider = false }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={subtitle ? `${title}. ${subtitle}` : title}
      onPress={onPress}
      style={({ pressed }) => [styles.navRow, divider && styles.hLine, pressed && { opacity: 0.7 }]}
    >
      <View style={[styles.navIcon, { backgroundColor: TONES[tone].bg }]}>
        <Ionicons name={iconName} size={15} color={TONES[tone].ink} />
      </View>
      <View style={styles.rowText}>
        <Text style={styles.navTitle} numberOfLines={1}>{title}</Text>
        {subtitle ? <Text style={styles.navSub} numberOfLines={1}>{subtitle}</Text> : null}
      </View>
      <Ionicons name="chevron-forward" size={16} color={ui.muted} />
    </Pressable>
  );
}

const styles = StyleSheet.create({
  // ScreenShell keeps 64 px free under every bottom-bar page for the floating chat button; here
  // Recalculate leaves room beside that button instead, so most of that space is taken back.
  page: { flex: 1, gap: 10, paddingBottom: 8 },
  targetCard: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: 'rgba(255,255,255,0.88)', borderRadius: 14, paddingHorizontal: 10, paddingVertical: 6 },
  nutHero: { gap: 10, paddingHorizontal: 14, paddingTop: 12, paddingBottom: 12, borderRadius: 20, overflow: 'hidden', borderWidth: 1, borderColor: 'rgba(94,127,82,0.12)' },
  nutHeroBadge: { width: 24, height: 24, borderRadius: 8, alignItems: 'center', justifyContent: 'center' },
  nutHeroTop: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  nutHeroIcons: { flexDirection: 'row', gap: 4 },
  targetValue: { fontSize: 20, lineHeight: 26 },
  nutHeroText: { flex: 1, minWidth: 0, gap: 2 },
  nutHeroTitle: { fontFamily: font.bold, fontSize: 17, lineHeight: 22, color: ui.ink, letterSpacing: -0.3 },
  nutHeroSubtitle: { fontFamily: font.regular, fontSize: 12, lineHeight: 16, color: ui.inkSoft },
  targetIcon: { width: 26, height: 26, borderRadius: 9, alignItems: 'center', justifyContent: 'center', backgroundColor: '#F6EAD7' },
  targetKicker: { flex: 1, fontFamily: font.medium, fontSize: 12, color: ui.sageInk },
  bigCompact: { fontSize: 24 },
  // The photo takes the room left after the tiles, so Recalculate always sits above the bottom bar.
  pushDown: { flexGrow: 0.001 },
  reminder: { flexDirection: 'row', alignItems: 'center', gap: 10, marginBottom: 20, paddingVertical: 9, paddingHorizontal: 12, borderRadius: 16, backgroundColor: '#EEF4E8', borderWidth: 1, borderColor: 'rgba(94,127,82,0.12)' },
  reminderIcon: { width: 28, height: 28, borderRadius: 10, alignItems: 'center', justifyContent: 'center', backgroundColor: 'rgba(255,255,255,0.85)' },
  reminderTitle: { fontFamily: font.semibold, fontSize: 12, color: TONES.sage.ink },
  reminderText: { fontFamily: font.regular, fontSize: 12, lineHeight: 16, color: ui.inkSoft },
  macros: { flexDirection: 'row', gap: 8 },
  macro: { flex: 1, borderRadius: 16, paddingVertical: 10, alignItems: 'center' },
  macroCompact: { paddingVertical: 7 },
  macroValue: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  macroLabel: { fontFamily: font.medium, fontSize: 12 },
  hLine: { borderTopWidth: 1, borderTopColor: ui.line },
  pageScroll: { flexGrow: 1 },
  statsBox: { borderRadius: 18, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, overflow: 'hidden' },
  statsHead: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 11, paddingHorizontal: 14 },
  statsBody: { paddingHorizontal: 10, paddingBottom: 10 },
  rows: { borderRadius: 18, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, overflow: 'hidden' },
  navRow: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 11, paddingHorizontal: 14 },
  navIcon: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  navTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  navSub: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  recalc: { marginHorizontal: 33, marginTop: 6, marginBottom: 12 },
  sagePill: { minHeight: 52, borderRadius: 999, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 22, backgroundColor: ui.blush },
  sagePillText: { fontFamily: font.semibold, fontSize: 15, color: ui.blushInk },
  editButton: { width: 40, height: 40, borderRadius: 20, backgroundColor: ui.ink, alignItems: 'center', justifyContent: 'center' },
  scrollContent: { gap: 10, paddingBottom: 16 },
  pageCompact: { gap: 7 },
  center: { alignItems: 'center', gap: 12, paddingVertical: 40 },
  muted: { fontFamily: font.regular, fontSize: 14, color: ui.muted },
  hero: { flexDirection: 'row', alignItems: 'center', gap: 14, backgroundColor: ui.sage, borderRadius: 24, padding: 14 },
  heroCompact: { paddingVertical: 10 },
  heroText: { flex: 1, gap: 2 },
  heroTitle: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  heroButton: { marginTop: 8 },
  ringWrap: { width: 64, height: 64 },
  ringIcon: { ...StyleSheet.absoluteFillObject, alignItems: 'center', justifyContent: 'center' },
  kicker: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  big: { fontFamily: font.heavy, fontSize: 28, lineHeight: 34, color: ui.ink, letterSpacing: -0.5 },
  unit: { fontFamily: font.regular, fontSize: 14, color: ui.inkSoft, letterSpacing: 0 },
  unitSmall: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  meta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  direction: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink, marginTop: 4 },
  more: { fontFamily: font.semibold, color: ui.sageInk },
  tiny: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  stack: { flexDirection: 'row', height: 8, borderRadius: 4, overflow: 'hidden', marginVertical: 3 },
  outdated: { flexDirection: 'row', alignItems: 'center', gap: 10, backgroundColor: ui.sand, borderRadius: 18, padding: 12 },
  outdatedCard: { backgroundColor: ui.sand, borderWidth: 0 },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  tile: { width: '48%', flexGrow: 1, backgroundColor: ui.card, borderRadius: 18, borderWidth: 1, borderColor: ui.line, padding: 10, gap: 1 },
  tileCompact: { paddingVertical: 8 },
  tileHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  smallIcon: { width: 22, height: 22, borderRadius: 11, alignItems: 'center', justifyContent: 'center' },
  tileValue: { fontFamily: font.bold, fontSize: 19, color: ui.ink },
  tileValueCompact: { fontSize: 17 },
  group: { backgroundColor: ui.card, borderRadius: 18, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 12 },
  linkRow: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 10 },
  editRow: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 12 },
  rowIcon: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  rowText: { flex: 1, gap: 1 },
  rowTitle: { flex: 1, fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  divider: { height: 1, backgroundColor: ui.line },
  spacer: { flex: 1, minHeight: 4 },
  bottomRow: { flexDirection: 'row', gap: 10 },
  ghost: {
    flex: 1,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: 6,
    borderRadius: 999,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    paddingVertical: 13,
  },
  ghostCompact: { paddingVertical: 10 },
  ghostDark: { backgroundColor: ui.ink, borderColor: ui.ink },
  ghostText: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  ghostTextDark: { color: ui.card },
  card: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 14, gap: 8 },
  cardTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  body: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.inkSoft },
  bodyLarge: { fontFamily: font.regular, fontSize: 15, lineHeight: 23, color: ui.ink },
  changeLine: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  chip: { backgroundColor: ui.line, borderRadius: 999, paddingVertical: 6, paddingHorizontal: 12 },
  chipText: { fontFamily: font.medium, fontSize: 13, color: ui.ink },
  checkRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 10 },
  check: { width: 24, height: 24, borderRadius: 12, alignItems: 'center', justifyContent: 'center' },
  checkDone: { backgroundColor: ui.sage },
  checkOpen: { backgroundColor: ui.blush },
  sheetWrap: { flex: 1, justifyContent: 'flex-end' },
  sheetBackdrop: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: 'rgba(27,31,29,0.3)' },
  sheet: {
    gap: 12,
    backgroundColor: ui.page,
    borderTopLeftRadius: 24,
    borderTopRightRadius: 24,
    paddingHorizontal: 16,
    paddingTop: 8,
    paddingBottom: 28,
    maxHeight: '85%',
  },
  sheetHandle: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, backgroundColor: ui.lineStrong, marginBottom: 4 },
  sheetTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  sheetScroll: { flexGrow: 0, flexShrink: 1 },
  sheetContent: { gap: 12, paddingBottom: 8 },
});
