import Ionicons from '@expo/vector-icons/Ionicons';
import { getConsultationPrice } from '../../api/consultationPrice';
import { listDietitianAppointments } from '../../api/appointments';
import { listDietitianAvailability } from '../../api/dietitianAvailability';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, AppState, Modal, Pressable, StyleSheet, Text, View } from 'react-native';
import { revokeSession, signIn } from '../../api/auth';
import { cancelDeletion, requestDeletion } from '../../api/deletion';
import { listManagedClinics } from '../../api/clinicAdmin';
import { getPlatformFeeSchedule } from '../../api/platformFees';
import { listDietitianClients } from '../../api/dietitianClients';
import { getProfileOptions } from '../../api/profile';
import { getSubscription } from '../../api/subscription';
import { getSync } from '../../api/sync';
import { ChipList, InfoRow, Section } from '../../components/form';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, CalmRow, PhotoHero, SoftNote, StatGrid, StatTile } from '../../components/calmPage';
import { FoldRow, IconBadge, InfoNote, RowGroup, TextLink, TextLinks, Tile, TileLabel } from '../../components/modern';

import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  canCancelDeletionRequest,
  describePendingDeletion,
  formatDeletionWhen,
  toDeletionRequestView,
} from '../../lib/deletionUi';
import { shouldReloadProfileOnAppState } from '../../lib/profileRefresh';
import {
  displayName,
  summarizeActivity,
  summarizeFood,
  summarizeHealth,
  summarizePlanning,
  summarizeSignIn,
  summarizeTracking,
} from '../../lib/profileSummary';
import { profileSectionHref } from '../../lib/profileSections';
import { fetchAuthIdentities, unlinkAuthIdentity } from '../../api/auth';
import { AuthOAuthButtons, AuthOAuthUnavailableNote } from '../../components/AuthOAuthButtons';
import {
  getOAuthReadiness,
  refreshOAuthReadiness,
  runOAuthProvider,
  runOAuthReauthentication,
} from '../../lib/oauthClient';
import { confirmAndRequestDeletion, deletionConfirmationMethod, sessionUserId } from '../../lib/deletionReauth';
import { canUnlinkIdentity, normalizeIdentities } from '../../lib/oauthLinking';
import { loadSession, saveSession, signOutSession } from '../../session';
import { calmColors as colors, colors as classicColors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';
import { font, ui } from '../../theme';

const BANNER = require('../../../assets/images/food/harvest-vegetable-flatlay.jpg');

// "Maria Moussallem" -> "MM"; one name gives one letter.
const initialsOfName = (name) => {
  const parts = String(name ?? '').trim().split(/\s+/).filter(Boolean);
  if (!parts.length) return '';
  return (parts[0][0] + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase();
};

const labelOf = (choices, value) => choices?.find((choice) => choice.value === value)?.label ?? null;
const namesOf = (lookup, ids) =>
  (lookup ?? []).filter((item) => ids.includes(item.id)).map((item) => item.name);

// FR-004. Sits apart at the very bottom of Profile. The confirmation dialog
// re-checks the password, or for a Google-only account runs Google sign-in again
// (the server requires a recent sign-in either way), and creates the deletion request; the server then permanently removes the Supabase login and
// associated data after the 30-day waiting period.
function DeletionAccountSection({
  email,
  deletionRequest,
  confirmMethod = 'password',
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
          <Text style={styles.deleteButtonText}>Delete account</Text>
        </Pressable>
      )}
      {deletionNotice && !confirmingDeletion ? <MessageBox {...deletionNotice} /> : null}

      <DeleteAccountDialog
        visible={confirmingDeletion && !pending}
        email={email}
        confirmMethod={confirmMethod}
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

function DeleteAccountDialog({
  visible,
  email,
  confirmMethod = 'password',
  password,
  setPassword,
  deleting,
  notice,
  onCancel,
  onConfirm,
}) {
  const google = confirmMethod === 'google';
  const blocked = deleting || (!google && !password);
  return (
    <Modal visible={visible} transparent statusBarTranslucent animationType="fade" onRequestClose={deleting ? undefined : onCancel}>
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
          {google ? (
            <Text style={styles.dialogText}>
              You sign in with Google, so you'll confirm it's you with Google. Choose the same Google account
              you use for SmartNutrition. Your Google password is never entered in or seen by SmartNutrition.
              If you cancel, no deletion request is made.
            </Text>
          ) : (
            <Field
              label="Password"
              value={password}
              onChangeText={setPassword}
              secureTextEntry
              autoComplete="current-password"
              hint="Checked with your login to confirm it's you. It is not stored."
            />
          )}
          {notice ? <MessageBox {...notice} /> : null}
          <View style={styles.dialogActions}>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={google ? 'Confirm with Google and delete my account' : 'Delete my account'}
              onPress={() => onConfirm(email)}
              disabled={blocked}
              style={({ pressed }) => [
                styles.confirmDelete,
                blocked && styles.confirmDeleteDisabled,
                pressed && { opacity: 0.85 },
              ]}
            >
              {deleting ? (
                <ActivityIndicator color={colors.white} />
              ) : (
                <Text style={styles.confirmDeleteText}>
                  {google ? 'Confirm with Google and delete' : 'Delete my account'}
                </Text>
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
  // Blocks a second confirmation while one is still running (double tap).
  const deletionInFlight = useRef(false);
  const focusedRef = useRef(false);
  const appStateRef = useRef(AppState.currentState);

  const [identities, setIdentities] = useState([]);
  const [linkBusy, setLinkBusy] = useState(false);
  const [linkNotice, setLinkNotice] = useState(null);
  const [oauthReadiness, setOauthReadiness] = useState(() => getOAuthReadiness());
  // Which detail sheet is open: 'food', 'health' or 'account' (2026-12-21 redesign).
  const [sheet, setSheet] = useState(null);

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

    setState((current) =>
      current.status === 'ready' || current.status === 'empty' || current.status === 'dietitian' || current.status === 'clinicAdmin' || current.status === 'systemAdmin'
        ? current
        : { status: 'loading' },
    );
    // FR-003: force-refresh sync whenever Profile gains focus (server is source of truth).
    // Dietitian JWTs are rejected by sync — load a role-aware account profile instead.
    const [syncResult, identitiesResult] = await Promise.all([
      getSync(session.accessToken, { force: true }),
      fetchAuthIdentities(session.accessToken),
    ]);

    if (syncResult.unauthorized || identitiesResult.unauthorized) {
      await signOut(true);
      return;
    }

    if (identitiesResult.ok) {
      setIdentities(normalizeIdentities(identitiesResult.identities));
    }

    if (!syncResult.ok) {
      if (syncResult.forbidden || syncResult.regularUserOnly) {
        const clientsResult = await listDietitianClients(session.accessToken, { force: true });
        if (clientsResult.unauthorized) {
          await signOut(true);
          return;
        }
        if (clientsResult.ok) {
          setState({
            status: 'dietitian',
            session,
            clientCount: Array.isArray(clientsResult.items) ? clientsResult.items.length : 0,
          });
          // Summary cards: existing dietitian requests, loaded once per visit; a failure shows "—".
          Promise.all([
            getConsultationPrice(session.accessToken).catch(() => null),
            listDietitianAppointments(session.accessToken).catch(() => null),
            listDietitianAvailability(session.accessToken).catch(() => null),
          ]).then(([priceResult, appointmentsResult, availabilityResult]) => {
            const now = Date.now();
            const future = (item) => {
              const at = new Date(item.startsAt).getTime();
              return Number.isFinite(at) && at > now;
            };
            const summary = {
              price: priceResult?.ok ? priceResult.pricing : null,
              upcoming: appointmentsResult?.ok
                ? appointmentsResult.items.filter((item) => item.status === 'Booked' && future(item)).length
                : null,
              openSlots: availabilityResult?.ok
                ? availabilityResult.items.filter((item) => item.status === 'Open' && future(item)).length
                : null,
            };
            setState((current) => (current.status === 'dietitian' ? { ...current, summary } : current));
          });
          return;
        }
        // FR-071: clinic administrators get their own account view instead of the Regular User error.
        const clinicsResult = await listManagedClinics(session.accessToken);
        if (clinicsResult.unauthorized) {
          await signOut(true);
          return;
        }
        if (clinicsResult.ok) {
          setState({ status: 'clinicAdmin', session, clinics: clinicsResult.clinics });
          return;
        }
        // The System Administrator (stored role Admin) is refused by sync and by the clinic endpoint; it is detected
        // exactly as on Home, by an admin-only request that the server allows only for that role.
        const adminResult = clinicsResult.forbidden ? await getPlatformFeeSchedule(session.accessToken) : { ok: false };
        if (adminResult.unauthorized) {
          await signOut(true);
          return;
        }
        if (adminResult.ok) {
          setState({ status: 'systemAdmin', session });
          return;
        }
      }
      setState({ status: 'error', message: syncResult });
      return;
    }

    const [optionsResult, subscriptionResult] = await Promise.all([
      getProfileOptions(session.accessToken),
      getSubscription(session.accessToken),
    ]);

    if (optionsResult.unauthorized) {
      await signOut(true);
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
    if (deletionInFlight.current) return;
    const session = await loadSession();
    if (!session) {
      await signOut(true);
      return;
    }

    deletionInFlight.current = true;
    setDeleting(true);
    setDeletionNotice(null);
    let outcome;
    try {
      // Backend requires a recent sign-in (iat) before creating a deletion request.
      outcome = await confirmAndRequestDeletion({
        method: deletionConfirmationMethod(identities),
        email,
        password: deletionPassword,
        expectedUserId: sessionUserId(session),
        deps: {
          signIn,
          reauthenticateWithGoogle: ({ expectedUserId }) =>
            runOAuthReauthentication({ provider: 'google', expectedUserId }),
          revokeSession,
          saveSession,
          requestDeletion,
        },
      });
    } finally {
      deletionInFlight.current = false;
      setDeleting(false);
    }

    if (!outcome.result) {
      setDeletionNotice(outcome.notice);
      return;
    }

    const result = outcome.result;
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
  }, [applyDeletionRequest, deletionPassword, identities, load, signOut]);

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
    confirmMethod: deletionConfirmationMethod(identities),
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
        {/* FR-070: clinic administrators have no profile here, but can see their clinic's payments. */}
        <GhostButton title="Payments" onPress={() => router.push('/payments')} />
      </ScreenShell>
    );
  }

  if (state.status === 'systemAdmin') {
    const name = state.session?.user?.fullName || state.session?.user?.FullName || null;
    const email = state.session?.user?.email || state.session?.user?.Email || null;
    const firstName = name?.split(/\s+/)[0] || null;
    return (
      <ScreenShell variant="modern">
        <PhotoHero source={BANNER} height={88} />
        <View style={adminStyles.head}>
          <View style={adminStyles.avatar} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
            <View style={adminStyles.avatarInner}>
              <Ionicons name="shield-checkmark" size={28} color={ui.sageInk} />
            </View>
          </View>
          <Text style={adminStyles.name} accessibilityRole="header" numberOfLines={1}>
            {firstName ? `${firstName}'s system administrator account` : 'System administrator account'}
          </Text>
          <View style={adminStyles.emailRow}>
            <Ionicons name="mail-outline" size={13} color={ui.muted} />
            <Text style={adminStyles.email} numberOfLines={1}>
              {email || 'Signed in'}
            </Text>
          </View>
          <View style={styles.roleChip}>
            <Ionicons name="shield-checkmark-outline" size={12} color={ui.sageInk} />
            <Text style={styles.roleChipText}>System administrator</Text>
          </View>
        </View>

        <View style={adminStyles.card}>
          <View style={adminStyles.cardHead}>
            <Ionicons name="person-circle-outline" size={16} color={ui.sageInk} />
            <Text style={adminStyles.cardTitle}>Account</Text>
          </View>
          <View style={adminStyles.pair}>
            <View style={adminStyles.cell} accessible accessibilityLabel={`Name: ${name || 'Not provided'}`}>
              <View style={adminStyles.cellHead}>
                <Ionicons name="person-outline" size={13} color={ui.sageInk} />
                <Text style={adminStyles.rowLabel}>Name</Text>
              </View>
              <Text style={adminStyles.rowValue} numberOfLines={2}>
                {name || 'Not provided'}
              </Text>
            </View>
            <View style={adminStyles.cell} accessible accessibilityLabel="Role: System administrator">
              <View style={adminStyles.cellHead}>
                <Ionicons name="shield-checkmark-outline" size={13} color={ui.sageInk} />
                <Text style={adminStyles.rowLabel}>Role</Text>
              </View>
              <Text style={adminStyles.rowValue} numberOfLines={2}>
                System administrator
              </Text>
            </View>
          </View>
          <View style={[adminStyles.cell, adminStyles.cellWide]} accessible accessibilityLabel={`Email: ${email || 'Not provided'}`}>
            <View style={adminStyles.cellHead}>
              <Ionicons name="mail-outline" size={13} color={ui.sageInk} />
              <Text style={adminStyles.rowLabel}>Email</Text>
            </View>
            <Text style={adminStyles.rowValue}>{email || 'Not provided'}</Text>
          </View>
        </View>

        <Pressable
          onPress={() => signOut(false)}
          accessibilityRole="button"
          accessibilityLabel="Sign out"
          style={({ pressed }) => [adminStyles.signOut, pressed && { opacity: 0.8 }]}
        >
          <Ionicons name="log-out-outline" size={16} color={ui.blushInk} />
          <Text style={adminStyles.signOutText}>Sign out</Text>
        </Pressable>
      </ScreenShell>
    );
  }

  if (state.status === 'clinicAdmin') {
    const name = state.session?.user?.fullName || state.session?.user?.FullName || null;
    const email = state.session?.user?.email || state.session?.user?.Email || null;
    const firstName = name?.split(/\s+/)[0] || null;
    const clinicNames = state.clinics.map((clinic) => clinic.name);
    const firstClinicId = state.clinics[0]?.clinicId ?? null;
    const withClinic = (pathname) => (firstClinicId ? { pathname, params: { clinicId: firstClinicId } } : pathname);
    const openClinicTool = (go) => {
      setSheet(null);
      go();
    };
    return (
      <ScreenShell variant="modern" right={signOutButton}>
        <PhotoHero source={BANNER} height={110} />
        <View style={styles.head}>
          <View style={styles.avatar} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
            <Ionicons name="business" size={30} color={ui.sageInk} />
          </View>
          <Text style={styles.name} accessibilityRole="header" numberOfLines={1}>
            {firstName ? `${firstName}'s clinic administrator account` : 'Clinic administrator account'}
          </Text>
          <Text style={styles.email} numberOfLines={1}>
            {email || 'Signed in'}
          </Text>
          <View style={styles.roleChip}>
            <Ionicons name="business-outline" size={12} color={ui.sageInk} />
            <Text style={styles.roleChipText}>{clinicNames.length ? clinicNames.join(', ') : 'Clinic administrator'}</Text>
          </View>
        </View>
        <RowGroup label="Account">
          <FoldRow
            key="account"
            iconName="person-outline"
            tone="mist"
            title={name || 'Clinic administrator'}
            summary={email || 'Signed in'}
          >
            <InfoRow label="Name" value={name} />
            <InfoRow label="Email" value={email} />
            <InfoRow label="Role" value="Clinic administrator" />
            <InfoRow label={clinicNames.length > 1 ? 'Clinics' : 'Clinic'} value={clinicNames.length ? clinicNames.join(', ') : 'No clinic linked yet'} />
          </FoldRow>
        </RowGroup>
        <RowGroup label="Clinic">
          <CalmRow
            iconName="business-outline"
            tone="sage"
            title="Clinic tools"
            subtitle="Clinic information, availability, statistics and payments"
            onPress={() => setSheet('clinicTools')}
          />
        </RowGroup>
        <BottomSheet visible={sheet === 'clinicTools'} title="Clinic tools" onClose={() => setSheet(null)}>
          <View style={styles.accountCard}>
            {firstClinicId ? (
              <ToolRow
                title="Clinic information"
                subtitle="Name and address"
                iconName="business-outline"
                tone="lavender"
                onPress={() => openClinicTool(() => router.push(withClinic('/clinic/edit')))}
              />
            ) : null}
            {firstClinicId ? (
              <ToolRow
                divider
                title="Clinic availability"
                subtitle="Schedule"
                iconName="time-outline"
                tone="blush"
                onPress={() => openClinicTool(() => router.push(withClinic('/clinic/availability')))}
              />
            ) : null}
            {firstClinicId ? (
              <ToolRow
                divider
                title="Clinic statistics"
                subtitle="Insights"
                iconName="stats-chart-outline"
                tone="lavender"
                onPress={() => openClinicTool(() => router.push(withClinic('/clinic/statistics')))}
              />
            ) : null}
            <ToolRow divider title="Payments" subtitle="Receipts" iconName="receipt-outline" tone="sand" onPress={() => openClinicTool(() => router.push('/payments'))} />
          </View>
        </BottomSheet>
      </ScreenShell>
    );
  }

  if (state.status === 'dietitian') {
    const name = state.session?.user?.fullName || state.session?.user?.FullName || null;
    const email = state.session?.user?.email || state.session?.user?.Email || null;
    const firstName = name?.split(/\s+/)[0] || null;
    const openTool = (go) => {
      setSheet(null);
      go();
    };
    return (
      <ScreenShell variant="modern" right={signOutButton}>
        <PhotoHero source={BANNER} height={110} />
        <View style={styles.head}>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel="Edit professional profile"
            onPress={() => router.push('/dietitian-profile')}
            style={({ pressed }) => [styles.avatar, pressed && { opacity: 0.85 }]}
          >
            <Text style={styles.avatarText}>{initialsOfName(name || '') || '🩺'}</Text>
            <View style={styles.avatarEdit}>
              <Ionicons name="pencil" size={12} color={ui.card} />
            </View>
          </Pressable>
          <Text style={styles.name} accessibilityRole="header" numberOfLines={1}>
            {firstName ? `${firstName}'s dietitian account` : 'Dietitian account'}
          </Text>
          <Text style={styles.email} numberOfLines={1}>
            {email || 'Signed in'}
          </Text>
          <View style={styles.roleChip}>
            <Ionicons name="medkit-outline" size={12} color={ui.sageInk} />
            <Text style={styles.roleChipText}>Dietitian</Text>
          </View>
        </View>
        <StatGrid>
          <StatTile
            tone="sage"
            iconName="pricetag-outline"
            label="Consultation price"
            value={
              state.summary?.price
                ? state.summary.price.hasPrice
                  ? Number(state.summary.price.consultationPrice).toLocaleString()
                  : 'Not set'
                : null
            }
            unit={state.summary?.price?.hasPrice ? state.summary.price.consultationCurrency : undefined}
            onPress={() => router.push('/consultation-price')}
          />
          <StatTile
            tone="lavender"
            iconName="people-outline"
            label="My clients"
            value={typeof state.clientCount === 'number' ? String(state.clientCount) : null}
            onPress={() => router.push('/clients')}
          />
          <StatTile
            tone="sand"
            iconName="calendar-outline"
            label="Upcoming booked"
            value={typeof state.summary?.upcoming === 'number' ? String(state.summary.upcoming) : null}
            onPress={() => router.push('/appointments')}
          />
          <StatTile
            tone="blush"
            iconName="time-outline"
            label="Open slots"
            value={
              typeof state.summary?.openSlots === 'number'
                ? state.summary.openSlots > 0 ? String(state.summary.openSlots) : 'None'
                : null
            }
            onPress={() => router.push('/availability')}
          />
        </StatGrid>
        <RowGroup label="Account">
          <FoldRow
            key="account"
            iconName="person-outline"
            tone="mist"
            title={name || 'Dietitian'}
            summary={email || 'Signed in'}
          >
            <InfoRow label="Name" value={name} />
            <InfoRow label="Email" value={email} />
            <InfoRow
              label="Active clients"
              value={
                typeof state.clientCount === 'number' ? String(state.clientCount) : null
              }
            />
          </FoldRow>
          <FoldRow
            key="signin"
            iconName="lock-closed-outline"
            tone="lavender"
            title="Sign-in methods"
            summary={summarizeSignIn(identities)}
          >
            <InfoNote
              title="Link Google to this account only"
              details={[
                'SmartNutrition never merges accounts. Matching verified emails may still be linked automatically by Supabase during Google sign-in.',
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
          </FoldRow>
        </RowGroup>
        <RowGroup label="Workspace">
          <CalmRow
            iconName="briefcase-outline"
            tone="sage"
            title="Dietitian tools"
            subtitle="Clients, appointments, availability, and price"
            onPress={() => setSheet('tools')}
          />
        </RowGroup>
        <BottomSheet visible={sheet === 'tools'} title="Dietitian tools" onClose={() => setSheet(null)}>
          <View style={styles.accountCard}>
            <ToolRow
              title="Professional profile"
              subtitle="Profile"
              iconName="ribbon-outline"
              tone="lavender"
              onPress={() => openTool(() => router.push('/dietitian-profile'))}
            />
            <ToolRow divider title="My clients" subtitle="Clients" iconName="people-outline" tone="sage" onPress={() => openTool(() => router.push('/clients'))} />
            <ToolRow
              divider
              title="My appointments"
              subtitle="Visits"
              iconName="calendar-outline"
              tone="mist"
              onPress={() => openTool(() => router.push('/appointments'))}
            />
            <ToolRow divider title="Payments" subtitle="Receipts" iconName="receipt-outline" tone="sand" onPress={() => openTool(() => router.push('/payments'))} />
            <ToolRow
              divider
              title="My availability"
              subtitle="Schedule"
              iconName="time-outline"
              tone="sage"
              onPress={() => openTool(() => router.push('/availability'))}
            />
            <ToolRow
              divider
              title="Consultation price"
              subtitle="Pricing"
              iconName="pricetag-outline"
              tone="blush"
              onPress={() => openTool(() => router.push('/consultation-price'))}
            />
            <ToolRow
              divider
              title="Appointment reminders"
              subtitle="Notifications"
              iconName="notifications-outline"
              tone="lavender"
              onPress={() => openTool(() => router.push('/appointment-reminders'))}
            />
          </View>
        </BottomSheet>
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
  const fullName = displayName(profile.fullName);
  const budget =
    profile.dailyBudget != null ? `${Number(profile.dailyBudget).toLocaleString()} ${profile.budgetCurrency}` : null;
  const activityLabel = labelOf(options.activityLevels, profile.activityLevel);
  const workoutLabel = labelOf(options.workoutTypes, profile.workoutType);
  const goalText = labelOf(options.goals, profile.goal);
  const allergies = namesOf(options.allergens, profile.allergenIds);
  const preferences = namesOf(options.dietaryPreferences, profile.dietaryPreferenceIds);
  const cuisines = namesOf(options.cuisines, profile.cuisineIds);
  const dislikes = profile.foodDislikes ?? [];
  const body = [
    profile.age != null ? String(profile.age) : null,
    profile.heightCm != null ? `${Number(profile.heightCm)} cm` : null,
    profile.weightKg != null ? `${Number(profile.weightKg)} kg` : null,
  ].filter(Boolean).join(' · ');
  const openSection = (section) => {
    setSheet(null);
    router.push(profileSectionHref(section));
  };

  // Profile (2026-12-21): photo banner, four tiles and three rows; details open in sheets
  // so the page fits one screen.
  return (
    <ScreenShell variant="modern" right={signOutButton}>
      <PhotoHero source={BANNER} height={110} />
      <View style={styles.head}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Edit name, birthday and body"
          onPress={() => openSection('you')}
          style={({ pressed }) => [styles.avatar, pressed && { opacity: 0.85 }]}
        >
          <Text style={styles.avatarText}>{initialsOfName(fullName) || '🙂'}</Text>
          <View style={styles.avatarEdit}>
            <Ionicons name="pencil" size={12} color={ui.card} />
          </View>
        </Pressable>
        <Text style={styles.name} accessibilityRole="header" numberOfLines={1}>
          {fullName}
        </Text>
        <Text style={styles.email} numberOfLines={1}>
          {body || profile.email}
        </Text>
      </View>

      <StatGrid>
        <StatTile tone="sage" iconName="flag-outline" label="Goal" value={goalText ? goalText.replace(/ weight$/i, '') : null} onPress={() => openSection('activity')} />
        <StatTile tone="lavender" iconName="walk-outline" label="Activity" value={activityLabel} onPress={() => openSection('activity')} />
        <StatTile tone="sand" iconName="restaurant-outline" label="Meals a day" value={profile.preferredMealsPerDay ? String(profile.preferredMealsPerDay) : null} onPress={() => openSection('planning')} />
        <StatTile tone="blush" iconName="wallet-outline" label="Daily budget" value={profile.dailyBudget != null ? Number(profile.dailyBudget).toLocaleString() : null} unit={profile.budgetCurrency} onPress={() => openSection('planning')} />
      </StatGrid>

      {profile.requiresDietitianReview ? (
        <SoftNote iconName="medkit-outline" tone="blush">
          A dietitian needs to review your medical conditions before new meal plans are made.
        </SoftNote>
      ) : null}

      {subscription ? (
        // FR-083: the plan card opens the existing Premium screen: Get Premium (Free) or Manage Premium (Premium).
        <Tile
          tone={subscription.isPremium ? 'lavender' : 'sage'}
          style={styles.planCard}
          accessibilityLabel={subscription.isPremium ? 'Premium plan. Manage Premium' : 'Free plan. Get Premium'}
          onPress={() => router.push('/profile/subscription')}
        >
          <View style={styles.planRow}>
            <IconBadge iconName={subscription.isPremium ? 'star' : 'leaf-outline'} tone="white" size={40} />
            <View style={{ flex: 1, minWidth: 0 }}>
              <TileLabel tone={subscription.isPremium ? 'lavender' : 'sage'}>YOUR PLAN</TileLabel>
              <Text style={styles.planValue} numberOfLines={1}>
                {subscription.isPremium ? 'Premium' : 'Free · 1 meal change a day'}
              </Text>
            </View>
            <View style={styles.planAction}>
              <Text style={styles.planActionText}>{subscription.isPremium ? 'Manage' : 'Get Premium'}</Text>
              <Ionicons name="chevron-forward" size={14} color={ui.ink} />
            </View>
          </View>
        </Tile>
      ) : null}

      <View style={styles.rowList}>
        <CalmRow
          iconName="nutrition-outline"
          tone="sage"
          title="Food preferences"
          subtitle={summarizeFood({ allergies, preferences, cuisines, dislikes })}
          onPress={() => setSheet('food')}
        />
        <CalmRow
          iconName="heart-outline"
          tone="blush"
          title="Health"
          subtitle={summarizeHealth(profile.medicalConditions)}
          onPress={() => setSheet('health')}
        />
        <CalmRow
          iconName="medkit-outline"
          tone="lavender"
          title="Dietitians and appointments"
          subtitle="Find a dietitian, appointments, payments and reminders"
          onPress={() => setSheet('care')}
        />
        <CalmRow
          iconName="nutrition-outline"
          tone="sand"
          title="Nutrition & meal planning"
          subtitle="Meal & plan notifications"
          onPress={() => setSheet('nutrition')}
        />
        <CalmRow
          iconName="settings-outline"
          tone="mist"
          title="Account"
          subtitle={summarizeSignIn(identities)}
          onPress={() => setSheet('account')}
        />
      </View>

      <BottomSheet visible={sheet === 'food'} title="Food preferences" onClose={() => setSheet(null)}>
        <ChipList label="Allergies" items={allergies} tint={colors.pink} />
        <ChipList label="Dietary preferences" items={preferences} tint={colors.green} />
        <ChipList label="Favourite cuisines" items={cuisines} tint={colors.yellow} />
        <ChipList label="Foods you dislike" items={dislikes} tint={colors.peach} />
        <TextLinks>
          <TextLink title="Edit food preferences" icon="create-outline" onPress={() => openSection('food')} />
        </TextLinks>
      </BottomSheet>

      <BottomSheet visible={sheet === 'health'} title="Health" onClose={() => setSheet(null)}>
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
        <InfoRow label="Gender" value={labelOf(options.genders, profile.gender)} />
        <InfoRow label="Workout type" value={workoutLabel} />
        <TextLinks>
          <TextLink title="Edit health" icon="create-outline" onPress={() => openSection('health')} />
        </TextLinks>
      </BottomSheet>

      <BottomSheet visible={sheet === 'care' || sheet === 'nutrition'} title={sheet === 'nutrition' ? 'Nutrition & meal planning' : 'Dietitians and appointments'} onClose={() => setSheet(null)}>
        <View style={styles.accountCard}>
          {(sheet === 'nutrition' ? NUTRITION_LINKS : CARE_LINKS).map((link, index) => (
            <Pressable
              key={link.title}
              accessibilityRole="button"
              onPress={() => {
                setSheet(null);
                link.go();
              }}
              style={({ pressed }) => [pressed && { opacity: 0.7 }]}
            >
              <AccountRow iconName={link.iconName} tone={link.tone} label={link.hint} value={link.title} divider={index > 0} right={<Ionicons name="chevron-forward" size={16} color={ui.muted} />} />
            </Pressable>
          ))}
        </View>
      </BottomSheet>

      <BottomSheet visible={sheet === 'account'} title="Account" onClose={() => setSheet(null)}>
        <View style={styles.accountCard}>
          <AccountRow iconName="mail-outline" tone="sage" label="Email" value={profile.email} />
          <AccountRow iconName="globe-outline" tone="mist" label="Time zone" value={profile.timeZone} divider />
        </View>

        <Text style={styles.accountHeading}>Sign-in methods</Text>
        <View style={styles.accountCard}>
          {identities.length > 0 ? (
            identities.map((identity, index) => {
              const id = identity.identityId || identity.id;
              const canUnlink = canUnlinkIdentity(identities, id).ok;
              const google = String(identity.provider).toLowerCase() === 'google';
              return (
                <AccountRow
                  key={id}
                  iconName={google ? 'logo-google' : 'key-outline'}
                  tone={google ? 'blush' : 'sand'}
                  label={google ? 'Google' : 'Email and password'}
                  value={identity.email || 'Connected'}
                  divider={index > 0}
                  right={
                    canUnlink ? (
                      <Pressable
                        accessibilityRole="button"
                        accessibilityLabel={`Unlink ${identity.provider}`}
                        disabled={linkBusy}
                        onPress={() => unlinkProvider(identity)}
                        hitSlop={8}
                      >
                        <Text style={styles.unlinkText}>Unlink</Text>
                      </Pressable>
                    ) : null
                  }
                />
              );
            })
          ) : (
            <AccountRow iconName="key-outline" tone="sand" label="Email and password" value={profile.email} />
          )}
        </View>
        {linkNotice ? <MessageBox {...linkNotice} /> : null}
        <AuthOAuthButtons
          readiness={oauthReadiness}
          mode="link"
          busy={linkBusy}
          linkedProviders={identities.map((row) => row.provider)}
          onGooglePress={() => linkProvider('google')}
        />
        <AuthOAuthUnavailableNote readiness={oauthReadiness} mode="link" />
        <InfoNote
          title="Link Google to this account only"
          details={[
            'SmartNutrition never merges accounts or moves meal plans between users. Matching verified emails may still be linked automatically by Supabase during Google sign-in. That is platform behavior, not an app merge.',
          ]}
        />

        <Text style={styles.accountHeading}>Synced with your login</Text>
        <View style={styles.accountCard}>
          <AccountRow
            iconName="calendar-outline"
            tone="sage"
            label="Meal plan"
            value={sync.currentMealPlan ? `${sync.currentMealPlan.startDate} to ${sync.currentMealPlan.endDate}` : null}
          />
          <AccountRow
            iconName="trending-up-outline"
            tone="lavender"
            label="Latest progress"
            value={
              sync.latestProgress
                ? `${sync.latestProgress.recordedOn}${sync.latestProgress.weightKg != null ? ` · ${Number(sync.latestProgress.weightKg)} kg` : ''}`
                : null
            }
            divider
          />
        </View>
      </BottomSheet>

      <DeletionAccountSection
        email={profile.email}
        deletionRequest={sync.deletionRequest}
        {...deletionProps}
      />
    </ScreenShell>
  );
}

const styles = calmSheet({
  identityRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  unlinkButton: { paddingHorizontal: 10, paddingVertical: 8 },
  accountCard: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14 },
  accountRow: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 11 },
  accountDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  accountText: { flex: 1, minWidth: 0, gap: 1 },
  accountLabel: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  accountValue: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  planCard: { marginTop: 12, padding: 14 },
  toolList: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14 },
  toolRow: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 11 },
  toolDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  toolTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  toolSub: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  roleChip: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 4,
    marginTop: 6,
    paddingHorizontal: 10,
    paddingVertical: 4,
    borderRadius: 999,
    backgroundColor: ui.sage,
  },
  roleChipText: { fontFamily: font.semibold, fontSize: 12, color: ui.sageInk },
  planRow: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  planValue: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  planAction: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 2,
    paddingHorizontal: 10,
    paddingVertical: 6,
    borderRadius: 999,
    backgroundColor: ui.card,
  },
  planActionText: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  accountHeading: { fontFamily: font.bold, fontSize: 15, color: ui.ink, marginTop: 6 },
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
  head: { alignItems: 'center', marginTop: -52, gap: 2 },
  avatarEdit: { position: 'absolute', right: 0, bottom: 0, width: 26, height: 26, borderRadius: 13, backgroundColor: ui.ink, borderWidth: 2, borderColor: ui.page, alignItems: 'center', justifyContent: 'center' },
  hero: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    marginTop: -4,
  },
  avatar: {
    width: 88,
    height: 88,
    borderRadius: 44,
    borderWidth: 4,
    borderColor: ui.page,
    backgroundColor: ui.sage,
    alignItems: 'center',
    justifyContent: 'center',
  },
  avatarText: {
    fontFamily: font.bold,
    fontSize: 28,
    color: ui.sageInk,
  },
  heroText: {
    flex: 1,
  },
  name: {
    fontFamily: font.bold,
    fontSize: 21,
    color: ui.ink,
    marginTop: 4,
  },
  email: {
    fontFamily: font.regular,
    fontSize: 13,
    color: ui.inkSoft,
    marginTop: 1,
  },
  editButton: {
    width: 38,
    height: 38,
    borderRadius: 19,
    backgroundColor: colors.text,
    alignItems: 'center',
    justifyContent: 'center',
  },
  statRow: {
    flexDirection: 'row',
    gap: 8,
  },
  statTile: {
    flex: 1,
    paddingVertical: 10,
    paddingHorizontal: 10,
    gap: 2,
  },
  statValue: {
    fontSize: 18,
    fontWeight: '700',
    color: colors.text,
  },
  statValueSmall: {
    fontSize: 13,
    paddingTop: 3,
  },
  statUnit: {
    fontSize: 11,
    fontWeight: '500',
    color: colors.muted,
  },
  notes: {
    marginTop: 12,
    fontSize: 14,
    lineHeight: 20,
    color: colors.text,
  },
  dangerZone: {
    marginTop: 2,
    gap: 12,
  },
  // Compact Profile: no divider; Delete account is a small text link.
  dangerDivider: {
    height: 0,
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
    minHeight: 36,
    paddingHorizontal: 12,
    borderRadius: radius.pill,
    alignItems: 'center',
    justifyContent: 'center',
  },
  deleteButtonText: {
    fontSize: 13,
    fontWeight: '500',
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

const CARE_LINKS = [
  { title: 'Find a dietitian', hint: 'Browse', iconName: 'search-outline', tone: 'sage', go: () => router.push('/dietitians') },
  { title: 'My appointments', hint: 'Visits', iconName: 'calendar-outline', tone: 'lavender', go: () => router.push('/appointments') },
  { title: 'Payments', hint: 'Receipts', iconName: 'receipt-outline', tone: 'sand', go: () => router.push('/payments') },
  { title: 'Appointment reminders', hint: 'Notifications', iconName: 'notifications-outline', tone: 'sage', go: () => router.push('/appointment-reminders') },
];

const NUTRITION_LINKS = [
  { title: 'Meal & plan notifications', hint: 'Notifications', iconName: 'alarm-outline', tone: 'sand', go: () => router.push('/notification-settings') },
];

// Dietitian tools row: the same row as the Regular User navigation sheet (icon, small label, bold title, chevron).
function ToolRow({ title, subtitle, iconName, tone, onPress, divider = false }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      onPress={onPress}
      style={({ pressed }) => [pressed && { opacity: 0.7 }]}
    >
      <AccountRow
        iconName={iconName}
        tone={tone}
        label={subtitle}
        value={title}
        divider={divider}
        right={<Ionicons name="chevron-forward" size={16} color={ui.muted} />}
      />
    </Pressable>
  );
}

// Account sheet row: colored icon, small label, value that wraps instead of running off the edge.
function AccountRow({ iconName, tone, label, value, right = null, divider = false }) {
  return (
    <View style={[styles.accountRow, divider && styles.accountDivider]}>
      <IconBadge iconName={iconName} tone={tone} size={34} />
      <View style={styles.accountText}>
        <Text style={styles.accountLabel}>{label}</Text>
        <Text style={styles.accountValue} numberOfLines={2}>{value || '—'}</Text>
      </View>
      {right}
    </View>
  );
}

// System Administrator Profile view only.
const adminStyles = StyleSheet.create({
  head: { alignItems: 'center', marginTop: -44, gap: 3 },
  avatar: { width: 80, height: 80, borderRadius: 40, padding: 4, backgroundColor: ui.card, shadowColor: '#000', shadowOpacity: 0.08, shadowRadius: 10, shadowOffset: { width: 0, height: 3 }, elevation: 3 },
  avatarInner: { flex: 1, borderRadius: 36, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sage },
  name: { marginTop: 4, fontFamily: font.bold, fontSize: 18, color: ui.ink, letterSpacing: -0.3, textAlign: 'center' },
  emailRow: { flexDirection: 'row', alignItems: 'center', gap: 5, maxWidth: '90%' },
  email: { flexShrink: 1, fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  card: { gap: 8, padding: 12, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 6, paddingHorizontal: 2 },
  cardTitle: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  pair: { flexDirection: 'row', gap: 8 },
  cell: { flex: 1, minWidth: 0, gap: 3, paddingVertical: 9, paddingHorizontal: 11, borderRadius: 14, backgroundColor: '#F6FAF3', borderWidth: 1, borderColor: ui.sage },
  cellWide: { flex: 0 },
  cellHead: { flexDirection: 'row', alignItems: 'center', gap: 5 },
  rowLabel: { fontFamily: font.medium, fontSize: 11, color: ui.muted },
  rowValue: { fontFamily: font.semibold, fontSize: 14, lineHeight: 19, color: ui.ink },
  signOut: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, alignSelf: 'center', minHeight: 40, paddingHorizontal: 20, borderRadius: 999, borderWidth: 1, borderColor: ui.blush, backgroundColor: '#FFF8F8' },
  signOutText: { fontFamily: font.semibold, fontSize: 14, color: ui.blushInk },
});
