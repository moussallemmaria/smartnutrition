import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { endClientAssignment, getDietitianClient } from '../../api/dietitianClients';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, FilterChips, SoftNote, Tag, TopTitle } from '../../components/calmPage';
import { Avatar, DateSquare, Group, Row, dietitianStyles as ds, readable, timeRange } from '../../components/dietitianCalm';
import { PillButton, TONES } from '../../components/modern';
import { describeClientDetailState, sectionEmptyLabel } from '../../lib/dietitianClientUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const TABS = [
  { value: 'overview', label: 'Overview' },
  { value: 'nutrition', label: 'Nutrition' },
  { value: 'plans', label: 'Plans' },
  { value: 'appointments', label: 'Appointments' },
  { value: 'progress', label: 'Progress' },
];

const STATUS_TONE = { Booked: 'sage', PendingDeposit: 'sand', Completed: 'mist', Cancelled: 'blush', Active: 'sage' };

function sinceLabel(value) {
  const date = value ? new Date(value) : null;
  if (!date || Number.isNaN(date.getTime())) return null;
  return `Client since ${date.toLocaleDateString(undefined, { month: 'short', day: 'numeric', year: 'numeric' })}`;
}

const listOr = (values) => (values?.length ? values.join(', ') : '—');

// FR-061. One assigned client: overview, nutrition, plans, appointments and progress.
// Calm layout 2026-12-23: client card, three tiles, chips for the sections, ending in a bottom sheet.
export default function DietitianClientDetailScreen() {
  const { clientId } = useLocalSearchParams();
  const id = Array.isArray(clientId) ? clientId[0] : clientId;
  const [tab, setTab] = useState('overview');
  const [state, setState] = useState({ status: 'loading' });
  const [confirmEnd, setConfirmEnd] = useState(false);
  const [ending, setEnding] = useState(false);
  const [notice, setNotice] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ force = false } = {}) => {
    setState({ status: 'loading' });
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      if (!id) {
        setState({
          status: 'notFound',
          message: { title: 'No client was selected.' },
        });
        return;
      }
      const result = await getDietitianClient(session.accessToken, id, { force });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (result.forbidden) {
        setState({ status: 'forbidden', message: result });
        return;
      }
      if (result.notFound) {
        setState({ status: 'notFound', message: result });
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }
      setState({ status: 'ready', detail: result.detail, token: session.accessToken });
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'Client details could not be loaded.',
        },
      });
    }
  }, [expired, id]);

  useEffect(() => {
    load();
  }, [load]);

  const onEndAssignment = async () => {
    if (!state.token || !id || ending) return;
    setEnding(true);
    setNotice(null);
    try {
      const result = await endClientAssignment(state.token, id);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setNotice({ kind: 'error', title: result.title || 'The assignment could not be ended.' });
        setConfirmEnd(false);
        return;
      }
      setConfirmEnd(false);
      router.replace('/clients');
    } finally {
      setEnding(false);
    }
  };

  const view = describeClientDetailState({
    loading: state.status === 'loading',
    forbidden: state.status === 'forbidden' ? state.message : null,
    notFound: state.status === 'notFound' ? state.message : null,
    error: state.status === 'error' ? state.message : null,
    detail: state.detail,
  });

  const back = () => (router.canGoBack() ? router.back() : router.replace('/clients'));
  const detail = view.detail;
  const overview = detail?.overview;

  return (
    <ScreenShell variant="modern" topTitle={<TopTitle>Client</TopTitle>} onBack={back}>
      {view.kind === 'loading' ? (
        <View style={ds.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      ) : null}

      {view.kind === 'forbidden' || view.kind === 'notFound' || view.kind === 'error' ? (
        <View style={ds.empty}>
          <Text style={ds.emptyTitle}>{view.title}</Text>
          {view.kind === 'error' ? (
            <PillButton title="Try again" onPress={() => load({ force: true })} />
          ) : (
            <PillButton title="Back to clients" onPress={() => router.replace('/clients')} />
          )}
        </View>
      ) : null}

      {view.kind === 'ready' && detail ? (
        <>
          {notice ? <SoftNote iconName="alert-circle-outline" tone="blush">{notice.title}</SoftNote> : null}

          <View style={styles.header}>
            <Avatar name={overview.displayName} size={56} />
            <View style={styles.grow}>
              <Text style={styles.name} numberOfLines={1}>{overview.displayName}</Text>
              <Text style={ds.tiny} numberOfLines={1}>{sinceLabel(overview.assignedAt) || overview.assignmentStatus}</Text>
              <View style={styles.tags}>
                {overview.goal ? <Tag label={readable(overview.goal)} tone="sage" /> : null}
                {overview.activityLevel ? <Tag label={readable(overview.activityLevel)} tone="mist" /> : null}
              </View>
            </View>
          </View>

          <View style={styles.tiles}>
            <MiniTile tone="blush" label="Weight" value={overview.weightKg} unit="kg" />
            <MiniTile tone="mist" label="Height" value={overview.heightCm} unit="cm" />
            <MiniTile tone="sand" label="Meals / day" value={overview.preferredMealsPerDay} />
          </View>

          <FilterChips options={TABS} value={tab} onChange={setTab} />

          {tab === 'overview' ? (
            <>
              <Group>
                <Row iconName="person-outline" tone="lavender" title="Gender" subtitle={readable(overview.gender) || '—'} />
                <Row iconName="alert-circle-outline" tone="blush" title="Allergies" subtitle={listOr(overview.allergies)} />
                <Row iconName="leaf-outline" tone="sage" title="Diet" subtitle={listOr(overview.dietaryPreferences)} />
                <Row iconName="restaurant-outline" tone="sand" title="Cuisines" subtitle={listOr(overview.cuisines)} />
              </Group>
              <Pressable accessibilityRole="button" onPress={() => setConfirmEnd(true)} disabled={ending} style={ds.link}>
                <Text style={ds.dangerText}>{ending ? 'Ending…' : 'End assignment'}</Text>
              </Pressable>
            </>
          ) : null}

          {tab === 'nutrition' ? (
            detail.assessments.length === 0 ? (
              <Empty text={sectionEmptyLabel('assessments')} />
            ) : (
              <Group>
                {detail.assessments.map((item) => (
                  <Row
                    key={item.assessmentId}
                    left={<DateSquare value={item.assessedAt} tone="sage" />}
                    title={item.calorieTarget != null ? `${Number(item.calorieTarget).toLocaleString('en-US')} kcal` : '—'}
                    subtitle={[
                      `P ${item.proteinTargetG ?? '—'} · C ${item.carbTargetG ?? '—'} · F ${item.fatTargetG ?? '—'} g`,
                      item.waterTargetMl != null ? `Water ${item.waterTargetMl} ml` : null,
                      readable(item.nutritionalDirection),
                    ].filter(Boolean).join(' · ')}
                  />
                ))}
              </Group>
            )
          ) : null}

          {tab === 'plans' ? (
            detail.plans.length === 0 ? (
              <Empty text={sectionEmptyLabel('plans')} />
            ) : (
              <Group>
                {detail.plans.map((item) => (
                  <Row
                    key={item.planId}
                    iconName="calendar-outline"
                    tone="lavender"
                    title={`${item.startDateLabel || '—'} → ${item.endDateLabel || '—'}`}
                    subtitle={readable(item.adaptationLevel) ? `Adaptation: ${readable(item.adaptationLevel)}` : null}
                    right={<Tag label={readable(item.status)} tone={item.status === 'Active' ? 'sage' : 'mist'} />}
                  />
                ))}
              </Group>
            )
          ) : null}

          {tab === 'appointments' ? (
            detail.appointments.length === 0 ? (
              <Empty text={sectionEmptyLabel('appointments')} />
            ) : (
              <Group>
                {detail.appointments.map((item) => (
                  <Row
                    key={item.appointmentId}
                    onPress={() => router.push(`/appointments/${item.appointmentId}`)}
                    left={<DateSquare value={item.startsAt} tone={STATUS_TONE[item.status] || 'lavender'} />}
                    title={timeRange(item.startsAt, item.endsAt)}
                    subtitle={item.mode === 'InPerson' ? 'In person' : readable(item.mode)}
                    right={<Tag label={readable(item.status)} tone={STATUS_TONE[item.status] || 'mist'} />}
                  />
                ))}
              </Group>
            )
          ) : null}

          {tab === 'progress' ? (
            detail.progress.length === 0 ? (
              <Empty text={sectionEmptyLabel('progress')} />
            ) : (
              <Group>
                {detail.progress.map((item) => (
                  <Row
                    key={item.progressId}
                    left={<DateSquare value={item.recordedOn} tone="blush" />}
                    title={item.weightKg != null ? `${item.weightKg} kg` : '—'}
                    subtitle={item.notes}
                  />
                ))}
              </Group>
            )
          ) : null}
        </>
      ) : null}

      <BottomSheet visible={confirmEnd} title="End this assignment?" onClose={ending ? undefined : () => setConfirmEnd(false)}>
        <Text style={ds.muted}>
          {overview?.displayName || 'This client'} will leave your Active client list. Plans, appointments, assessments, and
          progress stay on their account. You can re-assign later after Booked or Completed care exists.
        </Text>
        <PillButton title={ending ? 'Ending…' : 'End assignment'} onPress={onEndAssignment} disabled={ending} />
        <Pressable accessibilityRole="button" onPress={() => setConfirmEnd(false)} disabled={ending} style={ds.link}>
          <Text style={ds.linkText}>Keep assignment</Text>
        </Pressable>
      </BottomSheet>
    </ScreenShell>
  );
}

function MiniTile({ tone, label, value, unit }) {
  const colors = TONES[tone] ?? TONES.sage;
  const has = value != null && value !== '';
  return (
    <View style={[styles.tile, { backgroundColor: colors.bg }]}>
      <Text style={[styles.tileLabel, { color: colors.ink }]} numberOfLines={1}>{label}</Text>
      <Text style={styles.tileValue} numberOfLines={1}>
        {has ? value : '—'}
        {has && unit ? <Text style={styles.tileUnit}> {unit}</Text> : null}
      </Text>
    </View>
  );
}

function Empty({ text }) {
  return (
    <View style={ds.empty}>
      <Text style={[ds.muted, styles.centerText]}>{text}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  header: { flexDirection: 'row', alignItems: 'center', gap: 14 },
  grow: { flex: 1, gap: 2 },
  name: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  tags: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginTop: 4 },
  centerText: { textAlign: 'center' },
  tiles: { flexDirection: 'row', gap: 8 },
  tile: { flex: 1, borderRadius: 18, paddingVertical: 12, paddingHorizontal: 12, gap: 2 },
  tileLabel: { fontFamily: font.medium, fontSize: 12 },
  tileValue: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  tileUnit: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
});
