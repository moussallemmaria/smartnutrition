import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import {
  answerPlanningQuestion,
  completePlanningQuestionnaire,
  generateNextAdaptivePlan,
  getPlanningQuestionnaire,
  getPlanningReviewStatus,
} from '../../api/adaptivePlan';
import { Chip, IconBadge, InfoNote, MealRow, PillButton, TextLink, TextLinks } from '../../components/modern';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox } from '../../components/ui';
import {
  adaptationChip,
  answerSummary,
  appendSuggestion,
  choiceLabel,
  cleanPrompt,
  firstOpenStep,
  missingRequired,
  questionLook,
  stepAfter,
  mealsPerDayChoices,
  canRefreshAssessment,
  stepBefore,
  summarizeGeneratedPlan,
} from '../../lib/adaptivePlanUi';
import { calculateNutritionAssessment } from '../../api/nutritionAssessment';
import { getProfile, getProfileOptions, saveProfile } from '../../api/profile';
import { formFromProfile, requestFromForm } from '../../profileForm';
import { clearSession, loadSession } from '../../session';
import { font, ui, uiRadius } from '../../theme';

// FR-052–FR-055. Planning review, one question per screen:
// welcome → questions (tap a choice to save and continue; optional text questions can be
// saved or skipped) → review your answers → "Create my plan" (completes the questionnaire
// and generates the next plan) → plan ready.
const MEAL_ICONS = {
  Breakfast: 'cafe-outline',
  Lunch: 'leaf-outline',
  Dinner: 'restaurant-outline',
  Snack: 'nutrition-outline',
  Drink: 'water-outline',
};
const MEAL_TONES = { Breakfast: 'sand', Lunch: 'sage', Dinner: 'lavender', Snack: 'blush', Drink: 'mist' };

function formatEndDate(iso) {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(iso ?? ''));
  if (!match) return null;
  return new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3])).toLocaleDateString('en-US', {
    month: 'short',
    day: 'numeric',
  });
}

export default function PlanningReviewScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [step, setStep] = useState('welcome');
  const [busy, setBusy] = useState(false);
  const [pendingChoice, setPendingChoice] = useState(null);
  const [draft, setDraft] = useState('');
  const [notice, setNotice] = useState(null);
  // "No, change it" on keep_meal_pattern asks for the new meals per day (2026-12-21).
  const [mealsPick, setMealsPick] = useState(null);
  const [newMeals, setNewMeals] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const backHome = () => (router.canGoBack() ? router.back() : router.replace('/home'));

  // Moving to a step also loads that question's saved text into the box.
  const goTo = (nextStep, questionnaire) => {
    setNotice(null);
    setMealsPick(null);
    setStep(nextStep);
    const question = typeof nextStep === 'number' ? questionnaire?.questions?.[nextStep] : null;
    setDraft(question?.answerText || '');
  };

  const load = useCallback(async () => {
    const session = await loadSession();
    if (!session) {
      router.replace('/sign-in?expired=1');
      return;
    }
    setState({ status: 'loading' });
    setNotice(null);

    const reviewResult = await getPlanningReviewStatus(session.accessToken);
    if (reviewResult.unauthorized) {
      await expired();
      return;
    }
    if (!reviewResult.ok) {
      setState({ status: 'error', message: reviewResult });
      return;
    }
    if (!reviewResult.review.reviewRequired) {
      setState({ status: 'clear', session, review: reviewResult.review });
      return;
    }

    const questionnaireResult = await getPlanningQuestionnaire(session.accessToken);
    if (questionnaireResult.unauthorized) {
      await expired();
      return;
    }
    if (!questionnaireResult.ok) {
      setState({ status: 'error', message: questionnaireResult });
      return;
    }
    const questionnaire = questionnaireResult.questionnaire;
    setState({ status: 'ready', session, review: reviewResult.review, questionnaire });
    // Already finished earlier: go straight to the review with "Create my plan".
    setStep(questionnaire.completed ? 'review' : 'welcome');
    setDraft('');
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const saveAnswer = async (index, value) => {
    if (state.status !== 'ready' || busy) return;
    const question = state.questionnaire.questions[index];
    if (!question) return;
    setBusy(true);
    setNotice(null);
    const result = await answerPlanningQuestion(state.session.accessToken, question.questionCode, value);
    setBusy(false);
    setPendingChoice(null);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setState((current) => ({ ...current, questionnaire: result.questionnaire }));
    if (question.questionCode === 'keep_meal_pattern' && String(value).toLowerCase() === 'no') {
      await openMealsPick(index);
      return;
    }
    goTo(stepAfter(index, result.questionnaire), result.questionnaire);
  };

  // Loads the profile and its meals-per-day range for the follow-up question.
  const openMealsPick = async (index) => {
    setBusy(true);
    const [profileResult, optionsResult] = await Promise.all([
      getProfile(state.session.accessToken, { force: true }),
      getProfileOptions(state.session.accessToken),
    ]);
    setBusy(false);
    if (profileResult.unauthorized || optionsResult.unauthorized) {
      await expired();
      return;
    }
    if (!profileResult.ok || !optionsResult.ok) {
      setNotice(profileResult.ok ? optionsResult : profileResult);
      return;
    }
    setMealsPick({
      index,
      profile: profileResult.profile,
      choices: mealsPerDayChoices(optionsResult.options, profileResult.profile.preferredMealsPerDay),
    });
  };

  // Saves the new meals per day on the profile; the next plan is built from it.
  const chooseMeals = async (meals) => {
    if (!mealsPick || busy) return;
    setBusy(true);
    setPendingChoice(meals);
    setNotice(null);
    const form = { ...formFromProfile(mealsPick.profile), preferredMealsPerDay: meals };
    const result = await saveProfile(state.session.accessToken, requestFromForm(form));
    setBusy(false);
    setPendingChoice(null);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setNewMeals(meals);
    goTo(stepAfter(mealsPick.index, state.questionnaire), state.questionnaire);
  };

  const chooseOption = (index, value) => {
    setPendingChoice(value);
    saveAnswer(index, value);
  };

  // Optional questions: move on without saving anything.
  const skip = (index) => goTo(stepAfter(index, state.questionnaire), state.questionnaire);

  const createPlan = async () => {
    if (state.status !== 'ready' || busy) return;
    const { session } = state;
    setBusy(true);
    setNotice(null);
    if (!state.questionnaire.completed) {
      const completed = await completePlanningQuestionnaire(session.accessToken);
      if (completed.unauthorized) {
        setBusy(false);
        await expired();
        return;
      }
      if (!completed.ok) {
        setBusy(false);
        setNotice(completed);
        return;
      }
      setState((current) => ({ ...current, questionnaire: completed.questionnaire }));
    }
    setState((current) => ({ ...current, status: 'building' }));
    let result = await generateNextAdaptivePlan(session.accessToken);
    // The profile changed since the last assessment (for example a new weight): update the
    // assessment from the current profile and try once more.
    if (!result.ok && canRefreshAssessment(result.blockerCodes)) {
      const refreshed = await calculateNutritionAssessment(session.accessToken);
      if (refreshed.unauthorized) {
        setBusy(false);
        await expired();
        return;
      }
      result = refreshed.ok ? await generateNextAdaptivePlan(session.accessToken) : refreshed;
    }
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setState((current) => ({ ...current, status: 'ready' }));
      setNotice(result);
      return;
    }
    setState({ status: 'generated', session, result: result.result });
  };

  if (state.status === 'loading') {
    return (
      <ScreenShell variant="modern" onBack={backHome}>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" title="Planning review" onBack={backHome}>
        <MessageBox {...state.message} />
        <PillButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  if (state.status === 'clear') {
    return (
      <ScreenShell variant="modern" onBack={() => router.replace('/home')}>
        <View style={styles.hero}>
          <IconBadge iconName="checkmark-circle-outline" tone="sage" size={64} />
          <Text style={styles.heroTitle}>You're all set</Text>
          <Text style={styles.heroBody}>
            Your meal plan is still running. Home will remind you when it's time to plan the next one.
          </Text>
        </View>
        <PillButton title="Back to Home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  if (state.status === 'building') {
    return (
      <ScreenShell variant="modern">
        <View style={styles.hero}>
          <ActivityIndicator size="large" color={ui.sageInk} />
          <Text style={styles.heroTitle}>Building your plan…</Text>
          <Text style={styles.heroBody}>Choosing meals that fit your targets, preferences and answers.</Text>
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'generated') {
    const summary = summarizeGeneratedPlan(state.result.plan);
    return (
      <ScreenShell variant="modern" onBack={() => router.replace('/home')}>
        <View style={styles.hero}>
          <View style={styles.doneCircle}>
            <Ionicons name="checkmark" size={36} color={ui.card} />
          </View>
          <Text style={styles.heroTitle}>
            {summary ? `Your ${summary.dayCount}-day plan is ready` : 'Your next plan is ready'}
          </Text>
          {summary ? <Text style={styles.heroBody}>{summary.range}</Text> : null}
        </View>

        {summary?.firstDay?.length ? (
          <>
            <Text style={styles.sectionTitle}>Day 1</Text>
            <View style={styles.list}>
              {summary.firstDay.map((slot) => (
                <MealRow
                  key={slot.label}
                  iconName={MEAL_ICONS[slot.label] ?? 'restaurant-outline'}
                  iconTone={MEAL_TONES[slot.label] ?? 'sage'}
                  title={slot.label}
                  subtitle={
                    slot.name
                      ? `${slot.name}${slot.optionCount > 1 ? ` · +${slot.optionCount - 1} more` : ''}`
                      : 'No option yet'
                  }
                />
              ))}
            </View>
          </>
        ) : null}

        {state.result.adaptationReasons?.length ? (
          <InfoNote title="What changed in this plan" details={state.result.adaptationReasons} />
        ) : null}

        <PillButton title="Open my plan" onPress={() => router.replace('/plan')} />
        <TextLinks>
          <TextLink title="Back to Home" onPress={() => router.replace('/home')} />
        </TextLinks>
      </ScreenShell>
    );
  }

  // ---- ready: welcome, a question, or the review ----
  const { questionnaire, review } = state;
  const questions = questionnaire.questions;
  const total = questions.length;

  if (step === 'welcome') {
    const ended = formatEndDate(review.previousPlanEndDate);
    const chip = adaptationChip(questionnaire.access);
    return (
      <ScreenShell variant="modern" onBack={backHome}>
        <View style={styles.hero}>
          <IconBadge iconName="sparkles-outline" tone="sage" size={64} />
          <Text style={styles.heroTitle}>Let's plan what's next</Text>
          <Text style={styles.heroBody}>
            {ended ? `Your plan ended on ${ended}. ` : 'Your planning period has ended. '}
            {total} quick question{total === 1 ? '' : 's'} so your next plan fits you better. About 1 minute.
          </Text>
          {chip ? <Chip label={chip} tone="lavender" /> : null}
        </View>
        {questionnaire.adaptationReasonsPreview?.length ? (
          <InfoNote title="What your next plan will use" details={questionnaire.adaptationReasonsPreview} />
        ) : null}
        <PillButton title="Start" onPress={() => goTo(firstOpenStep(questionnaire), questionnaire)} />
        <TextLinks>
          <TextLink title="Not now" icon={null} onPress={backHome} />
        </TextLinks>
      </ScreenShell>
    );
  }

  if (step === 'review') {
    const missing = missingRequired(questionnaire);
    const locked = questionnaire.completed;
    return (
      <ScreenShell variant="modern" onBack={locked ? backHome : () => goTo(stepBefore('review', questionnaire), questionnaire)}>
        <Progress done={total} total={total} />
        <Text style={styles.pageTitle}>Check your answers</Text>
        <Text style={styles.pageBody}>
          {locked ? 'Your answers are saved.' : 'Tap an answer to change it.'}
        </Text>
        <View style={styles.list}>
          {questions.map((question, index) => (
            <MealRow
              key={question.questionCode}
              iconName={questionLook(question.questionCode).iconName}
              iconTone={!question.required && !question.answerText ? 'white' : 'sage'}
              title={
                question.questionCode === 'keep_meal_pattern' && newMeals && String(question.answerText).toLowerCase() === 'no'
                  ? `Change to ${newMeals} meals a day`
                  : answerSummary(question)
              }
              subtitle={cleanPrompt(question.prompt)}
              onPress={locked ? undefined : () => goTo(index, questionnaire)}
              right={locked ? null : <Ionicons name="create-outline" size={18} color={ui.faint} />}
            />
          ))}
        </View>
        {missing.length ? (
          <MessageBox kind="warning" title="Answer the questions marked “Not answered yet” first." />
        ) : null}
        {notice ? <MessageBox kind={notice.kind} title={notice.title} errors={notice.errors} /> : null}
        {notice?.blockerCodes?.includes('ProfileIncomplete') ? (
          <TextLinks>
            <TextLink title="Complete my profile" onPress={() => router.push('/profile')} />
          </TextLinks>
        ) : null}
        <PillButton title="Create my plan" onPress={createPlan} loading={busy} disabled={missing.length > 0} />
      </ScreenShell>
    );
  }

  const index = typeof step === 'number' ? step : 0;
  const question = questions[index];
  if (!question) {
    return (
      <ScreenShell variant="modern" onBack={backHome}>
        <PillButton title="Review answers" onPress={() => goTo('review', questionnaire)} />
      </ScreenShell>
    );
  }
  const look = questionLook(question.questionCode);

  if (mealsPick && mealsPick.index === index) {
    return (
      <ScreenShell variant="modern" onBack={() => setMealsPick(null)}>
        <Progress done={index} total={total} />
        <View style={styles.questionHead}>
          <Text style={styles.counter}>
            Question {index + 1} of {total}
          </Text>
        </View>
        <IconBadge iconName={look.iconName} tone="sage" size={48} />
        <Text style={styles.prompt} accessibilityRole="header">
          How many meals a day would you like?
        </Text>
        <View style={styles.list}>
          {mealsPick.choices.map((choice) => {
            const saving = busy && pendingChoice === choice.value;
            return (
              <Pressable
                key={choice.value}
                accessibilityRole="radio"
                accessibilityState={{ selected: choice.current, disabled: busy }}
                accessibilityLabel={choice.label}
                disabled={busy}
                onPress={() => chooseMeals(choice.value)}
                style={({ pressed }) => [styles.choice, pressed && { opacity: 0.85 }]}
              >
                <Text style={styles.choiceText}>
                  {choice.label}
                  {choice.current ? '  · now' : ''}
                </Text>
                {saving ? (
                  <ActivityIndicator color={ui.ink} />
                ) : (
                  <View style={styles.radio} />
                )}
              </Pressable>
            );
          })}
        </View>
        <Text style={styles.pageBody}>Saved to your profile and used for your next plan.</Text>
        {notice ? <MessageBox kind={notice.kind} title={notice.title} errors={notice.errors} /> : null}
      </ScreenShell>
    );
  }
  const isChoice = question.inputType === 'choice' && Array.isArray(question.choices);
  const optional = !question.required;

  return (
    <ScreenShell variant="modern" onBack={() => goTo(stepBefore(index, questionnaire), questionnaire)}>
      <Progress done={index} total={total} />
      <View style={styles.questionHead}>
        <Text style={styles.counter}>
          Question {index + 1} of {total}
        </Text>
        {optional ? <Chip label="Optional" tone="white" /> : null}
      </View>
      <IconBadge iconName={look.iconName} tone="sage" size={48} />
      <Text style={styles.prompt} accessibilityRole="header">
        {cleanPrompt(question.prompt)}
      </Text>

      {isChoice ? (
        <View style={styles.list}>
          {question.choices.map((choice) => {
            const saved = String(question.answerText ?? '') === String(choice);
            const saving = busy && pendingChoice === choice;
            return (
              <Pressable
                key={choice}
                accessibilityRole="radio"
                accessibilityState={{ selected: saved, disabled: busy }}
                accessibilityLabel={choiceLabel(question.questionCode, choice)}
                disabled={busy}
                onPress={() => chooseOption(index, choice)}
                style={({ pressed }) => [styles.choice, saved && styles.choiceOn, pressed && { opacity: 0.85 }]}
              >
                <Text style={[styles.choiceText, saved && styles.choiceTextOn]}>
                  {choiceLabel(question.questionCode, choice)}
                </Text>
                {saving ? (
                  <ActivityIndicator color={saved ? ui.card : ui.ink} />
                ) : (
                  <View style={[styles.radio, saved && styles.radioOn]}>
                    {saved ? <Ionicons name="checkmark" size={14} color={ui.ink} /> : null}
                  </View>
                )}
              </Pressable>
            );
          })}
        </View>
      ) : (
        <>
          <TextInput
            style={styles.input}
            value={draft}
            onChangeText={setDraft}
            placeholder="Type your answer"
            placeholderTextColor={ui.faint}
            editable={!busy}
            multiline
            maxLength={500}
            accessibilityLabel={cleanPrompt(question.prompt)}
          />
          {look.suggestions?.length ? (
            <View style={styles.suggestions}>
              {look.suggestions.map((suggestion) => (
                <Pressable
                  key={suggestion}
                  accessibilityRole="button"
                  accessibilityLabel={`Add ${suggestion}`}
                  disabled={busy}
                  onPress={() => setDraft((value) => appendSuggestion(value, suggestion))}
                  style={({ pressed }) => [styles.suggestion, pressed && { opacity: 0.8 }]}
                >
                  <Ionicons name="add" size={14} color={ui.sageInk} />
                  <Text style={styles.suggestionText}>{suggestion}</Text>
                </Pressable>
              ))}
            </View>
          ) : null}
          <PillButton
            title="Save and continue"
            onPress={() => saveAnswer(index, draft.trim())}
            loading={busy}
            disabled={!draft.trim()}
          />
          {optional ? (
            <TextLinks>
              <TextLink title="Skip this question" onPress={() => skip(index)} disabled={busy} />
            </TextLinks>
          ) : null}
        </>
      )}

      {notice ? <MessageBox kind={notice.kind} title={notice.title} errors={notice.errors} /> : null}
    </ScreenShell>
  );
}

// Thin segmented progress bar for the questions.
function Progress({ done, total }) {
  return (
    <View style={styles.progress} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
      {Array.from({ length: total }, (_, index) => (
        <View key={index} style={[styles.segment, index < done && styles.segmentDone, index === done && styles.segmentNow]} />
      ))}
    </View>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center' },
  hero: { alignItems: 'center', gap: 12, paddingTop: 24, paddingBottom: 8 },
  heroTitle: { fontFamily: font.heavy, fontSize: 26, color: ui.ink, letterSpacing: -0.6, textAlign: 'center' },
  heroBody: { fontFamily: font.regular, fontSize: 15, lineHeight: 22, color: ui.muted, textAlign: 'center' },
  doneCircle: {
    width: 72,
    height: 72,
    borderRadius: 36,
    backgroundColor: ui.sageInk,
    alignItems: 'center',
    justifyContent: 'center',
  },
  sectionTitle: { fontFamily: font.bold, fontSize: 17, color: ui.ink, marginTop: 4 },
  pageTitle: { fontFamily: font.heavy, fontSize: 26, color: ui.ink, letterSpacing: -0.6 },
  pageBody: { fontFamily: font.regular, fontSize: 14, color: ui.muted, marginTop: -6 },
  list: { gap: 8 },
  progress: { flexDirection: 'row', gap: 4 },
  segment: { flex: 1, height: 5, borderRadius: 3, backgroundColor: ui.line },
  segmentDone: { backgroundColor: ui.sageInk },
  segmentNow: { backgroundColor: ui.sageTrack },
  questionHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 6 },
  counter: { fontFamily: font.medium, fontSize: 13, color: ui.muted },
  prompt: { fontFamily: font.bold, fontSize: 22, lineHeight: 29, color: ui.ink, letterSpacing: -0.3 },
  choice: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: 12,
    minHeight: 58,
    paddingHorizontal: 18,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
  },
  choiceOn: { backgroundColor: ui.ink, borderColor: ui.ink },
  choiceText: { flex: 1, fontFamily: font.semibold, fontSize: 16, color: ui.ink },
  choiceTextOn: { color: ui.card },
  radio: {
    width: 24,
    height: 24,
    borderRadius: 12,
    borderWidth: 1.5,
    borderColor: ui.lineStrong,
    alignItems: 'center',
    justifyContent: 'center',
  },
  radioOn: { backgroundColor: ui.card, borderColor: ui.card },
  input: {
    minHeight: 110,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    borderColor: ui.lineStrong,
    backgroundColor: ui.card,
    paddingHorizontal: 16,
    paddingTop: 14,
    paddingBottom: 14,
    fontFamily: font.regular,
    fontSize: 15,
    color: ui.ink,
    textAlignVertical: 'top',
  },
  suggestions: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  suggestion: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 4,
    paddingHorizontal: 12,
    paddingVertical: 7,
    borderRadius: uiRadius.pill,
    backgroundColor: ui.sage,
  },
  suggestionText: { fontFamily: font.medium, fontSize: 13, color: ui.sageInk },
});
