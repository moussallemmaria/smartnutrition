import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  listDietitianAvailability,
  removeDietitianAvailability,
} from '../../api/dietitianAvailability';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { describeAvailabilityListState } from '../../lib/dietitianAvailabilityUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function DietitianAvailabilityScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [notice, setNotice] = useState(null);
  const [busyId, setBusyId] = useState(null);
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ soft = false, force = false } = {}) => {
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      if (!soft || !hasReadyRef.current) {
        setState({ status: 'loading' });
      }
      const result = await listDietitianAvailability(session.accessToken, { force });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (result.forbidden) {
        setState({ status: 'forbidden', message: result });
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }
      hasReadyRef.current = true;
      setState({ status: 'ready', items: result.items, token: session.accessToken });
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'Availability could not be loaded.',
        },
      });
    }
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load({ soft: hasReadyRef.current });
    }, [load]),
  );

  const onRemove = (item) => {
    if (!state.token || busyId || !item.canRemove) return;
    Alert.alert(
      'Remove availability?',
      `${item.windowLabel}\n${item.modeLabel}\n\nThis slot will no longer appear as open. Booked appointments are not deleted.`,
      [
        { text: 'Cancel', style: 'cancel' },
        {
          text: 'Remove',
          style: 'destructive',
          onPress: async () => {
            setBusyId(item.availabilityId);
            setNotice(null);
            try {
              const result = await removeDietitianAvailability(
                state.token,
                item.availabilityId,
              );
              if (result.unauthorized) {
                await expired();
                return;
              }
              if (!result.ok) {
                setNotice({
                  kind: 'error',
                  title: result.title || 'Availability could not be removed.',
                });
                return;
              }
              setNotice({ kind: 'success', title: 'Availability removed.' });
              await load({ force: true });
            } finally {
              setBusyId(null);
            }
          },
        },
      ],
    );
  };

  const view = describeAvailabilityListState({
    loading: state.status === 'loading',
    forbidden: state.status === 'forbidden' ? state.message : null,
    error: state.status === 'error' ? state.message : null,
    items: state.items,
  });

  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));

  return (
    <ScreenShell title="My availability" onBack={back}>
      <Text style={styles.lead}>
        Create, update, and remove open appointment windows. Pending or booked appointments that
        overlap a window block edits and removal so bookings stay intact.
      </Text>

      <PrimaryButton
        title="Add availability"
        onPress={() => router.push('/availability/edit')}
        showArrow={false}
      />
      <GhostButton title="Refresh" onPress={() => load({ force: true })} />

      {notice ? <MessageBox kind={notice.kind} title={notice.title} /> : null}

      {view.kind === 'loading' ? (
        <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} />
      ) : null}

      {view.kind === 'forbidden' ? (
        <View style={styles.block}>
          <MessageBox kind="warning" title={view.title} />
          <Text style={styles.muted}>
            Regular users browse verified dietitians from Find a dietitian. Managing open windows is
            for Dietitian accounts.
          </Text>
        </View>
      ) : null}

      {view.kind === 'error' ? (
        <View style={styles.block}>
          <MessageBox kind="error" title={view.title} />
          <PrimaryButton title="Retry" onPress={() => load({ force: true })} showArrow={false} />
        </View>
      ) : null}

      {view.kind === 'empty' ? (
        <View style={styles.empty}>
          <Text style={styles.emptyTitle}>{view.title}</Text>
          {view.hint ? <Text style={styles.muted}>{view.hint}</Text> : null}
          <PrimaryButton
            title="Create first slot"
            onPress={() => router.push('/availability/edit')}
            showArrow={false}
          />
        </View>
      ) : null}

      {view.kind === 'ready'
        ? view.items.map((item) => (
            <View key={item.availabilityId} style={styles.card}>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`Edit ${item.windowLabel}`}
                disabled={!item.canEdit || busyId != null}
                onPress={() =>
                  item.canEdit
                    ? router.push(`/availability/edit?availabilityId=${item.availabilityId}`)
                    : null
                }
              >
                <Text style={styles.cardTitle}>{item.windowLabel}</Text>
                <Text style={styles.meta}>Type: {item.modeLabel}</Text>
                {item.clinicName ? <Text style={styles.meta}>Clinic: {item.clinicName}</Text> : null}
                <Text style={item.hasBlockingAppointment ? styles.blocked : styles.meta}>
                  {item.availabilityStateLabel ||
                    (item.hasBlockingAppointment
                      ? 'Unavailable — overlapping pending or booked appointment'
                      : `Status: ${item.status}`)}
                </Text>
              </Pressable>
              <View style={styles.actions}>
                <GhostButton
                  title="Edit"
                  onPress={() =>
                    router.push(`/availability/edit?availabilityId=${item.availabilityId}`)
                  }
                  disabled={!item.canEdit || busyId != null}
                />
                <GhostButton
                  title={busyId === item.availabilityId ? 'Removing…' : 'Remove'}
                  onPress={() => onRemove(item)}
                  disabled={!item.canRemove || busyId != null}
                />
              </View>
            </View>
          ))
        : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
    marginBottom: 12,
  },
  block: {
    gap: 12,
    marginTop: 12,
  },
  empty: {
    marginTop: 24,
    gap: 8,
    padding: 16,
    borderRadius: radius.card,
    backgroundColor: colors.green,
  },
  emptyTitle: {
    fontSize: 16,
    fontWeight: '600',
    color: colors.text,
  },
  muted: {
    fontSize: 13,
    lineHeight: 18,
    color: colors.muted,
  },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 14,
    marginTop: 10,
    gap: 6,
  },
  cardTitle: {
    fontSize: 16,
    fontWeight: '600',
    color: colors.text,
  },
  meta: {
    fontSize: 13,
    color: colors.muted,
  },
  blocked: {
    fontSize: 13,
    color: colors.focus,
    fontWeight: '600',
  },
  actions: {
    flexDirection: 'row',
    gap: 8,
    marginTop: 4,
  },
});
