import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import {
  calculateNutritionAssessment,
  getNutritionAssessmentReadiness,
} from '../../api/nutritionAssessment';
import { ScreenShell } from '../../components/ScreenShell';
import { InfoNote, TextLink, TextLinks } from '../../components/modern';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  NUTRITION_ASSESSMENT_STATES,
  buildPlanChecklist,
  describeMedicalNotice,
  describeOutdatedNotice,
  formatAssessmentWhen,
  formatNumber,
  resolveNutritionAssessmentState,
} from '../../lib/nutritionAssessmentUi';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

function MetricCard({ tint, label, value, unit, hint }) {
  return (
    <View style={[styles.metricCard, { backgroundColor: tint }]}>
      <Text style={styles.metricLabel}>{label}</Text>
      <Text style={styles.metricValue}>
        {value}
        {unit ? <Text style={styles.metricUnit}> {unit}</Text> : null}
      </Text>
      {hint ? <Text style={styles.metricHint}>{hint}</Text> : null}
    </View>
  );
}

export default function NutritionAssessmentScreen() {
  const [loading, setLoading] = useState(true);
  const [calculating, setCalculating] = useState(false);
  const [recalculating, setRecalculating] = useState(false);
  const [readiness, setReadiness] = useState(null);
  const [assessment, setAssessment] = useState(null);
  const [errorTitle, setErrorTitle] = useState(null);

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

  const medicalNotice = describeMedicalNotice(assessment || readiness);
  const outdatedNotice = describeOutdatedNotice(assessment);
  const planChecklist = readiness && !readiness.missingFields?.length ? buildPlanChecklist(readiness) : null;
  // FR-009: editing from the review returns here after saving.
  const editProfile = () => router.push('/profile/edit?returnTo=nutrition-assessment');
  const recalculate = () => runCalculation({ isRecalculation: true });

  return (
    <ScreenShell variant="modern"
      title="Nutrition Assessment"
      subtitle="Personalized estimates from your profile"
      onBack={() => router.back()}
    >
      <InfoNote
        title="How these are calculated"
        details={[
          'SmartNutrition estimates BMI, BMR, TDEE, calorie and macronutrient targets, and water needs from the adult profile information you already saved. Values are planning estimates, not medical measurements.',
        ]}
      />

      {medicalNotice ? (
        <MessageBox
          kind={medicalNotice.kind}
          title={medicalNotice.title}
          errors={[medicalNotice.body]}
        />
      ) : null}

      {state === NUTRITION_ASSESSMENT_STATES.LOADING ? (
        <View style={styles.center}>
          <ActivityIndicator color={colors.focus} />
          <Text style={styles.muted}>Checking your profile…</Text>
        </View>
      ) : null}

      {state === NUTRITION_ASSESSMENT_STATES.ERROR ? (
        <MessageBox kind="danger" title={errorTitle} />
      ) : null}

      {state === NUTRITION_ASSESSMENT_STATES.MISSING_PROFILE ? (
        <View style={styles.panel}>
          <Text style={styles.panelTitle}>Required profile information</Text>
          <Text style={styles.muted}>
            Complete these fields before an assessment can be calculated. No invented personal values are used.
          </Text>
          {(readiness?.missingFields ?? []).map((field) => (
            <View key={field.field} style={styles.missingRow}>
              <Text style={styles.missingLabel}>{field.label || field.field}</Text>
              <Text style={styles.missingMessage}>{field.message}</Text>
            </View>
          ))}
          <PrimaryButton title="Complete profile" onPress={editProfile} />
          <GhostButton title="Refresh" onPress={refresh} tint={colors.blue} />
        </View>
      ) : null}

      {state === NUTRITION_ASSESSMENT_STATES.READY_TO_CALCULATE ? (
        <View style={styles.panel}>
          <Text style={styles.panelTitle}>Profile ready</Text>
          <Text style={styles.muted}>
            Your required profile fields are complete. Generate your initial personalized nutrition assessment.
          </Text>
          <PrimaryButton
            title="Generate assessment"
            loading={calculating}
            onPress={() => runCalculation({ isRecalculation: false })}
          />
        </View>
      ) : null}

      {(state === NUTRITION_ASSESSMENT_STATES.CALCULATING
        || state === NUTRITION_ASSESSMENT_STATES.RECALCULATING) ? (
        <View style={styles.center}>
          <ActivityIndicator color={colors.focus} />
          <Text style={styles.muted}>
            {state === NUTRITION_ASSESSMENT_STATES.RECALCULATING
              ? 'Recalculating from your latest profile…'
              : 'Calculating your nutrition assessment…'}
          </Text>
        </View>
      ) : null}

      {state === NUTRITION_ASSESSMENT_STATES.SHOWING_RESULT && assessment ? (
        <View style={styles.results}>
          <Text style={styles.panelTitle}>Your estimates</Text>
          {formatAssessmentWhen(assessment.assessedAt) ? (
            <Text style={styles.muted}>Calculated {formatAssessmentWhen(assessment.assessedAt)}</Text>
          ) : null}

          {outdatedNotice ? (
            <View style={styles.outdated} accessibilityRole="alert">
              <Text style={styles.outdatedTitle}>{outdatedNotice.title}</Text>
              <Text style={styles.body}>{outdatedNotice.body}</Text>
              {outdatedNotice.lines.map((line) => (
                <Text key={line} style={styles.changeLine}>• {line}</Text>
              ))}
              <PrimaryButton title="Recalculate now" loading={recalculating} onPress={recalculate} showArrow={false} />
            </View>
          ) : null}

          <View style={styles.metricGrid}>
            <MetricCard
              tint={colors.lavender}
              label="BMI"
              value={formatNumber(assessment.estimatedBmi, 1)}
              hint={assessment.bmiCategory}
            />
            <MetricCard
              tint={colors.blue}
              label="BMR"
              value={formatNumber(assessment.estimatedBmr, 0)}
              unit="kcal"
              hint={assessment.bmrEquation || 'Resting energy estimate'}
            />
            <MetricCard
              tint={colors.green}
              label="TDEE"
              value={formatNumber(assessment.estimatedTdee, 0)}
              unit="kcal"
              hint={
                assessment.activityFactor
                  ? `Activity factor ×${formatNumber(assessment.activityFactor, 3)}`
                  : 'Daily energy expenditure'
              }
            />
            <MetricCard
              tint={colors.peach}
              label="Daily calories"
              value={formatNumber(assessment.calorieTarget, 0)}
              unit="kcal"
              hint="Goal-adjusted target"
            />
          </View>

          <View style={[styles.panel, { backgroundColor: colors.yellow }]}>
            <Text style={styles.panelTitle}>Macronutrient targets</Text>
            <Text style={styles.macroLine}>Protein · {formatNumber(assessment.proteinTargetG, 1)} g</Text>
            <Text style={styles.macroLine}>Carbohydrates · {formatNumber(assessment.carbTargetG, 1)} g</Text>
            <Text style={styles.macroLine}>Fat · {formatNumber(assessment.fatTargetG, 1)} g</Text>
          </View>

          <MetricCard
            tint={colors.blue}
            label="Daily water"
            value={formatNumber(assessment.waterTargetMl, 0)}
            unit="ml"
            hint="Adult heuristic from body weight"
          />

          <View style={styles.panel}>
            <Text style={styles.panelTitle}>Recommended nutritional direction</Text>
            <Text style={styles.body}>{assessment.nutritionalDirection}</Text>
          </View>

          {(assessment.allergyNames?.length
            || assessment.dietaryPreferenceNames?.length
            || assessment.foodDislikes?.length
            || assessment.medicalConditionNames?.length) ? (
            <View style={styles.panel}>
              <Text style={styles.panelTitle}>From your current profile</Text>
              <Text style={styles.muted}>Shown as saved now. These are respected when your plan is created.</Text>
              {assessment.allergyNames?.length ? (
                <Text style={styles.body}>Allergies: {assessment.allergyNames.join(', ')}</Text>
              ) : null}
              {assessment.dietaryPreferenceNames?.length ? (
                <Text style={styles.body}>Preferences: {assessment.dietaryPreferenceNames.join(', ')}</Text>
              ) : null}
              {assessment.foodDislikes?.length ? (
                <Text style={styles.body}>Dislikes: {assessment.foodDislikes.join(', ')}</Text>
              ) : null}
              {assessment.medicalConditionNames?.length ? (
                <Text style={styles.body}>Medical conditions: {assessment.medicalConditionNames.join(', ')}</Text>
              ) : null}
            </View>
          ) : null}

          <InfoNote
            title="Estimates only, not a diagnosis"
            details={[
              assessment.disclaimer
                || 'These values are estimates for general wellness planning, not medical or laboratory measurements.',
            ]}
          />

          {outdatedNotice ? null : (
            <PrimaryButton title="Recalculate" loading={recalculating} onPress={recalculate} showArrow={false} />
          )}
          <TextLinks>
            <TextLink title="Edit profile" onPress={editProfile} />
            <TextLink title="AI body assessment" onPress={() => router.push('/assessment')} />
          </TextLinks>
        </View>
      ) : null}

      {planChecklist
        && (state === NUTRITION_ASSESSMENT_STATES.SHOWING_RESULT
          || state === NUTRITION_ASSESSMENT_STATES.READY_TO_CALCULATE) ? (
        <View style={[styles.panel, styles.checklist]}>
          <Text style={styles.panelTitle}>Before your personal plan</Text>
          <Text style={styles.muted}>
            {readiness.canGeneratePlan
              ? 'Everything is ready. Your personal plan will use this assessment.'
              : 'Review your assessment. These steps must be complete before a plan can be created.'}
          </Text>
          {planChecklist.map((step) => (
            <View key={step.code} style={styles.checkRow}>
              <Text style={[styles.checkMark, step.done ? styles.checkDone : styles.checkOpen]}>
                {step.done ? '✓' : '○'}
              </Text>
              <View style={styles.checkText}>
                <Text style={styles.checkLabel}>{step.label}</Text>
                {step.message ? <Text style={styles.missingMessage}>{step.message}</Text> : null}
              </View>
            </View>
          ))}
        </View>
      ) : null}

      {state === NUTRITION_ASSESSMENT_STATES.UNAVAILABLE ? (
        <MessageBox
          kind="warning"
          title="Nutrition assessment unavailable"
          errors={['Try refreshing after your profile is saved, or sign in again.']}
        />
      ) : null}
    </ScreenShell>
  );
}

const styles = calmSheet({
  lead: {
    color: colors.muted,
    fontSize: 15,
    lineHeight: 22,
    marginBottom: 16,
  },
  center: {
    alignItems: 'center',
    gap: 12,
    paddingVertical: 28,
  },
  muted: {
    color: colors.muted,
    fontSize: 14,
    lineHeight: 20,
  },
  panel: {
    backgroundColor: colors.white,
    borderColor: colors.border,
    borderRadius: radius.card,
    borderWidth: 1,
    gap: 10,
    marginBottom: 14,
    padding: 18,
  },
  panelTitle: {
    color: colors.text,
    fontSize: 18,
    fontWeight: '700',
  },
  missingRow: {
    borderLeftColor: colors.pink,
    borderLeftWidth: 3,
    gap: 2,
    paddingLeft: 10,
  },
  missingLabel: {
    color: colors.text,
    fontSize: 15,
    fontWeight: '600',
  },
  missingMessage: {
    color: colors.muted,
    fontSize: 14,
  },
  results: {
    gap: 4,
  },
  metricGrid: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 10,
    marginVertical: 10,
  },
  metricCard: {
    borderRadius: radius.tile,
    flexGrow: 1,
    minWidth: '46%',
    padding: 16,
  },
  metricLabel: {
    color: colors.muted,
    fontSize: 13,
    fontWeight: '600',
    marginBottom: 6,
    textTransform: 'uppercase',
  },
  metricValue: {
    color: colors.text,
    fontSize: 28,
    fontWeight: '700',
  },
  metricUnit: {
    color: colors.muted,
    fontSize: 14,
    fontWeight: '500',
  },
  metricHint: {
    color: colors.muted,
    fontSize: 12,
    marginTop: 6,
  },
  macroLine: {
    color: colors.text,
    fontSize: 16,
    fontWeight: '600',
  },
  body: {
    color: colors.text,
    fontSize: 15,
    lineHeight: 22,
  },
  outdated: {
    backgroundColor: colors.yellow,
    borderRadius: radius.card,
    gap: 8,
    marginVertical: 10,
    padding: 18,
  },
  outdatedTitle: {
    color: colors.warning,
    fontSize: 17,
    fontWeight: '700',
  },
  changeLine: {
    color: colors.text,
    fontSize: 15,
    fontWeight: '600',
  },
  checklist: {
    marginTop: 14,
  },
  checkRow: {
    alignItems: 'flex-start',
    flexDirection: 'row',
    gap: 10,
  },
  checkMark: {
    borderRadius: radius.pill,
    fontSize: 14,
    fontWeight: '700',
    height: 24,
    lineHeight: 24,
    overflow: 'hidden',
    textAlign: 'center',
    width: 24,
  },
  checkDone: {
    backgroundColor: colors.green,
    color: colors.success,
  },
  checkOpen: {
    backgroundColor: colors.pink,
    color: colors.danger,
  },
  checkText: {
    flex: 1,
    gap: 2,
  },
  checkLabel: {
    color: colors.text,
    fontSize: 15,
    fontWeight: '600',
  },
});
