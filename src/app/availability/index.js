import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  listDietitianAvailability,
  removeDietitianAvailability,
} from '../../api/dietitianAvailability';
import { ScreenShell } from '../../components/ScreenShell';
import { SoftNote, Tag } from '../../components/calmPage';
import { DateSquare, Group, RoundIcon, dayLabel, dietitianStyles as ds, timeRange } from '../../components/dietitianCalm';
import { PillButton } from '../../components/modern';
import { describeAvailabilityListState } from '../../lib/dietitianAvailabilityUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const MODE_SHORT = { Online: 'Online', InPerson: 'In person', Either: 'Both' };

// FR-062. The dietitian's open appointment windows.
// Calm layout 2026-12-23: a bottom-bar tab (no back arrow); tap a row to edit, the bin removes it.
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
              // No success pop-up: the row simply disappears.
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

  return (
    <ScreenShell
      variant="modern"
      title="My availability"
      footer={<PillButton title="Add availability" onPress={() => router.push('/availability/edit')} />}
    >
      {notice ? <SoftNote iconName="alert-circle-outline" tone="blush">{notice.title}</SoftNote> : null}

      {view.kind === 'loading' ? (
        <View style={ds.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      ) : null}

      {view.kind === 'forbidden' ? (
        <SoftNote iconName="lock-closed-outline" tone="sand">{view.title}</SoftNote>
      ) : null}

      {view.kind === 'error' ? (
        <View style={ds.empty}>
          <Text style={ds.emptyTitle}>{view.title}</Text>
          <PillButton title="Try again" onPress={() => load({ force: true })} />
        </View>
      ) : null}

      {view.kind === 'empty' ? (
        <View style={ds.empty}>
          <Ionicons name="time-outline" size={30} color={ui.muted} />
          <Text style={ds.emptyTitle}>{view.title}</Text>
          {view.hint ? <Text style={[ds.muted, styles.centerText]}>{view.hint}</Text> : null}
        </View>
      ) : null}

      {view.kind === 'ready' ? (
        <>
          <View style={ds.sectionRow}>
            <Text style={ds.section} accessibilityRole="header">Open times · {view.items.length}</Text>
            <RoundIcon iconName="refresh" accessibilityLabel="Refresh" onPress={() => load({ force: true })} />
          </View>
          <Group>
            {view.items.map((item) => (
              <View key={item.availabilityId} style={styles.row}>
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel={`Edit ${item.windowLabel}`}
                  disabled={!item.canEdit || busyId != null}
                  onPress={() => router.push(`/availability/edit?availabilityId=${item.availabilityId}`)}
                  style={({ pressed }) => [styles.rowMain, pressed && ds.pressed]}
                >
                  <DateSquare value={item.startsAt} tone={item.hasBlockingAppointment ? 'sand' : 'sage'} />
                  <View style={styles.grow}>
                    <Text style={styles.rowTitle} numberOfLines={1}>{timeRange(item.startsAt, item.endsAt)}</Text>
                    <Text style={styles.rowSub} numberOfLines={1}>
                      {[dayLabel(item.startsAt), MODE_SHORT[item.mode] || item.modeLabel, item.mode !== 'Online' ? item.clinicName : null].filter(Boolean).join(' · ')}
                    </Text>
                  </View>
                </Pressable>
                  <View style={styles.rowEnd}>
                    <Tag label={item.hasBlockingAppointment ? 'Booked' : item.status === 'Open' ? 'Open' : item.status} tone={item.hasBlockingAppointment ? 'sand' : 'sage'} />
                    {item.canRemove ? (
                      <Pressable
                        accessibilityRole="button"
                        accessibilityLabel={busyId === item.availabilityId ? 'Removing…' : `Remove ${item.windowLabel}`}
                        disabled={busyId != null}
                        onPress={() => onRemove(item)}
                        hitSlop={8}
                      >
                        <Ionicons name="trash-outline" size={18} color={busyId != null ? ui.faint : ui.muted} />
                      </Pressable>
                    ) : null}
                  </View>
              </View>
            ))}
          </Group>
          <Text style={[ds.tiny, styles.centerText]}>Times with a pending or booked visit can't be changed or removed.</Text>
        </>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  row: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 11 },
  rowMain: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 12 },
  grow: { flex: 1, gap: 1 },
  rowTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  rowSub: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  rowEnd: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  centerText: { textAlign: 'center' },
});
