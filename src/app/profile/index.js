import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, AppState, Pressable, StyleSheet, Text, View } from 'react-native';
import { signIn } from '../../api/auth';
import { cancelDeletion, requestDeletion } from '../../api/deletion';
import { getProfileOptions } from '../../api/profile';
import { getSync } from '../../api/sync';
import { ChipList, InfoRow, Section } from '../../components/form';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { clearSession, loadSession, saveSession } from '../../session';
import { colors, radius } from '../../theme';

const labelOf = (choices, value) => choices?.find((choice) => choice.value === value)?.label ?? null;
const namesOf = (lookup, ids) =>
  (lookup ?? []).filter((item) => ids.includes(item.id)).map((item) => item.name);

function formatWhen(value) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '';
  return date.toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });
}

export default function Profile() {
  const [state, setState] = useState({ status: 'loading' });
  const [deleting, setDeleting] = useState(false);
  const [deletionPassword, setDeletionPassword] = useState('');
  const [confirmingDeletion, setConfirmingDeletion] = useState(false);
  const [deletionNotice, setDeletionNotice] = useState(null);
  const deletionReceived = useRef(false);

  const signOut = useCallback(async (expired = false) => {
    await clearSession();
    router.replace(expired ? '/sign-in?expired=1' : '/');
  }, []);

  const load = useCallback(async () => {
    const session = await loadSession();
    if (!session) {
      await signOut(true);
      return;
    }

    if (deletionReceived.current) return;

    setState((current) =>
      deletionReceived.current || current.status === 'deletion-received' || current.status === 'ready'
        ? current
        : { status: 'loading' },
    );
    const [syncResult, optionsResult] = await Promise.all([
      getSync(session.accessToken),
      getProfileOptions(session.accessToken),
    ]);

    if (syncResult.unauthorized || optionsResult.unauthorized) {
      if (!deletionReceived.current) await signOut(true);
      return;
    }

    setState((current) => {
      if (deletionReceived.current || current.status === 'deletion-received') return current;
      if (!syncResult.ok) return { status: 'error', message: syncResult };
      if (!syncResult.sync.profile) return { status: 'empty', session, account: syncResult.sync.account };
      if (!optionsResult.ok) return { status: 'error', message: optionsResult };
      return {
        status: 'ready',
        profile: syncResult.sync.profile,
        options: optionsResult.options,
        sync: syncResult.sync,
      };
    });
  }, [signOut]);

  const submitDeletion = useCallback(async (email) => {
    const session = await loadSession();
    if (!session) {
      await signOut(true);
      return;
    }

    setDeleting(true);
    setDeletionNotice(null);
    const signedIn = await signIn({ email, password: deletionPassword });
    if (!signedIn.ok || !signedIn.session) {
      setDeleting(false);
      setDeletionNotice(signedIn.ok ? { kind: 'warning', title: 'Sign in again to confirm account deletion.' } : signedIn);
      return;
    }

    await saveSession(signedIn.session);
    const result = await requestDeletion(signedIn.session.accessToken);
    setDeleting(false);
    setDeletionPassword('');

    if (result.unauthorized) {
      await signOut(true);
      return;
    }

    if (!result.ok) {
      setDeletionNotice(result);
      return;
    }

    deletionReceived.current = true;
    setConfirmingDeletion(false);
    setState({ status: 'deletion-received' });
  }, [deletionPassword, signOut]);

  const cancelDeletionRequest = useCallback(async () => {
    const session = await loadSession();
    if (!session) {
      await signOut(true);
      return;
    }

    setDeleting(true);
    setDeletionNotice(null);
    const result = await cancelDeletion(session.accessToken);
    setDeleting(false);
    if (result.unauthorized) {
      await signOut(true);
      return;
    }
    if (!result.ok) {
      setDeletionNotice(result);
      return;
    }

    setDeletionNotice({
      kind: 'success',
      title: 'The deletion request was cancelled. Your account stays active.',
    });
    await load();
  }, [load, signOut]);

  const confirmDeletion = useCallback(() => {
    setDeletionNotice(null);
    setConfirmingDeletion(true);
  }, []);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  useEffect(() => {
    const subscription = AppState.addEventListener('change', (next) => {
      if (next === 'active') load();
    });
    return () => subscription.remove();
  }, [load]);

  const signOutButton = (
    <Pressable
      onPress={() => signOut(false)}
      accessibilityRole="button"
      accessibilityLabel="Sign out"
      hitSlop={8}
      style={({ pressed }) => [styles.signOut, pressed && { opacity: 0.7 }]}
    >
      <Text style={styles.signOutText}>Sign out</Text>
    </Pressable>
  );

  if (state.status === 'loading') {
    return (
      <ScreenShell right={signOutButton}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell title="Your profile" right={signOutButton}>
        <MessageBox {...state.message} />
        <GhostButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  if (state.status === 'deletion-received') {
    return (
      <ScreenShell>
        <View style={styles.welcome}>
          <Text style={styles.welcomeEmoji}>🌿</Text>
          <Text style={styles.welcomeTitle} accessibilityRole="header">
            Deletion request received
          </Text>
          <Text style={styles.welcomeText}>
            Your deletion request was submitted successfully. Your account and personal data have not been deleted yet.
          </Text>
          <PrimaryButton title="Return to Welcome" onPress={() => signOut(false)} showArrow={false} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'empty') {
    const name = state.account?.fullName || state.session.user?.fullName;
    const firstName = name?.split(' ')[0];
    return (
      <ScreenShell right={signOutButton}>
        <View style={styles.welcome}>
          <Text style={styles.welcomeEmoji}>🥗</Text>
          <Text style={styles.welcomeTitle} accessibilityRole="header">
            {firstName ? `Hi ${firstName}, let's set up your profile` : "Let's set up your profile"}
          </Text>
          <Text style={styles.welcomeText}>
            Tell us a little about yourself so your nutrition assessment and meal plans fit you.
          </Text>
          <Text style={styles.welcomeText}>
            Anything you save stays on your account, so it appears when you sign in on another device.
          </Text>
          <PrimaryButton title="Set up profile" onPress={() => router.push('/profile/edit')} />
        </View>
      </ScreenShell>
    );
  }

  const { profile, options, sync } = state;
  const initial = profile.fullName?.trim()?.[0]?.toUpperCase() ?? '🙂';
  const budget =
    profile.dailyBudget != null ? `${Number(profile.dailyBudget).toLocaleString()} ${profile.budgetCurrency}` : null;

  return (
    <ScreenShell right={signOutButton}>
      <View style={styles.hero}>
        <View style={styles.avatar}>
          <Text style={styles.avatarText}>{initial}</Text>
        </View>
        <View style={styles.heroText}>
          <Text style={styles.name} accessibilityRole="header">
            {profile.fullName}
          </Text>
          <Text style={styles.email}>{profile.email}</Text>
        </View>
      </View>
      <PrimaryButton title="Edit profile" onPress={() => router.push('/profile/edit')} showArrow={false} />
      <GhostButton title="AI Assessment" onPress={() => router.push('/assessment')} tint={colors.lavender} />
      <Section icon="🔄" tint={colors.blue} title="On your account">
        <Text style={styles.muted}>
          This information is stored with your login. Signing in on another device shows the same account, profile, meal plan, progress, and tracking.
        </Text>
        <InfoRow
          label="Meal plan"
          value={
            sync.currentMealPlan
              ? `${sync.currentMealPlan.startDate} to ${sync.currentMealPlan.endDate}`
              : null
          }
        />
        <InfoRow
          label="Latest progress"
          value={
            sync.latestProgress
              ? `${sync.latestProgress.recordedOn}${sync.latestProgress.weightKg != null ? `, ${Number(sync.latestProgress.weightKg)} kg` : ''}`
              : null
          }
        />
        <InfoRow
          label="Tracking"
          value={`${sync.tracking.foodLogCount} meals, ${sync.tracking.waterLogCount} water, ${sync.tracking.activityLogCount} activity`}
        />
      </Section>

      {profile.requiresDietitianReview ? (
        <MessageBox
          kind="warning"
          title="A dietitian needs to review your medical conditions before automatic meal plans are created."
        />
      ) : null}

      <Section icon="👤" tint={colors.blue} title="About you">
        <InfoRow label="Age" value={profile.age != null ? `${profile.age} years` : null} />
        <InfoRow label="Gender" value={labelOf(options.genders, profile.gender)} />
        <InfoRow label="Height" value={profile.heightCm != null ? `${Number(profile.heightCm)} cm` : null} />
        <InfoRow label="Weight" value={profile.weightKg != null ? `${Number(profile.weightKg)} kg` : null} />
      </Section>

      <Section icon="🏃" tint={colors.green} title="Activity and goal">
        <InfoRow label="Activity level" value={labelOf(options.activityLevels, profile.activityLevel)} />
        <InfoRow label="Workout type" value={labelOf(options.workoutTypes, profile.workoutType)} />
        <InfoRow label="Goal" value={labelOf(options.goals, profile.goal)} />
      </Section>

      <Section icon="🍽️" tint={colors.peach} title="Food preferences">
        <ChipList label="Allergies" items={namesOf(options.allergens, profile.allergenIds)} tint={colors.pink} />
        <ChipList
          label="Dietary preferences"
          items={namesOf(options.dietaryPreferences, profile.dietaryPreferenceIds)}
          tint={colors.green}
        />
        <ChipList label="Favourite cuisines" items={namesOf(options.cuisines, profile.cuisineIds)} tint={colors.yellow} />
        <ChipList label="Foods you dislike" items={profile.foodDislikes} tint={colors.peach} />
      </Section>

      <Section icon="🗓️" tint={colors.lavender} title="Planning">
        <InfoRow label="Meals per day" value={profile.preferredMealsPerDay ? String(profile.preferredMealsPerDay) : null} />
        <InfoRow label="Daily budget" value={budget} />
        <InfoRow label="Time zone" value={profile.timeZone} />
        {profile.planningPreferences ? <Text style={styles.notes}>{profile.planningPreferences}</Text> : null}
      </Section>

      <Section icon="🩺" tint={colors.pink} title="Health">
        {profile.medicalConditions.length === 0 ? (
          <Text style={styles.muted}>No medical conditions recorded.</Text>
        ) : (
          profile.medicalConditions.map((condition) => (
            <View key={condition.name} style={styles.condition}>
              <Text style={styles.conditionName}>{condition.name}</Text>
              <View style={[styles.status, condition.reviewStatus === 'Reviewed' ? styles.statusDone : styles.statusPending]}>
                <Text style={styles.statusText}>
                  {condition.reviewStatus === 'Reviewed' ? 'Reviewed' : 'Awaiting review'}
                </Text>
              </View>
            </View>
          ))
        )}
      </Section>

      <Section icon="🗑️" tint={colors.pink} title="Delete account">
        {sync.deletionRequest ? (
          <>
            <MessageBox
              kind="warning"
              title={
                sync.deletionRequest.status === 'Pending' && sync.deletionRequest.scheduledDeletionAt
                  ? `This deletion request is pending. Your account and personal data have not been deleted yet. Your account stays active until ${formatWhen(sync.deletionRequest.scheduledDeletionAt)}.`
                  : 'This deletion request has not been processed. Your account and personal data have not been deleted yet.'
              }
            />
            <Text style={styles.notes}>Deletion requested {formatWhen(sync.deletionRequest.requestedAt)}.</Text>
            {sync.deletionRequest.status === 'Pending'
            || sync.deletionRequest.status === 'Unreviewed'
            || !sync.deletionRequest.status ? (
              <GhostButton
                title={deleting ? 'Cancelling…' : 'Cancel deletion'}
                onPress={cancelDeletionRequest}
                disabled={deleting}
                tint={colors.pink}
              />
            ) : null}
          </>
        ) : (
          <>
            <Text style={styles.muted}>
              You can ask for your account and personal data to be deleted. The request is saved with your login, so it appears on your other devices. Your information stays until a retention rule says what to remove.
            </Text>
            {confirmingDeletion ? (
              <View style={styles.confirmDeletion}>
                <Text style={styles.notes}>
                  Enter your password to confirm. It is checked with your login and is not stored. Your account stays active for 30 days, and you can cancel until processing starts.
                </Text>
                <Field
                  label="Password"
                  value={deletionPassword}
                  onChangeText={setDeletionPassword}
                  secureTextEntry
                  autoComplete="current-password"
                />
                <GhostButton title="Cancel" onPress={() => setConfirmingDeletion(false)} disabled={deleting} />
                <PrimaryButton
                  title={deleting ? 'Sending request…' : 'Confirm deletion'}
                  onPress={() => submitDeletion(profile.email)}
                  loading={deleting}
                  disabled={!deletionPassword}
                  showArrow={false}
                />
              </View>
            ) : (
              <GhostButton title="Request deletion" onPress={confirmDeletion} disabled={deleting} />
            )}
          </>
        )}
        {deletionNotice ? <MessageBox {...deletionNotice} /> : null}
      </Section>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: {
    paddingVertical: 80,
    alignItems: 'center',
  },
  signOut: {
    minHeight: 42,
    paddingHorizontal: 14,
    borderRadius: 14,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    alignItems: 'center',
    justifyContent: 'center',
  },
  signOutText: {
    fontSize: 13,
    fontWeight: '600',
    color: colors.text,
  },
  welcome: {
    backgroundColor: 'rgba(255,255,255,0.92)',
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 24,
    gap: 14,
    marginTop: 40,
  },
  welcomeEmoji: {
    fontSize: 40,
  },
  welcomeTitle: {
    fontSize: 24,
    fontWeight: '800',
    color: colors.text,
    letterSpacing: -0.5,
  },
  welcomeText: {
    fontSize: 15,
    lineHeight: 22,
    color: colors.muted,
    marginBottom: 6,
  },
  hero: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 14,
    marginTop: 4,
  },
  avatar: {
    width: 64,
    height: 64,
    borderRadius: radius.tile,
    backgroundColor: colors.yellow,
    alignItems: 'center',
    justifyContent: 'center',
  },
  avatarText: {
    fontSize: 26,
    fontWeight: '800',
    color: colors.text,
  },
  heroText: {
    flex: 1,
  },
  name: {
    fontSize: 24,
    fontWeight: '800',
    color: colors.text,
    letterSpacing: -0.5,
  },
  email: {
    fontSize: 14,
    color: colors.muted,
    marginTop: 2,
  },
  notes: {
    marginTop: 12,
    fontSize: 14,
    lineHeight: 20,
    color: colors.text,
  },
  confirmDeletion: {
    marginTop: 8,
    gap: 10,
  },
  muted: {
    fontSize: 14,
    color: colors.muted,
  },
  condition: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: 12,
    paddingVertical: 10,
    borderBottomWidth: 1,
    borderBottomColor: colors.border,
  },
  conditionName: {
    flex: 1,
    fontSize: 15,
    fontWeight: '600',
    color: colors.text,
  },
  status: {
    borderRadius: radius.pill,
    paddingHorizontal: 10,
    paddingVertical: 4,
  },
  statusPending: {
    backgroundColor: colors.yellow,
  },
  statusDone: {
    backgroundColor: colors.green,
  },
  statusText: {
    fontSize: 12,
    fontWeight: '600',
    color: colors.text,
  },
});
