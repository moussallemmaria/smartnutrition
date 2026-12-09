import { useCallback, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import { useFocusEffect, useRouter } from 'expo-router';
import { compareBodyAssessments, listComparableBodyAssessments } from '../../api/comparison';
import { Section } from '../../components/form';
import { ScreenShell } from '../../components/ScreenShell';
import { InfoNote, TextLink, TextLinks } from '../../components/modern';
import { MessageBox, PrimaryButton } from '../../components/ui';
import { showDevTools } from '../../lib/devFlags';
import { DEMO_SCENARIOS } from '../../lib/comparisonSample';
import {
  assessmentOptionLabel,
  buildSummaryComparisonRows,
  canShowComparisonResults,
  describeComparisonState,
  formatAssessmentDate,
  listComparableAssessments,
  resolveComparisonState,
  selectionSummary,
  toComparisonOption,
} from '../../lib/comparisonUi';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

// Developer-only sample scenarios: hidden unless EXPO_PUBLIC_SHOW_DEV_TOOLS=1.
const SHOW_SAMPLE_PREVIEW = showDevTools();

function AssessmentPicker({ title, tint, options, selectedId, onSelect, disabled }) {
  return (
    <View style={[styles.picker, { backgroundColor: tint }]}>
      <Text style={styles.pickerTitle}>{title}</Text>
      {options.length === 0 ? (
        <Text style={styles.pickerEmpty}>No completed assessments are available to select.</Text>
      ) : (
        options.map((assessment) => {
          const selected = assessment.id === selectedId;
          return (
            <Pressable
              key={assessment.id}
              accessibilityRole="button"
              accessibilityState={{ selected, disabled }}
              disabled={disabled}
              onPress={() => onSelect(assessment.id)}
              style={({ pressed }) => [
                styles.option,
                selected && styles.optionSelected,
                pressed && !disabled && { opacity: 0.85 },
              ]}
            >
              <Text style={styles.optionTitle}>{assessment.title}</Text>
              <Text style={styles.optionMeta}>{formatAssessmentDate(assessment.recordedOn)}</Text>
              <Text style={styles.optionNote}>{assessment.note}</Text>
            </Pressable>
          );
        })
      )}
    </View>
  );
}

function ComparisonResultCard({ row, wide }) {
  return (
    <View style={styles.resultCard}>
      <Text style={styles.resultLabel}>{row.label}</Text>
      <View style={[styles.resultColumns, wide && styles.resultColumnsWide]}>
        <View style={[styles.resultPane, { backgroundColor: colors.peach }]}>
          <Text style={styles.paneEyebrow}>Earlier</Text>
          <Text style={styles.paneBody}>{row.earlier}</Text>
        </View>
        <View style={[styles.resultPane, { backgroundColor: colors.green }]}>
          <Text style={styles.paneEyebrow}>Newer</Text>
          <Text style={styles.paneBody}>{row.newer}</Text>
        </View>
      </View>
      <Text style={styles.changeCaption}>{row.change}</Text>
    </View>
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
  const summary = selectionSummary(assessments, earlierId, newerId);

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

  return (
    <ScreenShell variant="modern"
      title="Comparison"
      subtitle="Compare an earlier completed body assessment with a newer one using saved results."
      onBack={() => router.back()}
    >
      <InfoNote
        title="Summaries only"
        details={[
          'Comparison shows stored assessment result text side by side.',
          'It does not invent numerical changes, and it never shows body photographs.',
        ]}
      />

      {SHOW_SAMPLE_PREVIEW ? (
        <Section
          icon="🎛️"
          tint={colors.lavender}
          title="Developer sample preview"
          description="Temporary sample scenarios for layout testing. They are not your account assessments."
        >
          <View style={styles.scenarioRow}>
            {Object.values(DEMO_SCENARIOS).map((item) => {
              const selected = previewSampleId === item.id;
              return (
                <Pressable
                  key={item.id}
                  accessibilityRole="button"
                  accessibilityState={{ selected }}
                  onPress={() => applySamplePreview(item.id)}
                  style={[styles.scenarioChip, selected && styles.scenarioChipSelected]}
                >
                  <Text style={[styles.scenarioChipText, selected && styles.scenarioChipTextSelected]}>
                    {item.label}
                  </Text>
                </Pressable>
              );
            })}
            {previewSampleId ? (
              <Pressable
                accessibilityRole="button"
                onPress={refresh}
                style={styles.scenarioChip}
              >
                <Text style={styles.scenarioChipText}>Back to my assessments</Text>
              </Pressable>
            ) : null}
          </View>
        </Section>
      ) : null}

      {state === 'loading' ? (
        <View style={styles.loadingBox}>
          <ActivityIndicator color={colors.focus} />
          <Text style={styles.loadingText}>Loading assessments…</Text>
        </View>
      ) : null}

      <Section
        icon="📋"
        tint={colors.blue}
        title="Choose assessments"
        description="Select one earlier and one newer completed assessment. Photo deletion does not remove a saved assessment result."
      >
        <View style={[styles.pickers, wide && styles.pickersWide]}>
          <AssessmentPicker
            title="Earlier assessment"
            tint={colors.peach}
            options={comparable}
            selectedId={earlierId}
            onSelect={(id) => {
              setEarlierId(id);
              setComparison(null);
            }}
            disabled={comparable.length < 2 || loading}
          />
          <AssessmentPicker
            title="Newer assessment"
            tint={colors.green}
            options={comparable}
            selectedId={newerId}
            onSelect={(id) => {
              setNewerId(id);
              setComparison(null);
            }}
            disabled={comparable.length < 2 || loading}
          />
        </View>
        {earlierId && newerId && earlierId === newerId ? (
          <Text style={styles.inlineHint}>Choose two different assessments to compare.</Text>
        ) : null}
        {comparable.length >= 2 ? (
          <PrimaryButton
            title={comparing ? 'Comparing…' : 'Compare selected assessments'}
            onPress={onCompare}
            loading={comparing}
            disabled={comparing || !earlierId || !newerId || earlierId === newerId}
            showArrow={false}
          />
        ) : null}
      </Section>

      {emptyMessage && !showResults ? (
        <MessageBox
          kind={emptyMessage.kind}
          title={emptyMessage.title}
          errors={emptyMessage.detail ? [emptyMessage.detail] : []}
        />
      ) : null}

      {showResults ? (
        <Section
          icon="↔️"
          tint={colors.yellow}
          title="Comparison results"
          description={summary}
        >
          <View style={styles.summaryBanner}>
            <Text style={styles.summaryBannerText}>{summary}</Text>
            <Text style={styles.summaryBannerMeta}>
              Earlier: {assessmentOptionLabel(comparable.find((item) => item.id === earlierId))}
            </Text>
            <Text style={styles.summaryBannerMeta}>
              Newer: {assessmentOptionLabel(comparable.find((item) => item.id === newerId))}
            </Text>
          </View>

          {rows.map((row) => (
            <ComparisonResultCard key={row.id} row={row} wide={wide} />
          ))}

          {(comparison?.limitationNotice || !previewSampleId) ? (
            <InfoNote
              title="What Comparison can show today"
              details={[
                comparison?.limitationNotice
                  || 'Body assessments currently store a text estimate summary only. Numerical comparisons need structured measurement fields that are not in the database yet.',
              ]}
            />
          ) : null}

          <View style={styles.legend}>
            <View style={[styles.legendSwatch, { backgroundColor: colors.peach }]} />
            <Text style={styles.legendText}>Earlier assessment</Text>
            <View style={[styles.legendSwatch, { backgroundColor: colors.green }]} />
            <Text style={styles.legendText}>Newer assessment</Text>
          </View>
        </Section>
      ) : null}

      <TextLinks>
        <TextLink title="Go to AI Assessment" onPress={() => router.push('/assessment')} />
      </TextLinks>
    </ScreenShell>
  );
}

const styles = calmSheet({
  scenarioRow: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
  scenarioChip: {
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    borderRadius: radius.pill,
    paddingHorizontal: 12,
    paddingVertical: 8,
  },
  scenarioChipSelected: {
    backgroundColor: colors.lavender,
    borderColor: colors.focus,
  },
  scenarioChipText: {
    color: colors.text,
    fontSize: 12,
    fontWeight: '600',
  },
  scenarioChipTextSelected: {
    color: colors.buttonText,
  },
  loadingBox: {
    alignItems: 'center',
    gap: 10,
    paddingVertical: 16,
  },
  loadingText: {
    color: colors.muted,
    fontSize: 14,
  },
  pickers: {
    gap: 12,
  },
  pickersWide: {
    flexDirection: 'row',
  },
  picker: {
    flex: 1,
    borderRadius: radius.card,
    padding: 12,
    gap: 8,
  },
  pickerTitle: {
    fontSize: 15,
    fontWeight: '800',
    color: colors.text,
  },
  pickerEmpty: {
    color: colors.muted,
    fontSize: 13,
  },
  option: {
    backgroundColor: colors.white,
    borderRadius: radius.tile,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 12,
    gap: 2,
  },
  optionSelected: {
    borderColor: colors.focus,
    borderWidth: 2,
  },
  optionTitle: {
    fontSize: 14,
    fontWeight: '700',
    color: colors.text,
  },
  optionMeta: {
    fontSize: 13,
    color: colors.buttonText,
    fontWeight: '600',
  },
  optionNote: {
    fontSize: 12,
    color: colors.muted,
    marginTop: 2,
  },
  inlineHint: {
    color: colors.warning,
    fontSize: 13,
    marginTop: 4,
  },
  summaryBanner: {
    backgroundColor: colors.white,
    borderRadius: radius.tile,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 14,
    gap: 4,
  },
  summaryBannerText: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  summaryBannerMeta: {
    fontSize: 12,
    color: colors.muted,
  },
  resultCard: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 14,
    gap: 10,
  },
  resultLabel: {
    fontSize: 14,
    fontWeight: '800',
    color: colors.text,
  },
  resultColumns: {
    gap: 8,
  },
  resultColumnsWide: {
    flexDirection: 'row',
  },
  resultPane: {
    flex: 1,
    borderRadius: radius.tile,
    padding: 12,
    gap: 4,
  },
  paneEyebrow: {
    fontSize: 11,
    fontWeight: '700',
    textTransform: 'uppercase',
    letterSpacing: 0.4,
    color: colors.muted,
  },
  paneBody: {
    fontSize: 13,
    color: colors.text,
    lineHeight: 18,
  },
  changeCaption: {
    fontSize: 12,
    color: colors.muted,
  },
  legend: {
    flexDirection: 'row',
    alignItems: 'center',
    flexWrap: 'wrap',
    gap: 8,
  },
  legendSwatch: {
    width: 14,
    height: 14,
    borderRadius: 4,
  },
  legendText: {
    fontSize: 12,
    color: colors.muted,
    marginRight: 8,
  },
});
