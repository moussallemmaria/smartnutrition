import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getDietitianApplicationStatus, submitDietitianApplication } from '../../api/dietitianApplications';
import { ModeToggle } from '../../components/ModeToggle';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { clearApplicationDraft, loadApplicationDraft } from '../../lib/dietitianApplicationDraftStore';
import { LIMITS, MESSAGES, applicationRows, statusView, validateApplication } from '../../lib/dietitianApplicationUi';
import { clearSession, loadSession, signOutSession } from '../../session';
import { colors, radius } from '../../theme';

const EMPTY = { fullName: '', specialization: '', languages: '', offersOnline: false, offersInPerson: false, professionalDescription: '' };
const MESSAGE_KIND = { info: 'success', success: 'success', warning: 'warning', danger: 'danger' };

/**
 * FR-076 the signed-in applicant's dietitian application: Pending Review, Approved, or Rejected with the reason, and
 * the form to send (or, after a rejection, send again) the professional details. Shows only the caller's own
 * application; the server decides the state.
 */
export default function DietitianApplicationScreen() {
  const [state, setState] = useState({ loading: true, status: null, error: null });
  const [form, setForm] = useState(EMPTY);
  const [errors, setErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [busy, setBusy] = useState(false);
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await getDietitianApplicationStatus(session.accessToken);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (result.ok && result.value.canApply) {
      const draft = await loadApplicationDraft(session.user?.email);
      const previous = result.value.application;
      const source = draft || previous;
      setForm((current) => (current !== EMPTY ? current : {
        ...EMPTY,
        fullName: source?.fullName || session.user?.fullName || '',
        specialization: source?.specialization || '',
        languages: (source?.languages || []).join(', '),
        offersOnline: source?.offersOnline === true,
        offersInPerson: source?.offersInPerson === true,
        professionalDescription: source?.professionalDescription || '',
      }));
    }
    setState({ loading: false, status: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const set = (key) => (value) => setForm((current) => ({ ...current, [key]: value }));

  const submit = async () => {
    if (busy) return;
    const checked = validateApplication(form);
    setErrors(checked.errors);
    setMessage(null);
    if (!checked.ok) return;
    setBusy(true);
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      const result = await submitDietitianApplication(session.accessToken, checked.payload);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setErrors(result.fieldErrors || {});
        setMessage({ kind: result.kind || 'danger', title: result.title, errors: result.errors });
        if (result.conflict) await load();
        return;
      }
      await clearApplicationDraft();
      setState({ loading: false, status: result.value, error: null });
      setMessage({ kind: 'success', title: 'Your application was sent for review.' });
    } finally {
      setBusy(false);
    }
  };

  const signOut = async () => {
    await signOutSession();
    router.replace('/welcome');
  };

  const status = state.status;
  const view = status ? statusView(status) : null;
  const application = status?.application;

  return (
    <ScreenShell title="Dietitian application">
      {state.loading && !status ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading your application" /> : null}
      {state.error ? (
        <>
          <MessageBox kind={state.error.kind || 'danger'} title={state.error.title || MESSAGES.loadFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {message ? <MessageBox kind={message.kind} title={message.title} errors={message.errors} /> : null}

      {view ? (
        <View style={[styles.card, styles.cardHighlighted]} accessible accessibilityLabel={`${view.title}. ${view.body || ''}`}>
          <Text style={styles.statusTitle} accessibilityRole="header">{view.title}</Text>
          {view.body ? <Text style={styles.detail}>{view.body}</Text> : null}
        </View>
      ) : null}

      {view?.key === 'approved' || status?.accountState === 'DietitianAccount' ? (
        <PrimaryButton title="Open dietitian workspace" onPress={() => router.replace('/home')} />
      ) : null}

      {application && application.status !== 'Approved' ? (
        <>
          <Text style={styles.section}>{application.status === 'Rejected' ? 'Your last application' : 'Your application'}</Text>
          <View style={styles.card}>
            {applicationRows(application).map(([label, value]) => (
              <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
                <Text style={styles.lineLabel}>{label}</Text>
                <Text style={styles.lineValue}>{value}</Text>
              </View>
            ))}
          </View>
        </>
      ) : null}

      {status?.canApply ? (
        <>
          <Text style={styles.section}>{application ? 'Apply again' : 'Your professional details'}</Text>
          <Field label="Full name" value={form.fullName} onChangeText={set('fullName')} error={errors.fullName}
            autoCapitalize="words" maxLength={LIMITS.nameMax} editable={!busy} />
          <Field label="Specialization" value={form.specialization} onChangeText={set('specialization')} error={errors.specialization}
            placeholder="Clinical nutrition" maxLength={LIMITS.specializationMax} editable={!busy} />
          <Field label="Languages" value={form.languages} onChangeText={set('languages')} error={errors.languages}
            hint="Separate languages with commas, for example: English, Arabic." editable={!busy} />
          <Text style={styles.subhead}>Visit modes</Text>
          <View style={styles.toggles}>
            <ModeToggle label="Online" value={form.offersOnline} onChange={set('offersOnline')} disabled={busy} />
            <ModeToggle label="In person" value={form.offersInPerson} onChange={set('offersInPerson')} disabled={busy} />
          </View>
          {errors.modes ? <Text style={styles.error}>{errors.modes}</Text> : null}
          <Field label="Professional description (optional)" value={form.professionalDescription}
            onChangeText={set('professionalDescription')} error={errors.professionalDescription}
            multiline maxLength={LIMITS.descriptionMax} editable={!busy} />
          <PrimaryButton title="Send application" onPress={submit} loading={busy} disabled={busy} />
        </>
      ) : null}

      {status?.accountState === 'RegularAccount' ? (
        <GhostButton title="Back to Home" onPress={() => router.replace('/home')} />
      ) : null}
      {view && MESSAGE_KIND[view.tone] && status?.accountState !== 'RegularAccount' ? (
        <GhostButton title="Refresh status" onPress={load} disabled={state.loading} />
      ) : null}
      {status?.accountState !== 'RegularAccount' ? <GhostButton title="Sign out" onPress={signOut} /> : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  section: { fontSize: 16, fontWeight: '700', color: colors.text, marginTop: 16, marginBottom: 8 },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  statusTitle: { fontSize: 18, fontWeight: '700', color: colors.text },
  detail: { fontSize: 14, lineHeight: 20, color: colors.muted },
  error: { fontSize: 13, color: colors.warning },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  cardHighlighted: { borderColor: colors.focus },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 0, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  toggles: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 6 },
});
