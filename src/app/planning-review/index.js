import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, TextInput, View } from 'react-native';
import {
  answerPlanningQuestion,
  completePlanningQuestionnaire,
  generateNextAdaptivePlan,
  getPlanningQuestionnaire,
  getPlanningReviewStatus,
} from '../../api/adaptivePlan';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { describeAdaptationLevel, summarizeGeneratedPlan } from '../../lib/adaptivePlanUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function PlanningReviewScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [busy, setBusy] = useState(false);
  const [draft, setDraft] = useState('');
  const [notice, setNotice] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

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

    const current = questionnaireResult.questionnaire.questions[questionnaireResult.questionnaire.currentIndex];
    setDraft(current?.answerText || '');
    setState({
      status: 'ready',
      session,
      review: reviewResult.review,
      questionnaire: questionnaireResult.questionnaire,
    });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const saveAnswer = async () => {
    if (state.status !== 'ready' || busy) return;
    const question = state.questionnaire.questions[state.questionnaire.currentIndex];
    if (!question) return;
    setBusy(true);
    setNotice(null);
    const result = await answerPlanningQuestion(state.session.accessToken, question.questionCode, draft);
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    const next = result.questionnaire.questions[result.questionnaire.currentIndex];
    setDraft(next?.answerText || '');
    setState((current) => ({ ...current, questionnaire: result.questionnaire }));
  };

  const finishQuestionnaire = async () => {
    if (state.status !== 'ready' || busy) return;
    setBusy(true);
    setNotice(null);
    const result = await completePlanningQuestionnaire(state.session.accessToken);
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setState((current) => ({
      ...current,
      questionnaire: result.questionnaire,
      review: {
        ...current.review,
        questionnaireCompleted: true,
        canGenerate: true,
        message: 'Your questionnaire is complete. Generate your next adaptive meal plan to continue.',
      },
    }));
  };

  const generate = async () => {
    if (busy) return;
    setBusy(true);
    setNotice(null);
    const result = await generateNextAdaptivePlan(state.session.accessToken);
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setState({
      status: 'generated',
      session: state.session,
      result: result.result,
    });
  };

  if (state.status === 'loading') {
    return (
      <ScreenShell title="Planning review">
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell title="Planning review">
        <MessageBox {...state.message} />
        <GhostButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  if (state.status === 'clear') {
    return (
      <ScreenShell title="Planning review" onBack={() => router.replace('/home')}>
        <Text style={styles.lede}>You do not need a planning review right now.</Text>
        <Text style={styles.meta}>{describeAdaptationLevel(state.review.access)}</Text>
        <PrimaryButton title="Back to Today" onPress={() => router.replace('/home')} showArrow={false} />
        <GhostButton title="Open profile" onPress={() => router.push('/profile')} />
      </ScreenShell>
    );
  }

  if (state.status === 'generated') {
    const summary = summarizeGeneratedPlan(state.result.plan);
    return (
      <ScreenShell title="Next plan ready" onBack={() => router.replace('/plan')}>
        <MessageBox
          kind="success"
          title={`Your ${state.result.adaptationLevel.toLowerCase()} adaptive plan is ready.`}
          errors={state.result.adaptationReasons}
        />
        {summary ? (
          <View style={styles.card}>
            <Text style={styles.cardTitle}>
              {summary.dayCount} days · {summary.range}
            </Text>
            <Text style={styles.meta}>Day 1</Text>
            {summary.firstDay.map((slot) => (
              <Text key={slot.label} style={styles.lede}>
                {slot.label}: {slot.name ?? 'No option'}
                {slot.optionCount > 1 ? ` (+${slot.optionCount - 1} more option${slot.optionCount === 2 ? '' : 's'})` : ''}
              </Text>
            ))}
          </View>
        ) : null}
        <PrimaryButton title="Open my plan" onPress={() => router.replace('/plan')} showArrow={false} />
      </ScreenShell>
    );
  }

  const { questionnaire, review } = state;
  const question = questionnaire.questions[questionnaire.currentIndex];
  const requiredLeft = questionnaire.questions.filter((item) => item.required && !item.answerText).length;

  return (
    <ScreenShell title="Planning review">
      <Text style={styles.lede}>
        Your planning period has ended. Answer the next-plan questions, then generate your adaptive meal plan.
      </Text>
      <Text style={styles.meta}>{describeAdaptationLevel(questionnaire.access)}</Text>
      {review.message ? <MessageBox kind="warning" title={review.message} /> : null}
      {notice ? <MessageBox kind={notice.kind} title={notice.title} errors={notice.errors} /> : null}

      {questionnaire.adaptationReasonsPreview?.length ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>What the next plan will use</Text>
          {questionnaire.adaptationReasonsPreview.map((reason) => (
            <Text key={reason} style={styles.reason}>
              {reason}
            </Text>
          ))}
        </View>
      ) : null}

      {!questionnaire.completed && question ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>
            Question {questionnaire.currentIndex + 1} of {questionnaire.questions.length}
          </Text>
          <Text style={styles.prompt}>{question.prompt}</Text>
          {question.inputType === 'choice' && question.choices ? (
            <View style={styles.choices}>
              {question.choices.map((choice) => (
                <GhostButton
                  key={choice}
                  title={choice}
                  onPress={() => setDraft(choice)}
                  disabled={busy}
                />
              ))}
            </View>
          ) : (
            <TextInput
              style={styles.input}
              value={draft}
              onChangeText={setDraft}
              placeholder="Type your answer"
              editable={!busy}
              multiline
            />
          )}
          <Text style={styles.meta}>Selected: {draft || '—'}</Text>
          <PrimaryButton title={busy ? 'Saving…' : 'Save answer'} onPress={saveAnswer} disabled={busy} showArrow={false} />
        </View>
      ) : null}

      {!questionnaire.completed ? (
        <PrimaryButton
          title={busy ? 'Working…' : 'Finish questionnaire'}
          onPress={finishQuestionnaire}
          disabled={busy || requiredLeft > 0}
          showArrow={false}
        />
      ) : (
        <PrimaryButton
          title={busy ? 'Generating…' : 'Generate next adaptive plan'}
          onPress={generate}
          disabled={busy}
          showArrow={false}
        />
      )}

      <GhostButton title="Open profile & settings" onPress={() => router.push('/profile')} />
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center' },
  lede: { color: colors.muted, fontSize: 15, lineHeight: 22 },
  meta: { color: colors.buttonText, fontSize: 14, fontWeight: '600' },
  card: {
    backgroundColor: 'rgba(255,255,255,0.92)',
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    gap: 10,
  },
  cardTitle: { fontSize: 17, fontWeight: '800', color: colors.text },
  prompt: { fontSize: 15, color: colors.text, lineHeight: 22 },
  reason: { fontSize: 13, color: colors.muted, lineHeight: 18 },
  choices: { gap: 8 },
  input: {
    minHeight: 80,
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    padding: 12,
    color: colors.text,
    textAlignVertical: 'top',
  },
});
