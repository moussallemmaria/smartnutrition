import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, AppState, Pressable, StyleSheet, Text, View } from 'react-native';
import { signIn } from '../../api/auth';
import { cancelDeletion, requestDeletion } from '../../api/deletion';
import { getProfileOptions } from '../../api/profile';
import { getSync } from '../../api/sync';
import { ChipList, InfoRow, Section } from '../../components/form';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  canCancelDeletionRequest,
  describePendingDeletion,
  formatDeletionWhen,
  toDeletionRequestView,
} from '../../lib/deletionUi';
import { clearSession, loadSession, saveSession } from '../../session';
import { colors, radius } from '../../theme';

const labelOf = (choices, value) => choices?.find((choice) => choice.value === value)?.label ?? null;
const namesOf = (lookup, ids) =>
  (lookup ?? []).filter((item) => ids.includes(item.id)).map((item) => item.name);

function DeletionAccountSection({
  email,
  deletionRequest,
  confirmingDeletion,
  deletionPassword,
  setDeletionPassword,
  deleting,
  deletionNotice,
  onConfirmStart,
  onConfirmCancel,
  onSubmit,
  onCancelRequest,
}) {
  const pending = toDeletionRequestView(deletionRequest);
  const pendingMessage = describePendingDeletion(pending);

  return (
    <Section icon="🗑️" tint={colors.pink} title="Delete Account">
      {pending ? (
        <>
          {pendingMessage ? <MessageBox {...pendingMessage} /> : null}
          <InfoRow label="Status" value={pending.status || 'Pending'} />
          {pending.requestedAt ? (
            <InfoRow label="Requested" value={formatDeletionWhen(pending.requestedAt)} />
          ) : null}
          {pending.scheduledDeletionAt ? (
            <InfoRow label="Scheduled" value={formatDeletionWhen(pending.scheduledDeletionAt)} />
          ) : null}
          {canCancelDeletionRequest(pending.status) ? (
            <GhostButton
              title={deleting ? 'Cancelling…' : 'Cancel Deletion Request'}
              onPress={onCancelRequest}
              disabled={deleting}
              tint={colors.pink}
            />
          ) : (
            <Text style={styles.muted}>
              This deletion request can no longer be cancelled from the app.
            </Text>
          )}
        </>
      ) : (
        <>
          <Text style={styles.muted}>
            You can ask for your account and personal data to be deleted. The request is saved with your login, so it appears on your other devices. Your information stays until a retention rule says what to remove. Permanent deletion does not run while processing is disabled.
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
              <GhostButton title="Back" onPress={onConfirmCancel} disabled={deleting} />
              <PrimaryButton
                title={deleting ? 'Sending request…' : 'Confirm Delete Account'}
                onPress={() => onSubmit(email)}
                loading={deleting}
                disabled={!deletionPassword}
                showArrow={false}
              />
            </View>
          ) : (
            <GhostButton title="Delete Account" onPress={onConfirmStart} disabled={deleting} tint={colors.pink} />
          )}
        </>
      )}
      {deletionNotice ? <MessageBox {...deletionNotice} /> : null}
    </Section>
  );
}

export default function Profile() {
  const [state, setState] = useState({ status: 'loading' });
  const [deleting, setDeleting] = useState(false);
  const [deletionPassword, setDeletionPassword] = useState('');
  const [confirmingDeletion, setConfirmingDeletion] = useState(false);
  const [deletionNotice, setDeletionNotice] = useState(null);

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

    setState((current) => (current.status === 'ready' || current.status === 'empty' ? current : { status: 'loading' }));
    const [syncResult, optionsResult] = await Promise.all([
      getSync(session.accessToken),
      getProfileOptions(session.accessToken),
    ]);

    if (syncResult.unauthorized || optionsResult.unauthorized) {
      await signOut(true);
      return;
    }

    if (!syncResult.ok) {
      setState({ status: 'error', message: syncResult });
      return;
    }

    if (!syncResult.sync.profile) {
      setState({
        status: 'empty',
        session,
        account: syncResult.sync.account,
        sync: syncResult.sync,
      });
      return;
    }

    if (!optionsResult.ok) {
      setState({ status: 'error', message: optionsResult });
      return;
    }

    setState({
      status: 'ready',
      profile: syncResult.sync.profile,
      options: optionsResult.options,
      sync: syncResult.sync,
    });
  }, [signOut]);

  const applyDeletionRequest = useCallback((request) => {
    const view = toDeletionRequestView(request);
    setConfirmingDeletion(false);
    setDeletionPassword('');
    setState((current) => {
      if (current.status !== 'ready' && current.status !== 'empty') return current;
      return {
        ...current,
        sync: {
          ...(current.sync ?? {}),
          deletionRequest: view,
        },
      };
    });
  }, []);

  const submitDeletion = useCallback(async (email) => {
    const session = await loadSession();
    if (!session) {
      await signOut(true);
      return;
    }

    setDeleting(true);
    setDeletionNotice(null);
    // Backend requires a recent sign-in (iat) before creating a deletion request.
    const signedIn = await signIn({ email, password: deletionPassword });
    if (!signedIn.ok || !signedIn.session) {
      setDeleting(false);
      setDeletionNotice(
        signedIn.ok
          ? { kind: 'warning', title: 'Sign in again to confirm account deletion.' }
          : signedIn,
      );
      return;
    }

    await saveSession(signedIn.session);
    const result = await requestDeletion(signedIn.session.accessToken);
    setDeleting(false);

    if (result.unauthorized) {
      await signOut(true);
      return;
    }

    if (!result.ok) {
      setDeletionNotice(result);
      return;
    }

    applyDeletionRequest(result.request);
    setDeletionNotice({
      kind: 'success',
      title:
        'Deletion request received. Your account stays active, and you can cancel until processing starts. Nothing has been permanently deleted.',
    });
    await load();
  }, [applyDeletionRequest, deletionPassword, load, signOut]);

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

    setConfirmingDeletion(false);
    setDeletionPassword('');
    setState((current) => {
      if (current.status !== 'ready' && current.status !== 'empty') return current;
      return {
        ...current,
        sync: {
          ...(current.sync ?? {}),
          deletionRequest: null,
        },
      };
    });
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

  const deletionProps = {
    confirmingDeletion,
    deletionPassword,
    setDeletionPassword,
    deleting,
    deletionNotice,
    onConfirmStart: confirmDeletion,
    onConfirmCancel: () => setConfirmingDeletion(false),
    onSubmit: submitDeletion,
    onCancelRequest: cancelDeletionRequest,
  };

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

  if (state.status === 'empty') {
    const name = state.account?.fullName || state.session.user?.fullName;
    const firstName = name?.split(' ')[0];
    const email = state.account?.email || state.session.user?.email;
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
        <DeletionAccountSection
          email={email}
          deletionRequest={state.sync?.deletionRequest}
          {...deletionProps}
        />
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
      <GhostButton
        title="Nutrition Assessment"
        onPress={() => router.push('/nutrition-assessment')}
        tint={colors.green}
      />
      <GhostButton title="AI Assessment" onPress={() => router.push('/assessment')} tint={colors.lavender} />
      <GhostButton title="Comparison" onPress={() => router.push('/comparison')} tint={colors.peach} />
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

      <DeletionAccountSection
        email={profile.email}
        deletionRequest={sync.deletionRequest}
        {...deletionProps}
      />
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
