import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, Modal, Pressable, StyleSheet, Text, View } from 'react-native';
import { endClientAssignment, getDietitianClient } from '../../api/dietitianClients';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { describeClientDetailState, sectionEmptyLabel } from '../../lib/dietitianClientUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

const TABS = [
  { key: 'overview', label: 'Overview' },
  { key: 'nutrition', label: 'Nutrition' },
  { key: 'plans', label: 'Plans' },
  { key: 'appointments', label: 'Appointments' },
  { key: 'progress', label: 'Progress' },
];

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
    <ScreenShell title={overview?.displayName || 'Client'} onBack={back}>
      {view.kind === 'loading' ? (
        <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} />
      ) : null}

      {view.kind === 'forbidden' || view.kind === 'notFound' || view.kind === 'error' ? (
        <View style={styles.block}>
          <MessageBox
            kind={view.kind === 'error' ? 'error' : 'warning'}
            title={view.title}
          />
          {view.kind === 'error' ? (
            <PrimaryButton title="Retry" onPress={() => load({ force: true })} showArrow={false} />
          ) : (
            <PrimaryButton title="Back to clients" onPress={() => router.replace('/clients')} showArrow={false} />
          )}
        </View>
      ) : null}

      {view.kind === 'ready' && detail ? (
        <View style={styles.stack}>
          {notice ? <MessageBox kind={notice.kind} title={notice.title} /> : null}
          <View style={styles.tabs}>
            {TABS.map((item) => (
              <Pressable
                key={item.key}
                accessibilityRole="button"
                accessibilityState={{ selected: tab === item.key }}
                onPress={() => setTab(item.key)}
                style={[styles.tab, tab === item.key && styles.tabActive]}
              >
                <Text style={[styles.tabText, tab === item.key && styles.tabTextActive]}>{item.label}</Text>
              </Pressable>
            ))}
          </View>

          {tab === 'overview' ? (
            <OverviewSection
              overview={overview}
              onEndPress={() => setConfirmEnd(true)}
              ending={ending}
            />
          ) : null}
          {tab === 'nutrition' ? <NutritionSection assessments={detail.assessments} overview={overview} /> : null}
          {tab === 'plans' ? <PlansSection plans={detail.plans} /> : null}
          {tab === 'appointments' ? <AppointmentsSection appointments={detail.appointments} /> : null}
          {tab === 'progress' ? <ProgressSection progress={detail.progress} /> : null}
        </View>
      ) : null}

      <Modal visible={confirmEnd} transparent animationType="fade" onRequestClose={ending ? undefined : () => setConfirmEnd(false)}>
        <View style={styles.dialogBackdrop}>
          <View style={styles.dialog}>
            <Text style={styles.dialogTitle}>End this assignment?</Text>
            <Text style={styles.dialogText}>
              {overview?.displayName || 'This client'} will leave your Active client list. Plans,
              appointments, assessments, and progress stay on their account. You can re-assign later
              after Booked or Completed care exists.
            </Text>
            <PrimaryButton
              title={ending ? 'Ending…' : 'End assignment'}
              onPress={onEndAssignment}
              showArrow={false}
              disabled={ending}
            />
            <GhostButton title="Keep assignment" onPress={() => setConfirmEnd(false)} disabled={ending} />
          </View>
        </View>
      </Modal>
    </ScreenShell>
  );
}

function OverviewSection({ overview, onEndPress, ending }) {
  return (
    <View style={styles.section}>
      <Text style={styles.sectionTitle}>Client overview</Text>
      <Info label="Name" value={overview.displayName} />
      <Info label="Assignment" value={overview.assignmentStatus} />
      <Info label="Assigned" value={overview.assignedAtLabel} />
      <Info label="Goal" value={overview.goal} />
      <Info label="Activity" value={overview.activityLevel} />
      <Info label="Gender" value={overview.gender} />
      <Info
        label="Height"
        value={overview.heightCm != null ? `${overview.heightCm} cm` : null}
      />
      <Info
        label="Weight"
        value={overview.weightKg != null ? `${overview.weightKg} kg` : null}
      />
      <Info
        label="Meals / day"
        value={overview.preferredMealsPerDay != null ? String(overview.preferredMealsPerDay) : null}
      />
      <ChipBlock label="Allergies" values={overview.allergies} empty="No allergies recorded." />
      <ChipBlock
        label="Dietary preferences"
        values={overview.dietaryPreferences}
        empty="No dietary preferences recorded."
      />
      <ChipBlock label="Cuisines" values={overview.cuisines} empty="No cuisine preferences recorded." />
      <View style={{ marginTop: 16, gap: 8 }}>
        <GhostButton title={ending ? 'Ending…' : 'End assignment'} onPress={onEndPress} disabled={ending} />
      </View>
    </View>
  );
}

function NutritionSection({ assessments, overview }) {
  return (
    <View style={styles.section}>
      <Text style={styles.sectionTitle}>Nutrition information</Text>
      <ChipBlock label="Allergies" values={overview.allergies} empty="No allergies recorded." />
      <ChipBlock
        label="Dietary preferences"
        values={overview.dietaryPreferences}
        empty="No dietary preferences recorded."
      />
      {assessments.length === 0 ? (
        <Text style={styles.emptyLine}>{sectionEmptyLabel('assessments')}</Text>
      ) : (
        assessments.map((item) => (
          <View key={item.assessmentId} style={styles.card}>
            <Text style={styles.cardTitle}>{item.assessedAtLabel || 'Assessment'}</Text>
            {item.nutritionalDirection ? (
              <Text style={styles.meta}>Direction: {item.nutritionalDirection}</Text>
            ) : null}
            <Text style={styles.meta}>Calories: {item.calorieTarget}</Text>
            <Text style={styles.meta}>
              P {item.proteinTargetG} · C {item.carbTargetG} · F {item.fatTargetG}
            </Text>
            <Text style={styles.meta}>Water: {item.waterTargetMl} ml</Text>
          </View>
        ))
      )}
    </View>
  );
}

function PlansSection({ plans }) {
  return (
    <View style={styles.section}>
      <Text style={styles.sectionTitle}>Plans</Text>
      {plans.length === 0 ? (
        <Text style={styles.emptyLine}>{sectionEmptyLabel('plans')}</Text>
      ) : (
        plans.map((item) => (
          <View key={item.planId} style={styles.card}>
            <Text style={styles.cardTitle}>{item.status}</Text>
            <Text style={styles.meta}>
              {item.startDateLabel} → {item.endDateLabel}
            </Text>
            {item.adaptationLevel ? <Text style={styles.meta}>Adaptation: {item.adaptationLevel}</Text> : null}
          </View>
        ))
      )}
    </View>
  );
}

function AppointmentsSection({ appointments }) {
  return (
    <View style={styles.section}>
      <Text style={styles.sectionTitle}>Appointments</Text>
      {appointments.length === 0 ? (
        <Text style={styles.emptyLine}>{sectionEmptyLabel('appointments')}</Text>
      ) : (
        appointments.map((item) => (
          <View key={item.appointmentId} style={styles.card}>
            <Text style={styles.cardTitle}>{item.status}</Text>
            <Text style={styles.meta}>{item.startsAtLabel}</Text>
            <Text style={styles.meta}>Mode: {item.mode}</Text>
          </View>
        ))
      )}
    </View>
  );
}

function ProgressSection({ progress }) {
  return (
    <View style={styles.section}>
      <Text style={styles.sectionTitle}>Progress</Text>
      {progress.length === 0 ? (
        <Text style={styles.emptyLine}>{sectionEmptyLabel('progress')}</Text>
      ) : (
        progress.map((item) => (
          <View key={item.progressId} style={styles.card}>
            <Text style={styles.cardTitle}>{item.recordedOnLabel || 'Record'}</Text>
            {item.weightKg != null ? <Text style={styles.meta}>Weight: {item.weightKg} kg</Text> : null}
            {item.notes ? <Text style={styles.meta}>{item.notes}</Text> : null}
          </View>
        ))
      )}
    </View>
  );
}

function Info({ label, value }) {
  if (value == null || value === '') return null;
  return (
    <View style={styles.infoRow}>
      <Text style={styles.infoLabel}>{label}</Text>
      <Text style={styles.infoValue}>{value}</Text>
    </View>
  );
}

function ChipBlock({ label, values, empty }) {
  return (
    <View style={{ gap: 6, marginTop: 8 }}>
      <Text style={styles.infoLabel}>{label}</Text>
      {values?.length ? (
        <Text style={styles.infoValue}>{values.join(', ')}</Text>
      ) : (
        <Text style={styles.muted}>{empty}</Text>
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  block: {
    gap: 12,
    marginTop: 12,
  },
  stack: {
    gap: 14,
  },
  tabs: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
  tab: {
    paddingHorizontal: 12,
    paddingVertical: 8,
    borderRadius: radius.card,
    backgroundColor: colors.white,
    borderWidth: 1,
    borderColor: colors.border,
  },
  tabActive: {
    backgroundColor: colors.green,
    borderColor: colors.green,
  },
  tabText: {
    fontSize: 13,
    color: colors.muted,
    fontWeight: '500',
  },
  tabTextActive: {
    color: colors.text,
  },
  section: {
    gap: 8,
  },
  sectionTitle: {
    fontSize: 17,
    fontWeight: '600',
    color: colors.text,
    marginBottom: 4,
  },
  infoRow: {
    gap: 2,
    marginBottom: 6,
  },
  infoLabel: {
    fontSize: 12,
    color: colors.muted,
  },
  infoValue: {
    fontSize: 15,
    color: colors.text,
  },
  muted: {
    fontSize: 13,
    color: colors.muted,
  },
  emptyLine: {
    marginTop: 8,
    fontSize: 14,
    color: colors.muted,
    lineHeight: 20,
  },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 12,
    gap: 4,
    marginTop: 6,
  },
  cardTitle: {
    fontSize: 15,
    fontWeight: '600',
    color: colors.text,
  },
  meta: {
    fontSize: 13,
    color: colors.muted,
  },
  dialogBackdrop: {
    flex: 1,
    backgroundColor: 'rgba(0,0,0,0.35)',
    justifyContent: 'center',
    padding: 24,
  },
  dialog: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    padding: 20,
    gap: 12,
  },
  dialogTitle: {
    fontSize: 18,
    fontWeight: '600',
    color: colors.text,
  },
  dialogText: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
  },
});
