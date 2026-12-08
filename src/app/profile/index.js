import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, AppState, Modal, Pressable, StyleSheet, Text, View } from 'react-native';
import { signIn } from '../../api/auth';
import { cancelDeletion, requestDeletion } from '../../api/deletion';
import { getProfileOptions } from '../../api/profile';
import { getSubscription } from '../../api/subscription';
import { getSync } from '../../api/sync';
import { premiumExtras } from '../../lib/subscriptionUi';
import { ChipList, InfoRow, Section } from '../../components/form';
import { ScreenShell } from '../../components/ScreenShell';
import { InfoNote, MealRow } from '../../components/modern';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  canCancelDeletionRequest,
  describePendingDeletion,
  formatDeletionWhen,
  toDeletionRequestView,
} from '../../lib/deletionUi';
import { shouldReloadProfileOnAppState } from '../../lib/profileRefresh';
import { fetchAuthIdentities, unlinkAuthIdentity } from '../../api/auth';
import { AuthOAuthButtons, AuthOAuthUnavailableNote } from '../../components/AuthOAuthButtons';
import { getOAuthReadiness, refreshOAuthReadiness, runOAuthProvider } from '../../lib/oauthClient';
import { canUnlinkIdentity, normalizeIdentities } from '../../lib/oauthLinking';
import { loadSession, saveSession, signOutSession } from '../../session';
import { calmColors as colors, colors as classicColors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

const labelOf = (choices, value) => choices?.find((choice) => choice.value === value)?.label ?? null;
const namesOf = (lookup, ids) =>
  (lookup ?? []).filter((item) => ids.includes(item.id)).map((item) => item.name);

// FR-004. Sits apart at the very bottom of Profile. The confirmation dialog
// re-checks the password (the server requires a recent sign-in) and creates the
// deletion request; the server then permanently removes the Supabase login and
// associated data after the 30-day waiting period.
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
    <View style={styles.dangerZone}>
      <View style={styles.dangerDivider} />
      {pending ? (
        <View style={styles.pendingCard}>
          <Text style={styles.dangerTitle}>Account deletion requested</Text>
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
              title={deleting ? 'Cancelling…' : 'Cancel deletion request'}
              onPress={onCancelRequest}
              disabled={deleting}
            />
          ) : (
            <Text style={styles.muted}>
              This deletion request can no longer be cancelled from the app.
            </Text>
          )}
        </View>
      ) : (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Delete account"
          accessibilityHint="Opens a confirmation dialog"
          onPress={onConfirmStart}
          disabled={deleting}
          style={({ pressed }) => [styles.deleteButton, pressed && { opacity: 0.75 }]}
        >
          <Text style={styles.deleteButtonText}>🗑️  Delete account</Text>
        </Pressable>
      )}
      {deletionNotice && !confirmingDeletion ? <MessageBox {...deletionNotice} /> : null}

      <DeleteAccountDialog
        visible={confirmingDeletion && !pending}
        email={email}
        password={deletionPassword}
        setPassword={setDeletionPassword}
        deleting={deleting}
        notice={deletionNotice}
        onCancel={onConfirmCancel}
        onConfirm={onSubmit}
      />
    </View>
  );
}

function DeleteAccountDialog({ visible, email, password, setPassword, deleting, notice, onCancel, onConfirm }) {
  return (
    <Modal visible={visible} transparent animationType="fade" onRequestClose={deleting ? undefined : onCancel}>
      <View style={styles.dialogBackdrop}>
        <View style={styles.dialog} accessibilityViewIsModal accessibilityRole="alert">
          <View style={styles.dialogIcon}>
            <Text style={styles.dialogIconText}>⚠️</Text>
          </View>
          <Text style={styles.dialogTitle} accessibilityRole="header">
            Delete your account?
          </Text>
          <Text style={styles.dialogText}>
            Deleting your account is permanent. Your login, profile, assessments, photos, and all other
            SmartNutrition data will be removed and cannot be recovered.
          </Text>
          <Text style={styles.dialogText}>
            Deletion is scheduled 30 days after you confirm. Until then your account stays active and you can
            cancel the request from your profile.
          </Text>
          <Field
            label="Password"
            value={password}
            onChangeText={setPassword}
            secureTextEntry
            autoComplete="current-password"
            hint="Checked with your login to confirm it's you. It is not stored."
          />
          {notice ? <MessageBox {...notice} /> : null}
          <View style={styles.dialogActions}>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel="Delete my account"
              onPress={() => onConfirm(email)}
              disabled={!password || deleting}
              style={({ pressed }) => [
                styles.confirmDelete,
                (!password || deleting) && styles.confirmDeleteDisabled,
                pressed && { opacity: 0.85 },
              ]}
            >
              {deleting ? (
                <ActivityIndicator color={colors.white} />
              ) : (
                <Text style={styles.confirmDeleteText}>Delete my account</Text>
              )}
            </Pressable>
            <GhostButton title="Keep my account" onPress={onCancel} disabled={deleting} />
          </View>
        </View>
      </View>
    </Modal>
  );
}

export default function Profile() {
  const [state, setState] = useState({ status: 'loading' });
  const [deleting, setDeleting] = useState(false);
  const [deletionPassword, setDeletionPassword] = useState('');
  const [confirmingDeletion, setConfirmingDeletion] = useState(false);
  const [deletionNotice, setDeletionNotice] = useState(null);
  const focusedRef = useRef(false);
  const appStateRef = useRef(AppState.currentState);

  const [identities, setIdentities] = useState([]);
  const [linkBusy, setLinkBusy] = useState(false);
  const [linkNotice, setLinkNotice] = useState(null);
  const [oauthReadiness, setOauthReadiness] = useState(() => getOAuthReadiness());

  useEffect(() => {
    let cancelled = false;
    (async () => {
      const next = await refreshOAuthReadiness();
      if (!cancelled) setOauthReadiness(next);
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  const signOut = useCallback(async (expired = false) => {
    await signOutSession();
    router.replace(expired ? '/sign-in?expired=1' : '/welcome');
  }, []);

  const load = useCallback(async () => {
    const session = await loadSession();
    if (!session) {
      await signOut(true);
      return;
    }

    setState((current) => (current.status === 'ready' || current.status === 'empty' ? current : { status: 'loading' }));
    // FR-003: force-refresh sync whenever Profile gains focus (server is source of truth).
    const [syncResult, optionsResult, subscriptionResult, identitiesResult] = await Promise.all([
      getSync(session.accessToken, { force: true }),
      getProfileOptions(session.accessToken),
      getSubscription(session.accessToken),
      fetchAuthIdentities(session.accessToken),
    ]);

    if (syncResult.unauthorized || optionsResult.unauthorized || identitiesResult.unauthorized) {
      await signOut(true);
      return;
    }

    if (identitiesResult.ok) {
      setIdentities(normalizeIdentities(identitiesResult.identities));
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
      // Optional: the plan card is left out when it cannot be loaded.
      subscription: subscriptionResult.ok ? subscriptionResult.subscription : null,
    });
  }, [signOut]);

  const linkProvider = useCallback(
    async (provider) => {
      if (linkBusy) return;
      setLinkNotice(null);
      setLinkBusy(true);
      try {
        const session = await loadSession();
        if (!session?.user?.id) {
          await signOut(true);
          return;
        }
        const result = await runOAuthProvider({
          provider,
          mode: 'link',
          expectedUserId: session.user.id,
          accessToken: session.accessToken,
        });
        if (result.ok && result.session) {
          await saveSession(result.session);
          setLinkNotice({
            kind: 'success',
            title: 'Google is linked to this account.',
          });
          await load();
          return;
        }
        if (!result.cancelled) {
          setLinkNotice({
            kind: result.kind || 'danger',
            title: result.title || 'Linking could not be completed.',
          });
        }
      } finally {
        setLinkBusy(false);
      }
    },
    [linkBusy, load, signOut],
  );

  const unlinkProvider = useCallback(
    async (identity) => {
      if (linkBusy) return;
      const guard = canUnlinkIdentity(identities, identity.identityId || identity.id);
      if (!guard.ok) {
        setLinkNotice({
          kind: 'warning',
          title:
            guard.reason === 'only-usable-method'
              ? 'Keep at least one sign-in method on your account.'
              : 'That sign-in method could not be changed.',
        });
        return;
      }

      setLinkNotice(null);
      setLinkBusy(true);
      try {
        const session = await loadSession();
        if (!session?.accessToken) {
          await signOut(true);
          return;
        }
        const result = await unlinkAuthIdentity(session.accessToken, identity.identityId || identity.id);
        if (result.ok) {
          setLinkNotice({
            kind: 'success',
            title: `${String(identity.provider || 'Provider')} was unlinked.`,
          });
          await load();
          return;
        }
        setLinkNotice({
          kind: result.kind || 'danger',
          title: result.title || 'That sign-in method could not be unlinked.',
        });
      } finally {
        setLinkBusy(false);
      }
    },
    [identities, linkBusy, load, signOut],
  );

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

  // Navigate to Profile → always force-refresh. Leaving clears the focused flag so
  // AppState resume does not reload while another screen is showing.
  useFocusEffect(
    useCallback(() => {
      focusedRef.current = true;
      load();
      return () => {
        focusedRef.current = false;
      };
    }, [load]),
  );

  // Resume from background/inactive while Profile is still focused → one refresh.
  // Skip when already active (avoids duplicating the focus-effect load on mount).
  useEffect(() => {
    const subscription = AppState.addEventListener('change', (next) => {
      const previous = appStateRef.current;
      appStateRef.current = next;
      if (shouldReloadProfileOnAppState(previous, next, focusedRef.current)) {
        load();
      }
    });
    return () => subscription.remove();
  }, [load]);

  const signOutButton = (
    <Pressable
      onPress={() => signOut(false)}
      accessibilityRole="button"
      accessibilityLabel="Sign out"
      hitSlop={8}
      style={({ pressed }) => [signOutStyles.signOut, pressed && { opacity: 0.7 }]}
    >
      <Text style={signOutStyles.signOutText}>Sign out</Text>
    </Pressable>
  );

  const deletionProps = {
    confirmingDeletion,
    deletionPassword,
    setDeletionPassword,
    deleting,
    deletionNotice,
    onConfirmStart: confirmDeletion,
    onConfirmCancel: () => {
      setConfirmingDeletion(false);
      setDeletionPassword('');
      setDeletionNotice(null);
    },
    onSubmit: submitDeletion,
    onCancelRequest: cancelDeletionRequest,
  };

  if (state.status === 'loading') {
    return (
      <ScreenShell variant="modern" right={signOutButton}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" title="Your profile" right={signOutButton}>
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
      <ScreenShell variant="modern" right={signOutButton}>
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

  const { profile, options, sync, subscription } = state;
  const extras = premiumExtras(subscription);
  const initial = profile.fullName?.trim()?.[0]?.toUpperCase() ?? '🙂';
  const budget =
    profile.dailyBudget != null ? `${Number(profile.dailyBudget).toLocaleString()} ${profile.budgetCurrency}` : null;

  return (
    <ScreenShell variant="modern" right={signOutButton}>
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
      <View style={styles.rowList}>
        <MealRow iconName="water-outline" iconTone="mist" title="Water reminders" onPress={() => router.push('/water-reminders')} right={<Text style={styles.chevron}>›</Text>} />
        <MealRow iconName="walk-outline" iconTone="sage" title="Activity tracking" onPress={() => router.push('/activity-tracking')} right={<Text style={styles.chevron}>›</Text>} />
        <MealRow iconName="barbell-outline" iconTone="sand" title="Workout tracking" onPress={() => router.push('/workout-tracking')} right={<Text style={styles.chevron}>›</Text>} />
        <MealRow iconName="heart-outline" iconTone="blush" title="Favorites" onPress={() => router.push('/favorites')} right={<Text style={styles.chevron}>›</Text>} />
        <MealRow iconName="trending-up-outline" iconTone="sage" title="Progress Analytics" onPress={() => router.push('/progress')} right={<Text style={styles.chevron}>›</Text>} />
        <MealRow iconName="calendar-outline" iconTone="lavender" title="Weekly Nutrition Report" onPress={() => router.push('/weekly-report')} right={<Text style={styles.chevron}>›</Text>} />
        <MealRow iconName="sparkles-outline" iconTone="lavender" title="Replay App Introduction" onPress={() => router.push('/app-introduction?mode=replay')} right={<Text style={styles.chevron}>›</Text>} />
      </View>
      <Section icon="🔐" tint={colors.lavender} title="Sign-in methods">
        <InfoNote
          title="Link Google to this account only"
          details={[
            'SmartNutrition never merges accounts or moves meal plans between users. Matching verified emails may still be linked automatically by Supabase during Google sign-in. That is platform behavior, not an app merge.',
          ]}
        />
        {identities.length > 0 ? (
          identities.map((identity) => {
            const id = identity.identityId || identity.id;
            const canUnlink = canUnlinkIdentity(identities, id).ok;
            return (
              <View key={id} style={styles.identityRow}>
                <View style={{ flex: 1 }}>
                  <InfoRow label={identity.provider} value={identity.email || 'Connected'} />
                </View>
                {canUnlink ? (
                  <Pressable
                    accessibilityRole="button"
                    accessibilityLabel={`Unlink ${identity.provider}`}
                    disabled={linkBusy}
                    onPress={() => unlinkProvider(identity)}
                    style={styles.unlinkButton}
                  >
                    <Text style={styles.unlinkText}>Unlink</Text>
                  </Pressable>
                ) : null}
              </View>
            );
          })
        ) : (
          <Text style={styles.muted}>Email and password remain available on this account.</Text>
        )}
        {linkNotice ? <MessageBox {...linkNotice} /> : null}
        <AuthOAuthButtons
          readiness={oauthReadiness}
          mode="link"
          busy={linkBusy}
          linkedProviders={identities.map((row) => row.provider)}
          onGooglePress={() => linkProvider('google')}
        />
        <AuthOAuthUnavailableNote readiness={oauthReadiness} mode="link" />
      </Section>
      <Section icon="🔄" tint={colors.blue} title="On your account">
        <InfoNote
          title="Synced with your login"
          details={['Signing in on another device shows the same account, profile, meal plan, progress, and tracking.']}
        />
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

      {subscription ? (
        <Section icon={subscription.isPremium ? '⭐' : '🌱'} tint={colors.yellow} title="Your plan">
          <InfoRow label="Plan" value={subscription.isPremium ? 'Premium' : 'Free'} />
          {subscription.isPremium ? (
            <Text style={styles.muted}>
              You can change meals on any day of your plan, as often as you like, plus every other Premium feature.
            </Text>
          ) : (
            <>
              <Text style={styles.muted}>
                Your nutrition assessment and personal meal plan are included, with one free meal change a day.
                Premium adds:
              </Text>
              {extras.map((label) => (
                <Text key={label} style={styles.planExtra}>
                  • {label}
                </Text>
              ))}
              <Text style={styles.muted}>Premium can't be bought in the app yet.</Text>
            </>
          )}
          <View style={styles.rowList}>
            <MealRow iconName="chatbubble-ellipses-outline" iconTone="lavender" title="AI nutrition assistant" onPress={() => router.push('/assistant')} right={<Text style={styles.chevron}>›</Text>} />
            <MealRow iconName="medkit-outline" iconTone="mist" title="Find a dietitian" onPress={() => router.push('/dietitians')} right={<Text style={styles.chevron}>›</Text>} />
            <MealRow iconName="camera-outline" iconTone="blush" title="Food photo analysis" onPress={() => router.push('/food-photo')} right={<Text style={styles.chevron}>›</Text>} />
            <MealRow iconName="cart-outline" iconTone="sage" title="Grocery list" onPress={() => router.push('/grocery')} right={<Text style={styles.chevron}>›</Text>} />
            <MealRow iconName="storefront-outline" iconTone="sand" title="Restaurant recommendations" onPress={() => router.push('/restaurants')} right={<Text style={styles.chevron}>›</Text>} />
            <MealRow iconName="wallet-outline" iconTone="mist" title="Budget optimization" onPress={() => router.push('/budget')} right={<Text style={styles.chevron}>›</Text>} />
          </View>
        </Section>
      ) : null}

      <DeletionAccountSection
        email={profile.email}
        deletionRequest={sync.deletionRequest}
        {...deletionProps}
      />
    </ScreenShell>
  );
}

const styles = calmSheet({
  rowList: {
    gap: 8,
  },
  chevron: {
    fontSize: 22,
    color: colors.muted,
    paddingHorizontal: 4,
  },
  center: {
    paddingVertical: 80,
    alignItems: 'center',
  },
  welcome: {
    backgroundColor: colors.white,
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
  planExtra: {
    fontSize: 14,
    lineHeight: 21,
    color: colors.text,
  },
  dangerZone: {
    marginTop: 18,
    gap: 12,
  },
  dangerDivider: {
    height: 1,
    backgroundColor: colors.border,
    marginBottom: 6,
  },
  dangerTitle: {
    fontSize: 16,
    fontWeight: '700',
    color: colors.danger,
  },
  pendingCard: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.pink,
    padding: 18,
    gap: 10,
  },
  deleteButton: {
    alignSelf: 'center',
    minHeight: 44,
    paddingHorizontal: 22,
    borderRadius: radius.pill,
    backgroundColor: colors.pink,
    alignItems: 'center',
    justifyContent: 'center',
  },
  deleteButtonText: {
    fontSize: 14,
    fontWeight: '600',
    color: colors.danger,
  },
  dialogBackdrop: {
    flex: 1,
    backgroundColor: 'rgba(37,37,37,0.35)',
    alignItems: 'center',
    justifyContent: 'center',
    padding: 16,
  },
  dialog: {
    width: '100%',
    maxWidth: 420,
    backgroundColor: colors.background,
    borderRadius: radius.card,
    padding: 22,
    gap: 12,
  },
  dialogIcon: {
    width: 52,
    height: 52,
    borderRadius: radius.tile,
    backgroundColor: colors.pink,
    alignItems: 'center',
    justifyContent: 'center',
  },
  dialogIconText: {
    fontSize: 24,
  },
  dialogTitle: {
    fontSize: 22,
    fontWeight: '800',
    color: colors.text,
    letterSpacing: -0.4,
  },
  dialogText: {
    fontSize: 14,
    lineHeight: 21,
    color: colors.muted,
  },
  dialogActions: {
    gap: 10,
    marginTop: 4,
  },
  confirmDelete: {
    minHeight: 52,
    borderRadius: radius.input,
    backgroundColor: colors.danger,
    alignItems: 'center',
    justifyContent: 'center',
  },
  confirmDeleteDisabled: {
    opacity: 0.45,
  },
  confirmDeleteText: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.white,
  },
  identityRow: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 8,
  },
  unlinkButton: {
    paddingHorizontal: 10,
    paddingVertical: 8,
  },
  unlinkText: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.danger,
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

// The Sign out button keeps its original look (sign-in / sign-out are not part of the redesign).
const signOutStyles = StyleSheet.create({
  signOut: {
    minHeight: 42,
    paddingHorizontal: 14,
    borderRadius: 14,
    borderWidth: 1,
    borderColor: classicColors.border,
    backgroundColor: classicColors.white,
    alignItems: 'center',
    justifyContent: 'center',
  },
  signOutText: {
    fontSize: 13,
    fontWeight: '600',
    color: classicColors.text,
  },
});
