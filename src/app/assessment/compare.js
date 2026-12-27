import Ionicons from '@expo/vector-icons/Ionicons';
import { useCallback, useMemo, useState } from 'react';
import { ActivityIndicator, Modal, Pressable, ScrollView, StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import { useFocusEffect, useRouter } from 'expo-router';
import { compareBodyAssessments, listComparableBodyAssessments } from '../../api/comparison';
import { ScreenShell } from '../../components/ScreenShell';
import { PillButton, TONES } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import { showDevTools } from '../../lib/devFlags';
import { DEMO_SCENARIOS } from '../../lib/comparisonSample';
import {
  buildSummaryComparisonRows,
  canShowComparisonResults,
  describeComparisonState,
  formatAssessmentDate,
  listComparableAssessments,
  orderAssessmentPair,
  resolveComparisonState,
  toComparisonOption,
} from '../../lib/comparisonUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// Developer-only sample scenarios: hidden unless EXPO_PUBLIC_SHOW_DEV_TOOLS=1.
const SHOW_SAMPLE_PREVIEW = showDevTools();

// FR-008. Redesigned 2026-12-20 (option A): pick an earlier and a newer scan from two
// tiles (the list opens in a sheet), then read both saved results in one card.
function PickTile({ tone, label, assessment, onPress, disabled }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={`Change ${label.toLowerCase()} scan`}
      onPress={onPress}
      disabled={disabled}
      style={({ pressed }) => [styles.pick, pressed && styles.pressed]}
    >
      <View style={styles.pickHead}>
        <View style={[styles.dot, { backgroundColor: TONES[tone].ink }]} />
        <Text style={styles.tiny}>{label}</Text>
      </View>
      <Text style={styles.pickDate} numberOfLines={1}>
        {assessment ? formatAssessmentDate(assessment.recordedOn) || 'Scan' : 'Choose'}
      </Text>
      {!disabled ? <Text style={styles.change}>Change ▾</Text> : null}
    </Pressable>
  );
}

export default function ComparisonScreen() {
  const router = useRouter();
  const { width } = useWindowDimensions();
  const wide = width >= 720;

  const [loading, setLoading] = useState(true);
  const [errorTitle, setErrorTitle] = useState(null);
  const [assessments, setAssessments] = useState([]);
  const [totalAssessmentCount, setTotalAssessmentCount] = useState(0);
  const [earlierId, setEarlierId] = useState(null);
  const [newerId, setNewerId] = useState(null);
  const [comparing, setComparing] = useState(false);
  const [comparison, setComparison] = useState(null);
  const [previewSampleId, setPreviewSampleId] = useState(null);

  const signOut = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, [router]);

  const applyLiveList = useCallback((items, totalCount) => {
    const options = items.map(toComparisonOption).filter(Boolean);
    setAssessments(options);
    setTotalAssessmentCount(totalCount ?? options.length);
    const comparable = listComparableAssessments(options);
    const nextEarlier = comparable[0]?.id ?? null;
    const nextNewer = comparable.length > 1 ? comparable[comparable.length - 1].id : null;
    setEarlierId(nextEarlier);
    setNewerId(nextNewer);
    setComparison(null);
  }, []);

  const refresh = useCallback(async () => {
    setLoading(true);
    setErrorTitle(null);
    setPreviewSampleId(null);
    const session = await loadSession();
    if (!session?.accessToken) {
      setLoading(false);
      await signOut();
      return;
    }

    const result = await listComparableBodyAssessments(session.accessToken);
    setLoading(false);
    if (result.unauthorized) {
      await signOut();
      return;
    }
    if (!result.ok) {
      setAssessments([]);
      setTotalAssessmentCount(0);
      setEarlierId(null);
      setNewerId(null);
      setComparison(null);
      setErrorTitle(result.title || 'Comparison could not be loaded.');
      return;
    }

    applyLiveList(result.items, result.totalAssessmentCount);
  }, [applyLiveList, signOut]);

  useFocusEffect(
    useCallback(() => {
      refresh();
    }, [refresh]),
  );

  const applySamplePreview = (nextId) => {
    const next = DEMO_SCENARIOS[nextId] || DEMO_SCENARIOS.ready;
    const options = next.assessments.map((item) => ({
      ...item,
      comparable: item.retained,
      estimateSummary: item.retained
        ? `Sample summary for ${item.title} on ${item.recordedOn}.`
        : '',
    }));
    setPreviewSampleId(nextId);
    setErrorTitle(null);
    setLoading(false);
    setAssessments(options);
    setTotalAssessmentCount(options.length);
    const retained = listComparableAssessments(options);
    setEarlierId(retained[0]?.id ?? null);
    setNewerId(retained.length > 1 ? retained[retained.length - 1].id : null);
    setComparison(null);
  };

  const comparable = listComparableAssessments(assessments);
  const state = resolveComparisonState({
    loading,
    errorTitle,
    assessments,
    earlierId,
    newerId,
    totalAssessmentCount,
    comparisonAvailable: previewSampleId
      ? (DEMO_SCENARIOS[previewSampleId]?.comparisonAvailable ?? true)
      : true,
  });
  const emptyMessage = describeComparisonState(state, errorTitle);
  const showResults = canShowComparisonResults(state, earlierId, newerId);

  const rows = useMemo(() => {
    if (!showResults) return [];
    if (comparison?.rows?.length) return comparison.rows;
    const earlier = comparable.find((item) => item.id === earlierId);
    const newer = comparable.find((item) => item.id === newerId);
    return buildSummaryComparisonRows(earlier, newer);
  }, [showResults, comparison, comparable, earlierId, newerId]);

  const onCompare = useCallback(async () => {
    if (!earlierId || !newerId || earlierId === newerId) return;
    if (previewSampleId) {
      const earlier = comparable.find((item) => item.id === earlierId);
      const newer = comparable.find((item) => item.id === newerId);
      setComparison({
        earlier,
        newer,
        rows: buildSummaryComparisonRows(earlier, newer),
        limitationNotice:
          'Sample preview only. Live Comparison uses authenticated assessment summaries from your account.',
      });
      return;
    }

    setComparing(true);
    setErrorTitle(null);
    const session = await loadSession();
    if (!session?.accessToken) {
      setComparing(false);
      await signOut();
      return;
    }
    const result = await compareBodyAssessments(session.accessToken, earlierId, newerId);
    setComparing(false);
    if (result.unauthorized) {
      await signOut();
      return;
    }
    if (!result.ok) {
      setComparison(null);
      setErrorTitle(result.title || 'The comparison could not be loaded.');
      return;
    }
    setComparison(result);
  }, [comparable, earlierId, newerId, previewSampleId, signOut]);

  // The server lists scans newest first; show the pair in date order so "Earlier" is
  // always the older scan (the result rows are ordered the same way).
  const { earlier, newer } = orderAssessmentPair(
    comparable.find((item) => item.id === earlierId),
    comparable.find((item) => item.id === newerId),
  );
  const [sheet, setSheet] = useState(null);
  const canPick = comparable.length >= 2 && !loading;
  const sameScan = Boolean(earlierId && newerId && earlierId === newerId);
  const choose = (id) => {
    if (sheet === 'earlier') {
      setEarlierId(id);
      setNewerId(newer?.id ?? newerId);
    } else {
      setEarlierId(earlier?.id ?? earlierId);
      setNewerId(id);
    }
    setComparison(null);
    setSheet(null);
  };

  return (
    <ScreenShell
      variant="modern"
      title="Compare scans"
      onBack={() => router.back()}
      footer={
        comparable.length >= 2 ? (
          <PillButton
            title={comparing ? 'Comparing…' : 'Compare'}
            onPress={onCompare}
            loading={comparing}
            disabled={comparing || !earlierId || !newerId || sameScan}
          />
        ) : null
      }
    >
      <View style={styles.hero}>
        <View style={styles.heroIcon}>
          <Ionicons name="git-compare-outline" size={24} color={TONES.lavender.ink} />
        </View>
        <View style={styles.grow}>
          <Text style={styles.heroTitle}>Compare two scans</Text>
          <Text style={styles.meta}>Saved results side by side · no photos shown</Text>
        </View>
      </View>

      {SHOW_SAMPLE_PREVIEW ? (
        <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.devRow} style={styles.devScroll}>
          {Object.values(DEMO_SCENARIOS).map((item) => (
            <Pressable
              key={item.id}
              accessibilityRole="button"
              accessibilityState={{ selected: previewSampleId === item.id }}
              onPress={() => applySamplePreview(item.id)}
              style={[styles.devChip, previewSampleId === item.id && styles.devChipOn]}
            >
              <Text style={styles.devChipText}>Sample: {item.label}</Text>
            </Pressable>
          ))}
          {previewSampleId ? (
            <Pressable accessibilityRole="button" onPress={refresh} style={styles.devChip}>
              <Text style={styles.devChipText}>Back to my scans</Text>
            </Pressable>
          ) : null}
        </ScrollView>
      ) : null}

      {state === 'loading' ? (
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      ) : null}

      {comparable.length >= 2 ? (
        <View style={styles.pickRow}>
          <PickTile tone="blush" label="Earlier" assessment={earlier} onPress={() => setSheet('earlier')} disabled={!canPick} />
          <View style={styles.arrow}>
            <Ionicons name="arrow-forward" size={16} color={ui.inkSoft} />
          </View>
          <PickTile tone="sage" label="Newer" assessment={newer} onPress={() => setSheet('newer')} disabled={!canPick} />
        </View>
      ) : null}
      {sameScan ? <Text style={styles.hint}>Choose two different scans to compare.</Text> : null}

      {emptyMessage && !showResults && state !== 'loading' ? (
        <MessageBox kind={emptyMessage.kind} title={emptyMessage.title} errors={emptyMessage.detail ? [emptyMessage.detail] : []} />
      ) : null}

      {showResults
        ? rows.map((row) => (
            <View key={row.id} style={styles.card}>
              <View style={styles.cardHead}>
                <View style={[styles.icon, { backgroundColor: TONES.sage.bg }]}>
                  <Ionicons name="sparkles-outline" size={15} color={TONES.sage.ink} />
                </View>
                <Text style={[styles.cardTitle, styles.grow]}>{row.label}</Text>
              </View>
              <View style={[styles.blocks, wide && styles.blocksWide]}>
                <View style={[styles.block, { borderLeftColor: TONES.blush.ink }, wide && styles.grow]}>
                  <Text style={styles.tiny}>{earlier ? formatAssessmentDate(earlier.recordedOn) : 'Earlier'}</Text>
                  <Text style={styles.body}>{row.earlier}</Text>
                </View>
                <View style={[styles.block, { borderLeftColor: TONES.sage.ink }, wide && styles.grow]}>
                  <Text style={styles.tiny}>{newer ? formatAssessmentDate(newer.recordedOn) : 'Newer'}</Text>
                  <Text style={styles.body}>{row.newer}</Text>
                </View>
              </View>
              <Text style={styles.tiny}>
                {comparison?.limitationNotice || "Only text summaries are saved, so changes aren't measured in numbers."}
              </Text>
            </View>
          ))
        : null}

      <Modal visible={Boolean(sheet)} transparent statusBarTranslucent animationType="slide" onRequestClose={() => setSheet(null)}>
        <View style={styles.sheetWrap}>
          <Pressable style={styles.sheetBackdrop} onPress={() => setSheet(null)} accessibilityRole="button" accessibilityLabel="Close" />
          <View style={styles.sheet} accessibilityViewIsModal onAccessibilityEscape={() => setSheet(null)}>
            <View style={styles.sheetHandle} />
            <Text style={styles.sheetTitle}>{sheet === 'earlier' ? 'Earlier scan' : 'Newer scan'}</Text>
            <ScrollView style={styles.sheetScroll} contentContainerStyle={styles.sheetContent}>
              <View style={styles.group}>
                {comparable.map((item, index) => {
                  const on = item.id === (sheet === 'earlier' ? earlier?.id : newer?.id);
                  return (
                    <View key={item.id}>
                      {index ? <View style={styles.divider} /> : null}
                      <Pressable
                        accessibilityRole="radio"
                        accessibilityState={{ checked: on }}
                        onPress={() => choose(item.id)}
                        style={({ pressed }) => [styles.option, pressed && styles.pressed]}
                      >
                        <View style={[styles.icon, { backgroundColor: TONES.lavender.bg }]}>
                          <Ionicons name="scan" size={15} color={TONES.lavender.ink} />
                        </View>
                        <View style={styles.grow}>
                          <Text style={styles.cardTitle}>{formatAssessmentDate(item.recordedOn) || 'Scan'}</Text>
                          <Text style={styles.tiny}>{item.note}</Text>
                        </View>
                        {on ? <Ionicons name="checkmark" size={18} color={TONES.sage.ink} /> : null}
                      </Pressable>
                    </View>
                  );
                })}
              </View>
            </ScrollView>
          </View>
        </View>
      </Modal>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 32, alignItems: 'center' },
  pressed: { opacity: 0.8 },
  grow: { flex: 1, gap: 2 },
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, backgroundColor: ui.lavender, borderRadius: 24, paddingHorizontal: 16, paddingVertical: 14 },
  heroIcon: { width: 52, height: 52, borderRadius: 26, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  heroTitle: { fontFamily: font.bold, fontSize: 18, color: ui.ink },
  meta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  tiny: { fontFamily: font.regular, fontSize: 11, lineHeight: 16, color: ui.muted },
  hint: { fontFamily: font.medium, fontSize: 12, color: TONES.blush.ink },
  pickRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  pick: { flex: 1, backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 12, gap: 4 },
  pickHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  dot: { width: 8, height: 8, borderRadius: 4 },
  pickDate: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  change: { fontFamily: font.semibold, fontSize: 12, color: TONES.sage.ink },
  arrow: { width: 30, height: 30, borderRadius: 15, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, alignItems: 'center', justifyContent: 'center' },
  card: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 12, gap: 10 },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  icon: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  cardTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  blocks: { gap: 8 },
  blocksWide: { flexDirection: 'row' },
  block: { borderLeftWidth: 3, borderRadius: 4, backgroundColor: ui.page, paddingVertical: 8, paddingHorizontal: 10, gap: 2 },
  body: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.inkSoft },
  devScroll: { flexGrow: 0 },
  devRow: { gap: 8 },
  devChip: { borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, paddingVertical: 6, paddingHorizontal: 12 },
  devChipOn: { backgroundColor: ui.lavender, borderColor: ui.lavender },
  devChipText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  group: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 12 },
  divider: { height: 1, backgroundColor: ui.line },
  option: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 12 },
  sheetWrap: { flex: 1, justifyContent: 'flex-end' },
  sheetBackdrop: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: 'rgba(27,31,29,0.3)' },
  sheet: { gap: 12, backgroundColor: ui.page, borderTopLeftRadius: 24, borderTopRightRadius: 24, paddingHorizontal: 18, paddingTop: 10, paddingBottom: 24, maxHeight: '80%', width: '100%', maxWidth: 560, alignSelf: 'center' },
  sheetHandle: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, backgroundColor: ui.lineStrong, marginBottom: 4 },
  sheetTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  sheetScroll: { flexGrow: 0, flexShrink: 1 },
  sheetContent: { paddingBottom: 8 },
});
